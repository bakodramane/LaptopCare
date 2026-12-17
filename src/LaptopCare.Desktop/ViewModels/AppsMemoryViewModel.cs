using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Trends;

namespace LaptopCare.Desktop.ViewModels;

public sealed class AppsMemoryViewModel : PageViewModel
{
    private const double TrendWidth = 360;
    private const double TrendHeight = 60;

    private readonly IMemoryInfoProvider _memory;
    private readonly IProcessUsageProvider _processes;
    private readonly DispatcherTimer _timer;
    private readonly MemoryTrend _trend = new();
    private readonly List<ActionItemViewModel> _actions;
    private CancellationTokenSource? _pageCts;
    private IReadOnlyList<ProcessUsage> _lastProcesses = [];
    private PointCollection _trendPoints = [];
    private string _trendLatestText = string.Empty;
    private bool _isActive;
    private bool _isSampling;
    private bool _isLoadingProcesses;
    private string _processesErrorMessage = string.Empty;

    public AppsMemoryViewModel(
        LocalizationService localization,
        IMemoryInfoProvider memory,
        IProcessUsageProvider processes,
        MaintenanceActionService service,
        Action onActionCompleted)
        : base(localization)
    {
        _memory = memory;
        _processes = processes;
        _actions = ActionCatalog.ForCategory(MaintenanceCategory.AppsAndMemory)
            .Select(action => new ActionItemViewModel(action.Id, service, localization, _ => onActionCompleted()))
            .ToList();
        RefreshProcessesCommand = new AsyncRelayCommand(RefreshProcessesAsync, () => !IsLoadingProcesses);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += OnTimerTick;
    }

    public override string NavTitleKey => "Nav.AppsMemory";

    public IReadOnlyList<ActionItemViewModel> Actions => _actions;

    public ObservableCollection<string> ProcessRows { get; } = [];

    public AsyncRelayCommand RefreshProcessesCommand { get; }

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
                OnPropertyChanged(nameof(ShowProcessesEmpty));
            }
        }
    }

    public string ProcessesErrorMessage
    {
        get => _processesErrorMessage;
        private set
        {
            if (SetProperty(ref _processesErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasProcessesError));
                OnPropertyChanged(nameof(ShowProcessesEmpty));
            }
        }
    }

    public bool HasProcessRows => ProcessRows.Count > 0;

    public bool HasProcessesError => !string.IsNullOrEmpty(ProcessesErrorMessage);

    public bool ShowProcessesEmpty => !IsLoadingProcesses && !HasProcessRows && string.IsNullOrEmpty(ProcessesErrorMessage);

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

    private async Task RefreshProcessesAsync()
    {
        if (IsLoadingProcesses)
        {
            return;
        }

        IsLoadingProcesses = true;
        ProcessesErrorMessage = string.Empty;
        try
        {
            var items = await _processes.GetTopProcessesAsync(8, CancellationToken.None);
            _lastProcesses = items;
            RebuildProcessRows();
        }
        catch (OperationCanceledException)
        {
        }
        catch (ProviderException ex)
        {
            ProcessesErrorMessage = T.Format("AppsMemory.ProcessesErrorFormat", T.ErrorText(ex.Category));
        }
        catch (Exception)
        {
            ProcessesErrorMessage = T.Format("AppsMemory.ProcessesErrorFormat", T.ErrorText(ErrorCategory.ProviderFailed));
        }
        finally
        {
            IsLoadingProcesses = false;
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

    protected override void OnLanguageChanged()
    {
        UpdateTrend();
        RebuildProcessRows();
        if (!string.IsNullOrEmpty(ProcessesErrorMessage))
        {
            ProcessesErrorMessage = T.Format("AppsMemory.ProcessesErrorFormat", T.ErrorText(ErrorCategory.ProviderFailed));
        }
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
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
        foreach (var item in _actions)
        {
            item.Dispose();
        }

        base.Dispose();
    }
}
