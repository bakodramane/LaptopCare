using System.Collections.ObjectModel;
using System.Globalization;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Storage;

namespace LaptopCare.Desktop.ViewModels;

public sealed class StorageViewModel : PageViewModel
{
    private const string ScanAlreadyRunningKey = "Folder.ScanAlreadyRunning";
    private readonly FolderScopeService _scopeService;
    private readonly StorageAnalysisService _analysisService;
    private readonly IFolderPicker _folderPicker;
    private readonly IFolderPresenter _folderPresenter;
    private readonly List<ActionItemViewModel> _actions;

    private CancellationTokenSource? _scopeCts;
    private CancellationTokenSource? _scanCts;
    private long _scopeGeneration;
    private long _scanGeneration;
    private FolderScopeValidation? _scopeValidation;
    private string? _selectedFolderPath;
    private string _exclusionsText = string.Empty;
    private bool _suppressExclusionValidation;
    private bool _isValidatingScope;
    private bool _isScanning;
    private StorageScanProgress _lastProgress = new(0, 0, 0);
    private string? _scanNoticeKey;
    private StorageScanResult? _lastResult;
    private StorageFileFilter _activeFilter = StorageFileFilter.All;
    private IReadOnlyList<ScannedFile> _filteredFiles = [];
    private FileResultRow? _selectedFile;
    private string? _filterErrorKey;
    private bool _suppressFilterUpdates;
    private string _filterMinMiB = string.Empty;
    private string _filterMaxMiB = string.Empty;
    private string _filterExtensions = string.Empty;
    private DateTime? _filterModifiedFrom;
    private DateTime? _filterModifiedTo;
    private bool _isShowingInExplorer;
    private bool _explorerHasStatus;
    private bool _explorerSucceeded;
    private ErrorCategory _explorerErrorCategory = ErrorCategory.None;

    public StorageViewModel(
        LocalizationService localization,
        MaintenanceActionService service,
        Action onActionCompleted,
        FolderScopeService scopeService,
        StorageAnalysisService analysisService,
        IFolderPicker folderPicker,
        IFolderPresenter folderPresenter)
        : base(localization)
    {
        _scopeService = scopeService;
        _analysisService = analysisService;
        _folderPicker = folderPicker;
        _folderPresenter = folderPresenter;
        _actions = ActionCatalog.ForCategory(MaintenanceCategory.Storage)
            .Select(action => new ActionItemViewModel(action.Id, service, localization, _ => onActionCompleted()))
            .ToList();

        PickFolderCommand = new AsyncRelayCommand(PickFolderAsync, () => !IsScanning && !_isValidatingScope);
        StartScanCommand = new AsyncRelayCommand(StartScanAsync, () => CanStartScan);
        CancelScanCommand = new RelayCommand(CancelScan, () => IsScanning);
        ShowInExplorerCommand = new AsyncRelayCommand(ShowInExplorerAsync, () => SelectedFile is not null && !IsScanning && !_isShowingInExplorer);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
    }

    public override string NavTitleKey => "Nav.Storage";

    public IReadOnlyList<ActionItemViewModel> Actions => _actions;

    public ObservableCollection<FileResultRow> FileRows { get; } = [];

    public ObservableCollection<string> SkippedSummaryRows { get; } = [];

    public ObservableCollection<string> SkippedItemRows { get; } = [];

    public AsyncRelayCommand PickFolderCommand { get; }

    public AsyncRelayCommand StartScanCommand { get; }

    public RelayCommand CancelScanCommand { get; }

    public AsyncRelayCommand ShowInExplorerCommand { get; }

    public RelayCommand ClearFiltersCommand { get; }

