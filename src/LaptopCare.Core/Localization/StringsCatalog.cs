using System.Globalization;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Branding;
using LaptopCare.Core.Browsers;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;
using LaptopCare.Core.Software;
using LaptopCare.Core.Storage;

namespace LaptopCare.Core.Localization;

/// <summary>
/// Localised, strongly named access to every visible string. View models expose an
/// instance so bindings can use <c>{Binding T.Property}</c>.
/// </summary>
public sealed class StringsCatalog
{
    public StringsCatalog(CultureInfo culture)
    {
        Culture = culture;
    }

    public CultureInfo Culture { get; }

    public string Get(string key) => Strings.Get(key, Culture);

    public string Format(string key, params object?[] args) =>
        string.Format(Culture, Get(key), args);

    public string AppTitle => Format("App.TitleFormat", ProductInfo.DisplayName);
    public string AppWindowTitle => Format("App.WindowTitleFormat", ProductInfo.DisplayName);
    public string AppSubtitle => Get("App.Subtitle");
    public string AppFooterNote => Get("App.FooterNote");

    public string NavHome => Get("Nav.Home");
    public string NavStorage => Get("Nav.Storage");
    public string NavAppsMemory => Get("Nav.AppsMemory");
    public string NavBrowsers => Get("Nav.Browsers");
    public string NavActivitySettings => Get("Nav.ActivitySettings");
    public string NavNavigationList => Get("Nav.NavigationList");

    public string CommonUnknown => Get("Common.Unknown");
    public string CommonRefresh => Get("Common.Refresh");
    public string CommonCancel => Get("Common.Cancel");
    public string CommonRetry => Get("Common.Retry");
    public string CommonScanning => Get("Common.Scanning");
    public string CommonNotAvailable => Get("Common.NotAvailable");
    public string CommonCopy => Get("Common.Copy");
    public string CommonCopied => Get("Common.Copied");
    public string CommonCopyFailed => Get("Common.CopyFailed");
    public string CommonUnexpectedFailure => Get("Common.UnexpectedFailure");
    public string ActionNotRecorded => Get("Action.NotRecorded");

    public string HomeTitle => Get("Home.Title");
    public string HomeNeverRefreshed => Get("Home.NeverRefreshed");
    public string HomeDrivesHeading => Get("Home.DrivesHeading");
    public string HomeMemoryHeading => Get("Home.MemoryHeading");
    public string HomePrimaryActionsHeading => Get("Home.PrimaryActionsHeading");
    public string HomePrimaryActionsIntro => Get("Home.PrimaryActionsIntro");
    public string HomeNoDrives => Get("Home.NoDrives");
    public string HomeDriveUnavailable => Get("Home.DriveUnavailable");
    public string HomeMemoryUnavailable => Get("Home.MemoryUnavailable");
    public string CommonCancelling => Get("Common.Cancelling");
    public string HomeScanProgress => Get("Home.ScanProgress");
    public string HomeScanCancelled => Get("Home.ScanCancelled");
    public string HomeScanAlreadyRunning => Get("Home.ScanAlreadyRunning");
    public string HomeSummaryUnknownDrives => Get("Home.ScanSummaryUnknownDrives");
    public string HomeSummaryUnknownMemory => Get("Home.ScanSummaryUnknownMemory");

    public string StorageTitle => Get("Storage.Title");
    public string StorageIntro => Get("Storage.Intro");
    public string StorageOfflineHeading => Get("Storage.OfflineHeading");
    public string StorageNotesHeading => Get("Storage.NotesHeading");
    public string StorageNoteRollback => Get("Storage.NoteRollback");
    public string StorageNoteDownloads => Get("Storage.NoteDownloads");
    public string StorageNoteCloud => Get("Storage.NoteCloud");
    public string StorageNoteNeverDelete => Get("Storage.NoteNeverDelete");
    public string StorageCleanupNote => Get("Storage.CleanupNote");

