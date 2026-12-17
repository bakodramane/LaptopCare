using System.Windows;
using System.Windows.Input;
using LaptopCare.Core.Browsers;

namespace LaptopCare.Desktop.ViewModels;

public sealed class BrowserCardViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private readonly Action<string> _copy;

    public BrowserCardViewModel(BrowserGuide guide, LocalizationService localization, Action<string> copy)
    {
        Guide = guide;
        _localization = localization;
        _copy = copy;
        CopyCommand = new RelayCommand(() => _copy(Guide.InternalAddress));
        _localization.Changed += OnLanguageChanged;
    }

    public BrowserGuide Guide { get; }

    public string Title => _localization.Current.GetBrowserTitle(Guide);

    public string Menu => _localization.Current.GetBrowserMenu(Guide);

    public string InternalAddress => Guide.InternalAddress;

    public string AddressLabel => _localization.Current.BrowsersAddressLabel;

    public string CopyLabel => _localization.Current.CommonCopy;

    public ICommand CopyCommand { get; }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Menu));
        OnPropertyChanged(nameof(AddressLabel));
        OnPropertyChanged(nameof(CopyLabel));
    }

    public void Dispose()
    {
        _localization.Changed -= OnLanguageChanged;
        GC.SuppressFinalize(this);
    }
}

public sealed class BrowsersViewModel : PageViewModel
{
    private readonly List<BrowserCardViewModel> _cards;
    private string _copyStatus = string.Empty;
    private bool _copyFailed;

    public BrowsersViewModel(LocalizationService localization)
        : base(localization)
    {
        _cards = BrowserGuides.All
            .Select(guide => new BrowserCardViewModel(guide, localization, CopyAddress))
            .ToList();
    }

    public override string NavTitleKey => "Nav.Browsers";

    public IReadOnlyList<BrowserCardViewModel> Cards => _cards;

    public string CopyStatus
    {
        get => _copyStatus;
        private set => SetProperty(ref _copyStatus, value);
    }

    private void CopyAddress(string address)
    {
        try
        {
            Clipboard.SetText(address);
            _copyFailed = false;
            CopyStatus = T.CommonCopied;
        }
        catch (Exception)
        {
            _copyFailed = true;
            CopyStatus = T.CommonCopyFailed;
        }
    }

    protected override void OnLanguageChanged()
    {
        CopyStatus = _copyFailed || !string.IsNullOrEmpty(CopyStatus)
            ? _copyFailed ? T.CommonCopyFailed : T.CommonCopied
            : string.Empty;
    }

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        foreach (var card in _cards)
        {
            card.Dispose();
        }

        base.Dispose();
    }
}
