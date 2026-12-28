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

    public override string ToString() => Label;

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

    public override string ToString() => Label;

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
    private readonly SemaphoreSlim _settingsGate = new(1, 1);
    private LanguageOption _selectedLanguage;
    private ActivityRetentionOption _selectedRetention;
    private int? _activityRetentionDays;
    private string _persistedLanguage;
    private IReadOnlyList<ActivityRecord> _records = [];
    private DiagnosticReportDataState _activityLoadState = DiagnosticReportDataState.NotCollected;
    private bool _suppressLanguageChange;
    private bool _suppressRetentionChange;
    private int _loadVersion;
    private int _historyVersion;
    private int _languageRequestVersion;
    private int _retentionRequestVersion;
    private string? _statusKey;
    private string? _languageStatusKey;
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
        _persistedLanguage = SupportedLanguage.NormalizePreference(localization.Preference);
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
        ClearHistoryCommand = new AsyncRelayCommand(ClearHistoryAsync, () => HasEntries, SetUnexpectedFailure);
        SaveDiagnosticReportCommand = new AsyncRelayCommand(
            ExportDiagnosticReportAsync,
            () => !_isExportingReport && !IsDisposed,
            SetUnexpectedFailure);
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

            _ = RunGuardedAsync(() => ChangeRetentionAsync(value));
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

            _ = RunGuardedAsync(() => ChangeLanguageAsync(value));
        }
    }

    public AsyncRelayCommand ClearHistoryCommand { get; }

    public AsyncRelayCommand SaveDiagnosticReportCommand { get; }

    public string DiagnosticReportIntro => T.Get("Activity.DiagnosticIntro");

    public string DiagnosticReportStatus =>
        _reportStatusKey is null ? string.Empty : T.Get(_reportStatusKey);

    public string StatusMessage => _statusKey is null ? string.Empty : T.Get(_statusKey);

    public string LanguageStatus =>
        _languageStatusKey is null ? string.Empty : T.Get(_languageStatusKey);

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

    public Task LoadAsync() => RunGuardedAsync(LoadCoreAsync);

    private async Task LoadCoreAsync()
    {
        var loadVersion = ++_loadVersion;
        var historyVersion = ++_historyVersion;
        try
        {
            await _settingsGate.WaitAsync();
            try
            {
                var settings = await _settingsStore.LoadAsync(CancellationToken.None);
                if (loadVersion == _loadVersion && !IsDisposed)
                {
                    var normalized = settings.Normalized();
                    _activityRetentionDays = normalized.ActivityRetentionDays;
                    _persistedLanguage = normalized.Language;
                    SelectRetentionOption(_activityRetentionDays);
                }
            }
            finally
            {
                _settingsGate.Release();
            }
        }
        catch (Exception)
        {
            // Keep the existing selection; a settings read failure must not clear history.
        }

        IReadOnlyList<ActivityRecord> records;
        var loadState = DiagnosticReportDataState.Available;
        try
        {
            records = await _activityStore.LoadAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            records = [];
            loadState = DiagnosticReportDataState.Failed;
        }

        if (loadVersion != _loadVersion || historyVersion != _historyVersion || IsDisposed)
        {
            return;
        }

        _records = records;
        _activityLoadState = loadState;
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
        var requestVersion = ++_languageRequestVersion;
        ++_loadVersion;
        _languageStatusKey = null;
        OnPropertyChanged(nameof(LanguageStatus));
        _suppressLanguageChange = true;
        try
        {
            Localization.SetLanguagePreference(option.Preference);
        }
        finally
        {
            _suppressLanguageChange = false;
        }

        await _settingsGate.WaitAsync();
        try
        {
            if (IsDisposed)
            {
                return;
            }

            var requestedLanguage = SupportedLanguage.NormalizePreference(option.Preference);
            var settings = new AppSettings(
                AppSettings.CurrentSchemaVersion,
                requestedLanguage,
                _activityRetentionDays);
            try
            {
                await _settingsStore.SaveAsync(settings, CancellationToken.None);
                UpdatePersistedLanguage(requestedLanguage);
            }
            catch (Exception)
            {
                // Keep the immediate in-session switch, but never show it as persisted.
                if (requestVersion == _languageRequestVersion &&
                    !IsDisposed &&
                    !string.Equals(
                        SupportedLanguage.NormalizePreference(Localization.Preference),
                        _persistedLanguage,
                        StringComparison.Ordinal))
                {
                    _languageStatusKey = "Activity.LanguageSaveFailed";
                    OnPropertyChanged(nameof(LanguageStatus));
                }
            }
        }
        finally
        {
            _settingsGate.Release();
        }
    }

    private async Task ChangeRetentionAsync(ActivityRetentionOption option)
    {
        var requestVersion = ++_retentionRequestVersion;
        ++_loadVersion;
        _retentionStatusKey = null;
        OnPropertyChanged(nameof(RetentionStatus));
        await _settingsGate.WaitAsync();
        try
        {
            if (IsDisposed)
            {
                return;
            }

            var requestedDays = ActivityRetentionPolicy.NormalizeAgeDays(option.Days);
            var language = SupportedLanguage.NormalizePreference(Localization.Preference);
            var settings = new AppSettings(
                AppSettings.CurrentSchemaVersion,
                language,
                requestedDays);
            try
            {
                await _settingsStore.SaveAsync(settings, CancellationToken.None);
            }
            catch (Exception)
            {
                if (requestVersion == _retentionRequestVersion && !IsDisposed)
                {
                    SelectRetentionOption(_activityRetentionDays);
                    _retentionStatusKey = "Activity.RetentionSettingsFailed";
                    OnPropertyChanged(nameof(RetentionStatus));
                }

                return;
            }

            _activityRetentionDays = requestedDays;
            UpdatePersistedLanguage(language);
            if (IsDisposed)
            {
                return;
            }

            var historyVersion = _historyVersion;
            try
            {
                var retained = await _activityStore.ApplyRetentionAsync(requestedDays, CancellationToken.None);
                if (IsDisposed || historyVersion != _historyVersion)
                {
                    return;
                }

                _records = retained;
                _activityLoadState = DiagnosticReportDataState.Available;
                RebuildEntries();
                if (requestVersion == _retentionRequestVersion)
                {
                    _retentionStatusKey = "Activity.RetentionSaved";
                    OnPropertyChanged(nameof(RetentionStatus));
                }
            }
            catch (Exception)
            {
                // Keep the current displayed history and never claim success after a failed prune.
                if (requestVersion == _retentionRequestVersion &&
                    historyVersion == _historyVersion &&
                    !IsDisposed)
                {
                    _retentionStatusKey = "Activity.RetentionHistoryFailed";
                    OnPropertyChanged(nameof(RetentionStatus));
                }
            }
        }
        finally
        {
            _settingsGate.Release();
        }
    }

    private void UpdatePersistedLanguage(string language)
    {
        _persistedLanguage = SupportedLanguage.NormalizePreference(language);
        if (!IsDisposed &&
            _languageStatusKey is not null &&
            string.Equals(
                SupportedLanguage.NormalizePreference(Localization.Preference),
                _persistedLanguage,
                StringComparison.Ordinal))
        {
            _languageStatusKey = null;
            OnPropertyChanged(nameof(LanguageStatus));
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
        var clearVersion = ++_historyVersion;
        ++_loadVersion;
        _statusKey = null;
        OnPropertyChanged(nameof(StatusMessage));
        try
        {
            await _activityStore.ClearAsync(CancellationToken.None);
            if (IsDisposed || clearVersion != _historyVersion)
            {
                return;
            }

            _records = [];
            _activityLoadState = DiagnosticReportDataState.Available;
            RebuildEntries();
            _statusKey = "Activity.HistoryCleared";
            OnPropertyChanged(nameof(StatusMessage));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // Keep the displayed entries; nothing was confirmed as removed.
            if (!IsDisposed)
            {
                _statusKey = "Activity.HistoryClearFailed";
                OnPropertyChanged(nameof(StatusMessage));
            }
        }
    }

    private void RebuildEntries()
    {
        // "History cleared" no longer describes the list once it has entries again.
        if (_records.Count > 0 && _statusKey == "Activity.HistoryCleared")
        {
            _statusKey = null;
            OnPropertyChanged(nameof(StatusMessage));
        }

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
        OnPropertyChanged(nameof(LanguageStatus));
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
