using System.IO;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class ActivityRetentionRaceTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public async Task RetentionThenLanguage_QueuedLanguageSaveDoesNotRestoreOldRetention()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.SaveHandlers.Enqueue(GatedSave(firstSave, harness.Calls));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = Retention(viewModel, 7);
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "retention save start");
        viewModel.SelectedLanguage = Language(viewModel, "fr");
        Assert.Equal("fr", harness.Localization.Preference);
        Assert.Equal("fr", viewModel.SelectedLanguage.Preference);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
        Assert.Single(harness.Settings.Attempts);
        AssertCountTwo(harness.Activity.Records);
        AssertCountTwo(viewModel.Entries);

        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 2 &&
                  harness.Activity.Records.Count == 1 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSaved,
            "retention then language settlement");

        Assert.Equal(new AppSettings(1, "fr", 7), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "en-GB", 7), new AppSettings(1, "fr", 7)],
            harness.Settings.Attempts);
        Assert.Equal(["settings", "history:7", "settings"], harness.Calls.Snapshot());
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(7, harness.Activity.RetentionDays);
        Assert.Single(harness.Activity.Records);
        Assert.Single(viewModel.Entries);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);

        await viewModel.ExportDiagnosticReportAsync();
        var report = Assert.Single(harness.Report.Saves);
        Assert.Contains(
            harness.Localization.Current.Format("Report.Activity.Entries", 1),
            report.Content,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LanguageThenRetention_DelayedLanguageSaveUsesLatestRetentionAfterItCompletes()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.SaveHandlers.Enqueue(GatedSave(firstSave, harness.Calls));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedLanguage = Language(viewModel, "fr");
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "language save start");
        viewModel.SelectedRetention = Retention(viewModel, 7);
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Single(harness.Settings.Attempts);
        AssertCountTwo(harness.Activity.Records);

        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 2 &&
                  harness.Activity.Records.Count == 1 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSaved,
            "language then retention settlement");

        Assert.Equal(new AppSettings(1, "fr", 7), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "fr", null), new AppSettings(1, "fr", 7)],
            harness.Settings.Attempts);
        Assert.Equal(["settings", "settings", "history:7"], harness.Calls.Snapshot());
        Assert.Equal("fr", viewModel.SelectedLanguage.Preference);
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(7, harness.Activity.RetentionDays);
        Assert.Single(harness.Activity.Records);
        Assert.Single(viewModel.Entries);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
    }

    [Fact]
    public async Task RapidChanges_SerializeCompleteRecordsAndLastSelectionsWin()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.SaveHandlers.Enqueue(GatedSave(firstSave, harness.Calls));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = Retention(viewModel, 7);
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "first rapid save start");
        viewModel.SelectedRetention = Retention(viewModel, 30);
        viewModel.SelectedLanguage = Language(viewModel, "fr");
        Assert.Equal(30, viewModel.SelectedRetention.Days);
        Assert.Equal("fr", harness.Localization.Preference);
        Assert.Single(harness.Settings.Attempts);

        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 3 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSaved,
            "rapid changes settlement");

        Assert.Equal(new AppSettings(1, "fr", 30), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "en-GB", 7), new AppSettings(1, "fr", 30), new AppSettings(1, "fr", 30)],
            harness.Settings.Attempts);
        Assert.Equal(
            ["settings", "history:7", "settings", "history:30", "settings"],
            harness.Calls.Snapshot());
        Assert.Equal(30, viewModel.SelectedRetention.Days);
        Assert.Equal(30, harness.Activity.RetentionDays);
        Assert.Equal([FixedTime.AddDays(-1)], harness.Activity.Records.Select(record => record.TimestampUtc).ToArray());
        Assert.Single(viewModel.Entries);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
    }

    [Fact]
    public async Task RapidLanguageChanges_LastSelectionWinsWhenFirstSaveIsDelayed()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", 7));
        harness.Settings.SaveHandlers.Enqueue(GatedSave(firstSave, harness.Calls));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedLanguage = Language(viewModel, "fr");
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "first language save start");
        viewModel.SelectedLanguage = Language(viewModel, "en-GB");
        Assert.Equal("en-GB", harness.Localization.Preference);
        Assert.Equal("en-GB", viewModel.SelectedLanguage.Preference);
        Assert.Single(harness.Settings.Attempts);

        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 2 && viewModel.LanguageStatus == string.Empty,
            "rapid language settlement");

        Assert.Equal(new AppSettings(1, "en-GB", 7), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "fr", 7), new AppSettings(1, "en-GB", 7)],
            harness.Settings.Attempts);
        Assert.Equal(["settings", "settings"], harness.Calls.Snapshot());
        Assert.Equal("en-GB", viewModel.SelectedLanguage.Preference);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
    }

    [Fact]
    public async Task DelayedOlderLanguageFailure_DoesNotShowStaleErrorForNewerSelection()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", 7));
        harness.Settings.SaveHandlers.Enqueue(FailingGatedSave(firstSave, "Sensitive language path C:\\Users\\alice\\secret.json"));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedLanguage = Language(viewModel, "fr");
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "failing language save start");
        viewModel.SelectedLanguage = Language(viewModel, "en-GB");
        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 1 && viewModel.LanguageStatus == string.Empty,
            "newer language save settlement");

        Assert.Equal(new AppSettings(1, "en-GB", 7), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "fr", 7), new AppSettings(1, "en-GB", 7)],
            harness.Settings.Attempts);
        Assert.Equal(["settings"], harness.Calls.Snapshot());
        Assert.Equal("en-GB", harness.Localization.Preference);
        Assert.Equal("en-GB", viewModel.SelectedLanguage.Preference);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
    }

    [Fact]
    public async Task DelayedOlderRetentionFailure_DoesNotRevertNewerSelectionOrShowStaleError()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.SaveHandlers.Enqueue(FailingGatedSave(firstSave, "Sensitive settings path C:\\Users\\alice\\secret.json"));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = Retention(viewModel, 7);
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "failing retention save start");
        viewModel.SelectedRetention = Retention(viewModel, 30);
        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 1 &&
                  harness.Activity.RetentionDays == 30 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSaved,
            "newer retention save settlement");

        Assert.Equal(new AppSettings(1, "en-GB", 30), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "en-GB", 7), new AppSettings(1, "en-GB", 30)],
            harness.Settings.Attempts);
        Assert.Equal(["settings", "history:30"], harness.Calls.Snapshot());
        Assert.Equal(30, viewModel.SelectedRetention.Days);
        Assert.Equal(30, harness.Activity.RetentionDays);
        AssertCountTwo(harness.Activity.Records);
        AssertCountTwo(viewModel.Entries);
        Assert.Equal(harness.Localization.Current.ActivityRetentionSaved, viewModel.RetentionStatus);
        Assert.DoesNotContain("Sensitive", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DelayedRetentionFailure_RevertsRetentionAndQueuedLanguageSavesOldValue()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.SaveHandlers.Enqueue(FailingGatedSave(firstSave, "Sensitive settings path C:\\Users\\alice\\secret.json"));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = Retention(viewModel, 7);
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "failing retention save start");
        viewModel.SelectedLanguage = Language(viewModel, "fr");
        Assert.Equal("fr", harness.Localization.Preference);
        Assert.Single(harness.Settings.Attempts);

        firstSave.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 1 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSettingsFailed &&
                  viewModel.LanguageStatus == string.Empty,
            "delayed retention failure settlement");

        Assert.Equal(new AppSettings(1, "fr", null), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "en-GB", 7), new AppSettings(1, "fr", null)],
            harness.Settings.Attempts);
        Assert.Equal(["settings"], harness.Calls.Snapshot());
        Assert.Null(viewModel.SelectedRetention.Days);
        Assert.Null(harness.Activity.RetentionDays);
        AssertCountTwo(harness.Activity.Records);
        AssertCountTwo(viewModel.Entries);
        Assert.Equal("fr", viewModel.SelectedLanguage.Preference);
        Assert.Equal(harness.Localization.Current.ActivityRetentionSettingsFailed, viewModel.RetentionStatus);
        Assert.DoesNotContain("Sensitive", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
    }

    [Fact]
    public async Task DelayedPruneFailure_AfterSettingsSaveKeepsNewRetentionAndQueuedLanguageUsesIt()
    {
        var pruneStarted = NewGate();
        var pruneGate = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        harness.Activity.OnApplyRetention = async days =>
        {
            harness.Calls.Add($"history:{days}");
            pruneStarted.TrySetResult();
            await pruneGate.Task;
            throw new IOException("Sensitive history path C:\\Users\\alice\\activity.json");
        };
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = Retention(viewModel, 7);
        await pruneStarted.Task;
        Assert.Equal(new AppSettings(1, "en-GB", 7), harness.Settings.Settings);
        Assert.Single(harness.Settings.Attempts);
        viewModel.SelectedLanguage = Language(viewModel, "fr");
        Assert.Equal("fr", harness.Localization.Preference);
        Assert.Single(harness.Settings.Attempts);

        pruneGate.SetResult();
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 2 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionHistoryFailed &&
                  viewModel.LanguageStatus == string.Empty,
            "delayed prune failure settlement");

        Assert.Equal(new AppSettings(1, "fr", 7), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "en-GB", 7), new AppSettings(1, "fr", 7)],
            harness.Settings.Attempts);
        Assert.Equal(["settings", "history:7", "settings"], harness.Calls.Snapshot());
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(7, harness.Activity.RetentionDays);
        AssertCountTwo(harness.Activity.Records);
        AssertCountTwo(viewModel.Entries);
        Assert.Equal("Entrées affichées : 2", viewModel.HistoryCountText);
        Assert.Equal("fr", viewModel.SelectedLanguage.Preference);
        Assert.Equal(harness.Localization.Current.ActivityRetentionHistoryFailed, viewModel.RetentionStatus);
        Assert.DoesNotContain("Sensitive", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            harness.Localization.Current.ActivityRetentionSaved,
            viewModel.RetentionStatus);

        await viewModel.ExportDiagnosticReportAsync();
        var report = Assert.Single(harness.Report.Saves);
        Assert.Contains(
            harness.Localization.Current.Format("Report.Activity.Entries", 2),
            report.Content,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DelayedLanguageSaveFailure_KeepsSessionSwitchShowsErrorAndLaterSavePersistsIt()
    {
        var firstSave = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.SaveHandlers.Enqueue(FailingGatedSave(firstSave, "Sensitive language path C:\\Users\\alice\\secret.json"));
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();

        viewModel.SelectedLanguage = Language(viewModel, "fr");
        await WaitUntilAsync(() => harness.Settings.Attempts.Length == 1, "failing language save start");
        firstSave.SetResult();
        await WaitUntilAsync(
            () => viewModel.LanguageStatus == harness.Localization.Current.ActivityLanguageSaveFailed,
            "language save failure status");

        Assert.Equal(new AppSettings(1, "en-GB", null), harness.Settings.Settings);
        Assert.Equal("fr", harness.Localization.Preference);
        Assert.Equal("fr", viewModel.SelectedLanguage.Preference);
        Assert.Equal(harness.Localization.Current.ActivityLanguageSaveFailed, viewModel.LanguageStatus);
        Assert.DoesNotContain("Sensitive", viewModel.LanguageStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", viewModel.LanguageStatus, StringComparison.OrdinalIgnoreCase);

        viewModel.SelectedRetention = Retention(viewModel, 7);
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 1 &&
                  harness.Activity.Records.Count == 1 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSaved &&
                  viewModel.LanguageStatus == string.Empty,
            "later retention save settlement");

        Assert.Equal(new AppSettings(1, "fr", 7), harness.Settings.Settings);
        Assert.Equal(
            [new AppSettings(1, "fr", null), new AppSettings(1, "fr", 7)],
            harness.Settings.Attempts);
        Assert.Equal(["settings", "history:7"], harness.Calls.Snapshot());
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(7, harness.Activity.RetentionDays);
        Assert.Single(harness.Activity.Records);
        Assert.Equal(string.Empty, viewModel.LanguageStatus);
    }

    [Fact]
    public async Task StaleLoadAfterRetentionChange_DoesNotRestoreOldSelectionOrEntries()
    {
        var loadStarted = NewGate();
        var loadGate = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        harness.Calls.SetApplyRetention(harness.Activity);
        harness.Settings.LoadHandler = async _ =>
        {
            loadStarted.TrySetResult();
            await loadGate.Task;
            return new AppSettings(1, "en-GB", null);
        };
        harness.Settings.SaveHandlers.Enqueue(CompleteSave(harness.Calls));
        using var viewModel = harness.ViewModel;

        var loadTask = viewModel.LoadAsync();
        await loadStarted.Task;
        viewModel.SelectedRetention = Retention(viewModel, 7);
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Empty(harness.Settings.Attempts);

        loadGate.SetResult();
        await loadTask;
        await WaitUntilAsync(
            () => harness.Settings.Applied.Length == 1 &&
                  harness.Activity.Records.Count == 1 &&
                  viewModel.RetentionStatus == harness.Localization.Current.ActivityRetentionSaved,
            "stale load and retention settlement");

        Assert.Equal(new AppSettings(1, "en-GB", 7), harness.Settings.Settings);
        Assert.Equal([new AppSettings(1, "en-GB", 7)], harness.Settings.Attempts);
        Assert.Equal(["settings", "history:7"], harness.Calls.Snapshot());
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(7, harness.Activity.RetentionDays);
        Assert.Single(harness.Activity.Records);
        Assert.Single(viewModel.Entries);
        Assert.Equal(harness.Localization.Current.ActivityRetentionSaved, viewModel.RetentionStatus);
    }

    [Fact]
    public async Task StaleActivityLoadAfterClear_DoesNotRestoreEntriesAndReportUsesClearedCount()
    {
        var loadStarted = NewGate();
        var loadGate = NewGate();
        var harness = CreateHarness(new AppSettings(1, "en-GB", null), OldRecord(), FreshRecord());
        using var viewModel = harness.ViewModel;
        await viewModel.LoadAsync();
        AssertCountTwo(viewModel.Entries);
        var staleRecords = harness.Activity.Records.ToArray();
        harness.Activity.OnLoad = async _ =>
        {
            loadStarted.TrySetResult();
            await loadGate.Task;
            return staleRecords;
        };

        var loadTask = viewModel.LoadAsync();
        await loadStarted.Task;
        Assert.True(viewModel.ClearHistoryCommand.CanExecute(null));
        viewModel.ClearHistoryCommand.Execute(null);
        Assert.Empty(harness.Activity.Records);
        Assert.Empty(viewModel.Entries);
        Assert.Equal("Entries shown: 0", viewModel.HistoryCountText);
        Assert.Equal(harness.Localization.Current.ActivityHistoryCleared, viewModel.StatusMessage);

        loadGate.SetResult();
        await loadTask;

        Assert.Empty(harness.Activity.Records);
        Assert.Empty(viewModel.Entries);
        Assert.Equal("Entries shown: 0", viewModel.HistoryCountText);
        Assert.Equal(harness.Localization.Current.ActivityHistoryCleared, viewModel.StatusMessage);
        Assert.True(viewModel.IsEmpty);

        await viewModel.ExportDiagnosticReportAsync();
        var report = Assert.Single(harness.Report.Saves);
        Assert.Contains(
            harness.Localization.Current.Format("Report.Activity.Entries", 0),
            report.Content,
            StringComparison.Ordinal);
        Assert.Equal(harness.Localization.Current.ActivityReportSaved, viewModel.DiagnosticReportStatus);
    }

    private static void AssertCountTwo<T>(IEnumerable<T> items)
    {
        using var enumerator = items.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        Assert.True(enumerator.MoveNext());
        Assert.False(enumerator.MoveNext());
    }

    private static TaskCompletionSource NewGate() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static ActivityRetentionOption Retention(ActivityViewModel viewModel, int? days) =>
        viewModel.RetentionOptions.Single(option => option.Days == days);

    private static LanguageOption Language(ActivityViewModel viewModel, string preference) =>
        viewModel.LanguageOptions.Single(option => option.Preference == preference);

    private static Func<AppSettings, Task> GatedSave(TaskCompletionSource gate, CallLog calls) =>
        async _ =>
        {
            await gate.Task;
            calls.Add("settings");
        };

    private static Func<AppSettings, Task> FailingGatedSave(TaskCompletionSource gate, string message) =>
        async _ =>
        {
            await gate.Task;
            throw new IOException(message);
        };

    private static Func<AppSettings, Task> CompleteSave(CallLog calls) =>
        _ =>
        {
            calls.Add("settings");
            return Task.CompletedTask;
        };

    private static ActivityRecord OldRecord() =>
        CreateRecord(FixedTime.AddDays(-10), MaintenanceActionId.ReviewTemporaryFiles);

    private static ActivityRecord FreshRecord() =>
        CreateRecord(FixedTime.AddDays(-1), MaintenanceActionId.OpenTaskManager);

    private static ActivityRecord CreateRecord(DateTimeOffset timestampUtc, MaintenanceActionId action) =>
        new(Guid.NewGuid(), timestampUtc, action, ActivityOutcome.OpenedSettings, ErrorCategory.None);

    private static Harness CreateHarness(AppSettings initial, params ActivityRecord[] records)
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference(initial.Language);
        var clock = new FakeClock { UtcNow = FixedTime };
        var settingsStore = new SerializedSettingsStore(initial);
        var activityStore = new InMemoryActivityStore { Clock = clock };
        activityStore.Records.AddRange(records);
        var reportBoundary = new FakeDiagnosticReportSaveBoundary();
        var calls = new CallLog();
        var dashboard = new DiagnosticReportDashboard(
            null,
            new DiagnosticReportDrives(DiagnosticReportDataState.NotCollected, 0, 0, null, null, null, null),
            new DiagnosticReportMemory(DiagnosticReportDataState.NotCollected, null, null, null, null));
        var viewModel = new ActivityViewModel(
            localization,
            settingsStore,
            activityStore,
            reportBoundary,
            clock,
            () => dashboard,
            () => null,
            () => null,
            () => null);
        return new Harness(viewModel, localization, settingsStore, activityStore, reportBoundary, calls);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException($"Timed out waiting for {description}.");
            }

            await Task.Delay(5);
        }
    }

    private sealed record Harness(
        ActivityViewModel ViewModel,
        LocalizationService Localization,
        SerializedSettingsStore Settings,
        InMemoryActivityStore Activity,
        FakeDiagnosticReportSaveBoundary Report,
        CallLog Calls);

    private sealed class CallLog
    {
        private readonly object _sync = new();
        private readonly List<string> _calls = [];

        public void Add(string call)
        {
            lock (_sync)
            {
                _calls.Add(call);
            }
        }

        public string[] Snapshot()
        {
            lock (_sync)
            {
                return [.. _calls];
            }
        }

        public void SetApplyRetention(InMemoryActivityStore store)
        {
            store.OnApplyRetention = days =>
            {
                Add($"history:{days?.ToString() ?? "default"}");
                return Task.CompletedTask;
            };
        }
    }

    private sealed class SerializedSettingsStore : ISettingsStore
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly object _sync = new();
        private readonly List<AppSettings> _attempts = [];
        private readonly List<AppSettings> _applied = [];
        private AppSettings _settings;

        public SerializedSettingsStore(AppSettings initial)
        {
            _settings = initial.Normalized();
        }

        public Func<CancellationToken, Task<AppSettings>>? LoadHandler { get; set; }

        public Queue<Func<AppSettings, Task>> SaveHandlers { get; } = new();

        public AppSettings Settings
        {
            get
            {
                lock (_sync)
                {
                    return _settings;
                }
            }
        }

        public AppSettings[] Attempts
        {
            get
            {
                lock (_sync)
                {
                    return [.. _attempts];
                }
            }
        }

        public AppSettings[] Applied
        {
            get
            {
                lock (_sync)
                {
                    return [.. _applied];
                }
            }
        }

        public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken)
        {
            if (LoadHandler is not null)
            {
                return await LoadHandler(cancellationToken).ConfigureAwait(false);
            }

            return Settings;
        }

        public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        {
            var normalized = settings.Normalized();
            lock (_sync)
            {
                _attempts.Add(normalized);
            }

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Func<AppSettings, Task>? handler;
                lock (_sync)
                {
                    SaveHandlers.TryDequeue(out handler);
                }

                if (handler is not null)
                {
                    await handler(normalized).ConfigureAwait(false);
                }

                lock (_sync)
                {
                    _settings = normalized;
                    _applied.Add(normalized);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