    public string ExclusionsText
    {
        get => _exclusionsText;
        set
        {
            if (SetProperty(ref _exclusionsText, value) &&
                !_suppressExclusionValidation &&
                !IsDisposed)
            {
                _ = ValidateScopeAsync();
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(IsScopeEditable));
                OnPropertyChanged(nameof(ShowNotScanned));
                OnPropertyChanged(nameof(ScanStatusText));
                OnPropertyChanged(nameof(ShowSelectFileHint));
                OnPropertyChanged(nameof(CanStartScan));
                RaiseCommandStates();
            }
        }
    }

    public bool IsScopeEditable => !IsScanning;

    public bool HasSelectedFolder => _selectedFolderPath is not null;

    public string SelectedScopeText =>
        _selectedFolderPath is null
            ? string.Empty
            : T.FolderSelectedScope(_scopeValidation is { IsValid: true } ? _scopeValidation.NormalizedPath : _selectedFolderPath);

    public string ExclusionsSummaryText =>
        T.FolderExclusionsSummary(_scopeValidation is { IsValid: true } ? _scopeValidation.Exclusions.Entries : StorageExclusionSet.Empty.Entries);

    public string ScopeStatusText
    {
        get
        {
            if (_selectedFolderPath is null)
            {
                return T.FolderNoFolderSelected;
            }

            if (_isValidatingScope)
            {
                return T.CommonScanning;
            }

            if (_scopeValidation is not { } validation)
            {
                return string.Empty;
            }

            if (validation.IsValid)
            {
                return T.FolderScopeReady;
            }

            if (validation.Reason == FolderScopeRejectionReason.InvalidExclusion &&
                !string.IsNullOrEmpty(validation.InvalidExclusion))
            {
                return T.FolderInvalidExclusion(validation.InvalidExclusion);
            }

            return T.FolderScopeRejectionText(validation.Reason);
        }
    }

    public bool CanStartScan =>
        _scopeValidation is { IsValid: true } && !IsScanning && !_isValidatingScope && !IsDisposed;

    public string ScanStatusText
    {
        get
        {
            if (_scanNoticeKey is not null)
            {
                return T.Get(_scanNoticeKey);
            }

            return IsScanning ? T.FolderScanProgress(_lastProgress) : string.Empty;
        }
    }

    public bool ShowNotScanned => _lastResult is null && !IsScanning;

    public bool HasResult => _lastResult is not null;

    public bool ShowResultDetails => _lastResult is { Outcome: not StorageScanOutcome.Inaccessible };

    public string OutcomeText =>
        _lastResult is null ? string.Empty : T.FolderOutcomeText(_lastResult.Outcome);

    public string TotalsFilesText =>
        _lastResult is null ? string.Empty : T.FolderTotalsFiles(_lastResult.Totals);

    public string TotalsFoldersText =>
        _lastResult is null ? string.Empty : T.FolderTotalsFolders(_lastResult.Totals);

    public string TotalsLogicalText =>
        _lastResult is null ? string.Empty : T.FolderTotalsLogical(_lastResult.Totals);

    public string TotalsAllocatedText =>
        _lastResult is null ? string.Empty : T.FolderTotalsAllocated(_lastResult.Totals);

    public bool ShowAllocatedUnknownNote => _lastResult is { Totals.AllocatedUnknownFileCount: > 0 };

    public bool HasIdentityUnknownNote => _lastResult is { Totals.IdentityUnknownFileCount: > 0 };

    public string IdentityUnknownNote =>
        _lastResult is { Totals.IdentityUnknownFileCount: > 0 } result
            ? T.FolderIdentityUnknownNote(result.Totals.IdentityUnknownFileCount)
            : string.Empty;

    public string TotalsExplanation => T.FolderTotalsExplanation;

    public string AgeNote => T.FolderAgeNote;

    public bool HasSkippedItems => _lastResult is { SkippedTotalCount: > 0 };

    public bool ShowSkippedNone => _lastResult is { SkippedTotalCount: 0 };

    public bool HasSkippedListTruncated => _lastResult is { SkippedListTruncated: true };

    public string SkippedTruncatedText =>
        _lastResult is { SkippedListTruncated: true } result
            ? T.FolderSkippedTruncated(result.SkippedItems.Count, result.SkippedTotalCount)
            : string.Empty;

    public string FilterMinMiB
    {
        get => _filterMinMiB;
        set
        {
            if (SetProperty(ref _filterMinMiB, value) && !_suppressFilterUpdates)
            {
                ApplyFilters();
            }
        }
    }

    public string FilterMaxMiB
    {
        get => _filterMaxMiB;
        set
        {
            if (SetProperty(ref _filterMaxMiB, value) && !_suppressFilterUpdates)
            {
                ApplyFilters();
            }
        }
    }

    public string FilterExtensions
    {
        get => _filterExtensions;
        set
        {
            if (SetProperty(ref _filterExtensions, value) && !_suppressFilterUpdates)
            {
                ApplyFilters();
            }
        }
    }

    public DateTime? FilterModifiedFrom
    {
        get => _filterModifiedFrom;
        set
        {
            if (SetProperty(ref _filterModifiedFrom, value) && !_suppressFilterUpdates)
            {
                ApplyFilters();
            }
        }
    }

    public DateTime? FilterModifiedTo
    {
        get => _filterModifiedTo;
        set
        {
            if (SetProperty(ref _filterModifiedTo, value) && !_suppressFilterUpdates)
            {
                ApplyFilters();
            }
        }
    }

    public bool HasFilterError => _filterErrorKey is not null;

    public string FilterErrorText => _filterErrorKey is null ? string.Empty : T.Get(_filterErrorKey);

    public string FilterSummaryText =>
        _lastResult is null ? string.Empty : T.FolderResultsSummary(_filteredFiles.Count, _lastResult.Files.Count);

    public bool ShowNoResults => ShowResultDetails && _filteredFiles.Count == 0;

    public FileResultRow? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (SetProperty(ref _selectedFile, value))
            {
                OnPropertyChanged(nameof(ShowSelectFileHint));
                ShowInExplorerCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool ShowSelectFileHint => ShowResultDetails && SelectedFile is null;

    public bool HasExplorerStatus => _explorerHasStatus;

    public string ExplorerStatusText =>
        !_explorerHasStatus
            ? string.Empty
            : _explorerSucceeded
                ? T.FolderExplorerSuccess
                : T.FolderExplorerFailure(_explorerErrorCategory);

    public async Task PickFolderAsync()
    {
        if (IsScanning || IsDisposed)
        {
            return;
        }

        var picked = _folderPicker.PickFolder(T.FolderPickFolder);
        if (string.IsNullOrWhiteSpace(picked) || IsDisposed)
        {
            return;
        }

        _selectedFolderPath = picked;
        _suppressExclusionValidation = true;
        try
        {
            ExclusionsText = string.Empty;
        }
        finally
        {
            _suppressExclusionValidation = false;
        }

        ClearResult();
        await ValidateScopeAsync();
    }

    public async Task StartScanAsync()
    {
        if (IsScanning || IsDisposed || _selectedFolderPath is null)
        {
            return;
        }

        await ValidateScopeAsync();
        if (IsDisposed || _scopeValidation is not { IsValid: true } validation || IsScanning)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _scanGeneration);
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        _scanNoticeKey = null;
        _lastProgress = new StorageScanProgress(0, 0, 0);
        IsScanning = true;
        ClearResult();

        var progress = new Progress<StorageScanProgress>(value => OnScanProgress(generation, value));
        try
        {
            var request = new StorageScanRequest(validation.NormalizedPath, validation.Exclusions);
            var result = await _analysisService.ScanAsync(request, progress, cts.Token);
            if (IsDisposed || generation != Volatile.Read(ref _scanGeneration) || !ReferenceEquals(_scanCts, cts))
            {
                return;
            }

            _lastResult = result;
            _scanNoticeKey = null;
            _explorerHasStatus = false;
            _explorerSucceeded = false;
            _explorerErrorCategory = ErrorCategory.None;
            UpdateSkippedRows();
            ApplyFilters();
            OnPropertyChanged(string.Empty);
            RaiseCommandStates();
        }
        catch (StorageScanInProgressException)
        {
            if (!IsDisposed && ReferenceEquals(_scanCts, cts))
            {
                _scanNoticeKey = ScanAlreadyRunningKey;
                OnPropertyChanged(nameof(ScanStatusText));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!IsDisposed && ReferenceEquals(_scanCts, cts))
            {
                _scanNoticeKey = "Error.ProviderFailed";
                OnPropertyChanged(nameof(ScanStatusText));
            }
        }
        finally
        {
            if (ReferenceEquals(_scanCts, cts))
            {
                _scanCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    IsScanning = false;
                    OnPropertyChanged(nameof(ScanStatusText));
                }
            }
        }
    }

    public void CancelScan()
    {
        _scanCts?.Cancel();
    }

    public async Task ShowInExplorerAsync()
    {
        if (IsDisposed || IsScanning || _isShowingInExplorer || SelectedFile is not { } selected)
        {
            return;
        }

        _isShowingInExplorer = true;
        _explorerHasStatus = false;
        OnPropertyChanged(nameof(HasExplorerStatus));
        OnPropertyChanged(nameof(ExplorerStatusText));
        ShowInExplorerCommand.RaiseCanExecuteChanged();
        try
        {
            var result = await _folderPresenter.ShowInExplorerAsync(selected.FullPath, CancellationToken.None);
            if (IsDisposed)
            {
                return;
            }

            _explorerHasStatus = true;
            _explorerSucceeded = result.Status == LaunchStatus.Opened;
            _explorerErrorCategory = result.ErrorCategory;
        }
        catch (Exception)
        {
            if (IsDisposed)
            {
                return;
            }

            _explorerHasStatus = true;
            _explorerSucceeded = false;
            _explorerErrorCategory = ErrorCategory.LaunchFailed;
        }
        finally
        {
            _isShowingInExplorer = false;
            if (!IsDisposed)
            {
                OnPropertyChanged(nameof(HasExplorerStatus));
                OnPropertyChanged(nameof(ExplorerStatusText));
                ShowInExplorerCommand.RaiseCanExecuteChanged();
            }
        }
    }

    private async Task ValidateScopeAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _scopeGeneration);
        _scopeCts?.Cancel();
        _scopeCts?.Dispose();
        var cts = new CancellationTokenSource();
        _scopeCts = cts;
        _isValidatingScope = true;
        RaiseCommandStates();
        OnPropertyChanged(nameof(ScopeStatusText));
        OnPropertyChanged(nameof(CanStartScan));

        try
        {
            FolderScopeValidation validation;
            if (_selectedFolderPath is null)
            {
                validation = FolderScopeValidation.Invalid(string.Empty, FolderScopeRejectionReason.EmptyPath);
            }
            else
            {
                var lines = _exclusionsText
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .ToArray();
                validation = await _scopeService.ValidateAsync(_selectedFolderPath, lines, cts.Token);
            }

            if (IsDisposed || generation != Volatile.Read(ref _scopeGeneration))
            {
                return;
            }

            _scopeValidation = validation;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!IsDisposed && generation == Volatile.Read(ref _scopeGeneration))
            {
                _scopeValidation = FolderScopeValidation.Invalid(
                    _selectedFolderPath ?? string.Empty,
                    FolderScopeRejectionReason.Inaccessible);
            }
        }
        finally
        {
            if (ReferenceEquals(_scopeCts, cts))
            {
                _scopeCts = null;
                cts.Dispose();
            }

            if (!IsDisposed && generation == Volatile.Read(ref _scopeGeneration))
            {
                _isValidatingScope = false;
                OnPropertyChanged(nameof(SelectedScopeText));
                OnPropertyChanged(nameof(ExclusionsSummaryText));
                OnPropertyChanged(nameof(ScopeStatusText));
                OnPropertyChanged(nameof(HasSelectedFolder));
                OnPropertyChanged(nameof(CanStartScan));
                RaiseCommandStates();
            }
        }
    }

    private void ClearResult()
    {
        _lastResult = null;
        _filteredFiles = [];
        _selectedFile = null;
        _explorerHasStatus = false;
        _explorerSucceeded = false;
        _explorerErrorCategory = ErrorCategory.None;
        SkippedSummaryRows.Clear();
        SkippedItemRows.Clear();
        RebuildFileRows();
        OnPropertyChanged(string.Empty);
        RaiseCommandStates();
    }

    private void ApplyFilters()
    {
        _filterErrorKey = null;
        var filter = StorageFileFilter.All;
        if (TryBuildFilter(out var built, out var errorKey))
        {
            filter = built;
        }
        else
        {
            _filterErrorKey = errorKey;
        }

        _activeFilter = filter;
        _filteredFiles = _lastResult is null
            ? []
            : _lastResult.Files.Where(_activeFilter.Matches).ToArray();
        RebuildFileRows();
        OnPropertyChanged(nameof(FilterErrorText));
        OnPropertyChanged(nameof(HasFilterError));
        OnPropertyChanged(nameof(FilterSummaryText));
        OnPropertyChanged(nameof(ShowNoResults));
        OnPropertyChanged(nameof(ShowSelectFileHint));
    }

    private void RebuildFileRows()
    {
        var selectedPath = _selectedFile?.FullPath;
        FileRows.Clear();
        foreach (var file in _filteredFiles)
        {
            FileRows.Add(new FileResultRow(file, T));
        }

        _selectedFile = selectedPath is null
            ? null
            : FileRows.FirstOrDefault(row => string.Equals(row.FullPath, selectedPath, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedFile));
        OnPropertyChanged(nameof(ShowSelectFileHint));
        ShowInExplorerCommand.RaiseCanExecuteChanged();
    }

    private void UpdateSkippedRows()
    {
        SkippedSummaryRows.Clear();
        SkippedItemRows.Clear();
        if (_lastResult is null)
        {
            return;
        }

        foreach (var pair in _lastResult.SkippedCounts.OrderBy(pair => pair.Key))
        {
            SkippedSummaryRows.Add(T.FolderSkippedCount(pair.Key, pair.Value));
        }

        foreach (var item in _lastResult.SkippedItems)
        {
            SkippedItemRows.Add(T.FolderSkippedItem(item));
        }
    }

    private void ClearFilters()
    {
        _suppressFilterUpdates = true;
        try
        {
            FilterMinMiB = string.Empty;
            FilterMaxMiB = string.Empty;
            FilterExtensions = string.Empty;
            FilterModifiedFrom = null;
            FilterModifiedTo = null;
        }
        finally
        {
            _suppressFilterUpdates = false;
        }

        ApplyFilters();
    }

    private bool TryBuildFilter(out StorageFileFilter filter, out string? errorKey)
    {
        filter = StorageFileFilter.All;
        errorKey = null;

        if (!TryParseOptionalMiB(FilterMinMiB, out var minimum) ||
            !TryParseOptionalMiB(FilterMaxMiB, out var maximum))
        {
            errorKey = "Folder.FilterInvalidSize";
            return false;
        }

        if (minimum is not null && maximum is not null && minimum > maximum)
        {
            errorKey = "Folder.FilterInvalidRange";
            return false;
        }

        HashSet<string>? extensions = null;
        if (!string.IsNullOrWhiteSpace(FilterExtensions))
        {
            extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawPart in FilterExtensions.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                var part = rawPart.Trim().ToLowerInvariant();
                if (part.StartsWith('*'))
                {
                    part = part[1..];
                }

                if (!part.StartsWith('.'))
                {
                    part = "." + part;
                }

                if (part.Length < 2 ||
                    part[1..].Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
                {
                    errorKey = "Folder.FilterInvalidExtension";
                    return false;
                }

                extensions.Add(part);
            }
        }

        DateTimeOffset? modifiedFrom = null;
        DateTimeOffset? modifiedBefore = null;
        if (FilterModifiedFrom is { } fromDate &&
            FilterModifiedTo is { } toDate &&
            fromDate.Date > toDate.Date)
        {
            errorKey = "Folder.FilterInvalidDate";
            return false;
        }

        if (FilterModifiedFrom is { } from)
        {
            modifiedFrom = LocalDayStart(from);
        }

        if (FilterModifiedTo is { } to)
        {
            modifiedBefore = LocalDayStart(to.AddDays(1));
        }

        filter = new StorageFileFilter(minimum, maximum, extensions, modifiedFrom, modifiedBefore);
        return true;
    }

    private bool TryParseOptionalMiB(string text, out long? bytes)
    {
        bytes = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var trimmed = text.Trim();
        double value;
        if (!double.TryParse(trimmed, NumberStyles.Float, T.Culture, out value) &&
            !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
        {
            return false;
        }

        var byteValue = value * 1024d * 1024d;
        if (byteValue > long.MaxValue)
        {
            return false;
        }

        bytes = (long)Math.Round(byteValue);
        return true;
    }

    private static DateTimeOffset LocalDayStart(DateTime date)
    {
        var unspecified = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(unspecified, TimeZoneInfo.Local);
        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    private void OnScanProgress(long generation, StorageScanProgress progress)
    {
        if (IsDisposed || !IsScanning || generation != Volatile.Read(ref _scanGeneration))
        {
            return;
        }

        _lastProgress = progress;
        OnPropertyChanged(nameof(ScanStatusText));
    }

    private void RaiseCommandStates()
    {
        PickFolderCommand.RaiseCanExecuteChanged();
        StartScanCommand.RaiseCanExecuteChanged();
        CancelScanCommand.RaiseCanExecuteChanged();
        ShowInExplorerCommand.RaiseCanExecuteChanged();
    }

    protected override void OnLanguageChanged()
    {
        UpdateSkippedRows();
        RebuildFileRows();
        OnPropertyChanged(string.Empty);
    }

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        Interlocked.Increment(ref _scopeGeneration);
        Interlocked.Increment(ref _scanGeneration);
        _scopeCts?.Cancel();
        _scanCts?.Cancel();

        foreach (var item in _actions)
        {
            item.Dispose();
        }

        base.Dispose();
    }
}
