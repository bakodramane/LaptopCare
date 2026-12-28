using System.Windows.Input;
using LaptopCare.Core.Localization;

namespace LaptopCare.Desktop.ViewModels;

public abstract class PageViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private bool _disposed;
    private bool _hasUnexpectedFailure;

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

    public bool HasUnexpectedFailure => _hasUnexpectedFailure;

    public string UnexpectedFailureMessage => _hasUnexpectedFailure ? T.CommonUnexpectedFailure : string.Empty;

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

    /// <summary>Shows or clears the generic notice for a failure nothing else reported.</summary>
    protected void SetUnexpectedFailure(bool failed)
    {
        if (!_disposed && SetProperty(ref _hasUnexpectedFailure, failed, nameof(HasUnexpectedFailure)))
        {
            OnPropertyChanged(nameof(UnexpectedFailureMessage));
        }
    }

    /// <summary>For work that runs outside a command, so that nothing is lost or left unobserved.</summary>
    protected async Task RunGuardedAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            SetUnexpectedFailure(true);
        }
    }

    private void OnLocalizationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(T));
        OnPropertyChanged(nameof(NavTitle));
        OnPropertyChanged(nameof(UnexpectedFailureMessage));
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