    public string FolderHeading => Get("Folder.Heading");
    public string FolderIntro => Get("Folder.Intro");
    public string FolderPickFolder => Get("Folder.PickFolder");
    public string FolderNoFolderSelected => Get("Folder.NoFolderSelected");
    public string FolderExclusionsLabel => Get("Folder.ExclusionsLabel");
    public string FolderExclusionsHelp => Get("Folder.ExclusionsHelp");
    public string FolderExclusionsNone => Get("Folder.ExclusionsNone");
    public string FolderScopeReady => Get("Folder.ScopeReady");
    public string FolderStartScan => Get("Folder.StartScan");
    public string FolderCancelScan => Get("Folder.CancelScan");
    public string FolderScanAlreadyRunning => Get("Folder.ScanAlreadyRunning");
    public string FolderNotScanned => Get("Folder.NotScanned");
    public string FolderOutcomeHeading => Get("Folder.OutcomeHeading");
    public string FolderOutcomeComplete => Get("Folder.OutcomeComplete");
    public string FolderOutcomePartial => Get("Folder.OutcomePartial");
    public string FolderOutcomeCancelled => Get("Folder.OutcomeCancelled");
    public string FolderOutcomeInaccessible => Get("Folder.OutcomeInaccessible");
    public string FolderTotalsHeading => Get("Folder.TotalsHeading");
    public string FolderUsageHeading => Get("FolderUsage.Heading");
    public string FolderUsageIntro => Get("FolderUsage.Intro");
    public string FolderUsageDenominatorNote => Get("FolderUsage.DenominatorNote");
    public string FolderUsageCountingNote => Get("FolderUsage.CountingNote");
    public string FolderUsagePartialNote => Get("FolderUsage.PartialNote");
    public string FolderUsageCancelledNote => Get("FolderUsage.CancelledNote");
    public string FolderUsageEmptyNote => Get("FolderUsage.EmptyNote");
    public string FolderUsageZeroBytesNote => Get("FolderUsage.ZeroBytesNote");
    public string FolderUsageInaccessibleNote => Get("FolderUsage.InaccessibleNote");
    public string FolderUsageRootFilesLabel => Get("FolderUsage.RootFilesLabel");
    public string FolderAllocatedUnknownNote => Get("Folder.AllocatedUnknownNote");
    public string FolderTotalsExplanation => Get("Folder.TotalsExplanation");
    public string FolderAgeNote => Get("Folder.AgeNote");
    public string FolderSkippedHeading => Get("Folder.SkippedHeading");
    public string FolderSkippedNone => Get("Folder.SkippedNone");
    public string FolderFiltersHeading => Get("Folder.FiltersHeading");
    public string FolderFilterMinMiB => Get("Folder.FilterMinMiB");
    public string FolderFilterMaxMiB => Get("Folder.FilterMaxMiB");
    public string FolderFilterExtensions => Get("Folder.FilterExtensions");
    public string FolderFilterModifiedFrom => Get("Folder.FilterModifiedFrom");
    public string FolderFilterModifiedTo => Get("Folder.FilterModifiedTo");
    public string FolderFilterClear => Get("Folder.FilterClear");
    public string FolderFilterInvalidSize => Get("Folder.FilterInvalidSize");
    public string FolderFilterInvalidRange => Get("Folder.FilterInvalidRange");
    public string FolderFilterInvalidExtension => Get("Folder.FilterInvalidExtension");
    public string FolderFilterInvalidDate => Get("Folder.FilterInvalidDate");
    public string FolderResultsHeading => Get("Folder.ResultsHeading");
    public string FolderNoResults => Get("Folder.NoResults");
    public string FolderColumnName => Get("Folder.ColumnName");
    public string FolderColumnFolder => Get("Folder.ColumnFolder");
    public string FolderColumnExtension => Get("Folder.ColumnExtension");
    public string FolderColumnLogical => Get("Folder.ColumnLogical");
    public string FolderColumnAllocated => Get("Folder.ColumnAllocated");
    public string FolderColumnModified => Get("Folder.ColumnModified");
    public string FolderShowInExplorer => Get("Folder.ShowInExplorer");
    public string FolderExplorerSuccess => Get("Folder.ExplorerSuccess");
    public string FolderSelectFileHint => Get("Folder.SelectFileHint");
    public string FolderDuplicateHeading => Get("Duplicate.Heading");
    public string FolderDuplicateIntro => Get("Duplicate.Intro");
    public string FolderFindDuplicates => Get("Duplicate.Find");
    public string FolderCancelDuplicates => Get("Duplicate.Cancel");
    public string FolderDuplicateNotStarted => Get("Duplicate.NotStarted");
    public string FolderDuplicateAlreadyRunning => Get("Duplicate.AlreadyRunning");
    public string FolderDuplicateOutcomeHeading => Get("Duplicate.OutcomeHeading");
    public string FolderDuplicateOutcomeComplete => Get("Duplicate.OutcomeComplete");
    public string FolderDuplicateOutcomePartial => Get("Duplicate.OutcomePartial");
    public string FolderDuplicateOutcomeCancelled => Get("Duplicate.OutcomeCancelled");
    public string FolderDuplicateOutcomeInaccessible => Get("Duplicate.OutcomeInaccessible");
    public string FolderDuplicateGroupsHeading => Get("Duplicate.GroupsHeading");
    public string FolderDuplicateNoGroups => Get("Duplicate.NoGroups");
    public string FolderDuplicateSkippedHeading => Get("Duplicate.SkippedHeading");
    public string FolderDuplicateSkippedNone => Get("Duplicate.SkippedNone");
    public string FolderDuplicateColumnGroup => Get("Duplicate.ColumnGroup");
    public string FolderDuplicateColumnPath => Get("Duplicate.ColumnPath");
    public string FolderDuplicateColumnSize => Get("Duplicate.ColumnSize");
    public string FolderDuplicateColumnStatus => Get("Duplicate.ColumnStatus");
    public string FolderDuplicateSelectHint => Get("Duplicate.SelectHint");
    public string FolderDuplicateExplorerGuidance => Get("Duplicate.ExplorerGuidance");
    public string FolderDuplicateExplorerButtonName => Get("Duplicate.ExplorerButtonName");
    public string FolderDuplicateExplanation => Get("Duplicate.Explanation");
    public string FolderDuplicateReadsNote => Get("Duplicate.ReadsNote");
    public string FolderDuplicateStatusConfirmedIdentical => Get("Duplicate.Status.ConfirmedIdentical");
    public string FolderDuplicateStatusConfirmedEmpty => Get("Duplicate.Status.ConfirmedEmpty");
    public string FolderDuplicatePlanHeading => Get("DuplicatePlan.Heading");
    public string FolderDuplicatePlanProposalNotice => Get("DuplicatePlan.ProposalNotice");
    public string FolderDuplicatePlanExplanation => Get("DuplicatePlan.Explanation");
    public string FolderDuplicatePlanAvailableNote => Get("DuplicatePlan.AvailableNote");
    public string FolderDuplicatePlanUnavailablePartial => Get("DuplicatePlan.UnavailablePartial");
    public string FolderDuplicatePlanUnavailableCancelled => Get("DuplicatePlan.UnavailableCancelled");
    public string FolderDuplicatePlanUnavailableGeneric => Get("DuplicatePlan.UnavailableGeneric");
    public string FolderDuplicatePlanKeepOneRequired => Get("DuplicatePlan.KeepOneRequired");
    public string FolderDuplicatePlanColumnPropose => Get("DuplicatePlan.ColumnPropose");
    public string FolderDuplicatePlanNoSelections => Get("DuplicatePlan.NoSelections");
    public string FolderDuplicatePlanClear => Get("DuplicatePlan.Clear");
    public string FolderDuplicateRevalidationHeading => Get("DuplicateRevalidation.Heading");
    public string FolderDuplicateRevalidationGuidance => Get("DuplicateRevalidation.Guidance");
    public string FolderDuplicateRevalidationCheckButton => Get("DuplicateRevalidation.CheckButton");
    public string FolderDuplicateRevalidationCancelButton => Get("DuplicateRevalidation.CancelButton");
    public string FolderDuplicateRevalidationProgress => Get("DuplicateRevalidation.Progress");
    public string FolderDuplicateRevalidationAlreadyRunning => Get("DuplicateRevalidation.AlreadyRunning");
    public string FolderDuplicateRevalidationErrorGeneric => Get("DuplicateRevalidation.ErrorGeneric");
    public string FolderDuplicateRevalidationOutcomePassed => Get("DuplicateRevalidation.Outcome.Passed");
    public string FolderDuplicateRevalidationOutcomeFailed => Get("DuplicateRevalidation.Outcome.Failed");
    public string FolderDuplicateRevalidationOutcomeCancelled => Get("DuplicateRevalidation.Outcome.Cancelled");

