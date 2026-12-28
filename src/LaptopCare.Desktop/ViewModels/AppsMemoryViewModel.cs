using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Diagnostics;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Software;
using LaptopCare.Core.Trends;

namespace LaptopCare.Desktop.ViewModels;

public sealed class AppsMemoryViewModel : PageViewModel
{
    private const double TrendWidth = 360;
    private const double TrendHeight = 60;
    private const string SoftwareAlreadyRunningKey = "Software.AlreadyRunning";
    private const string SoftwareErrorKey = "Software.ErrorFormat";

    private readonly IMemoryInfoProvider _memory;
    private readonly IProcessUsageProvider _processes;
    private readonly InstalledSoftwareService _software;
    private readonly DispatcherTimer _timer;
    private readonly MemoryTrend _trend = new();
    private readonly List<ActionItemViewModel> _actions;
    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _softwareCts;
    private IReadOnlyList<ProcessUsage> _lastProcesses = [];
    private PointCollection _trendPoints = [];
    private string _trendLatestText = string.Empty;
    private bool _isActive;
    private bool _isSampling;
    private bool _isLoadingProcesses;
    private CancellationTokenSource? _processCts;
    private ErrorCategory? _processError;
    private long _softwareGeneration;
    private bool _isLoadingSoftware;
    private InstalledSoftwareInventoryResult? _softwareResult;
    private string? _softwareErrorKey;
    private ErrorCategory _softwareErrorCategory = ErrorCategory.None;
    private bool _softwareWasCancelled;

    public AppsMemoryViewModel(
        LocalizationService localization,
        IMemoryInfoProvider memory,
        IProcessUsageProvider processes,
        InstalledSoftwareService software,
        MaintenanceActionService service,
        Action onActionCompleted)
        : base(localization)
    {
        _memory = memory;
        _processes = processes;
        _software = software;
        _actions = ActionCatalog.ForCategory(MaintenanceCategory.AppsAndMemory)
            .Select(action => new ActionItemViewModel(action.Id, service, localization, _ => onActionCompleted(), SetUnexpectedFailure))
            .ToList();
        RefreshProcessesCommand = new AsyncRelayCommand(
            RefreshProcessesAsync, () => !IsDisposed && !IsLoadingProcesses, SetUnexpectedFailure);
        CancelProcessesCommand = new RelayCommand(CancelProcesses,
            () => !IsDisposed && _processCts is { IsCancellationRequested: false });
        LoadSoftwareCommand = new AsyncRelayCommand(
            LoadInstalledSoftwareAsync, () => !IsLoadingSoftware && !IsDisposed, SetUnexpectedFailure);
        CancelSoftwareCommand = new RelayCommand(CancelInstalledSoftware, () => IsLoadingSoftware);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += OnTimerTick;
    }

    public override string NavTitleKey => "Nav.AppsMemory";

    public IReadOnlyList<ActionItemViewModel> Actions => _actions;

    public ObservableCollection<string> ProcessRows { get; } = [];

    public ObservableCollection<InstalledSoftwareRow> SoftwareRows { get; } = [];

    public ObservableCollection<string> SoftwareSkippedSummaryRows { get; } = [];

    public ObservableCollection<string> SoftwareSkippedItemRows { get; } = [];

    public AsyncRelayCommand RefreshProcessesCommand { get; }

    public RelayCommand CancelProcessesCommand { get; }

    public AsyncRelayCommand LoadSoftwareCommand { get; }

    public RelayCommand CancelSoftwareCommand { get; }

    public override ICommand? ActiveCancellationCommand =>
        IsLoadingSoftware ? CancelSoftwareCommand : CancelProcessesCommand;

    public PointCollection TrendPoints
    {
        get => _trendPoints;
        private set => SetProperty(ref _trendPoints, value);
    }

    public string TrendLatestText
    {
        get => _trendLatestText;
        private set => SetProperty(ref _trendLatestText, value);
    }

    public bool HasTrendSamples => _trend.Count > 0;

