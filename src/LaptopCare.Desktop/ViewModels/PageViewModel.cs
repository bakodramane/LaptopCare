using System.Windows.Input;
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

    public override string ToString() => NavTitle;

    /// <summary>
    /// The existing cancel command for an active read-only operation on this page,
    /// or null when no operation can be cancelled. Shortcuts reuse this command.
    /// </summary>
    public virtual ICommand? ActiveCancellationCommand => null;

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