    public string AppsMemoryTitle => Get("AppsMemory.Title");
    public string AppsMemoryIntro => Get("AppsMemory.Intro");
    public string AppsMemoryMemoryTrendHeading => Get("AppsMemory.MemoryTrendHeading");
    public string AppsMemoryTrendEmpty => Get("AppsMemory.TrendEmpty");
    public string AppsMemoryTopProcessesHeading => Get("AppsMemory.TopProcessesHeading");
    public string AppsMemoryTopProcessesNote => Get("AppsMemory.TopProcessesNote");
    public string AppsMemoryTopProcessesButton => Get("AppsMemory.TopProcessesButton");
    public string AppsMemoryProcessesEmpty => Get("AppsMemory.ProcessesEmpty");
    public string AppsMemoryProcessesLoading => Get("AppsMemory.ProcessesLoading");
    public string AppsMemoryGuidanceHeading => Get("AppsMemory.GuidanceHeading");
    public string AppsMemoryGuidance1 => Get("AppsMemory.Guidance1");
    public string AppsMemoryGuidance2 => Get("AppsMemory.Guidance2");
    public string AppsMemoryGuidance3 => Get("AppsMemory.Guidance3");
    public string AppsMemoryGuidance4 => Get("AppsMemory.Guidance4");
    public string AppsMemoryGuidance5 => Get("AppsMemory.Guidance5");
    public string AppsMemoryGuidance6 => Get("AppsMemory.Guidance6");

