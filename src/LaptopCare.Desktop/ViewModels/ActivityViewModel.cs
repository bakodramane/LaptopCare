using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Branding;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Localization;

namespace LaptopCare.Desktop.ViewModels;

public sealed class LanguageOption : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private readonly Func<StringsCatalog, string> _label;

    public LanguageOption(string preference, Func<StringsCatalog, string> label, LocalizationService localization)
    {
        Preference = preference;
        _label = label;
        _localization = localization;
        _localization.Changed += OnLanguageChanged;
    }

    public string Preference { get; }

    public string Label => _label(_localization.Current);

    private void OnLanguageChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(Label));

    public void Dispose()
    {
        _localization.Changed -= OnLanguageChanged;
        GC.SuppressFinalize(this);
    }
}

public sealed class ActivityRetentionOption : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private readonly Func<StringsCatalog, string> _label;

    public ActivityRetentionOption(int? days, Func<StringsCatalog, string> label, LocalizationService localization)
    {
        Days = days;
        _label = label;
        _localization = localization;
        _localization.Changed += OnLanguageChanged;
    }

    public int? Days { get; }

    public string Label => _label(_localization.Current);

    private void OnLanguageChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(Label));

    public void Dispose()
    {
        _localization.Changed -= OnLanguageChanged;
        GC.SuppressFinalize(this);
    }
}

public sealed class ActivityViewModel : PageViewModel
{
    private readonly ISettingsStore _settingsStore;
    private readonly IActivityStore _activityStore;
    private readonly IDiagnosticReportSaveBoundary _reportSaveBoundary;
    private readonly IClock _clock;
    private readonly Func<DiagnosticReportDashboard> _captureDashboard;
    private readonly Func<DiagnosticReportScan?> _captureScan;
    private readonly Func<DiagnosticReportDuplicates?> _captureDuplicates;
    private readonly Func<DiagnosticReportSoftware?> _captureSoftware;
    private readonly List<LanguageOption> _languageOptions;
    private readonly List<ActivityRetentionOption> _retentionOptions;
    private LanguageOption _selectedLanguage;
    private ActivityRetentionOption _selectedRetention;
    private int? _activityRetentionDays;
    private IReadOnlyList<ActivityRecord> _records = [];
    private DiagnosticReportDataState _activityLoadState = DiagnosticReportDataState.NotCollected;
    private bool _suppressLanguageChange;
    private bool _suppressRetentionChange;
    private bool _isChangingRetention;
    private string? _statusKey;
    private string? _reportStatusKey;
    private string? _retentionStatusKey;
    private bool _isExportingReport;

    public ActivityViewModel(
        LocalizationService localization,
        ISettingsStore settingsStore,
        IActivityStore activityStore,
        IDiagnosticReportSaveBoundary reportSaveBoundary,
        IClock clock,
        Func<DiagnosticReportDashboard> captureDashboard,
        Func<DiagnosticReportScan?> captureScan,
        Func<DiagnosticReportDuplicates?> captureDuplicates,
        Func<DiagnosticReportSoftware?> captureSoftware)
        : base(localization)
    {
        _settingsStore = settingsStore;
        _activityStore = activityStore;
        _reportSaveBoundary = reportSaveBoundary;
        _clock = clock;
        _captureDashboard = captureDashboard;
        _captureScan = captureScan;
        _captureDuplicates = captureDuplicates;
        _captureSoftware = captureSoftware;
        _languageOptions =
        [
            new LanguageOption(SupportedLanguage.Auto, t => t.ActivityLanguageSystem, localization),
            new LanguageOption(SupportedLanguage.English, t => t.ActivityLanguageEnglish, localization),
            new LanguageOption(SupportedLanguage.French, t => t.ActivityLanguageFrench, localization),
        ];
        _selectedLanguage = _languageOptions.FirstOrDefault(option => option.Preference == localization.Preference)
            ?? _languageOptions[0];
        _retentionOptions =
        [
            new ActivityRetentionOption(null, t => t.ActivityRetentionDefault, localization),
            new ActivityRetentionOption(7, t => t.ActivityRetention7Days, localization),
            new ActivityRetentionOption(30, t => t.ActivityRetention30Days, localization),
            new ActivityRetentionOption(90, t => t.ActivityRetention90Days, localization),
        ];
        _selectedRetention = _retentionOptions[0];
        ClearHistoryCommand = new AsyncRelayCommand(ClearHistoryAsync, () => HasEntries);
        SaveDiagnosticReportCommand = new AsyncRelayCommand(
            ExportDiagnosticReportAsync,
            () => !_isExportingReport && !IsDisposed);
    }

    public override string NavTitleKey => "Nav.ActivitySettings";

