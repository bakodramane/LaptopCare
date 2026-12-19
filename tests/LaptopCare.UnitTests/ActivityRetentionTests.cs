using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Persistence;
using LaptopCare.Application.Services;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Localization;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class ActivityRetentionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 2, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string _directory;

    public ActivityRetentionTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "LaptopCareRetentionTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    private string PathFor(string fileName) => Path.Combine(_directory, fileName);

    private static ActivityRecord RecordAt(
        DateTimeOffset timestampUtc,
        MaintenanceActionId action = MaintenanceActionId.ReviewTemporaryFiles,
        ActivityOutcome outcome = ActivityOutcome.OpenedSettings) =>
        new(Guid.NewGuid(), timestampUtc, action, outcome, ErrorCategory.None);

    private static async Task<JsonActivityStore> SeedAsync(
        string path,
        IEnumerable<ActivityRecord> records,
        int maxEntries = 200)
    {
        var store = new JsonActivityStore(path, new FixedClock(Now), retentionDays: null, maxEntries: maxEntries);
        foreach (var record in records)
        {
            await store.AppendAsync(record, CancellationToken.None);
        }

        return store;
    }

    [Fact]
    public void Settings_DefaultHasNoAgeLimitAndNormalizesInvalidValues()
    {
        Assert.Null(AppSettings.Default.ActivityRetentionDays);
        Assert.Equal(SupportedLanguage.Auto, AppSettings.Default.Language);

        foreach (var invalid in new int?[] { -1, 0, 1, 6, 8, 14, 29, 31, 89, 91, 365, int.MaxValue })
        {
            var normalized = new AppSettings(1, SupportedLanguage.English, invalid).Normalized();
            Assert.Null(normalized.ActivityRetentionDays);
            Assert.Equal(SupportedLanguage.English, normalized.Language);
        }

        foreach (var valid in new[] { 7, 30, 90 })
        {
            Assert.Equal(valid, new AppSettings(1, SupportedLanguage.English, valid).Normalized().ActivityRetentionDays);
        }

        Assert.Equal(ActivityRetentionPolicy.SupportedAgeDays, new[] { 7, 30, 90 });
    }

    [Fact]
    public async Task SettingsStore_LoadsOldFileWithoutRetentionAndSafelyHandlesInvalidValues()
    {
        var path = PathFor("settings.json");
        var store = new JsonSettingsStore(path);

        await File.WriteAllTextAsync(path, """{ "schemaVersion": 1, "language": "fr" }""");
        var oldSettings = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(SupportedLanguage.French, oldSettings.Language);
        Assert.Null(oldSettings.ActivityRetentionDays);

        foreach (var raw in new[] { "0", "-7", "1", "15", "365" })
        {
            await File.WriteAllTextAsync(
                path,
                $$"""{ "schemaVersion": 1, "language": "fr", "activityRetentionDays": {{raw}} }""");
            var settings = await store.LoadAsync(CancellationToken.None);
            Assert.Equal(SupportedLanguage.French, settings.Language);
            Assert.Null(settings.ActivityRetentionDays);
        }

        await File.WriteAllTextAsync(
            path,
            """{ "schemaVersion": 1, "language": "fr", "activityRetentionDays": "not-a-number" }""");
        Assert.Equal(AppSettings.Default, await store.LoadAsync(CancellationToken.None));

        foreach (var valid in new[] { 7, 30, 90 })
        {
            await store.SaveAsync(new AppSettings(1, SupportedLanguage.French, valid), CancellationToken.None);
            var loaded = await store.LoadAsync(CancellationToken.None);
            Assert.Equal(valid, loaded.ActivityRetentionDays);
            Assert.Equal(SupportedLanguage.French, loaded.Language);
        }

        await store.SaveAsync(new AppSettings(1, SupportedLanguage.English, 14), CancellationToken.None);
        var normalized = await store.LoadAsync(CancellationToken.None);
        Assert.Null(normalized.ActivityRetentionDays);
        Assert.Equal(SupportedLanguage.English, normalized.Language);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void RetentionPolicy_ExactCutoffKeepsBoundaryRecordAndRemovesOlderRecords()
    {
        var cutoff = Now - TimeSpan.FromDays(7);
        var beforeCutoff = RecordAt(cutoff.AddTicks(-1));
        var atCutoff = RecordAt(cutoff);
        var afterCutoff = RecordAt(cutoff.AddTicks(1));

        var retained = ActivityRetentionPolicy.Apply(
            [beforeCutoff, atCutoff, afterCutoff],
            Now,
            ageDays: 7,
            maxEntries: 200);

        Assert.Equal([atCutoff, afterCutoff], retained);
        Assert.Equal(cutoff, ActivityRetentionPolicy.GetCutoffUtc(Now, 7));
        Assert.Null(ActivityRetentionPolicy.GetCutoffUtc(Now, null));
        Assert.Null(ActivityRetentionPolicy.GetCutoffUtc(Now, 14));
    }

    [Fact]
    public async Task Store_AppliesExactCutoffOnLoadAppendAndExplicitChange()
    {
        var path = PathFor("activity.json");
        var cutoff = Now - TimeSpan.FromDays(30);
        var old = RecordAt(cutoff.AddTicks(-1));
        var boundary = RecordAt(cutoff);
        var fresh = RecordAt(Now.AddMinutes(-5));
        await SeedAsync(path, [old, boundary, fresh]);

        var store = new JsonActivityStore(path, new FixedClock(Now), retentionDays: 30);
        Assert.Equal([boundary, fresh], await store.LoadAsync(CancellationToken.None));

        var appended = RecordAt(Now);
        await store.AppendAsync(appended, CancellationToken.None);
        Assert.Equal([boundary, fresh, appended], await store.LoadAsync(CancellationToken.None));

        var retained = await store.ApplyRetentionAsync(7, CancellationToken.None);
        Assert.Equal([fresh, appended], retained);
        Assert.Equal([fresh, appended], await store.LoadAsync(CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task Store_KeepsRecordCountBoundWithDefaultAndAgeRetention()
    {
        var defaultPath = PathFor("default-activity.json");
        var defaultRecords = Enumerable.Range(0, 205)
            .Select(index => RecordAt(Now.AddMinutes(-205 + index)))
            .ToArray();
        await SeedAsync(defaultPath, defaultRecords);
        var defaultStore = new JsonActivityStore(defaultPath, new FixedClock(Now));
        var loadedDefault = await defaultStore.LoadAsync(CancellationToken.None);
        Assert.Equal(200, loadedDefault.Count);
        Assert.Equal(defaultRecords[^200], loadedDefault[0]);
        Assert.Equal(defaultRecords[^1], loadedDefault[^1]);

        var agedPath = PathFor("aged-activity.json");
        var agedRecords = Enumerable.Range(0, 5)
            .Select(index => RecordAt(Now.AddDays(-1).AddMinutes(index)))
            .ToArray();
        await SeedAsync(agedPath, agedRecords, maxEntries: 3);
        var agedStore = new JsonActivityStore(agedPath, new FixedClock(Now), retentionDays: 7, maxEntries: 3);
        var loadedAged = await agedStore.LoadAsync(CancellationToken.None);
        Assert.Equal(3, loadedAged.Count);
        Assert.Equal(agedRecords[^3], loadedAged[0]);
        Assert.Equal(agedRecords[^2], loadedAged[1]);
        Assert.Equal(agedRecords[^1], loadedAged[2]);

        await agedStore.AppendAsync(RecordAt(Now), CancellationToken.None);
        var afterAppend = await agedStore.LoadAsync(CancellationToken.None);
        Assert.Equal(3, afterAppend.Count);
        Assert.Equal(agedRecords[^2], afterAppend[0]);
        Assert.Equal(agedRecords[^1], afterAppend[1]);
        Assert.Equal(Now, afterAppend[2].TimestampUtc);
    }

    [Fact]
    public async Task Store_RetainsWellFormedFutureTimestampsAndDropsMalformedTimestamps()
    {
        var path = PathFor("activity.json");
        var future = RecordAt(Now.AddDays(2));
        await SeedAsync(path, [future, RecordAt(Now.AddHours(-1))]);

        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "entries": [
                { "id": "11111111-1111-1111-1111-111111111111", "timestampUtc": "2026-02-03T12:00:00+00:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "22222222-2222-2222-2222-222222222222", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "33333333-3333-3333-3333-333333333333", "timestampUtc": "2026-02-01T10:00:00+02:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "44444444-4444-4444-4444-444444444444", "timestampUtc": "2026-02-01T10:00:00+00:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" }
              ]
            }
            """);

        var store = new JsonActivityStore(path, new FixedClock(Now), retentionDays: 7, maxEntries: 3);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(2, loaded.Count);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 12, 0, 0, TimeSpan.Zero), loaded[0].TimestampUtc);
        Assert.Equal(new DateTimeOffset(2026, 2, 1, 10, 0, 0, TimeSpan.Zero), loaded[1].TimestampUtc);
        Assert.All(loaded, record => Assert.Equal(TimeSpan.Zero, record.TimestampUtc.Offset));

        await store.AppendAsync(RecordAt(Now), CancellationToken.None);
        var afterAppend = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(3, afterAppend.Count);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 12, 0, 0, TimeSpan.Zero), afterAppend[0].TimestampUtc);
    }

    [Fact]
    public async Task Store_RetentionWritesOnlyRedactedStructuredRecords()
    {
        var path = PathFor("activity.json");
        var old = RecordAt(Now.AddDays(-40), MaintenanceActionId.ReviewTemporaryFiles, ActivityOutcome.OpenedSettings);
        var fresh = RecordAt(Now.AddMinutes(-1), MaintenanceActionId.OpenInstalledApps, ActivityOutcome.OpenedSettings);
        await SeedAsync(path, [old, fresh]);

        var store = new JsonActivityStore(path, new FixedClock(Now), retentionDays: 30);
        var retained = await store.ApplyRetentionAsync(30, CancellationToken.None);

        Assert.Equal([fresh], retained);
        var json = await File.ReadAllTextAsync(path);
        Assert.Contains("openInstalledApps", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ms-settings", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("uninstall", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("command", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("path", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MaintenanceAction_RetentionPruningDoesNotChangeActionOutcomeOrRedaction()
    {
        var path = PathFor("activity.json");
        var old = RecordAt(Now.AddDays(-20));
        await SeedAsync(path, [old]);
        var store = new JsonActivityStore(path, new FixedClock(Now), retentionDays: 7);
        var launcher = new FakePlatformLauncher();
        var service = new MaintenanceActionService(launcher, store, new FixedClock(Now));

        var result = await service.InvokeAsync(MaintenanceActionId.OpenTaskManager);

        Assert.Equal(LaunchStatus.Opened, result.Launch.Status);
        Assert.Equal(ActivityOutcome.OpenedTool, result.Outcome);
        Assert.True(result.HistorySaved);
        Assert.Equal([LaunchTarget.TaskManager], launcher.Calls);
        var loaded = await store.LoadAsync(CancellationToken.None);
        var record = Assert.Single(loaded);
        Assert.Equal(MaintenanceActionId.OpenTaskManager, record.Action);
        Assert.Equal(ActivityOutcome.OpenedTool, record.Outcome);
        Assert.Equal(Now, record.TimestampUtc);
        Assert.NotEqual(old.Id, record.Id);
    }

    [Fact]
    public async Task MaintenanceAction_HistoryWriteFailureStillLeavesActionOutcomeUnchanged()
    {
        var store = new InMemoryActivityStore
        {
            OnAppend = _ => throw new IOException("simulated history write failure"),
        };
        var launcher = new FakePlatformLauncher();
        var service = new MaintenanceActionService(launcher, store, new FixedClock(Now));

        var result = await service.InvokeAsync(MaintenanceActionId.OpenInstalledApps);

        Assert.Equal(LaunchStatus.Opened, result.Launch.Status);
        Assert.Equal(ActivityOutcome.OpenedSettings, result.Outcome);
        Assert.False(result.HistorySaved);
        Assert.Equal([LaunchTarget.AppsFeaturesSettings], launcher.Calls);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
