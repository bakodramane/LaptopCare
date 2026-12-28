using System.Collections.ObjectModel;
using System.Windows.Input;
using LaptopCare.Application.Diagnostics;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

namespace LaptopCare.Desktop.ViewModels;

public sealed record DriveRow(string Name, string CapacityText, string UsedText, bool IsCapacityKnown);

public sealed class HomeViewModel : PageViewModel
{
    private readonly DashboardService _dashboard;
    private readonly List<ActionItemViewModel> _actionItems;
    private CancellationTokenSource? _scanCts;
    private DashboardSnapshot? _snapshot;
    private bool _isScanning;
    private bool _wasCancelled;
    private string _scanStatusText = string.Empty;

    public HomeViewModel(
        LocalizationService localization,
        DashboardService dashboard,
        MaintenanceActionService actions,
        Action onActionCompleted)
        : base(localization)
    {
        _dashboard = dashboard;
        _actionItems = ActionCatalog.All
            .Select(action => new ActionItemViewModel(action.Id, actions, localization, _ => onActionCompleted(), SetUnexpectedFailure))
            .ToList();
        QuickScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsDisposed && !IsScanning, SetUnexpectedFailure);
        CancelCommand = new RelayCommand(Cancel, () => !IsDisposed && _scanCts is { IsCancellationRequested: false });
        RetryCommand = new AsyncRelayCommand(ScanAsync, () => !IsDisposed && ShowRetry, SetUnexpectedFailure);
    }

    public override string NavTitleKey => "Nav.Home";

    public IReadOnlyList<ActionItemViewModel> Actions => _actionItems;

    public ObservableCollection<DriveRow> Drives { get; } = [];

    public AsyncRelayCommand QuickScanCommand { get; }

    public RelayCommand CancelCommand { get; }

    public AsyncRelayCommand RetryCommand { get; }

    public override ICommand? ActiveCancellationCommand => CancelCommand;

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(ShowRetry));
                RaiseCommandStates();
            }
        }
    }

    public string ScanStatusText
    {
        get => _scanStatusText;
        private set => SetProperty(ref _scanStatusText, value);
    }

    public string LastRefreshText =>
        _snapshot is null
            ? T.HomeNeverRefreshed
            : T.Format("Home.LastRefreshFormat", _snapshot.RefreshedAtUtc.ToLocalTime().ToString("HH:mm:ss", T.Culture));

    public string SummaryText => _wasCancelled
        ? T.HomeScanCancelled
        : _snapshot is null ? string.Empty : BuildSummary(_snapshot);

    public bool ShowRetry => !IsScanning && (_wasCancelled || _snapshot?.HasIssues == true);

    public bool HasNoDrives => _snapshot is { Drives.IsAvailable: true } && Drives.Count == 0;

    public bool HasDrivesError => _snapshot?.Drives.Error is not null;

    public string DrivesErrorMessage =>
        _snapshot?.Drives.Error is { } error
            ? T.Format("Home.ProviderErrorFormat", T.HomeDrivesHeading, T.ProviderErrorText(error))
            : string.Empty;

    public bool HasMemoryError => _snapshot?.Memory.Error is not null;

    public string MemoryErrorMessage =>
        _snapshot?.Memory.Error is { } error
            ? T.Format("Home.ProviderErrorFormat", T.HomeMemoryHeading, T.ProviderErrorText(error))
            : string.Empty;

    public string MemoryAvailableText =>
        _snapshot?.Memory is { IsAvailable: true, Value: { } memory }
            ? T.FormatMemoryAvailable(memory)
            : string.Empty;

    public string MemoryUsedText =>
        _snapshot?.Memory is { IsAvailable: true, Value: { } memory }
            ? T.FormatMemoryUsed(memory)
            : string.Empty;

    public Task ScanOnLaunchAsync() => RunGuardedAsync(ScanAsync);

    public DiagnosticReportDashboard CaptureReportDashboard() =>
        DiagnosticReportSnapshotFactory.CaptureDashboard(_snapshot, _wasCancelled);

    private void Cancel()
    {
        _scanCts?.Cancel();
        ScanStatusText = T.CommonCancelling;
        CancelCommand.RaiseCanExecuteChanged();
    }

    private async Task ScanAsync()
    {
        if (IsDisposed || IsScanning)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _scanCts = cts;
        ScanStatusText = T.HomeScanProgress;
        IsScanning = true;

        try
        {
            var snapshot = await _dashboard.QuickScanAsync(cts.Token);
            if (IsDisposed)
            {
                return;
            }

            // Cancellation can arrive after the workers finish but before this dispatcher turn.
            _wasCancelled = cts.IsCancellationRequested || snapshot.WasCancelled;
            if (!_wasCancelled)
            {
                _snapshot = snapshot;
            }

            ApplySnapshot();
        }
        catch (RefreshInProgressException)
        {
            if (!IsDisposed)
            {
                ScanStatusText = T.HomeScanAlreadyRunning;
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                _wasCancelled = true;
                ApplySnapshot();
            }
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cts))
            {
                _scanCts = null;
            }

            cts.Dispose();
            if (!IsDisposed)
            {
                IsScanning = false;
            }
        }
    }

    private void ApplySnapshot()
    {
        Drives.Clear();
        if (_snapshot is { Drives.IsAvailable: true, Drives.Value: { } drives })
        {
            foreach (var drive in drives)
            {
                Drives.Add(BuildDriveRow(drive));
            }
        }

        OnPropertyChanged(nameof(LastRefreshText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(HasNoDrives));
        OnPropertyChanged(nameof(HasDrivesError));
        OnPropertyChanged(nameof(DrivesErrorMessage));
        OnPropertyChanged(nameof(HasMemoryError));
        OnPropertyChanged(nameof(MemoryErrorMessage));
        OnPropertyChanged(nameof(MemoryAvailableText));
        OnPropertyChanged(nameof(MemoryUsedText));
    }

    private DriveRow BuildDriveRow(DriveMeasurement drive)
    {
        var name = string.IsNullOrWhiteSpace(drive.VolumeLabel)
            ? drive.Name
            : T.Format("Home.DriveLabelFormat", drive.Name, drive.VolumeLabel);
        return new DriveRow(
            name,
            T.FormatDriveCapacity(drive),
            T.FormatDriveUsed(drive),
            drive.HasKnownCapacity);
    }

    private string BuildSummary(DashboardSnapshot snapshot)
    {
        string drives;
        if (snapshot.Drives is { IsAvailable: true, Value: { } list })
        {
            var known = list.Where(item => item.HasKnownCapacity).ToArray();
            if (known.Length == 0)
            {
                drives = T.HomeSummaryUnknownDrives;
            }
            else
            {
                var free = known.Sum(item => item.FreeBytes!.Value);
                var total = known.Sum(item => item.TotalBytes!.Value);
                drives = T.Format("Home.ScanSummaryDrivesFormat", list.Count, T.FormatBytes(free), T.FormatBytes(total));
            }
        }
        else
        {
            drives = T.HomeSummaryUnknownDrives;
        }

        string memory;
        if (snapshot.Memory is { IsAvailable: true, Value: { HasKnownMemory: true } measurement })
        {
            memory = T.Format(
                "Home.ScanSummaryMemoryFormat",
                T.FormatBytes(measurement.AvailableBytes),
                T.FormatBytes(measurement.TotalBytes));
        }
        else
        {
            memory = T.HomeSummaryUnknownMemory;
        }

        return $"{drives} {memory}";
    }

    private void RaiseCommandStates()
    {
        QuickScanCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        RetryCommand.RaiseCanExecuteChanged();
    }

    protected override void OnLanguageChanged()
    {
        if (IsScanning)
        {
            ScanStatusText = _scanCts?.IsCancellationRequested == true ? T.CommonCancelling : T.HomeScanProgress;
        }

        ApplySnapshot();
        OnPropertyChanged(nameof(ShowRetry));
    }

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        _scanCts?.Cancel();
        _scanCts = null;
        foreach (var item in _actionItems)
        {
            item.Dispose();
        }

        base.Dispose();
    }
}