    public ObservableCollection<string> Entries { get; } = [];

    public IReadOnlyList<LanguageOption> LanguageOptions => _languageOptions;

    public IReadOnlyList<ActivityRetentionOption> RetentionOptions => _retentionOptions;

    public ActivityRetentionOption SelectedRetention
    {
        get => _selectedRetention;
        set
        {
            if (value is null || !SetProperty(ref _selectedRetention, value) || _suppressRetentionChange)
            {
                return;
            }

            _ = ChangeRetentionAsync(value);
        }
    }

    public LanguageOption SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value is null || !SetProperty(ref _selectedLanguage, value) || _suppressLanguageChange)
            {
                return;
            }

            _ = ChangeLanguageAsync(value);
        }
    }

    public AsyncRelayCommand ClearHistoryCommand { get; }

    public AsyncRelayCommand SaveDiagnosticReportCommand { get; }

    public string DiagnosticReportIntro => T.Get("Activity.DiagnosticIntro");

    public string DiagnosticReportStatus =>
        _reportStatusKey is null ? string.Empty : T.Get(_reportStatusKey);

    public string StatusMessage => _statusKey is null ? string.Empty : T.Get(_statusKey);

    public string RetentionExplanation => T.Get("Activity.RetentionExplanation");

    public string RetentionStatus =>
        _retentionStatusKey is null ? string.Empty : T.Get(_retentionStatusKey);

    public string HistoryCountText => T.Format("Activity.HistoryCountFormat", Entries.Count);

    public bool HasEntries => Entries.Count > 0;

    public bool IsEmpty => Entries.Count == 0;

    public override void OnActivated()
    {
        _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        try
        {
            var settings = await _settingsStore.LoadAsync(CancellationToken.None);
            _activityRetentionDays = ActivityRetentionPolicy.NormalizeAgeDays(settings.ActivityRetentionDays);
            SelectRetentionOption(_activityRetentionDays);
        }
        catch (Exception)
        {
            // Keep the existing selection; a settings read failure must not clear history.
        }

        try
        {
            _records = await _activityStore.LoadAsync(CancellationToken.None);
            _activityLoadState = DiagnosticReportDataState.Available;
        }
        catch (Exception)
        {
            _records = [];
            _activityLoadState = DiagnosticReportDataState.Failed;
        }

        RebuildEntries();
    }

    /// <summary>
    /// Captures one snapshot on the calling thread, shows the native Save dialog, then
    /// writes the formatted report through the save boundary. It never collects data,
    /// appends activity history or opens a browser.
    /// </summary>
    public Task ExportDiagnosticReportAsync()
    {
        if (_isExportingReport || IsDisposed)
        {
            return Task.CompletedTask;
        }

        _isExportingReport = true;
        SaveDiagnosticReportCommand.RaiseCanExecuteChanged();
        _reportStatusKey = null;
        OnPropertyChanged(nameof(DiagnosticReportStatus));
        try
        {
            var catalog = T;
            var reportTimeUtc = _clock.UtcNow;
            var snapshot = new DiagnosticReportSnapshot(
                ProductInfo.Version,
                reportTimeUtc,
                _captureDashboard(),
                _captureScan(),
                _captureDuplicates(),
                _captureSoftware(),
                new DiagnosticReportActivity(_activityLoadState, _activityLoadState == DiagnosticReportDataState.Failed ? null : _records.Count));
            var suggestedFileName = string.Create(
                CultureInfo.InvariantCulture,
                $"LaptopCare-diagnostic-{reportTimeUtc.UtcDateTime:yyyyMMdd-HHmmss}.txt");

            var selection = _reportSaveBoundary.ChooseTarget(
                catalog.Get("Report.SaveDialogTitle"),
                catalog.Get("Report.SaveDialogFilter"),
                suggestedFileName,
                catalog.Get("Report.OverwriteConfirmTitle"),
                catalog.Get("Report.OverwriteConfirmMessage"));
            if (selection is null)
            {
                _reportStatusKey = "Activity.ReportCancelled";
                return Task.CompletedTask;
            }

            var content = DiagnosticReportFormatter.Format(snapshot, catalog);
            var status = _reportSaveBoundary.Save(selection, content);
            _reportStatusKey = status switch
            {
                DiagnosticReportSaveStatus.Saved => "Activity.ReportSaved",
                DiagnosticReportSaveStatus.AccessDenied => "Activity.ReportAccessDenied",
                DiagnosticReportSaveStatus.WriteFailed => "Activity.ReportWriteFailed",
                DiagnosticReportSaveStatus.OverwriteRequired => "Activity.ReportOverwriteRequired",
                _ => "Activity.ReportCancelled",
            };
        }
        catch (Exception)
        {
            // Never show raw exception text or claim success when the boundary fails.
            _reportStatusKey = "Activity.ReportWriteFailed";
        }
        finally
        {
            _isExportingReport = false;
            OnPropertyChanged(nameof(DiagnosticReportStatus));
            SaveDiagnosticReportCommand.RaiseCanExecuteChanged();
        }

        return Task.CompletedTask;
    }

    private async Task ChangeLanguageAsync(LanguageOption option)
    {
        _suppressLanguageChange = true;
        try
        {
            Localization.SetLanguagePreference(option.Preference);
        }
        finally
        {
            _suppressLanguageChange = false;
        }

        try
        {
            await _settingsStore.SaveAsync(
                new AppSettings(AppSettings.CurrentSchemaVersion, option.Preference, _activityRetentionDays),
                CancellationToken.None);
        }
        catch (Exception)
        {
            // A failed settings write must not break the language switch in this session.
        }
    }

    private async Task ChangeRetentionAsync(ActivityRetentionOption option)
    {
        if (_isChangingRetention || IsDisposed)
        {
            SelectRetentionOption(_activityRetentionDays);
            return;
        }

        _isChangingRetention = true;
        var previousDays = _activityRetentionDays;
        var requestedDays = ActivityRetentionPolicy.NormalizeAgeDays(option.Days);
        _retentionStatusKey = null;
        OnPropertyChanged(nameof(RetentionStatus));
        try
        {
            try
            {
                await _settingsStore.SaveAsync(
                    new AppSettings(
                        AppSettings.CurrentSchemaVersion,
                        Localization.Preference,
                        requestedDays),
                    CancellationToken.None);
            }
            catch (Exception)
            {
                _activityRetentionDays = previousDays;
                SelectRetentionOption(previousDays);
                _retentionStatusKey = "Activity.RetentionSettingsFailed";
                return;
            }

            _activityRetentionDays = requestedDays;
            try
            {
                var retained = await _activityStore.ApplyRetentionAsync(requestedDays, CancellationToken.None);
                _records = retained;
                _activityLoadState = DiagnosticReportDataState.Available;
                RebuildEntries();
                _retentionStatusKey = "Activity.RetentionSaved";
            }
            catch (Exception)
            {
                // Keep the current displayed history and never claim success after a failed prune.
                _retentionStatusKey = "Activity.RetentionHistoryFailed";
            }
        }
        finally
        {
            _isChangingRetention = false;
            OnPropertyChanged(nameof(RetentionStatus));
        }
    }

    private void SelectRetentionOption(int? days)
    {
        var normalized = ActivityRetentionPolicy.NormalizeAgeDays(days);
        var option = _retentionOptions.FirstOrDefault(item => item.Days == normalized) ?? _retentionOptions[0];
        if (ReferenceEquals(_selectedRetention, option))
        {
            return;
        }

        _suppressRetentionChange = true;
        try
        {
            _selectedRetention = option;
            OnPropertyChanged(nameof(SelectedRetention));
        }
        finally
        {
            _suppressRetentionChange = false;
        }
    }

    private async Task ClearHistoryAsync()
    {
        try
        {
            await _activityStore.ClearAsync(CancellationToken.None);
            _records = [];
            _activityLoadState = DiagnosticReportDataState.Available;
            RebuildEntries();
            _statusKey = "Activity.HistoryCleared";
            OnPropertyChanged(nameof(StatusMessage));
        }
        catch (Exception)
        {
        }
    }

    private void RebuildEntries()
    {
        Entries.Clear();
        foreach (var record in _records.OrderByDescending(item => item.TimestampUtc).ThenByDescending(item => item.Id))
        {
            var line = $"{record.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", T.Culture)} — {T.ActionTitle(record.Action)}: {T.OutcomeText(record.Outcome)}";
            if (record.ErrorCategory != ErrorCategory.None &&
                record.Outcome is ActivityOutcome.Failed or ActivityOutcome.Unavailable or ActivityOutcome.Blocked)
            {
                line = $"{line} — {T.ErrorText(record.ErrorCategory)}";
            }

            Entries.Add(line);
        }

        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HistoryCountText));
        ClearHistoryCommand.RaiseCanExecuteChanged();
    }

    protected override void OnLanguageChanged()
    {
        RebuildEntries();
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(RetentionExplanation));
        OnPropertyChanged(nameof(RetentionStatus));
        OnPropertyChanged(nameof(DiagnosticReportIntro));
        OnPropertyChanged(nameof(DiagnosticReportStatus));
    }

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        foreach (var option in _languageOptions)
        {
            option.Dispose();
        }

        foreach (var option in _retentionOptions)
        {
            option.Dispose();
        }

        base.Dispose();
    }
}