    public string SoftwareHeading => Get("Software.Heading");
    public string SoftwareIntro => Get("Software.Intro");
    public string SoftwareSourcesNote => Get("Software.SourcesNote");
    public string SoftwareSizeNote => Get("Software.SizeNote");
    public string SoftwareReadOnlyNote => Get("Software.ReadOnlyNote");
    public string SoftwareUninstallNote => Get("Software.UninstallNote");
    public string SoftwareLoadButton => Get("Software.LoadButton");
    public string SoftwareCancelButton => Get("Software.CancelButton");
    public string SoftwareLoading => Get("Software.Loading");
    public string SoftwareNotLoaded => Get("Software.NotLoaded");
    public string SoftwareOutcomeHeading => Get("Software.OutcomeHeading");
    public string SoftwareOutcomeComplete => Get("Software.Outcome.Complete");
    public string SoftwareOutcomePartial => Get("Software.Outcome.Partial");
    public string SoftwareOutcomeCancelled => Get("Software.Outcome.Cancelled");
    public string SoftwareResultsHeading => Get("Software.ResultsHeading");
    public string SoftwareNoApplications => Get("Software.NoApplications");
    public string SoftwareColumnName => Get("Software.ColumnName");
    public string SoftwareColumnVersion => Get("Software.ColumnVersion");
    public string SoftwareColumnPublisher => Get("Software.ColumnPublisher");
    public string SoftwareColumnInstalled => Get("Software.ColumnInstalled");
    public string SoftwareColumnSize => Get("Software.ColumnSize");
    public string SoftwareColumnScope => Get("Software.ColumnScope");
    public string SoftwareColumnView => Get("Software.ColumnView");
    public string SoftwareSkippedHeading => Get("Software.SkippedHeading");
    public string SoftwareSkippedNone => Get("Software.SkippedNone");
    public string SoftwareAlreadyRunning => Get("Software.AlreadyRunning");

    public string BrowsersTitle => Get("Browsers.Title");
    public string BrowsersIntro => Get("Browsers.Intro");
    public string BrowsersCacheHeading => Get("Browsers.CacheHeading");
    public string BrowsersStep1 => Get("Browsers.Step1");
    public string BrowsersStep2 => Get("Browsers.Step2");
    public string BrowsersStep3 => Get("Browsers.Step3");
    public string BrowsersStep4 => Get("Browsers.Step4");
    public string BrowsersDataHeading => Get("Browsers.DataHeading");
    public string BrowsersDataDistinction => Get("Browsers.DataDistinction");
    public string BrowsersCacheEffects => Get("Browsers.CacheEffects");
    public string BrowsersControlsHeading => Get("Browsers.ControlsHeading");
    public string BrowsersControlsNote => Get("Browsers.ControlsNote");
    public string BrowsersExtensionsLabel => Get("Browsers.ExtensionsLabel");
    public string BrowsersCacheControlsLabel => Get("Browsers.CacheControlsLabel");
    public string BrowsersAddressLabel => Get("Browsers.AddressLabel");
    public string BrowsersCacheAddressLabel => Get("Browsers.CacheAddressLabel");

    public string ActivityTitle => Get("Activity.Title");
    public string ActivityLanguageHeading => Get("Activity.LanguageHeading");
    public string ActivityLanguageLabel => Get("Activity.LanguageLabel");
    public string ActivityLanguageSystem => Get("Activity.LanguageSystem");
    public string ActivityLanguageEnglish => Get("Activity.LanguageEnglish");
    public string ActivityLanguageFrench => Get("Activity.LanguageFrench");
    public string ActivityLanguageSaveFailed => Get("Activity.LanguageSaveFailed");
    public string ActivityHistoryHeading => Get("Activity.HistoryHeading");
    public string ActivityHistoryNote => Get("Activity.HistoryNote");
    public string ActivityClearHistory => Get("Activity.ClearHistory");
    public string ActivityHistoryCleared => Get("Activity.HistoryCleared");
    public string ActivityHistoryEmpty => Get("Activity.HistoryEmpty");
    public string ActivityRetentionLabel => Get("Activity.RetentionLabel");
    public string ActivityRetentionDefault => Get("Activity.RetentionDefault");
    public string ActivityRetention7Days => Get("Activity.Retention7Days");
    public string ActivityRetention30Days => Get("Activity.Retention30Days");
    public string ActivityRetention90Days => Get("Activity.Retention90Days");
    public string ActivityRetentionExplanation => Get("Activity.RetentionExplanation");
    public string ActivityRetentionSaved => Get("Activity.RetentionSaved");
    public string ActivityRetentionSettingsFailed => Get("Activity.RetentionSettingsFailed");
    public string ActivityRetentionHistoryFailed => Get("Activity.RetentionHistoryFailed");
    public string ActivitySettingsNote => Get("Activity.SettingsNote");
    public string ShortcutsHeading => Get("Shortcuts.Heading");
    public string ShortcutsNextPage => Get("Shortcuts.NextPage");
    public string ShortcutsPreviousPage => Get("Shortcuts.PreviousPage");
    public string ShortcutsToggleFocus => Get("Shortcuts.ToggleFocus");
    public string ShortcutsCancelOperation => Get("Shortcuts.CancelOperation");
    public string ShortcutsNote => Get("Shortcuts.Note");
    public string ActivityDiagnosticHeading => Get("Activity.DiagnosticHeading");
    public string ActivityDiagnosticIntro => Get("Activity.DiagnosticIntro");
    public string ActivitySaveDiagnostic => Get("Activity.SaveDiagnostic");
    public string ActivityReportSaved => Get("Activity.ReportSaved");
    public string ActivityReportCancelled => Get("Activity.ReportCancelled");
    public string ActivityReportAccessDenied => Get("Activity.ReportAccessDenied");
    public string ActivityReportWriteFailed => Get("Activity.ReportWriteFailed");
    public string ActivityReportOverwriteRequired => Get("Activity.ReportOverwriteRequired");
    public string ReportOverwriteConfirmTitle => Get("Report.OverwriteConfirmTitle");
    public string ReportOverwriteConfirmMessage => Get("Report.OverwriteConfirmMessage");

