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
        var firstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settingsStore = new SerializedSettingsStore(new AppSettings(1, "en-GB", null));
        settingsStore.SaveHandlers.Enqueue(_ => firstSave.Task);
        settingsStore.SaveHandlers.Enqueue(_ => Task.CompletedTask);
        var activityStore = new InMemoryActivityStore { Clock = new FakeClock { UtcNow = FixedTime } };
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-10), MaintenanceActionId.ReviewTemporaryFiles));
        activityStore.Records.Add(CreateRecord(FixedTime.AddDays(-1), MaintenanceActionId.OpenTaskManager));
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        using var viewModel = CreateViewModel(localization, settingsStore, activityStore);
        await viewModel.LoadAsync();

        viewModel.SelectedRetention = viewModel.RetentionOptions.Single(option => option.Days == 7);
        await WaitUntilAsync(() => settingsStore.SaveAttempts.Count == 1, "retention save start");
        viewModel.SelectedLanguage = viewModel.LanguageOptions.Single(option => option.Preference == "fr");
        await WaitUntilAsync(() => settingsStore.SaveAttempts.Count == 2, "queued language save");
        Assert.Equal("fr", localization.Preference);
        Assert.Null(settingsStore.Settings.ActivityRetentionDays);

        firstSave.SetResult();
        await WaitUntilAsync(
            () => settingsStore.AppliedSaves.Count == 2 && viewModel.RetentionStatus == localization.Current.ActivityRetentionSaved,
            "retention and language saves settle");

        Assert.Equal(new AppSettings(1, "fr", 7), settingsStore.Settings);
        Assert.Equal(7, viewModel.SelectedRetention.Days);
        Assert.Equal(7, activityStore.RetentionDays);
        Assert.Single(activityStore.Records);
        Assert.Single(viewModel.Entries);
    }

    private static ActivityRecord CreateRecord(DateTimeOffset timestampUtc, MaintenanceActionId action) =>
        new(Guid.NewGuid(), timestampUtc, action, ActivityOutcome.OpenedSettings, ErrorCategory.None);

    private static ActivityViewModel CreateViewModel(
        LocalizationService localization,
        ISettingsStore settingsStore,
        IActivityStore activityStore)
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
            new FakeClock { UtcNow = FixedTime },
            () => dashboard,
            () => null,
            () => null,
            () => null);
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

    private sealed class SerializedSettingsStore : ISettingsStore
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        public SerializedSettingsStore(AppSettings initial)
        {
            Settings = initial;
        }

        public AppSettings Settings { get; private set; }

        public Queue<Func<AppSettings, Task>> SaveHandlers { get; } = new();

        public List<AppSettings> SaveAttempts { get; } = [];

        public List<AppSettings> AppliedSaves { get; } = [];

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Settings);

        public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        {
            SaveAttempts.Add(settings);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (SaveHandlers.Count > 0)
                {
                    await SaveHandlers.Dequeue()(settings).ConfigureAwait(false);
                }

                Settings = settings.Normalized();
                AppliedSaves.Add(Settings);
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
