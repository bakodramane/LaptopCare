using System.Globalization;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Branding;
using LaptopCare.Core.Browsers;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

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

    public string CommonUnknown => Get("Common.Unknown");
    public string CommonRefresh => Get("Common.Refresh");
    public string CommonCancel => Get("Common.Cancel");
    public string CommonRetry => Get("Common.Retry");
    public string CommonScanning => Get("Common.Scanning");
    public string CommonNotAvailable => Get("Common.NotAvailable");
    public string CommonCopy => Get("Common.Copy");
    public string CommonCopied => Get("Common.Copied");
    public string CommonCopyFailed => Get("Common.CopyFailed");

    public string HomeTitle => Get("Home.Title");
    public string HomeNeverRefreshed => Get("Home.NeverRefreshed");
    public string HomeDrivesHeading => Get("Home.DrivesHeading");
    public string HomeMemoryHeading => Get("Home.MemoryHeading");
    public string HomePrimaryActionsHeading => Get("Home.PrimaryActionsHeading");
    public string HomePrimaryActionsIntro => Get("Home.PrimaryActionsIntro");
    public string HomeNoDrives => Get("Home.NoDrives");
    public string HomeDriveUnavailable => Get("Home.DriveUnavailable");
    public string HomeMemoryUnavailable => Get("Home.MemoryUnavailable");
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

    public string BrowsersTitle => Get("Browsers.Title");
    public string BrowsersIntro => Get("Browsers.Intro");
    public string BrowsersStep1 => Get("Browsers.Step1");
    public string BrowsersStep2 => Get("Browsers.Step2");
    public string BrowsersStep3 => Get("Browsers.Step3");
    public string BrowsersStep4 => Get("Browsers.Step4");
    public string BrowsersExtensionsHeading => Get("Browsers.ExtensionsHeading");
    public string BrowsersExtensionsNote => Get("Browsers.ExtensionsNote");
    public string BrowsersAddressLabel => Get("Browsers.AddressLabel");

    public string ActivityTitle => Get("Activity.Title");
    public string ActivityLanguageHeading => Get("Activity.LanguageHeading");
    public string ActivityLanguageLabel => Get("Activity.LanguageLabel");
    public string ActivityLanguageSystem => Get("Activity.LanguageSystem");
    public string ActivityLanguageEnglish => Get("Activity.LanguageEnglish");
    public string ActivityLanguageFrench => Get("Activity.LanguageFrench");
    public string ActivityHistoryHeading => Get("Activity.HistoryHeading");
    public string ActivityHistoryNote => Get("Activity.HistoryNote");
    public string ActivityClearHistory => Get("Activity.ClearHistory");
    public string ActivityHistoryCleared => Get("Activity.HistoryCleared");
    public string ActivityHistoryEmpty => Get("Activity.HistoryEmpty");
    public string ActivitySettingsNote => Get("Activity.SettingsNote");

    public string GetBrowserTitle(BrowserGuide guide) => Get(guide.TitleKey);
    public string GetBrowserMenu(BrowserGuide guide) => Get(guide.MenuKey);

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
}