    public string GetBrowserTitle(BrowserGuide guide) => Get(guide.TitleKey);
    public string GetBrowserMenu(BrowserGuide guide) => Get(guide.MenuKey);
    public string GetBrowserCacheMenu(BrowserGuide guide) => Get(guide.CacheMenuKey);
    public string BrowserCopyButtonName(string address) => Format("Browsers.CopyButtonNameFormat", address);

    public string ActionTitle(MaintenanceActionId id) => Get($"Action.{id}.Title");
    public string ActionDescription(MaintenanceActionId id) => Get($"Action.{id}.Description");
    public string ActionSteps(MaintenanceActionId id) => Get($"Action.{id}.Steps");
    public string ActionButton(MaintenanceActionId id) => Get($"Action.{id}.Button");

    public string OutcomeText(ActivityOutcome outcome) => Get($"Outcome.{outcome}");

    public string ErrorText(ErrorCategory category) => Get(category switch
    {
        ErrorCategory.None => "Error.Unknown",
        ErrorCategory.Unavailable => "Error.Unavailable",
        ErrorCategory.AccessDenied => "Error.AccessDenied",
        ErrorCategory.NotFound => "Error.NotFound",
        ErrorCategory.LaunchFailed => "Error.LaunchFailed",
        ErrorCategory.Blocked => "Error.Blocked",
        ErrorCategory.Cancelled => "Error.Cancelled",
        ErrorCategory.InvalidRequest => "Error.InvalidRequest",
        ErrorCategory.ProviderUnavailable => "Error.ProviderUnavailable",
        ErrorCategory.ProviderFailed => "Error.ProviderFailed",
        _ => "Error.Unknown",
    });

    public string ProviderErrorText(ProviderError error) =>
        error.Category == ErrorCategory.None ? Get(error.Code) : ErrorText(error.Category);

    public string FormatBytes(long? bytes) =>
        bytes is { } value && value >= 0
            ? ByteSizeFormatter.Format(value)
            : CommonUnknown;

    public string FormatDriveUsed(DriveMeasurement drive) =>
        drive.UsedBytes is { } used ? Format("Home.DriveUsedFormat", FormatBytes(used)) : string.Empty;

    public string FormatDriveCapacity(DriveMeasurement drive) =>
        drive.FreeBytes is { } free && drive.TotalBytes is { } total
            ? Format("Home.DriveLineFormat", FormatBytes(free), FormatBytes(total))
            : HomeDriveUnavailable;

    public string FormatMemoryAvailable(MemoryMeasurement memory) =>
        memory.TotalBytes is { } total && memory.AvailableBytes is { } available
            ? Format("Home.MemoryLineFormat", FormatBytes(available), FormatBytes(total))
            : HomeMemoryUnavailable;

    public string FormatMemoryUsed(MemoryMeasurement memory) =>
        memory.UsedBytes is { } used ? Format("Home.MemoryUsedFormat", FormatBytes(used)) : string.Empty;

    public string FolderExclusionsSummary(IReadOnlyList<string> entries) =>
        entries.Count == 0
            ? Format("Folder.ExclusionsSummaryFormat", FolderExclusionsNone)
            : Format("Folder.ExclusionsSummaryFormat", string.Join(", ", entries));

    public string FolderSelectedScope(string normalizedPath) =>
        Format("Folder.SelectedScopeFormat", normalizedPath);

    public string FolderInvalidExclusion(string entry) =>
        Format("Folder.InvalidExclusionFormat", entry);

    public string FolderScanProgress(StorageScanProgress progress) =>
        Format("Folder.ScanProgressFormat", progress.FilesScanned, progress.DirectoriesScanned, FormatBytes(progress.LogicalBytes));

    public string FolderOutcomeText(StorageScanOutcome outcome) => outcome switch
    {
        StorageScanOutcome.Complete => FolderOutcomeComplete,
        StorageScanOutcome.Partial => FolderOutcomePartial,
        StorageScanOutcome.Cancelled => FolderOutcomeCancelled,
        _ => FolderOutcomeInaccessible,
    };

