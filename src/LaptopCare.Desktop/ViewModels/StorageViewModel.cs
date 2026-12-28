using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Diagnostics;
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
    private readonly DuplicateDiscoveryService _duplicateService;
    private readonly DuplicateProposalRevalidationService _revalidationService;
    private readonly IFolderPicker _folderPicker;
    private readonly IFolderPresenter _folderPresenter;
    private readonly List<ActionItemViewModel> _actions;

    private CancellationTokenSource? _scopeCts;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _duplicateCts;
    private CancellationTokenSource? _revalidationCts;
    private long _scopeGeneration;
    private long _scanGeneration;
    private long _duplicateGeneration;
    private long _revalidationGeneration;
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
    // One row per scanned file for the current result and language, reused across filter edits.
    private FileResultRow[]? _allRows;
    private FolderUsageSummary? _folderUsageSummary;
    private FileResultRow? _selectedFile;
    private string? _filterErrorKey;
    private bool _invalidMinimum;
    private bool _invalidMaximum;
    private bool _suppressFilterUpdates;
    private string _filterMinMiB = string.Empty;
    private string _filterMaxMiB = string.Empty;
    private string _filterExtensions = string.Empty;
    private DateTime? _filterModifiedFrom;
    private DateTime? _filterModifiedTo;
    private bool _isShowingInExplorer;
    private long _explorerGeneration;
    private bool _explorerHasStatus;
    private bool _explorerSucceeded;
    private bool _explorerForDuplicates;
    private string? _explorerDuplicatePath;
    private ErrorCategory _explorerErrorCategory = ErrorCategory.None;
    private bool _isDiscoveringDuplicates;
    private DuplicateDiscoveryProgress _duplicateProgress = new(0, 0, 0);
    private string? _duplicateNoticeKey;
    private DuplicateDiscoveryResult? _duplicateResult;
    private readonly DuplicateRecyclingPlanSession _planSession = new();
    private readonly DuplicateRevalidationSession _revalidationSession = new();
    private string? _proposalNoticeKey;
    private bool _isRevalidating;
    private string? _revalidationNoticeKey;
    private DuplicateMemberRow? _selectedDuplicateFile;

    public StorageViewModel(
        LocalizationService localization,
        MaintenanceActionService service,
        Action onActionCompleted,
        FolderScopeService scopeService,
        StorageAnalysisService analysisService,
        DuplicateDiscoveryService duplicateService,
        DuplicateProposalRevalidationService revalidationService,
        IFolderPicker folderPicker,
        IFolderPresenter folderPresenter)
        : base(localization)
    {
        _scopeService = scopeService;
        _analysisService = analysisService;
        _duplicateService = duplicateService;
        _revalidationService = revalidationService;
        _folderPicker = folderPicker;
        _folderPresenter = folderPresenter;
        _actions = ActionCatalog.ForCategory(MaintenanceCategory.Storage)
            .Select(action => new ActionItemViewModel(action.Id, service, localization, _ => onActionCompleted(), SetUnexpectedFailure))
            .ToList();

        PickFolderCommand = new AsyncRelayCommand(
            PickFolderAsync, () => !IsBusy && !_isValidatingScope, SetUnexpectedFailure);
        StartScanCommand = new AsyncRelayCommand(StartScanAsync, () => CanStartScan, SetUnexpectedFailure);
        CancelScanCommand = new RelayCommand(CancelScan, () => IsScanning);
        FindDuplicatesCommand = new AsyncRelayCommand(FindDuplicatesAsync, () => CanFindDuplicates, SetUnexpectedFailure);
        CancelDuplicatesCommand = new RelayCommand(CancelDuplicates, () => IsDiscoveringDuplicates);
        ClearProposedCommand = new RelayCommand(ClearProposedCandidates, () => CanClearProposals);
        CheckProposalCommand = new AsyncRelayCommand(CheckProposalAsync, () => CanCheckProposal, SetUnexpectedFailure);
        CancelRevalidationCommand = new RelayCommand(CancelRevalidation, () => IsRevalidating);
        ShowInExplorerCommand = new AsyncRelayCommand(
            ShowInExplorerAsync,
            () => !IsDisposed && SelectedFile is not null && !IsBusy && !_isShowingInExplorer,
            SetUnexpectedFailure);
        ShowDuplicateInExplorerCommand = new AsyncRelayCommand(
            ShowDuplicateInExplorerAsync,
            () => !IsDisposed && SelectedDuplicateFile is not null && !IsBusy && !_isShowingInExplorer,
            SetUnexpectedFailure);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
    }

    public override string NavTitleKey => "Nav.Storage";

    public IReadOnlyList<ActionItemViewModel> Actions => _actions;

    public BulkObservableCollection<FileResultRow> FileRows { get; } = [];

    public ObservableCollection<FolderUsageRow> FolderUsageRows { get; } = [];

    public ObservableCollection<string> SkippedSummaryRows { get; } = [];

    public ObservableCollection<string> SkippedItemRows { get; } = [];

    public BulkObservableCollection<string> DuplicateGroupHeaderRows { get; } = [];

    public BulkObservableCollection<DuplicateMemberRow> DuplicateRows { get; } = [];

    public ObservableCollection<string> DuplicateSkippedSummaryRows { get; } = [];

    public ObservableCollection<string> DuplicateSkippedItemRows { get; } = [];

    public ObservableCollection<string> RevalidationGroupRows { get; } = [];

    public AsyncRelayCommand PickFolderCommand { get; }

    public AsyncRelayCommand StartScanCommand { get; }

    public RelayCommand CancelScanCommand { get; }

    public AsyncRelayCommand FindDuplicatesCommand { get; }

    public RelayCommand CancelDuplicatesCommand { get; }

    public RelayCommand ClearProposedCommand { get; }

    public AsyncRelayCommand CheckProposalCommand { get; }

    public RelayCommand CancelRevalidationCommand { get; }

    public AsyncRelayCommand ShowInExplorerCommand { get; }

    public AsyncRelayCommand ShowDuplicateInExplorerCommand { get; }

    public RelayCommand ClearFiltersCommand { get; }

    /// <summary>
    /// Raised before every binding is refreshed or the selected result is used, so a view can
    /// deliver text it is still delaying. A refresh would otherwise overwrite that text.
    /// </summary>
    public event EventHandler? PendingInputRequested;

    public override ICommand? ActiveCancellationCommand =>
        IsScanning ? CancelScanCommand :
        IsDiscoveringDuplicates ? CancelDuplicatesCommand :
        IsRevalidating ? CancelRevalidationCommand :
        null;

    public string ExclusionsText
    {
        get => _exclusionsText;
        set
        {
            if (SetProperty(ref _exclusionsText, value) &&
                !_suppressExclusionValidation &&
                !IsDisposed)
            {
                if (_duplicateResult is not null)
                {
                    ClearDuplicateResult();
                }
                else
                {
                    ResetExplorerStatus();
                }

                _ = RunGuardedAsync(ValidateScopeAsync);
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
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(IsScopeEditable));
                OnPropertyChanged(nameof(ShowNotScanned));
                OnPropertyChanged(nameof(ScanStatusText));
                OnPropertyChanged(nameof(ShowSelectFileHint));
                OnPropertyChanged(nameof(CanStartScan));
                OnPropertyChanged(nameof(CanFindDuplicates));
                OnPropertyChanged(nameof(CanCheckProposal));
                RaiseCommandStates();
            }
        }
    }

    public bool IsDiscoveringDuplicates
    {
        get => _isDiscoveringDuplicates;
        private set
        {
            if (SetProperty(ref _isDiscoveringDuplicates, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(IsScopeEditable));
                OnPropertyChanged(nameof(ShowDuplicateNotStarted));
                OnPropertyChanged(nameof(DuplicateProgressText));
                OnPropertyChanged(nameof(ShowDuplicateSelectHint));
                OnPropertyChanged(nameof(CanEditDuplicatePlan));
                OnPropertyChanged(nameof(CanClearProposals));
                OnPropertyChanged(nameof(CanStartScan));
                OnPropertyChanged(nameof(CanFindDuplicates));
                OnPropertyChanged(nameof(CanCheckProposal));
                UpdateDuplicateProposalAvailability();
                RaiseCommandStates();
            }
        }
    }

    public bool IsRevalidating
    {
        get => _isRevalidating;
        private set
        {
            if (SetProperty(ref _isRevalidating, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                OnPropertyChanged(nameof(IsScopeEditable));
                OnPropertyChanged(nameof(CanStartScan));
                OnPropertyChanged(nameof(CanFindDuplicates));
                OnPropertyChanged(nameof(CanEditDuplicatePlan));
                OnPropertyChanged(nameof(CanClearProposals));
                OnPropertyChanged(nameof(CanCheckProposal));
                OnPropertyChanged(nameof(RevalidationProgressText));
                UpdateDuplicateProposalAvailability();
                RaiseCommandStates();
            }
        }
    }

    public bool IsBusy => IsScanning || IsDiscoveringDuplicates || IsRevalidating;

    public DiagnosticReportScan? CaptureReportScan() =>
        DiagnosticReportSnapshotFactory.CaptureScan(_lastResult);

    public DiagnosticReportDuplicates? CaptureReportDuplicates() =>
        DiagnosticReportSnapshotFactory.CaptureDuplicates(_duplicateResult);

    public bool IsScopeEditable => !IsBusy;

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
        _scopeValidation is { IsValid: true } && !IsBusy && !_isValidatingScope && !IsDisposed;

    public bool CanFindDuplicates =>
        _scopeValidation is { IsValid: true } && !IsBusy && !_isValidatingScope && !IsDisposed;

    public bool CanCheckProposal =>
        !IsDisposed &&
        !IsBusy &&
        !_isValidatingScope &&
        _duplicateResult is not null &&
        _planSession.Current is { CanPropose: true, SelectedCount: > 0 } plan &&
        ReferenceEquals(plan.Result, _duplicateResult);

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

    public bool ShowNotScanned => _lastResult is null && !IsBusy;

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

    public bool HasFolderUsageSummary => _folderUsageSummary is not null;

    public bool ShowFolderUsageInaccessible => _lastResult is { Outcome: StorageScanOutcome.Inaccessible };

    public string FolderUsageIntro => T.FolderUsageIntro;

    public string FolderUsageGroupingRuleText =>
        T.FolderUsageGroupingRule(FolderUsageSummary.DefaultMaximumFolderGroups);

    public string FolderUsageDenominatorNote => T.FolderUsageDenominatorNote;

    public string FolderUsageCountingNote => T.FolderUsageCountingNote;

    public string FolderUsageTotalText =>
        _folderUsageSummary is null ? string.Empty : T.FolderUsageTotal(_folderUsageSummary);

    public bool ShowFolderUsagePartialNote =>
        _folderUsageSummary is not null && _lastResult is { Outcome: StorageScanOutcome.Partial };

    public bool ShowFolderUsageCancelledNote =>
        _folderUsageSummary is not null && _lastResult is { Outcome: StorageScanOutcome.Cancelled };

    public bool ShowFolderUsageOutcomeNote =>
        ShowFolderUsagePartialNote || ShowFolderUsageCancelledNote;

    public string FolderUsageOutcomeNote =>
        ShowFolderUsagePartialNote ? T.FolderUsagePartialNote :
        ShowFolderUsageCancelledNote ? T.FolderUsageCancelledNote : string.Empty;

    public bool ShowFolderUsageSkippedNote =>
        _folderUsageSummary is not null && _lastResult is { SkippedTotalCount: > 0 };

    public string FolderUsageSkippedNote =>
        _folderUsageSummary is not null && _lastResult is { SkippedTotalCount: > 0 } result
            ? T.FolderUsageSkippedNote(result.SkippedTotalCount)
            : string.Empty;

    public bool ShowFolderUsageEmptyNote => _folderUsageSummary is { IncludedFileCount: 0 };

    public bool ShowFolderUsageZeroBytesNote =>
        _folderUsageSummary is { IncludedFileCount: > 0, RepresentedLogicalBytes: 0 };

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

    public string MinSizeFilterError => _invalidMinimum ? FilterErrorText : string.Empty;

    public string MaxSizeFilterError => _invalidMaximum ? FilterErrorText : string.Empty;

    public string ExtensionFilterError => _filterErrorKey == "Folder.FilterInvalidExtension" ? FilterErrorText : string.Empty;

    public string DateFilterError => _filterErrorKey == "Folder.FilterInvalidDate" ? FilterErrorText : string.Empty;

    public string FilterSummaryText => _lastResult is null ? string.Empty :
        HasFilterError ? T.Format("Folder.FilterInvalidSummaryFormat", _lastResult.Files.Count) :
        T.FolderResultsSummary(FileRows.Count, _lastResult.Files.Count);

    public bool ShowNoResults => ShowResultDetails && FileRows.Count == 0;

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

    public bool HasScanExplorerStatus => _explorerHasStatus && !_explorerForDuplicates;

    public bool HasDuplicateExplorerStatus => _explorerHasStatus && _explorerForDuplicates;

    public string ExplorerStatusText =>
        !_explorerHasStatus
            ? string.Empty
            : _explorerSucceeded
                ? _explorerForDuplicates && _explorerDuplicatePath is not null
                    ? T.FolderDuplicateExplorerSuccess(_explorerDuplicatePath)
                    : T.FolderExplorerSuccess
                : T.FolderExplorerFailure(_explorerErrorCategory);

    public bool HasDuplicateExplorerFailure =>
        _explorerHasStatus && _explorerForDuplicates && !_explorerSucceeded;

    public string ExplorerFailureGuidanceText =>
        _explorerHasStatus && !_explorerSucceeded
            ? T.FolderExplorerFailureGuidance(_explorerErrorCategory)
            : string.Empty;

    public bool HasDuplicateExplorerTarget => SelectedDuplicateFile is not null;

    public string DuplicateExplorerTargetText =>
        SelectedDuplicateFile is { } selected
            ? T.FolderDuplicateExplorerTarget(selected.FullPath, selected.IsProposedCandidate)
            : string.Empty;

    public bool HasDuplicateNotice => _duplicateNoticeKey is not null;

    public string DuplicateNoticeText => _duplicateNoticeKey is null ? string.Empty : T.Get(_duplicateNoticeKey);

    public string DuplicateProgressText =>
        IsDiscoveringDuplicates
            ? _duplicateProgress.CandidateFileCount > 0
                ? T.FolderDuplicateProgress(_duplicateProgress)
                : T.CommonScanning
            : string.Empty;

    public bool ShowDuplicateNotStarted => _duplicateResult is null && !IsDiscoveringDuplicates;

    public bool HasDuplicateResult => _duplicateResult is not null;

    public bool ShowDuplicateResultDetails =>
        _duplicateResult is { Outcome: not DuplicateDiscoveryOutcome.Inaccessible };

    public string DuplicateOutcomeText =>
        _duplicateResult is null ? string.Empty : T.FolderDuplicateOutcomeText(_duplicateResult.Outcome);

    public bool HasDuplicateRejection =>
        _duplicateResult is { Outcome: DuplicateDiscoveryOutcome.Inaccessible, RejectionReason: not FolderScopeRejectionReason.None };

    public string DuplicateRejectionText =>
        _duplicateResult is { Outcome: DuplicateDiscoveryOutcome.Inaccessible, RejectionReason: var reason } &&
        reason != FolderScopeRejectionReason.None
            ? T.FolderScopeRejectionText(reason)
            : string.Empty;

    public string DuplicateSummaryText =>
        _duplicateResult is null ? string.Empty : T.FolderDuplicateSummary(_duplicateResult);

    public bool HasDuplicatePlan => ShowDuplicateResultDetails && _planSession.Current is not null;

    public bool CanEditDuplicatePlan =>
        !IsDisposed && !IsBusy && _planSession.Current is { CanPropose: true };

    public bool HasRevalidationResult =>
        HasDuplicatePlan && _revalidationSession.IsCurrent(_planSession.Current, _duplicateResult);

    public string RevalidationProgressText =>
        IsRevalidating ? T.FolderDuplicateRevalidationProgress : string.Empty;

    public bool HasRevalidationNotice => _revalidationNoticeKey is not null;

    public string RevalidationNoticeText =>
        _revalidationNoticeKey is null ? string.Empty : T.Get(_revalidationNoticeKey);

    public string RevalidationOutcomeText =>
        _revalidationSession.Current is { } check && HasRevalidationResult
            ? T.FolderDuplicateRevalidationOutcomeText(check.Outcome)
            : string.Empty;

    public string RevalidationSummaryText =>
        _revalidationSession.Current is { } check && HasRevalidationResult
            ? T.FolderDuplicateRevalidationResultText(check)
            : string.Empty;

    public bool CanClearProposals => CanEditDuplicatePlan && _planSession.Current is { SelectedCount: > 0 };

    public string DuplicatePlanPolicyText =>
        _duplicateResult is null ? string.Empty : T.FolderDuplicatePlanPolicyText(_duplicateResult.Outcome);

    public bool HasProposalNotice => _proposalNoticeKey is not null;

    public string ProposalNoticeText =>
        _proposalNoticeKey is null ? string.Empty : T.Get(_proposalNoticeKey);

    public string DuplicatePlanSummaryText =>
        _planSession.Current is { } plan
            ? T.FolderDuplicatePlanSummary(plan.SelectedCount, plan.SelectedGroupCount, plan.ProposedLogicalBytes)
            : string.Empty;

    public bool ShowDuplicateNoGroups =>
        _duplicateResult is { Groups.Count: 0 } && ShowDuplicateResultDetails;

    public bool HasDuplicateSkippedItems => _duplicateResult is { SkippedTotalCount: > 0 };

    public bool ShowDuplicateSkippedNone =>
        _duplicateResult is { SkippedTotalCount: 0 } && ShowDuplicateResultDetails;

    public bool HasDuplicateSkippedListTruncated => _duplicateResult is { SkippedListTruncated: true };

    public string DuplicateSkippedTruncatedText =>
        _duplicateResult is { SkippedListTruncated: true } result
            ? T.FolderSkippedTruncated(result.SkippedItems.Count, result.SkippedTotalCount)
            : string.Empty;

    public DuplicateMemberRow? SelectedDuplicateFile
    {
        get => _selectedDuplicateFile;
        set
        {
            if (SetProperty(ref _selectedDuplicateFile, value))
            {
                OnPropertyChanged(nameof(ShowDuplicateSelectHint));
                OnPropertyChanged(nameof(HasDuplicateExplorerTarget));
                OnPropertyChanged(nameof(DuplicateExplorerTargetText));
                ShowDuplicateInExplorerCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool ShowDuplicateSelectHint => ShowDuplicateResultDetails && SelectedDuplicateFile is null;

    public async Task PickFolderAsync()
    {
        if (IsBusy || IsDisposed)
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
        ClearDuplicateResult();
        await ValidateScopeAsync();
    }

    public async Task StartScanAsync()
    {
        if (IsBusy || IsDisposed || _selectedFolderPath is null)
        {
            return;
        }

        await ValidateScopeAsync();
        if (IsDisposed || _scopeValidation is not { IsValid: true } validation || IsBusy)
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
        ClearDuplicateResult();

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
            ResetExplorerStatus();
            RebuildFolderUsageRows();
            UpdateSkippedRows();
            ApplyFilters();
            RefreshAll();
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

    public async Task FindDuplicatesAsync()
    {
        if (IsBusy || IsDisposed || _selectedFolderPath is null)
        {
            return;
        }

        await ValidateScopeAsync();
        if (IsDisposed || _scopeValidation is not { IsValid: true } validation || IsBusy)
        {
            return;
        }

        var generation = Interlocked.Increment(ref _duplicateGeneration);
        var cts = new CancellationTokenSource();
        _duplicateCts = cts;
        _duplicateNoticeKey = null;
        _duplicateProgress = new DuplicateDiscoveryProgress(0, 0, 0);
        IsDiscoveringDuplicates = true;
        ClearDuplicateResult();
        ClearResult();

        var progress = new Progress<DuplicateDiscoveryProgress>(value => OnDuplicateProgress(generation, value));
        try
        {
            var request = new DuplicateDiscoveryRequest(validation.NormalizedPath, validation.Exclusions);
            var result = await _duplicateService.DiscoverAsync(request, progress, cts.Token);
            if (IsDisposed || generation != Volatile.Read(ref _duplicateGeneration) || !ReferenceEquals(_duplicateCts, cts))
            {
                return;
            }

            _duplicateResult = result;
            _planSession.SetResult(result);
            _proposalNoticeKey = null;
            _lastResult = result.Scan;
            _duplicateNoticeKey = null;
            ResetExplorerStatus();
            RebuildFolderUsageRows();
            UpdateSkippedRows();
            UpdateDuplicateSkippedRows();
            ApplyFilters();
            RebuildDuplicateRows();
            RefreshAll();
            RaiseCommandStates();
        }
        catch (Exception ex) when (ex is DuplicateDiscoveryInProgressException or StorageScanInProgressException)
        {
            if (!IsDisposed && ReferenceEquals(_duplicateCts, cts))
            {
                _duplicateNoticeKey = "Duplicate.AlreadyRunning";
                OnPropertyChanged(nameof(HasDuplicateNotice));
                OnPropertyChanged(nameof(DuplicateNoticeText));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!IsDisposed && ReferenceEquals(_duplicateCts, cts))
            {
                _duplicateNoticeKey = "Error.ProviderFailed";
                OnPropertyChanged(nameof(HasDuplicateNotice));
                OnPropertyChanged(nameof(DuplicateNoticeText));
            }
        }
        finally
        {
            if (ReferenceEquals(_duplicateCts, cts))
            {
                _duplicateCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    IsDiscoveringDuplicates = false;
                    OnPropertyChanged(nameof(DuplicateProgressText));
                }
            }
        }
    }

    public void CancelDuplicates()
    {
        _duplicateCts?.Cancel();
    }

    public async Task CheckProposalAsync()
    {
        if (!CanCheckProposal || IsDisposed || _duplicateResult is not { } result || _planSession.Current is not { } plan)
        {
            return;
        }

        if (!ReferenceEquals(plan.Result, result))
        {
            return;
        }

        var generation = Interlocked.Increment(ref _revalidationGeneration);
        var cts = new CancellationTokenSource();
        _revalidationCts = cts;
        ClearRevalidationResult();
        IsRevalidating = true;
        try
        {
            var check = await _revalidationService.RevalidateAsync(plan, cts.Token);
            if (IsDisposed ||
                generation != Volatile.Read(ref _revalidationGeneration) ||
                !ReferenceEquals(_revalidationCts, cts) ||
                !ReferenceEquals(_planSession.Current, plan) ||
                !ReferenceEquals(_duplicateResult, result) ||
                !ReferenceEquals(check.Plan, plan) ||
                !ReferenceEquals(check.DiscoveryResult, result) ||
                check.SelectionVersion != plan.SelectionVersion)
            {
                // A stale result from an older plan, selection or scope must not attach.
                return;
            }

            _revalidationSession.Set(check);
            _revalidationNoticeKey = null;
            RebuildRevalidationRows();
            RaiseRevalidationChanged();
        }
        catch (DuplicateProposalRevalidationInProgressException)
        {
            if (!IsDisposed && generation == Volatile.Read(ref _revalidationGeneration) && ReferenceEquals(_revalidationCts, cts))
            {
                _revalidationNoticeKey = "DuplicateRevalidation.AlreadyRunning";
                RaiseRevalidationChanged();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!IsDisposed && generation == Volatile.Read(ref _revalidationGeneration) && ReferenceEquals(_revalidationCts, cts))
            {
                _revalidationNoticeKey = "DuplicateRevalidation.ErrorGeneric";
                RaiseRevalidationChanged();
            }
        }
        finally
        {
            if (ReferenceEquals(_revalidationCts, cts))
            {
                _revalidationCts = null;
                cts.Dispose();
                if (!IsDisposed)
                {
                    IsRevalidating = false;
                }
            }
        }
    }

    public void CancelRevalidation()
    {
        _revalidationCts?.Cancel();
    }

    public async Task ShowInExplorerAsync()
    {
        // An access key runs this without moving focus; the pending filter may hide the selection.
        PendingInputRequested?.Invoke(this, EventArgs.Empty);
        if (IsDisposed || SelectedFile is not { } selected)
        {
            return;
        }

        await ShowPathInExplorerAsync(selected.FullPath, forDuplicates: false);
    }

    public async Task ShowDuplicateInExplorerAsync()
    {
        if (IsDisposed || SelectedDuplicateFile is not { } selected)
        {
            return;
        }

        await ShowPathInExplorerAsync(selected.FullPath, forDuplicates: true);
    }

    private async Task ShowPathInExplorerAsync(string fullPath, bool forDuplicates)
    {
        if (IsDisposed || IsBusy || _isShowingInExplorer)
        {
            // Reject overlap before changing the pending target, status or context.
            return;
        }

        _isShowingInExplorer = true;
        var generation = Interlocked.Increment(ref _explorerGeneration);
        _explorerHasStatus = false;
        _explorerSucceeded = false;
        _explorerForDuplicates = forDuplicates;
        _explorerDuplicatePath = forDuplicates ? fullPath : null;
        _explorerErrorCategory = ErrorCategory.None;
        RaiseExplorerStatusChanged();
        ShowInExplorerCommand.RaiseCanExecuteChanged();
        ShowDuplicateInExplorerCommand.RaiseCanExecuteChanged();
        try
        {
            var result = await _folderPresenter.ShowInExplorerAsync(fullPath, CancellationToken.None);
            if (IsDisposed || generation != Volatile.Read(ref _explorerGeneration))
            {
                // A scope, result or disposal change invalidated this pending presentation.
                return;
            }

            _explorerHasStatus = true;
            _explorerSucceeded = result.Status == LaunchStatus.Opened;
            _explorerErrorCategory = result.ErrorCategory;
        }
        catch (Exception)
        {
            if (IsDisposed || generation != Volatile.Read(ref _explorerGeneration))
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
                if (generation == Volatile.Read(ref _explorerGeneration))
                {
                    RaiseExplorerStatusChanged();
                }

                ShowInExplorerCommand.RaiseCanExecuteChanged();
                ShowDuplicateInExplorerCommand.RaiseCanExecuteChanged();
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
        OnPropertyChanged(nameof(CanFindDuplicates));
        RaiseCommandStates();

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
                OnPropertyChanged(nameof(CanFindDuplicates));
                OnPropertyChanged(nameof(CanCheckProposal));
                RaiseCommandStates();
            }
        }
    }

    private void ClearResult()
    {
        _lastResult = null;
        _allRows = null;
        _selectedFile = null;
        ResetExplorerStatus();
        SkippedSummaryRows.Clear();
        SkippedItemRows.Clear();
        RebuildFolderUsageRows();
        PublishFileRows();
        RefreshAll();
        RaiseCommandStates();
    }

    private void ClearDuplicateResult()
    {
        Interlocked.Increment(ref _revalidationGeneration);
        _revalidationCts?.Cancel();
        _revalidationSession.Clear();
        _revalidationNoticeKey = null;
        RevalidationGroupRows.Clear();
        _duplicateResult = null;
        _planSession.Clear();
        _proposalNoticeKey = null;
        _selectedDuplicateFile = null;
        ResetExplorerStatus();
        DuplicateGroupHeaderRows.Clear();
        DuplicateRows.Clear();
        DuplicateSkippedSummaryRows.Clear();
        DuplicateSkippedItemRows.Clear();
        OnPropertyChanged(nameof(HasDuplicateResult));
        OnPropertyChanged(nameof(ShowDuplicateResultDetails));
        OnPropertyChanged(nameof(ShowDuplicateNotStarted));
        OnPropertyChanged(nameof(DuplicateOutcomeText));
        OnPropertyChanged(nameof(HasDuplicateRejection));
        OnPropertyChanged(nameof(DuplicateRejectionText));
        OnPropertyChanged(nameof(DuplicateSummaryText));
        OnPropertyChanged(nameof(HasDuplicatePlan));
        OnPropertyChanged(nameof(CanEditDuplicatePlan));
        OnPropertyChanged(nameof(CanClearProposals));
        OnPropertyChanged(nameof(DuplicatePlanPolicyText));
        OnPropertyChanged(nameof(HasProposalNotice));
        OnPropertyChanged(nameof(ProposalNoticeText));
        OnPropertyChanged(nameof(DuplicatePlanSummaryText));
        OnPropertyChanged(nameof(ShowDuplicateNoGroups));
        OnPropertyChanged(nameof(HasDuplicateSkippedItems));
        OnPropertyChanged(nameof(ShowDuplicateSkippedNone));
        OnPropertyChanged(nameof(HasDuplicateSkippedListTruncated));
        OnPropertyChanged(nameof(DuplicateSkippedTruncatedText));
        OnPropertyChanged(nameof(SelectedDuplicateFile));
        OnPropertyChanged(nameof(ShowDuplicateSelectHint));
        OnPropertyChanged(nameof(HasRevalidationResult));
        OnPropertyChanged(nameof(RevalidationOutcomeText));
        OnPropertyChanged(nameof(RevalidationSummaryText));
        OnPropertyChanged(nameof(RevalidationProgressText));
        OnPropertyChanged(nameof(HasRevalidationNotice));
        OnPropertyChanged(nameof(RevalidationNoticeText));
        OnPropertyChanged(nameof(CanCheckProposal));
        RaiseCommandStates();
    }

    private void ClearRevalidationResult()
    {
        _revalidationSession.Clear();
        _revalidationNoticeKey = null;
        RevalidationGroupRows.Clear();
        RaiseRevalidationChanged();
    }

    private void InvalidateRevalidation()
    {
        if (_revalidationSession.Current is null && _revalidationNoticeKey is null && RevalidationGroupRows.Count == 0)
        {
            return;
        }

        _revalidationSession.Clear();
        _revalidationNoticeKey = null;
        RevalidationGroupRows.Clear();
        RaiseRevalidationChanged();
    }

    private void RebuildRevalidationRows()
    {
        RevalidationGroupRows.Clear();
        if (_revalidationSession.Current is not { } check || !HasRevalidationResult)
        {
            return;
        }

        foreach (var group in check.Groups)
        {
            RevalidationGroupRows.Add(T.FolderDuplicateRevalidationGroupText(group));
        }
    }

    private void RaiseRevalidationChanged()
    {
        OnPropertyChanged(nameof(HasRevalidationResult));
        OnPropertyChanged(nameof(RevalidationOutcomeText));
        OnPropertyChanged(nameof(RevalidationSummaryText));
        OnPropertyChanged(nameof(RevalidationProgressText));
        OnPropertyChanged(nameof(HasRevalidationNotice));
        OnPropertyChanged(nameof(RevalidationNoticeText));
        OnPropertyChanged(nameof(CanCheckProposal));
        CheckProposalCommand.RaiseCanExecuteChanged();
        CancelRevalidationCommand.RaiseCanExecuteChanged();
    }

    private void ResetExplorerStatus()
    {
        Interlocked.Increment(ref _explorerGeneration);
        _explorerHasStatus = false;
        _explorerSucceeded = false;
        _explorerForDuplicates = false;
        _explorerDuplicatePath = null;
        _explorerErrorCategory = ErrorCategory.None;
        RaiseExplorerStatusChanged();
    }

    private void RaiseExplorerStatusChanged()
    {
        OnPropertyChanged(nameof(HasExplorerStatus));
        OnPropertyChanged(nameof(HasScanExplorerStatus));
        OnPropertyChanged(nameof(HasDuplicateExplorerStatus));
        OnPropertyChanged(nameof(HasDuplicateExplorerFailure));
        OnPropertyChanged(nameof(ExplorerFailureGuidanceText));
        OnPropertyChanged(nameof(ExplorerStatusText));
    }

    private void UpdateDuplicateSkippedRows()
    {
        DuplicateSkippedSummaryRows.Clear();
        DuplicateSkippedItemRows.Clear();
        if (_duplicateResult is null)
        {
            return;
        }

        foreach (var pair in _duplicateResult.SkippedCounts.OrderBy(pair => pair.Key))
        {
            DuplicateSkippedSummaryRows.Add(T.FolderSkippedCount(pair.Key, pair.Value));
        }

        foreach (var item in _duplicateResult.SkippedItems)
        {
            DuplicateSkippedItemRows.Add(T.FolderSkippedItem(item));
        }
    }

    private void RebuildDuplicateRows()
    {
        var selectedPath = _selectedDuplicateFile?.FullPath;
        var headers = new List<string>();
        var rows = new List<DuplicateMemberRow>();
        if (_duplicateResult is not null)
        {
            var plan = _planSession.Current;
            foreach (var group in _duplicateResult.Groups)
            {
                headers.Add(T.FolderDuplicateGroupText(group));
                foreach (var file in group.Files)
                {
                    rows.Add(new DuplicateMemberRow(
                        group,
                        file,
                        T,
                        plan,
                        TrySetDuplicateProposal,
                        CanEditDuplicatePlan));
                }
            }
        }

        DuplicateGroupHeaderRows.ReplaceAll(headers);
        DuplicateRows.ReplaceAll(rows);
        _selectedDuplicateFile = selectedPath is null
            ? null
            : DuplicateRows.FirstOrDefault(row => string.Equals(row.FullPath, selectedPath, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedDuplicateFile));
        OnPropertyChanged(nameof(ShowDuplicateSelectHint));
        OnPropertyChanged(nameof(HasDuplicateExplorerTarget));
        OnPropertyChanged(nameof(DuplicateExplorerTargetText));
        ShowDuplicateInExplorerCommand.RaiseCanExecuteChanged();
    }

    private void ApplyFilters()
    {
        if (IsDisposed)
        {
            return;
        }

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
        PublishFileRows();
        OnPropertyChanged(nameof(FilterErrorText));
        OnPropertyChanged(nameof(HasFilterError));
        OnPropertyChanged(nameof(MinSizeFilterError));
        OnPropertyChanged(nameof(MaxSizeFilterError));
        OnPropertyChanged(nameof(ExtensionFilterError));
        OnPropertyChanged(nameof(DateFilterError));
        OnPropertyChanged(nameof(FilterSummaryText));
        OnPropertyChanged(nameof(ShowNoResults));
        OnPropertyChanged(nameof(ShowSelectFileHint));
    }

    private void PublishFileRows()
    {
        // Read the selection first: the grid can write null back while it handles the Reset.
        var selectedPath = _selectedFile?.FullPath;
        FileResultRow[] rows = [];
        if (_lastResult is not null)
        {
            var catalog = T;
            _allRows ??= _lastResult.Files.Select((file, index) => new FileResultRow(file, catalog, index)).ToArray();
            rows = _allRows.Where(row => _activeFilter.Matches(row.File)).ToArray();
        }

        FileRows.ReplaceAll(rows);
        _selectedFile = selectedPath is null
            ? null
            : FileRows.FirstOrDefault(row => string.Equals(row.FullPath, selectedPath, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(SelectedFile));
        OnPropertyChanged(nameof(ShowSelectFileHint));
        ShowInExplorerCommand.RaiseCanExecuteChanged();
    }

    private void RebuildFolderUsageRows()
    {
        FolderUsageRows.Clear();
        _folderUsageSummary = _lastResult is { Outcome: not StorageScanOutcome.Inaccessible } result
            ? FolderUsageSummary.Create(result)
            : null;
        if (_folderUsageSummary is not { } summary)
        {
            return;
        }

        foreach (var group in summary.TopFolderGroups)
        {
            FolderUsageRows.Add(CreateFolderUsageRow(
                group.Name,
                group.LogicalBytes,
                group.FileCount,
                summary.RepresentedLogicalBytes));
        }

        if (summary.HasOtherFolders)
        {
            FolderUsageRows.Add(CreateFolderUsageRow(
                T.FolderUsageOtherFoldersLabel(summary.OtherFoldersGroupCount),
                summary.OtherFoldersLogicalBytes,
                summary.OtherFoldersFileCount,
                summary.RepresentedLogicalBytes));
        }

        if (summary.RootLevelFileCount > 0)
        {
            FolderUsageRows.Add(CreateFolderUsageRow(
                T.FolderUsageRootFilesLabel,
                summary.RootLevelLogicalBytes,
                summary.RootLevelFileCount,
                summary.RepresentedLogicalBytes));
        }
    }

    private FolderUsageRow CreateFolderUsageRow(
        string label,
        long logicalBytes,
        int fileCount,
        long representedLogicalBytes)
    {
        var sharePercent = representedLogicalBytes > 0
            ? logicalBytes * 100.0 / representedLogicalBytes
            : 0.0;
        var sizeText = T.FormatBytes(logicalBytes);
        var percentText = T.FolderUsagePercent(sharePercent);
        return new FolderUsageRow(
            label,
            logicalBytes,
            fileCount,
            sharePercent,
            sizeText,
            percentText,
            T.FolderUsageValue(sizeText, percentText),
            T.FolderUsageRowAccessible(label, sizeText, percentText));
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

        // Raised even for values that were already empty, to replace text a view is still delaying.
        OnPropertyChanged(nameof(FilterMinMiB));
        OnPropertyChanged(nameof(FilterMaxMiB));
        OnPropertyChanged(nameof(FilterExtensions));
        ApplyFilters();
    }

    private void RefreshAll()
    {
        PendingInputRequested?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(string.Empty);
    }

    private bool TryBuildFilter(out StorageFileFilter filter, out string? errorKey)
    {
        filter = StorageFileFilter.All;
        errorKey = null;

        _invalidMinimum = !TryParseOptionalMiB(FilterMinMiB, out var minimum);
        _invalidMaximum = !TryParseOptionalMiB(FilterMaxMiB, out var maximum);
        if (_invalidMinimum || _invalidMaximum)
        {
            errorKey = "Folder.FilterInvalidSize";
            return false;
        }

        if (minimum is not null && maximum is not null && minimum > maximum)
        {
            _invalidMinimum = true;
            _invalidMaximum = true;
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

        if (!StorageDateRange.TryGetUtcBounds(FilterModifiedFrom, FilterModifiedTo, TimeZoneInfo.Local,
                out var modifiedFrom, out var modifiedBefore))
        {
            errorKey = "Folder.FilterInvalidDate";
            return false;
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
        // The first out-of-range double is exactly 2^63 (long.MaxValue rounds up to it).
        if (byteValue >= (double)long.MaxValue)
        {
            return false;
        }

        bytes = (long)Math.Round(byteValue);
        return true;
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

    private void OnDuplicateProgress(long generation, DuplicateDiscoveryProgress progress)
    {
        if (IsDisposed || !IsDiscoveringDuplicates || generation != Volatile.Read(ref _duplicateGeneration))
        {
            return;
        }

        _duplicateProgress = progress;
        OnPropertyChanged(nameof(DuplicateProgressText));
    }

    private void RaiseCommandStates()
    {
        PickFolderCommand.RaiseCanExecuteChanged();
        StartScanCommand.RaiseCanExecuteChanged();
        CancelScanCommand.RaiseCanExecuteChanged();
        FindDuplicatesCommand.RaiseCanExecuteChanged();
        CancelDuplicatesCommand.RaiseCanExecuteChanged();
        ClearProposedCommand.RaiseCanExecuteChanged();
        ShowInExplorerCommand.RaiseCanExecuteChanged();
        ShowDuplicateInExplorerCommand.RaiseCanExecuteChanged();
        CheckProposalCommand.RaiseCanExecuteChanged();
        CancelRevalidationCommand.RaiseCanExecuteChanged();
    }

    private bool TrySetDuplicateProposal(DuplicateMemberRow row, bool proposed)
    {
        if (IsDisposed || _planSession.Current is not { } plan || !ReferenceEquals(row.Plan, plan))
        {
            return false;
        }

        if (IsBusy)
        {
            // Reject edits while a check or another operation is active and keep the
            // effective check box state from the unchanged plan.
            return plan.IsProposed(row.GroupIndex, row.File);
        }

        var outcome = plan.SetProposed(row.GroupIndex, row.File, proposed);
        switch (outcome)
        {
            case DuplicatePlanChangeOutcome.Selected:
            case DuplicatePlanChangeOutcome.Deselected:
                _proposalNoticeKey = null;
                InvalidateRevalidation();
                break;
            case DuplicatePlanChangeOutcome.Unchanged:
                break;
            case DuplicatePlanChangeOutcome.KeepOneCopyRequired:
                _proposalNoticeKey = "DuplicatePlan.KeepOneRequired";
                break;
            case DuplicatePlanChangeOutcome.Unavailable:
                _proposalNoticeKey = "DuplicatePlan.UnavailableGeneric";
                break;
            case DuplicatePlanChangeOutcome.MissingIdentity:
                _proposalNoticeKey = "DuplicatePlan.UnavailableGeneric";
                break;
            default:
                return false;
        }

        RaiseProposalChanged();
        return plan.IsProposed(row.GroupIndex, row.File);
    }

    private void ClearProposedCandidates()
    {
        if (IsDisposed || IsBusy || _planSession.Current is not { CanPropose: true } plan)
        {
            return;
        }

        plan.Clear();
        _proposalNoticeKey = null;
        InvalidateRevalidation();
        foreach (var row in DuplicateRows)
        {
            row.SyncProposalState();
        }

        RaiseProposalChanged();
    }

    private void UpdateDuplicateProposalAvailability()
    {
        var canEdit = CanEditDuplicatePlan;
        foreach (var row in DuplicateRows)
        {
            row.SetProposalEditingEnabled(canEdit);
        }
    }

    private void RaiseProposalChanged()
    {
        OnPropertyChanged(nameof(HasProposalNotice));
        OnPropertyChanged(nameof(ProposalNoticeText));
        OnPropertyChanged(nameof(DuplicatePlanSummaryText));
        OnPropertyChanged(nameof(DuplicateExplorerTargetText));
        OnPropertyChanged(nameof(CanClearProposals));
        OnPropertyChanged(nameof(CanEditDuplicatePlan));
        OnPropertyChanged(nameof(CanCheckProposal));
        ClearProposedCommand.RaiseCanExecuteChanged();
        CheckProposalCommand.RaiseCanExecuteChanged();
    }

    protected override void OnLanguageChanged()
    {
        RebuildFolderUsageRows();
        UpdateSkippedRows();
        UpdateDuplicateSkippedRows();
        var language = T;
        _allRows = _allRows?.Select(row => row.WithCatalog(language)).ToArray();
        PublishFileRows();
        RebuildDuplicateRows();
        RebuildRevalidationRows();
        OnPropertyChanged(nameof(DuplicateNoticeText));
        OnPropertyChanged(nameof(DuplicateProgressText));
        OnPropertyChanged(nameof(DuplicatePlanPolicyText));
        OnPropertyChanged(nameof(ProposalNoticeText));
        OnPropertyChanged(nameof(DuplicatePlanSummaryText));
        OnPropertyChanged(nameof(RevalidationOutcomeText));
        OnPropertyChanged(nameof(RevalidationSummaryText));
        OnPropertyChanged(nameof(RevalidationProgressText));
        OnPropertyChanged(nameof(RevalidationNoticeText));
        OnPropertyChanged(nameof(ExplorerStatusText));
        OnPropertyChanged(nameof(ExplorerFailureGuidanceText));
        OnPropertyChanged(nameof(DuplicateExplorerTargetText));
        RefreshAll();
    }

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        Interlocked.Increment(ref _scopeGeneration);
        Interlocked.Increment(ref _scanGeneration);
        Interlocked.Increment(ref _duplicateGeneration);
        Interlocked.Increment(ref _revalidationGeneration);
        Interlocked.Increment(ref _explorerGeneration);
        _scopeCts?.Cancel();
        _scanCts?.Cancel();
        _duplicateCts?.Cancel();
        _revalidationCts?.Cancel();
        _allRows = null;

        foreach (var item in _actions)
        {
            item.Dispose();
        }

        base.Dispose();
    }
}
