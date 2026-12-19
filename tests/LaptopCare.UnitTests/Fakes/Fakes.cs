using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;
using LaptopCare.Core.Software;

namespace LaptopCare.UnitTests.Fakes;

public sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
}

public sealed class FakeDriveInfoProvider : IDriveInfoProvider
{
    public Func<CancellationToken, Task<IReadOnlyList<DriveMeasurement>>> Handler { get; set; } =
        _ => Task.FromResult<IReadOnlyList<DriveMeasurement>>([new DriveMeasurement("C:\\", "System", "NTFS", 500L * 1024 * 1024 * 1024, 200L * 1024 * 1024 * 1024)]);

    public int CallCount { get; private set; }

    public async Task<IReadOnlyList<DriveMeasurement>> GetDrivesAsync(CancellationToken cancellationToken)
    {
        CallCount++;
        return await Handler(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class FakeMemoryInfoProvider : IMemoryInfoProvider
{
    public Func<CancellationToken, Task<MemoryMeasurement>> Handler { get; set; } =
        _ => Task.FromResult(new MemoryMeasurement(16L * 1024 * 1024 * 1024, 8L * 1024 * 1024 * 1024));

    public int CallCount { get; private set; }

    public async Task<MemoryMeasurement> GetMemoryAsync(CancellationToken cancellationToken)
    {
        CallCount++;
        return await Handler(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class FakeProcessUsageProvider : IProcessUsageProvider
{
    public Func<int, CancellationToken, Task<IReadOnlyList<ProcessUsage>>> Handler { get; set; } =
        (_, _) => Task.FromResult<IReadOnlyList<ProcessUsage>>([]);

    public async Task<IReadOnlyList<ProcessUsage>> GetTopProcessesAsync(int maximumCount, CancellationToken cancellationToken) =>
        await Handler(maximumCount, cancellationToken).ConfigureAwait(false);
}

public sealed class FakeInstalledSoftwareReader : IInstalledSoftwareReader
{
    public InstalledSoftwareReadResult Result { get; set; } = new([], []);

    public Func<CancellationToken, InstalledSoftwareReadResult>? Handler { get; set; }

    public int CallCount { get; private set; }

    public InstalledSoftwareReadResult Read(CancellationToken cancellationToken)
    {
        CallCount++;
        cancellationToken.ThrowIfCancellationRequested();
        return Handler is null ? Result : Handler(cancellationToken);
    }
}

/// <summary>
/// Test double for the platform launcher. It never opens Settings, tools or folders.
/// </summary>
public sealed class FakePlatformLauncher : IPlatformLauncher
{
    public List<LaunchTarget> Calls { get; } = [];

    public Func<LaunchTarget, CancellationToken, Task<LaunchResult>> Handler { get; set; } =
        (_, _) => Task.FromResult(LaunchResult.Opened());

    public async Task<LaunchResult> LaunchAsync(LaunchTarget target, CancellationToken cancellationToken)
    {
        Calls.Add(target);
        return await Handler(target, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class FakeDiagnosticReportSaveBoundary : IDiagnosticReportSaveBoundary
{
    public DiagnosticReportSaveSelection? NextSelection { get; set; } =
        new("C:\\Temp\\LaptopCare-diagnostic-test.txt");

    public DiagnosticReportSaveStatus NextStatus { get; set; } = DiagnosticReportSaveStatus.Saved;

    public Action<DiagnosticReportSaveSelection>? OnChooseTarget { get; set; }

    public Action<DiagnosticReportSaveSelection, string>? OnSave { get; set; }

    public int ChooseCount { get; private set; }

    public string? LastDialogTitle { get; private set; }

    public string? LastFilter { get; private set; }

    public string? LastSuggestedFileName { get; private set; }

    public string? LastOverwriteConfirmTitle { get; private set; }

    public string? LastOverwriteConfirmMessage { get; private set; }

    public List<(DiagnosticReportSaveSelection Selection, string Content)> Saves { get; } = [];

    public DiagnosticReportSaveSelection? ChooseTarget(
        string dialogTitle,
        string filter,
        string suggestedFileName,
        string overwriteConfirmTitle,
        string overwriteConfirmMessage)
    {
        ChooseCount++;
        LastDialogTitle = dialogTitle;
        LastFilter = filter;
        LastSuggestedFileName = suggestedFileName;
        LastOverwriteConfirmTitle = overwriteConfirmTitle;
        LastOverwriteConfirmMessage = overwriteConfirmMessage;
        if (NextSelection is { } selection)
        {
            OnChooseTarget?.Invoke(selection);
        }

        return NextSelection;
    }

    public DiagnosticReportSaveStatus Save(DiagnosticReportSaveSelection selection, string content)
    {
        Saves.Add((selection, content));
        OnSave?.Invoke(selection, content);
        return NextStatus;
    }
}

public sealed class InMemoryActivityStore : IActivityStore
{
    public List<ActivityRecord> Records { get; } = [];

    public IClock Clock { get; set; } = new FakeClock();

    public int? RetentionDays { get; set; }

    public Func<ActivityRecord, Task>? OnAppend { get; set; }

    public Func<int?, Task>? OnApplyRetention { get; set; }

    public Func<CancellationToken, Task<IReadOnlyList<ActivityRecord>>>? OnLoad { get; set; }

    public async Task<IReadOnlyList<ActivityRecord>> LoadAsync(CancellationToken cancellationToken)
    {
        if (OnLoad is not null)
        {
            return await OnLoad(cancellationToken).ConfigureAwait(false);
        }

        return ActivityRetentionPolicy.Apply(Records, Clock.UtcNow, RetentionDays, 200).ToList();
    }

    public async Task AppendAsync(ActivityRecord record, CancellationToken cancellationToken)
    {
        if (OnAppend is not null)
        {
            await OnAppend(record).ConfigureAwait(false);
        }

        Records.Add(record);
        var retained = ActivityRetentionPolicy.Apply(Records, Clock.UtcNow, RetentionDays, 200).ToList();
        Records.Clear();
        Records.AddRange(retained);
    }

    public async Task<IReadOnlyList<ActivityRecord>> ApplyRetentionAsync(
        int? retentionDays,
        CancellationToken cancellationToken)
    {
        RetentionDays = ActivityRetentionPolicy.NormalizeAgeDays(retentionDays);
        if (OnApplyRetention is not null)
        {
            await OnApplyRetention(retentionDays).ConfigureAwait(false);
        }

        var retained = ActivityRetentionPolicy.Apply(Records, Clock.UtcNow, RetentionDays, 200).ToList();
        Records.Clear();
        Records.AddRange(retained);
        return retained;
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        Records.Clear();
        return Task.CompletedTask;
    }
}

public sealed class InMemorySettingsStore : ISettingsStore
{
    public AppSettings Settings { get; set; } = AppSettings.Default;

    public Func<AppSettings, Task>? OnSave { get; set; }

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Settings);

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        if (OnSave is not null)
        {
            await OnSave(settings).ConfigureAwait(false);
        }

        Settings = settings;
    }
}
