using System.Collections.ObjectModel;
using System.Windows.Input;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Activity;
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

public sealed class ActivityViewModel : PageViewModel
{
    private readonly ISettingsStore _settingsStore;
    private readonly IActivityStore _activityStore;
    private readonly List<LanguageOption> _languageOptions;
    private LanguageOption _selectedLanguage;
    private IReadOnlyList<ActivityRecord> _records = [];
    private bool _suppressLanguageChange;
    private string? _statusKey;

    public ActivityViewModel(
        LocalizationService localization,
        ISettingsStore settingsStore,
        IActivityStore activityStore)
        : base(localization)
    {
        _settingsStore = settingsStore;
        _activityStore = activityStore;
        _languageOptions =
        [
            new LanguageOption(SupportedLanguage.Auto, t => t.ActivityLanguageSystem, localization),
            new LanguageOption(SupportedLanguage.English, t => t.ActivityLanguageEnglish, localization),
            new LanguageOption(SupportedLanguage.French, t => t.ActivityLanguageFrench, localization),
        ];
        _selectedLanguage = _languageOptions.FirstOrDefault(option => option.Preference == localization.Preference)
            ?? _languageOptions[0];
        ClearHistoryCommand = new AsyncRelayCommand(ClearHistoryAsync, () => HasEntries);
    }

    public override string NavTitleKey => "Nav.ActivitySettings";

    public ObservableCollection<string> Entries { get; } = [];

    public IReadOnlyList<LanguageOption> LanguageOptions => _languageOptions;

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

    public string StatusMessage => _statusKey is null ? string.Empty : T.Get(_statusKey);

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
            _records = await _activityStore.LoadAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            _records = [];
        }

        RebuildEntries();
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
                new AppSettings(AppSettings.CurrentSchemaVersion, option.Preference),
                CancellationToken.None);
        }
        catch (Exception)
        {
            // A failed settings write must not break the language switch in this session.
        }
    }

    private async Task ClearHistoryAsync()
    {
        try
        {
            await _activityStore.ClearAsync(CancellationToken.None);
            _records = [];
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
        ClearHistoryCommand.RaiseCanExecuteChanged();
    }

    protected override void OnLanguageChanged()
    {
        RebuildEntries();
        OnPropertyChanged(nameof(StatusMessage));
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

        base.Dispose();
    }
}
