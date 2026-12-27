using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Persistence;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Localization;
using LaptopCare.Application.Services;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _directory;

    public PersistenceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "LaptopCareTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    private string PathFor(string fileName) => Path.Combine(_directory, fileName);

    private static ActivityRecord CreateRecord(int index, MaintenanceActionId action = MaintenanceActionId.ReviewTemporaryFiles) =>
        new(
            Guid.NewGuid(),
            new DateTimeOffset(2026, 1, 2, 3, 4, index, TimeSpan.Zero),
            action,
            ActivityOutcome.OpenedSettings,
            ErrorCategory.None);

    [Fact]
    public async Task ActivityStore_RoundTripsEntriesInOrder()
    {
        var store = new JsonActivityStore(PathFor("activity.json"));
        var first = CreateRecord(1);
        var second = CreateRecord(2, MaintenanceActionId.OpenTaskManager);

        await store.AppendAsync(first, CancellationToken.None);
        await store.AppendAsync(second, CancellationToken.None);

        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(new[] { first, second }, loaded);
    }

    [Fact]
    public async Task ActivityStore_IsMissingFileEmptyAndBounded()
    {
        var store = new JsonActivityStore(PathFor("activity.json"), maxEntries: 3);

        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        for (var index = 0; index < 5; index++)
        {
            await store.AppendAsync(CreateRecord(index), CancellationToken.None);
        }

        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(3, loaded.Count);
        Assert.Equal(new[] { 2, 3, 4 }, loaded.Select(record => record.TimestampUtc.Second).ToArray());
    }

    [Fact]
    public async Task ActivityStore_RecoversFromCorruptFile()
    {
        var path = PathFor("activity.json");
        await File.WriteAllTextAsync(path, "{ not valid json");
        var store = new JsonActivityStore(path);

        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        var record = CreateRecord(1);
        await store.AppendAsync(record, CancellationToken.None);

        Assert.Equal(new[] { record }, await store.LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ActivityStore_DropsInvalidEntriesAndWrongSchema()
    {
        var path = PathFor("activity.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 99, "entries": [] }""");
        var store = new JsonActivityStore(path);
        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "entries": [
                { "id": "00000000-0000-0000-0000-000000000000", "timestampUtc": "2026-01-02T03:04:05+00:00", "action": "ReviewTemporaryFiles", "outcome": "OpenedSettings", "errorCategory": "None" },
                { "id": "11111111-1111-1111-1111-111111111111", "timestampUtc": "2026-01-02T03:04:05+00:00", "action": "ReviewTemporaryFiles", "outcome": "OpenedSettings", "errorCategory": "None" }
              ]
            }
            """);
        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.Single(loaded);
    }

    [Fact]
    public async Task ActivityStore_ClearEmptiesFileAndLeavesNoTemporaryFiles()
    {
        var path = PathFor("activity.json");
        var store = new JsonActivityStore(path);
        await store.AppendAsync(CreateRecord(1), CancellationToken.None);

        await store.ClearAsync(CancellationToken.None);

        Assert.Empty(await store.LoadAsync(CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task ActivityStore_WritesOnlyRedactedFields()
    {
        var path = PathFor("activity.json");
        var store = new JsonActivityStore(path);
        await store.AppendAsync(CreateRecord(1), CancellationToken.None);

        var json = await File.ReadAllTextAsync(path);

        Assert.Contains("schemaVersion", json, StringComparison.Ordinal);
        Assert.Contains("openedSettings", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ms-settings", json, StringComparison.Ordinal);
        Assert.DoesNotContain("cleanmgr", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("path", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("command", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstalledAppsHandoff_WritesOnlyStructuredRedactedOutcome()
    {
        var path = PathFor("activity.json");
        var store = new JsonActivityStore(path);
        var launcher = new FakePlatformLauncher();
        var service = new MaintenanceActionService(launcher, store, new FakeClock());

        var result = await service.InvokeAsync(MaintenanceActionId.OpenInstalledApps);

        Assert.Equal(LaunchStatus.Opened, result.Launch.Status);
        Assert.Equal(ActivityOutcome.OpenedSettings, result.Outcome);
        Assert.Equal(new[] { LaunchTarget.AppsFeaturesSettings }, launcher.Calls);
        var json = await File.ReadAllTextAsync(path);
        Assert.Contains("openInstalledApps", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("openedSettings", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ms-settings", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("appsfeatures", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("uninstallstring", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("quietuninstallstring", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("registry", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("displayname", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("publisher", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("estimatedsize", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SettingsStore_MissingFileReturnsDefaults()
    {
        var store = new JsonSettingsStore(PathFor("settings.json"));

        var settings = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(AppSettings.Default, settings);
        Assert.Equal(SupportedLanguage.Auto, settings.Language);
    }

    [Fact]
    public async Task SettingsStore_RoundTripsAndNormalizes()
    {
        var store = new JsonSettingsStore(PathFor("settings.json"));

        await store.SaveAsync(new AppSettings(1, SupportedLanguage.French), CancellationToken.None);
        Assert.Equal(SupportedLanguage.French, (await store.LoadAsync(CancellationToken.None)).Language);

        await store.SaveAsync(new AppSettings(1, "not-a-language"), CancellationToken.None);
        Assert.Equal(SupportedLanguage.Auto, (await store.LoadAsync(CancellationToken.None)).Language);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task SettingsStore_RecoversFromCorruptFileAndBacksItUpOnSave()
    {
        var path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, "corrupt");
        var store = new JsonSettingsStore(path);

        Assert.Equal(AppSettings.Default, await store.LoadAsync(CancellationToken.None));

        await store.SaveAsync(new AppSettings(1, SupportedLanguage.English), CancellationToken.None);

        Assert.True(File.Exists(path + ".corrupt"));
        Assert.Equal(SupportedLanguage.English, (await store.LoadAsync(CancellationToken.None)).Language);
    }

    [Fact]
    public async Task SettingsStore_WrongSchemaFallsBackToDefaults()
    {
        var path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 42, "language": "fr" }""");
        var store = new JsonSettingsStore(path);

        var settings = await store.LoadAsync(CancellationToken.None);

        Assert.Equal(AppSettings.Default, settings);
    }

    [Fact]
    public async Task SettingsStore_TruncatedAndUnknownFieldsLoadSafely()
    {
        var path = PathFor("settings.json");
        var store = new JsonSettingsStore(path);

        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 1, \"language\": \"klingon\", \"activityRetentionDays\": 999, \"unexpectedField\": true }");
        var unknown = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(SupportedLanguage.Auto, unknown.Language);
        Assert.Null(unknown.ActivityRetentionDays);

        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 1 }");
        var missing = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(SupportedLanguage.Auto, missing.Language);
        Assert.Null(missing.ActivityRetentionDays);

        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 1, \"language\": \"fr\", \"activityRetentionDays\": 30, \"another\": [1,2,3] }");
        var extra = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(SupportedLanguage.French, extra.Language);
        Assert.Equal(30, extra.ActivityRetentionDays);

        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 1, \"language\":");
        var truncated = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(AppSettings.Default, truncated);

        var originalBytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(AppSettings.Default, await store.LoadAsync(CancellationToken.None));
        var afterBytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(originalBytes, afterBytes);
    }

    [Fact]
    public async Task ActivityStore_TruncatedAndWrongRootTypeReturnEmpty()
    {
        var path = PathFor("activity.json");
        var store = new JsonActivityStore(path);

        await File.WriteAllTextAsync(path, "{ \"schemaVersion\": 1, \"entries\": [");
        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        await File.WriteAllTextAsync(path, "[]");
        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        await File.WriteAllTextAsync(path, "\"not an object\"");
        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        await File.WriteAllTextAsync(path, "null");
        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        var originalBytes = await File.ReadAllBytesAsync(path);
        Assert.Empty(await store.LoadAsync(CancellationToken.None));
        var afterBytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(originalBytes, afterBytes);
    }

    [Fact]
    public async Task ActivityStore_MixedValidInvalidNonUtcAndFutureEntriesFiltersSafely()
    {
        var path = PathFor("activity.json");
        var now = new DateTimeOffset(2026, 2, 1, 12, 0, 0, TimeSpan.Zero);
        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "entries": [
                { "id": "11111111-1111-1111-1111-111111111111", "timestampUtc": "2026-02-03T12:00:00+00:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "00000000-0000-0000-0000-000000000000", "timestampUtc": "2026-02-01T10:00:00+00:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "22222222-2222-2222-2222-222222222222", "timestampUtc": "2026-02-01T10:00:00+02:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "33333333-3333-3333-3333-333333333333", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" },
                { "id": "00000000-0000-0000-0000-000000000000", "timestampUtc": "2026-02-01T10:00:00+00:00", "action": "OpenTaskManager", "outcome": "OpenedTool", "errorCategory": "None" }
              ]
            }
            """);
        var store = new JsonActivityStore(path);
        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.Single(loaded);
        Assert.Equal(new Guid("11111111-1111-1111-1111-111111111111"), loaded[0].Id);
    }

    private const string FutureSettings = """{"schemaVersion":2,"language":"fr","future":true}""";
    private const string FutureHistory = """{"schemaVersion":2,"entries":[],"future":true}""";
    private const string FutureHistoryWithRecord = """
        {"schemaVersion":2,"entries":[
          {"id":"11111111-1111-1111-1111-111111111111","timestampUtc":"2026-01-02T03:04:05+00:00",
           "action":"OpenTaskManager","outcome":"OpenedTool","errorCategory":"None"}
        ],"future":true}
        """;

    [Theory]
    [InlineData(FutureSettings)]
    [InlineData("""{"schemaVersion":4294967296,"future":true}""")]
    [InlineData("""{"language":{"code":"fr"},"SCHEMAVERSION":2,"future":true}""")]
    public async Task SettingsStore_RefusesToReplaceUnsupportedSettings(string json)
    {
        var path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, json);
        var original = await File.ReadAllBytesAsync(path);
        var store = new JsonSettingsStore(path);
        Assert.Equal(AppSettings.Default, await store.LoadAsync(CancellationToken.None));

        var failure = await Record.ExceptionAsync(() => store.SaveAsync(AppSettings.Default, CancellationToken.None));

        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.IsAssignableFrom<IOException>(failure);
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    public static TheoryData<byte[]> UndecodableNames => new()
    {
        new byte[] { (byte)'{', (byte)'"', 0xff, (byte)'"', (byte)':', (byte)'1', (byte)'}' },
        """{"\uD800":1}"""u8.ToArray(),
        """{"schemaVersion":2,"\uD800":1}"""u8.ToArray(),
    };

    [Theory]
    [MemberData(nameof(UndecodableNames))]
    public async Task SettingsStore_PreservesFileWithUndecodablePropertyName(byte[] original)
    {
        var path = PathFor("settings.json");
        await File.WriteAllBytesAsync(path, original);
        var store = new JsonSettingsStore(path);

        Assert.Equal(AppSettings.Default, await store.LoadAsync(CancellationToken.None));
        await Assert.ThrowsAnyAsync<IOException>(() => store.SaveAsync(AppSettings.Default, CancellationToken.None));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task SettingsStore_ReadsCurrentJsonWithUtf8Bom()
    {
        var path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, """{"schemaVersion":1,"language":"fr"}""", System.Text.Encoding.UTF8);
        var store = new JsonSettingsStore(path);

        Assert.Equal("fr", (await store.LoadAsync(CancellationToken.None)).Language);
        await store.SaveAsync(AppSettings.Default, CancellationToken.None);
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task SettingsStore_PreservesCorruptOriginalWhenBackupFails()
    {
        var path = PathFor("settings.json");
        await File.WriteAllTextAsync(path, "{");
        var original = await File.ReadAllBytesAsync(path);
        Directory.CreateDirectory(path + ".corrupt");
        var store = new JsonSettingsStore(path);

        var failure = await Record.ExceptionAsync(() => store.SaveAsync(AppSettings.Default, CancellationToken.None));

        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.True(failure is IOException or UnauthorizedAccessException);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public async Task SettingsStore_RefusesToReplaceFileBeyondReaderLimits()
    {
        var path = PathFor("settings.json");
        var store = new JsonSettingsStore(path);
        var deepValue = new string('[', 66) + "0" + new string(']', 66);
        var oversizedValue = '"' + new string('x', 4 * 1024 * 1024) + '"';
        foreach (var (value, version) in new[] { (deepValue, 2), (oversizedValue, 1) })
        {
            await File.WriteAllTextAsync(path, $$"""{"future":{{value}},"schemaVersion":{{version}}}""");
            var original = await File.ReadAllBytesAsync(path);
            Assert.Equal(AppSettings.Default, await store.LoadAsync(CancellationToken.None));

            var failure = await Record.ExceptionAsync(() => store.SaveAsync(AppSettings.Default, CancellationToken.None));

            Assert.Equal(original, await File.ReadAllBytesAsync(path));
            Assert.IsAssignableFrom<IOException>(failure);
            Assert.Equal([path], Directory.GetFiles(_directory));
        }
    }

    [Theory]
    [InlineData(FutureHistory)]
    [InlineData(FutureHistoryWithRecord)]
    [InlineData("""{"entries":{"records":[]},"SchemaVersion":2,"future":true}""")]
    public async Task ActivityStore_RefusesAppendToUnsupportedHistory(string json)
    {
        var path = PathFor("activity.json");
        await File.WriteAllTextAsync(path, json);
        var original = await File.ReadAllBytesAsync(path);
        var store = new JsonActivityStore(path);
        Assert.Empty(await store.LoadAsync(CancellationToken.None));

        var failure = await Record.ExceptionAsync(() =>
            store.AppendAsync(CreateRecord(1, MaintenanceActionId.OpenTaskManager), CancellationToken.None));

        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.IsAssignableFrom<IOException>(failure);
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task ActivityStore_UnsupportedHistoryRejectsRetentionButAllowsExplicitClear()
    {
        var path = PathFor("activity.json");
        await File.WriteAllTextAsync(path, FutureHistoryWithRecord);
        var original = await File.ReadAllBytesAsync(path);
        var store = new JsonActivityStore(path);

        var failure = await Record.ExceptionAsync(() => store.ApplyRetentionAsync(7, CancellationToken.None));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.IsAssignableFrom<IOException>(failure);

        await store.ClearAsync(CancellationToken.None);
        Assert.Empty(await store.LoadAsync(CancellationToken.None));
        Assert.DoesNotContain("future", await File.ReadAllTextAsync(path));
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task UnsupportedHistory_ReportsUnsavedAfterSingleSuccessfulHandoff()
    {
        var path = PathFor("activity.json");
        await File.WriteAllTextAsync(path, FutureHistoryWithRecord);
        var original = await File.ReadAllBytesAsync(path);
        var launcher = new FakePlatformLauncher();
        var service = new MaintenanceActionService(launcher, new JsonActivityStore(path), new FakeClock());

        var result = await service.InvokeAsync(MaintenanceActionId.OpenTaskManager);

        Assert.Equal([LaunchTarget.TaskManager], launcher.Calls);
        Assert.Equal(LaunchStatus.Opened, result.Launch.Status);
        Assert.Equal(ActivityOutcome.OpenedTool, result.Outcome);
        Assert.False(result.HistorySaved);
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Stores_RejectRoutineWritesWhileFilesCannotBeReadAndAllowRetry()
    {
        var settingsPath = PathFor("settings.json");
        var historyPath = PathFor("activity.json");
        var settings = new JsonSettingsStore(settingsPath);
        var history = new JsonActivityStore(historyPath);
        await settings.SaveAsync(new AppSettings(1, "fr"), CancellationToken.None);
        await history.AppendAsync(CreateRecord(0), CancellationToken.None);
        var originalSettings = await File.ReadAllBytesAsync(settingsPath);
        var originalHistory = await File.ReadAllBytesAsync(historyPath);

        using (File.Open(settingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(historyPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(AppSettings.Default, await settings.LoadAsync(CancellationToken.None));
            Assert.Empty(await history.LoadAsync(CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => settings.SaveAsync(AppSettings.Default, CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => history.AppendAsync(CreateRecord(1), CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => history.ApplyRetentionAsync(7, CancellationToken.None));
        }

        Assert.Equal(originalSettings, await File.ReadAllBytesAsync(settingsPath));
        Assert.Equal(originalHistory, await File.ReadAllBytesAsync(historyPath));
        await settings.SaveAsync(AppSettings.Default, CancellationToken.None);
        await history.ClearAsync(CancellationToken.None);
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
    }

    [Fact]
    public async Task ActivityStore_FailedClearCleansUpAndReleasesGate()
    {
        var path = PathFor("activity.json");
        Directory.CreateDirectory(path);
        var store = new JsonActivityStore(path);

        var failure = await Record.ExceptionAsync(() => store.ClearAsync(CancellationToken.None));

        Assert.True(failure is IOException or UnauthorizedAccessException);
        Assert.Empty(Directory.GetFiles(_directory));
        Directory.Delete(path);
        await store.ClearAsync(CancellationToken.None);
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task ActivityStore_CancelledOperationsPreserveHistoryAndConcurrentAppendsSucceed()
    {
        var path = PathFor("activity.json");
        var store = new JsonActivityStore(path);
        var first = CreateRecord(0);
        await store.AppendAsync(first, CancellationToken.None);
        var original = await File.ReadAllBytesAsync(path);
        var cancelled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.AppendAsync(CreateRecord(1), cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ApplyRetentionAsync(7, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ClearAsync(cancelled));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));

        var records = Enumerable.Range(1, 8).Select(index => CreateRecord(index)).ToList();
        await Task.WhenAll(records.Select(record => store.AppendAsync(record, CancellationToken.None)));

        var loaded = await store.LoadAsync(CancellationToken.None);
        Assert.Equal(records.Prepend(first).OrderBy(record => record.Id), loaded.OrderBy(record => record.Id));
        Assert.Equal([path], Directory.GetFiles(_directory));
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
}