    public string FolderScopeRejectionText(FolderScopeRejectionReason reason) => reason switch
    {
        FolderScopeRejectionReason.EmptyPath => Get("Folder.Reject.EmptyPath"),
        FolderScopeRejectionReason.RelativePath => Get("Folder.Reject.RelativePath"),
        FolderScopeRejectionReason.NetworkOrDevicePath => Get("Folder.Reject.NetworkOrDevicePath"),
        FolderScopeRejectionReason.InvalidPath => Get("Folder.Reject.InvalidPath"),
        FolderScopeRejectionReason.NotFixedDrive => Get("Folder.Reject.NotFixedDrive"),
        FolderScopeRejectionReason.NotFound => Get("Folder.Reject.NotFound"),
        FolderScopeRejectionReason.NotDirectory => Get("Folder.Reject.NotDirectory"),
        FolderScopeRejectionReason.ProtectedLocation => Get("Folder.Reject.ProtectedLocation"),
        FolderScopeRejectionReason.ReparsePoint => Get("Folder.Reject.ReparsePoint"),
        FolderScopeRejectionReason.OfflinePlaceholder => Get("Folder.Reject.OfflinePlaceholder"),
        FolderScopeRejectionReason.Inaccessible => Get("Folder.Reject.Inaccessible"),
        FolderScopeRejectionReason.TraversalNotVerified => Get("Folder.Reject.TraversalNotVerified"),
        FolderScopeRejectionReason.InvalidExclusion => Get("Folder.Reject.InvalidExclusion"),
        _ => Get("Error.InvalidRequest"),
    };

    public string FolderSkipReasonText(StorageSkipReason reason) => Get($"Folder.Skip.{reason}");

    public string FolderTotalsFiles(FolderTotals totals) =>
        Format("Folder.TotalFilesFormat", totals.FileCount, totals.DeduplicatedFileCount);

    public string FolderTotalsFolders(FolderTotals totals) =>
        Format("Folder.TotalFoldersFormat", totals.DirectoryCount);

    public string FolderTotalsLogical(FolderTotals totals) =>
        Format("Folder.LogicalTotalFormat", FormatBytes(totals.LogicalBytes));

    public string FolderTotalsAllocated(FolderTotals totals) =>
        Format("Folder.AllocatedTotalFormat", FormatBytes(totals.AllocatedBytes));

    public string FolderUsageGroupingRule(int maximumFolderGroups) =>
        Format("FolderUsage.GroupingRuleFormat", maximumFolderGroups);

    public string FolderUsageTotal(FolderUsageSummary summary) =>
        Format("FolderUsage.TotalFormat", FormatBytes(summary.RepresentedLogicalBytes), summary.IncludedFileCount);

    public string FolderUsageOtherFoldersLabel(int groupCount) =>
        Format("FolderUsage.OtherFoldersFormat", groupCount);

    public string FolderUsageSkippedNote(int skippedCount) =>
        Format("FolderUsage.SkippedNoteFormat", skippedCount);

    public string FolderUsagePercent(double percent) =>
        Format("FolderUsage.PercentFormat", percent);

    public string FolderUsageValue(string sizeText, string percentText) =>
        Format("FolderUsage.ValueFormat", sizeText, percentText);

    public string FolderUsageRowAccessible(string label, string sizeText, string percentText) =>
        Format("FolderUsage.RowAccessibleFormat", label, sizeText, percentText);

    public string FolderIdentityUnknownNote(int count) =>
        Format("Folder.IdentityUnknownNoteFormat", count);

    public string FolderSkippedCount(StorageSkipReason reason, int count) =>
        Format("Folder.SkippedCountFormat", FolderSkipReasonText(reason), count);

    public string FolderSkippedItem(SkippedStorageItem item) =>
        Format("Folder.SkippedItemFormat", item.FullPath, FolderSkipReasonText(item.Reason));

    public string FolderSkippedTruncated(int shown, int total) =>
        Format("Folder.SkippedTruncatedFormat", shown, total);

    public string FolderResultsSummary(int shown, int total) =>
        Format("Folder.ResultsSummaryFormat", shown, total);

    public string FolderExplorerFailure(ErrorCategory category) =>
        Format("Folder.ExplorerFailureFormat", ErrorText(category));

    public string FolderExplorerFailureGuidance(ErrorCategory category) => Get(category switch
    {
        ErrorCategory.NotFound => "Folder.ExplorerGuidance.NotFound",
        ErrorCategory.AccessDenied => "Folder.ExplorerGuidance.AccessDenied",
        ErrorCategory.Cancelled => "Folder.ExplorerGuidance.Cancelled",
        ErrorCategory.Blocked or ErrorCategory.InvalidRequest => "Folder.ExplorerGuidance.Blocked",
        _ => "Folder.ExplorerGuidance.Generic",
    });

