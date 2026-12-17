using LaptopCare.Core.Localization;

namespace LaptopCare.Desktop.ViewModels;

public abstract class PageViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private bool _disposed;

    protected PageViewModel(LocalizationService localization)
    {
        _localization = localization;
        _localization.Changed += OnLocalizationChanged;
    }

    public StringsCatalog T => _localization.Current;

    protected LocalizationService Localization => _localization;

    public abstract string NavTitleKey { get; }

    public string NavTitle => T.Get(NavTitleKey);

    protected bool IsDisposed => _disposed;

    public virtual void OnActivated()
    {
    }

    public virtual void OnDeactivated()
    {
    }

    protected virtual void OnLanguageChanged()
    {
    }

    private void OnLocalizationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(T));
        OnPropertyChanged(nameof(NavTitle));
        OnLanguageChanged();
    }

    public virtual void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _localization.Changed -= OnLocalizationChanged;
        GC.SuppressFinalize(this);
    }
}
