using System.IO;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Desktop.ViewModels;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class ActivityRetentionTests
{
    private static readonly DateTimeOffset FixedTime = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public async Task ChangingRetention_SavesPreferenceBeforePruningAndUpdatesCountsAndLanguage()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        var clock = new FakeClock { UtcNow = FixedTime };
        var settingsStore = new InMemorySettingsStore
        {
            Settings = new AppSettings(1, "en-GB", null),
        };
        var activityStore = new InMemoryActivityStore { Clock = clock };
        var oldRecord = CreateRecord(FixedTime.AddDays(-10), MaintenanceActionId.ReviewTemporaryFiles);
        var freshRecord = CreateRecord(FixedTime.AddDays(-1), MaintenanceActionId.OpenTaskManager, ActivityOutcome.OpenedTool);
        activityStore.Records.AddRange([oldRecord, freshRecord]);
        var calls = new List<string>();
        int? retentionDuringPrune = null;
        AppSettings? settingsDuringSave = null;
        settingsStore.OnSave = settings =>
        {
            calls.Add("settings");
            settingsDuringSave = settings;
            return Task.CompletedTask;
        };
        activityStore.OnApplyRetention = days =>
        {
            calls.Add("history");
            retentionDuringPrune = days;
            return Task.CompletedTask;
        };
        using var viewModel = CreateViewModel(localization, settingsStore, activityStore, clock);

        await viewModel.LoadAsync();
        Assert.Equal(2, viewModel.Entries.Count);
        Assert.Equal("Entries shown: 2", viewModel.HistoryCountText);
        Assert.Contains("does not undo, repeat or change", viewModel.RetentionExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.True(viewModel.ClearHistoryCommand.CanExecute(null));

        viewModel.SelectedRetention = viewModel.RetentionOptions.Single(option => option.Days == 7);

        Assert.Equal(["settings", "history"], calls);
        Assert.Equal(7, retentionDuringPrune);
        Assert.Equal(7, settingsDuringSave?.ActivityRetentionDays);
        Assert.Equal(7, settingsStore.Settings.ActivityRetentionDays);
        Assert.Equal("en-GB", settingsStore.Settings.Language);
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal([freshRecord], activityStore.Records);
        Assert.Single(viewModel.Entries);
        Assert.Equal("Entries shown: 1", viewModel.HistoryCountText);
        Assert.Equal(localization.Current.ActivityRetentionSaved, viewModel.RetentionStatus);

        var french = viewModel.LanguageOptions.Single(option => option.Preference == "fr");
        viewModel.SelectedLanguage = french;

        Assert.Equal("fr", settingsStore.Settings.Language);
        Assert.Equal(7, settingsStore.Settings.ActivityRetentionDays);
        Assert.Equal("Entrées affichées : 1", viewModel.HistoryCountText);
        Assert.Equal(localization.Current.ActivityRetentionExplanation, viewModel.RetentionExplanation);
        Assert.Contains("n’annule, ne répète", viewModel.RetentionExplanation, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(localization.Current.ActivityRetentionSaved, viewModel.RetentionStatus);
        Assert.Equal("7 jours", viewModel.SelectedRetention.Label);
    }

    [Fact]
    public async Task RetentionSettingsFailure_RevertsSelectionLeavesHistoryAndShowsErrorWithoutRawException()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        var clock = new FakeClock { UtcNow = FixedTime };
        var settingsStore = new InMemorySettingsStore
        {
            Settings = new AppSettings(1, "en-GB", null),
            OnSave = _ => throw new IOException("Sensitive settings path C:\\Users\\alice\\secret.json"),
        };
        var activityStore = new InMemoryActivityStore { Clock = clock };
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-20), MaintenanceActionId.ReviewTemporaryFiles));
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-1), MaintenanceActionId.OpenTaskManager));
        var applyCalls = 0;
        activityStore.OnApplyRetention = _ =>
        {
            applyCalls++;
            return Task.CompletedTask;
        };
        using var viewModel = CreateViewModel(localization, settingsStore, activityStore, clock);
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = viewModel.RetentionOptions.Single(option => option.Days == 7);

        Assert.Null(settingsStore.Settings.ActivityRetentionDays);
        Assert.Equal(0, applyCalls);
        Assert.Equal(2, activityStore.Records.Count);
        Assert.Equal(2, viewModel.Entries.Count);
        Assert.Equal("Entries shown: 2", viewModel.HistoryCountText);
        Assert.Null(viewModel.SelectedRetention.Days);
        Assert.Equal(localization.Current.ActivityRetentionSettingsFailed, viewModel.RetentionStatus);
        Assert.DoesNotContain("Sensitive", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(viewModel.HistoryCountText, viewModel.RetentionStatus);
    }

    [Fact]
    public async Task RetentionHistoryFailure_AfterSettingsSaveKeepsDisplayedHistoryAndShowsError()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        var clock = new FakeClock { UtcNow = FixedTime };
        var settingsStore = new InMemorySettingsStore
        {
            Settings = new AppSettings(1, "en-GB", null),
        };
        var activityStore = new InMemoryActivityStore { Clock = clock };
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-20), MaintenanceActionId.ReviewTemporaryFiles));
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-1), MaintenanceActionId.OpenTaskManager));
        activityStore.OnApplyRetention = _ => throw new IOException("Sensitive history path C:\\Users\\alice\\activity.json");
        using var viewModel = CreateViewModel(localization, settingsStore, activityStore, clock);
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = viewModel.RetentionOptions.Single(option => option.Days == 7);

        Assert.Equal(7, settingsStore.Settings.ActivityRetentionDays);
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(2, activityStore.Records.Count);
        Assert.Equal(2, viewModel.Entries.Count);
        Assert.Equal("Entries shown: 2", viewModel.HistoryCountText);
        Assert.True(viewModel.ClearHistoryCommand.CanExecute(null));
        Assert.Equal(localization.Current.ActivityRetentionHistoryFailed, viewModel.RetentionStatus);
        Assert.DoesNotContain("Sensitive", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\\\", viewModel.RetentionStatus, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(localization.Current.ActivityRetentionSaved, viewModel.RetentionStatus);

        viewModel.ClearHistoryCommand.Execute(null);
        Assert.Empty(activityStore.Records);
        Assert.Empty(viewModel.Entries);
        Assert.Equal("Entries shown: 0", viewModel.HistoryCountText);
        Assert.True(viewModel.IsEmpty);
        Assert.Equal(localization.Current.ActivityHistoryCleared, viewModel.StatusMessage);
    }

    [Fact]
    public async Task Load_ShowsSavedRetentionSelectionAndAppliesItToDisplayedEntries()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("fr");
        var clock = new FakeClock { UtcNow = FixedTime };
        var settingsStore = new InMemorySettingsStore
        {
            Settings = new AppSettings(1, "fr", 30),
        };
        var activityStore = new InMemoryActivityStore
        {
            Clock = clock,
            RetentionDays = 30,
        };
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-40), MaintenanceActionId.ReviewTemporaryFiles));
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-1), MaintenanceActionId.OpenTaskManager));
        using var viewModel = CreateViewModel(localization, settingsStore, activityStore, clock);

        await viewModel.LoadAsync();

        Assert.Equal(30, viewModel.SelectedRetention.Days);
        Assert.Equal("30 jours", viewModel.SelectedRetention.Label);
        Assert.Single(viewModel.Entries);
        Assert.Equal("Entrées affichées : 1", viewModel.HistoryCountText);
        Assert.Equal(localization.Current.ActivityRetentionExplanation, viewModel.RetentionExplanation);
        Assert.Equal(string.Empty, viewModel.RetentionStatus);
    }

    private static ActivityRecord CreateRecord(
        DateTimeOffset timestampUtc,
        MaintenanceActionId action,
        ActivityOutcome outcome = ActivityOutcome.OpenedSettings) =>
        new(Guid.NewGuid(), timestampUtc, action, outcome, ErrorCategory.None);

    private static ActivityViewModel CreateViewModel(
        LocalizationService localization,
        ISettingsStore settingsStore,
        IActivityStore activityStore,
        IClock clock)
    {
        var dashboard = new DiagnosticReportDashboard(
            null,
            new DiagnosticReportDrives(DiagnosticReportDataState.NotCollected, 0, 0, null, null, null, null),
            new DiagnosticReportMemory(DiagnosticReportDataState.NotCollected, null, null, null, null));
        return new ActivityViewModel(
            localization,
            settingsStore,
            activityStore,
            new FakeDiagnosticReportSaveBoundary(),
            clock,
            () => dashboard,
            () => null,
            () => null,
            () => null);
    }
}