    public string FolderDuplicateExplorerTarget(string path, bool isProposed) =>
        Format(
            "Duplicate.ExplorerTargetFormat",
            path,
            Get(isProposed ? "Duplicate.ExplorerTargetProposed" : "Duplicate.ExplorerTargetUnselected"));

    public string FolderDuplicateExplorerSuccess(string path) =>
        Format("Duplicate.ExplorerSuccessFormat", path);

    public string FolderDuplicateOutcomeText(DuplicateDiscoveryOutcome outcome) => outcome switch
    {
        DuplicateDiscoveryOutcome.Complete => FolderDuplicateOutcomeComplete,
        DuplicateDiscoveryOutcome.Partial => FolderDuplicateOutcomePartial,
        DuplicateDiscoveryOutcome.Cancelled => FolderDuplicateOutcomeCancelled,
        _ => FolderDuplicateOutcomeInaccessible,
    };

    public string FolderDuplicateComparisonText(DuplicateComparisonStatus status) => status switch
    {
        DuplicateComparisonStatus.ConfirmedEmpty => FolderDuplicateStatusConfirmedEmpty,
        _ => FolderDuplicateStatusConfirmedIdentical,
    };

    public string FolderDuplicateProgress(DuplicateDiscoveryProgress progress) =>
        Format("Duplicate.ProgressFormat", progress.FilesHashed, progress.CandidateFileCount);

    public string FolderDuplicateSummary(DuplicateDiscoveryResult result) =>
        Format(
            "Duplicate.SummaryFormat",
            result.Scan.Files.Count,
            result.SizeCandidateFileCount,
            result.HashedFileCount,
            result.ConfirmedGroupCount,
            result.ConfirmedFileCount,
            result.UnmatchedCandidateFileCount);

    public string FolderDuplicateGroupText(DuplicateGroup group) =>
        Format(
            "Duplicate.GroupFormat",
            group.Index,
            group.Files.Count,
            FormatBytes(group.LogicalBytes),
            FolderDuplicateComparisonText(group.ComparisonStatus));

    public string FolderDuplicatePlanPolicyText(DuplicateDiscoveryOutcome outcome) => outcome switch
    {
        DuplicateDiscoveryOutcome.Complete => FolderDuplicatePlanAvailableNote,
        DuplicateDiscoveryOutcome.Partial => FolderDuplicatePlanUnavailablePartial,
        DuplicateDiscoveryOutcome.Cancelled => FolderDuplicatePlanUnavailableCancelled,
        _ => FolderDuplicatePlanUnavailableGeneric,
    };

    public string FolderDuplicatePlanCheckboxName(ScannedFile file) =>
        Format("DuplicatePlan.CheckboxNameFormat", file.FullPath);

    public string FolderDuplicatePlanSummary(int candidateCount, int groupCount, long logicalBytes) =>
        candidateCount == 0
            ? FolderDuplicatePlanNoSelections
            : Format("DuplicatePlan.SummaryFormat", candidateCount, groupCount, FormatBytes(logicalBytes));

    public string FolderDuplicateRevalidationOutcomeText(DuplicateRevalidationOutcome outcome) => outcome switch
    {
        DuplicateRevalidationOutcome.Passed => FolderDuplicateRevalidationOutcomePassed,
        DuplicateRevalidationOutcome.Failed => FolderDuplicateRevalidationOutcomeFailed,
        _ => FolderDuplicateRevalidationOutcomeCancelled,
    };

    public string FolderDuplicateRevalidationResultText(DuplicateRevalidationResult result)
    {
        var passed = result.Groups.Count(group => group.Outcome == DuplicateRevalidationGroupOutcome.Passed);
        var failed = result.Groups.Count(group => group.Outcome == DuplicateRevalidationGroupOutcome.Failed);
        var cancelled = result.Groups.Count(group => group.Outcome == DuplicateRevalidationGroupOutcome.Cancelled);
        var skipped = result.Groups.Count(group => group.Outcome == DuplicateRevalidationGroupOutcome.Skipped);
        return result.Outcome switch
        {
            DuplicateRevalidationOutcome.Passed => Format(
                "DuplicateRevalidation.ResultPassedFormat",
                result.Groups.Where(group => group.Outcome == DuplicateRevalidationGroupOutcome.Passed)
                    .Sum(group => group.ProposedCandidateCount),
                passed),
            DuplicateRevalidationOutcome.Failed => Format(
                "DuplicateRevalidation.ResultFailedFormat",
                passed,
                failed),
            _ => Format(
                "DuplicateRevalidation.ResultCancelledFormat",
                passed,
                failed,
                cancelled,
                skipped),
        };
    }