    public bool IsLoadingProcesses
    {
        get => _isLoadingProcesses;
        private set
        {
            if (SetProperty(ref _isLoadingProcesses, value))
            {
                RefreshProcessesCommand.RaiseCanExecuteChanged();
                CancelProcessesCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(ProcessProgressText));
                OnPropertyChanged(nameof(ShowProcessesEmpty));
            }
        }
    }

    public string ProcessProgressText => _processCts?.IsCancellationRequested == true
        ? T.CommonCancelling : T.AppsMemoryProcessesLoading;

    public string ProcessesErrorMessage => _processError is { } category
        ? T.Format("AppsMemory.ProcessesErrorFormat", T.ErrorText(category))
        : string.Empty;

    private void SetProcessError(ErrorCategory? category)
    {
        _processError = category;
        OnPropertyChanged(nameof(ProcessesErrorMessage));
        OnPropertyChanged(nameof(HasProcessesError));
        OnPropertyChanged(nameof(ShowProcessesEmpty));
    }

    public bool HasProcessRows => ProcessRows.Count > 0;

    public bool HasProcessesError => !string.IsNullOrEmpty(ProcessesErrorMessage);

    public bool ShowProcessesEmpty => !IsLoadingProcesses && !HasProcessRows && string.IsNullOrEmpty(ProcessesErrorMessage);

    public bool IsLoadingSoftware
    {
        get => _isLoadingSoftware;
        private set
        {
            if (SetProperty(ref _isLoadingSoftware, value))
            {
                OnPropertyChanged(nameof(ShowSoftwareNotLoaded));
                OnPropertyChanged(nameof(ShowSoftwareNoApplications));
                LoadSoftwareCommand.RaiseCanExecuteChanged();
                CancelSoftwareCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasSoftwareResult => _softwareResult is not null;

    public DiagnosticReportSoftware? CaptureReportSoftware() =>
        DiagnosticReportSnapshotFactory.CaptureSoftware(_softwareResult, _softwareErrorCategory, _softwareWasCancelled);

    public bool ShowSoftwareNotLoaded => _softwareResult is null && !IsLoadingSoftware;

    public string SoftwareOutcomeText =>
        _softwareResult is null ? string.Empty : T.InstalledSoftwareOutcomeText(_softwareResult.Outcome);

    public string SoftwareSummaryText =>
        _softwareResult is null ? string.Empty : T.InstalledSoftwareSummary(_softwareResult);

    public bool HasSoftwareRows => SoftwareRows.Count > 0;

    public bool ShowSoftwareNoApplications =>
        _softwareResult is { Applications.Count: 0, Outcome: not InstalledSoftwareOutcome.Cancelled } &&
        !IsLoadingSoftware;

    public bool HasSoftwareSkippedItems => _softwareResult is { SkippedTotalCount: > 0 };

    public bool ShowSoftwareSkippedNone => _softwareResult is { SkippedTotalCount: 0 };

    public bool HasSoftwareSkippedListTruncated => _softwareResult is { SkippedListTruncated: true };

    public string SoftwareSkippedTruncatedText =>
        _softwareResult is { SkippedListTruncated: true } result
            ? T.InstalledSoftwareSkippedTruncated(result.SkippedItems.Count, result.SkippedTotalCount)
            : string.Empty;

    public bool HasSoftwareError => _softwareErrorKey is not null;

    public string SoftwareErrorText =>
        _softwareErrorKey is null
            ? string.Empty
            : string.Equals(_softwareErrorKey, SoftwareAlreadyRunningKey, StringComparison.Ordinal)
                ? T.Get(_softwareErrorKey)
                : T.Format(_softwareErrorKey, T.ErrorText(_softwareErrorCategory));

    public override void OnActivated()
    {
        _isActive = true;
        _pageCts?.Dispose();
        _pageCts = new CancellationTokenSource();
        _timer.Start();
        _ = SampleAsync();
    }

    public override void OnDeactivated()
    {
        _isActive = false;
        _timer.Stop();
        CancelProcesses();
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        await SampleAsync();
    }

    private async Task SampleAsync()
    {
        if (!_isActive || _isSampling)
        {
            return;
        }

        _isSampling = true;
        try
        {
            var token = _pageCts?.Token ?? CancellationToken.None;
            var measurement = await _memory.GetMemoryAsync(token);
            if (!_isActive)
            {
                return;
            }

            if (_trend.TryAdd(DateTimeOffset.UtcNow, measurement.AvailableBytes, measurement.TotalBytes))
            {
                UpdateTrend();
            }
            else
            {
                TrendLatestText = T.HomeMemoryUnavailable;
                OnPropertyChanged(nameof(HasTrendSamples));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (_isActive)
            {
                TrendLatestText = T.HomeMemoryUnavailable;
                OnPropertyChanged(nameof(HasTrendSamples));
            }
        }
        finally
        {
            _isSampling = false;
        }
    }

    private void UpdateTrend()
    {
        var samples = _trend.Snapshot();
        var points = new PointCollection();
        if (samples.Count > 0)
        {
            double maxTotal = samples.Max(sample => (double)sample.TotalBytes);
            for (var index = 0; index < samples.Count; index++)
            {
                var x = samples.Count == 1
                    ? TrendWidth / 2
                    : TrendWidth * index / (samples.Count - 1);
                var ratio = maxTotal > 0 ? samples[index].AvailableBytes / maxTotal : 0d;
                var y = TrendHeight - (Math.Clamp(ratio, 0d, 1d) * (TrendHeight - 4)) - 2;
                points.Add(new Point(x, y));
            }

            var last = samples[^1];
            TrendLatestText = T.Format(
                "AppsMemory.TrendLatestFormat",
                last.Timestamp.ToLocalTime().ToString("HH:mm:ss", T.Culture),
                T.FormatBytes(last.AvailableBytes),
                T.FormatBytes(last.TotalBytes));
        }
        else
        {
            TrendLatestText = string.Empty;
        }

        TrendPoints = points;
        OnPropertyChanged(nameof(HasTrendSamples));
    }

    private void CancelProcesses()
    {
        if (_processCts is { IsCancellationRequested: false } cts)
        {
            cts.Cancel();
            CancelProcessesCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(ProcessProgressText));
        }
    }

    private async Task RefreshProcessesAsync()
    {
        if (IsDisposed || IsLoadingProcesses)
        {
            return;
        }

        using var cts = new CancellationTokenSource();
        _processCts = cts;
        IsLoadingProcesses = true;
        SetProcessError(null);
        _lastProcesses = [];
        RebuildProcessRows();
        try
        {
            // The provider may enumerate synchronously. Keep the command busy until it exits.
            var items = await Task.Run(() => _processes.GetTopProcessesAsync(8, cts.Token), cts.Token);
            if (!cts.IsCancellationRequested && !IsDisposed)
            {
                _lastProcesses = items;
                RebuildProcessRows();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested && !IsDisposed)
            {
                SetProcessError(ex is ProviderException error ? error.Category : ErrorCategory.ProviderFailed);
            }
        }
        finally
        {
            _processCts = null;
            if (!IsDisposed)
            {
                IsLoadingProcesses = false;
            }
        }
    }

    private void RebuildProcessRows()
    {
        ProcessRows.Clear();
        foreach (var process in _lastProcesses)
        {
            ProcessRows.Add(T.Format(
                "AppsMemory.ProcessLineFormat",
                process.ProcessName,
                process.ProcessId,
                T.FormatBytes(process.WorkingSetBytes)));
        }

        OnPropertyChanged(nameof(HasProcessRows));
        OnPropertyChanged(nameof(ShowProcessesEmpty));
    }

    public async Task LoadInstalledSoftwareAsync()
    {
        if (IsLoadingSoftware || IsDisposed)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _softwareGeneration);
        var cts = new CancellationTokenSource();
        _softwareCts = cts;
        _softwareErrorKey = null;
        _softwareErrorCategory = ErrorCategory.None;
        _softwareWasCancelled = false;
        ClearSoftwareResult();
        RaiseSoftwareErrorChanged();
        IsLoadingSoftware = true;

        try
        {
            var result = await _software.GetInventoryAsync(cts.Token);
            if (IsDisposed || generation != Volatile.Read(ref _softwareGeneration) || !ReferenceEquals(_softwareCts, cts))
            {
                return;
            }

            _softwareResult = result;
            _softwareWasCancelled = false;
            RebuildSoftwareRows();
            OnPropertyChanged(string.Empty);
        }
        catch (InstalledSoftwareInProgressException)
        {
            if (!IsDisposed && ReferenceEquals(_softwareCts, cts))
            {
                _softwareErrorKey = SoftwareAlreadyRunningKey;
                _softwareErrorCategory = ErrorCategory.None;
                RaiseSoftwareErrorChanged();
            }
        }
        catch (ProviderException ex)
        {
            if (!IsDisposed && ReferenceEquals(_softwareCts, cts))
            {
                _softwareErrorKey = SoftwareErrorKey;
                _softwareErrorCategory = ex.Category;
                RaiseSoftwareErrorChanged();
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && ReferenceEquals(_softwareCts, cts))
            {
                _softwareWasCancelled = true;
            }
        }
        catch (Exception)
        {
            if (!IsDisposed && ReferenceEquals(_softwareCts, cts))
            {
                _softwareWasCancelled = false;
                _softwareErrorKey = SoftwareErrorKey;
                _softwareErrorCategory = ErrorCategory.ProviderFailed;
                RaiseSoftwareErrorChanged();
            }
        }
        finally
        {
            if (ReferenceEquals(_softwareCts, cts))
            {
                _softwareCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    IsLoadingSoftware = false;
                }
            }
        }
    }

    public void CancelInstalledSoftware()
    {
        _softwareCts?.Cancel();
    }

    private void ClearSoftwareResult()
    {
        _softwareResult = null;
        SoftwareRows.Clear();
        SoftwareSkippedSummaryRows.Clear();
        SoftwareSkippedItemRows.Clear();
        OnPropertyChanged(nameof(HasSoftwareResult));
        OnPropertyChanged(nameof(ShowSoftwareNotLoaded));
        OnPropertyChanged(nameof(SoftwareOutcomeText));
        OnPropertyChanged(nameof(SoftwareSummaryText));
        OnPropertyChanged(nameof(HasSoftwareRows));
        OnPropertyChanged(nameof(ShowSoftwareNoApplications));
        OnPropertyChanged(nameof(HasSoftwareSkippedItems));
        OnPropertyChanged(nameof(ShowSoftwareSkippedNone));
        OnPropertyChanged(nameof(HasSoftwareSkippedListTruncated));
        OnPropertyChanged(nameof(SoftwareSkippedTruncatedText));
    }

    private void RebuildSoftwareRows()
    {
        SoftwareRows.Clear();
        SoftwareSkippedSummaryRows.Clear();
        SoftwareSkippedItemRows.Clear();
        if (_softwareResult is null)
        {
            return;
        }

        foreach (var application in _softwareResult.Applications)
        {
            SoftwareRows.Add(new InstalledSoftwareRow(application, T));
        }

        foreach (var pair in _softwareResult.SkippedCounts.OrderBy(pair => pair.Key))
        {
            SoftwareSkippedSummaryRows.Add(T.InstalledSoftwareSkippedCount(pair.Key, pair.Value));
        }

        foreach (var item in _softwareResult.SkippedItems)
        {
            SoftwareSkippedItemRows.Add(T.InstalledSoftwareSkippedItem(item));
        }

        OnPropertyChanged(nameof(HasSoftwareResult));
        OnPropertyChanged(nameof(HasSoftwareRows));
        OnPropertyChanged(nameof(ShowSoftwareNoApplications));
        OnPropertyChanged(nameof(SoftwareOutcomeText));
        OnPropertyChanged(nameof(SoftwareSummaryText));
        OnPropertyChanged(nameof(HasSoftwareSkippedItems));
        OnPropertyChanged(nameof(ShowSoftwareSkippedNone));
        OnPropertyChanged(nameof(HasSoftwareSkippedListTruncated));
        OnPropertyChanged(nameof(SoftwareSkippedTruncatedText));
    }

    private void RaiseSoftwareErrorChanged()
    {
        OnPropertyChanged(nameof(HasSoftwareError));
        OnPropertyChanged(nameof(SoftwareErrorText));
    }

    protected override void OnLanguageChanged()
    {
        UpdateTrend();
        RebuildProcessRows();
        RebuildSoftwareRows();
        RaiseSoftwareErrorChanged();

        OnPropertyChanged(string.Empty);
    }

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        _isActive = false;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _processCts?.Cancel();
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
        Interlocked.Increment(ref _softwareGeneration);
        _softwareCts?.Cancel();
        foreach (var item in _actions)
        {
            item.Dispose();
        }

        base.Dispose();
    }
}