    public string FolderDuplicateRevalidationGroupText(DuplicateRevalidationGroupResult group) => group.Outcome switch
    {
        DuplicateRevalidationGroupOutcome.Passed => Format(
            "DuplicateRevalidation.GroupPassedFormat",
            group.GroupIndex,
            group.ProposedCandidateCount),
        DuplicateRevalidationGroupOutcome.Failed => group.FailedRole is { } role
            ? Format(
                "DuplicateRevalidation.GroupFailedFormat",
                group.GroupIndex,
                FolderDuplicateRevalidationRoleText(role),
                FolderDuplicateRevalidationReasonText(group.FailureReason),
                group.FailedPath ?? string.Empty)
            : Format(
                "DuplicateRevalidation.GroupFailedNeutralFormat",
                group.GroupIndex,
                FolderDuplicateRevalidationReasonText(group.FailureReason)),
        DuplicateRevalidationGroupOutcome.Cancelled => Format(
            "DuplicateRevalidation.GroupCancelledFormat",
            group.GroupIndex),
        _ => Format("DuplicateRevalidation.GroupSkippedFormat", group.GroupIndex),
    };

    public string FolderDuplicateRevalidationRoleText(DuplicateRevalidationRole role) => role switch
    {
        DuplicateRevalidationRole.UnselectedComparisonCopy => Get("DuplicateRevalidation.Role.UnselectedComparisonCopy"),
        _ => Get("DuplicateRevalidation.Role.ProposedCandidate"),
    };

    public string FolderDuplicateRevalidationReasonText(DuplicateRevalidationFailureReason reason) => reason switch
    {
        DuplicateRevalidationFailureReason.ChangedOrReplaced => Get("DuplicateRevalidation.Reason.ChangedOrReplaced"),
        DuplicateRevalidationFailureReason.Missing => Get("DuplicateRevalidation.Reason.Missing"),
        DuplicateRevalidationFailureReason.Unreadable => Get("DuplicateRevalidation.Reason.Unreadable"),
        DuplicateRevalidationFailureReason.UnsafeOrScopeRejected => Get("DuplicateRevalidation.Reason.UnsafeOrScopeRejected"),
        DuplicateRevalidationFailureReason.ContentMismatch => Get("DuplicateRevalidation.Reason.ContentMismatch"),
        DuplicateRevalidationFailureReason.NoComparisonCopy => Get("DuplicateRevalidation.Reason.NoComparisonCopy"),
        _ => Get("DuplicateRevalidation.Reason.Unreadable"),
    };

    public string InstalledSoftwareOutcomeText(InstalledSoftwareOutcome outcome) => outcome switch
    {
        InstalledSoftwareOutcome.Complete => SoftwareOutcomeComplete,
        InstalledSoftwareOutcome.Partial => SoftwareOutcomePartial,
        _ => SoftwareOutcomeCancelled,
    };

    public string InstalledSoftwareScopeText(InstalledSoftwareScope scope) => scope switch
    {
        InstalledSoftwareScope.CurrentUser => Get("Software.Scope.CurrentUser"),
        _ => Get("Software.Scope.AllUsers"),
    };

    public string InstalledSoftwareViewText(InstalledSoftwareRegistryView view) => view switch
    {
        InstalledSoftwareRegistryView.Registry64 => Get("Software.View.Registry64"),
        _ => Get("Software.View.Registry32"),
    };

    public string InstalledSoftwareSkipReasonText(InstalledSoftwareSkipReason reason) => reason switch
    {
        InstalledSoftwareSkipReason.Unnamed => Get("Software.Skip.Unnamed"),
        InstalledSoftwareSkipReason.SystemComponent => Get("Software.Skip.SystemComponent"),
        InstalledSoftwareSkipReason.UpdateEntry => Get("Software.Skip.UpdateEntry"),
        InstalledSoftwareSkipReason.AccessDenied => Get("Software.Skip.AccessDenied"),
        InstalledSoftwareSkipReason.ReadFailed => Get("Software.Skip.ReadFailed"),
        _ => Get("Software.Skip.Unknown"),
    };

    public string InstalledSoftwareSummary(InstalledSoftwareInventoryResult result) =>
        Format(
            "Software.SummaryFormat",
            result.Applications.Count,
            result.MissingInstallDateCount,
            result.MissingEstimatedSizeCount,
            result.SkippedTotalCount,
            result.DuplicateViewAliasCount);

    public string InstalledSoftwareSkippedCount(InstalledSoftwareSkipReason reason, int count) =>
        Format("Software.SkippedCountFormat", InstalledSoftwareSkipReasonText(reason), count);

    public string InstalledSoftwareSkippedItem(InstalledSoftwareIssue issue)
    {
        var scope = InstalledSoftwareScopeText(issue.Scope);
        var view = InstalledSoftwareViewText(issue.View);
        var reason = InstalledSoftwareSkipReasonText(issue.Reason);
        return string.IsNullOrWhiteSpace(issue.KeyName)
            ? Format("Software.SkippedSourceFormat", scope, view, reason)
            : Format("Software.SkippedEntryFormat", scope, view, reason, issue.KeyName);
    }

    public string InstalledSoftwareSkippedTruncated(int shown, int total) =>
        Format("Software.SkippedTruncatedFormat", shown, total);
}
