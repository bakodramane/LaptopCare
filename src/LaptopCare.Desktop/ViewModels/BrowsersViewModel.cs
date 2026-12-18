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
        CacheCopyCommand = new RelayCommand(() => _copy(Guide.CacheInternalAddress));
        _localization.Changed += OnLanguageChanged;
    }

    public BrowserGuide Guide { get; }

    public string Title => _localization.Current.GetBrowserTitle(Guide);

    public string Menu => _localization.Current.GetBrowserMenu(Guide);

    public string CacheMenu => _localization.Current.GetBrowserCacheMenu(Guide);

    public string InternalAddress => Guide.InternalAddress;

    public string CacheInternalAddress => Guide.CacheInternalAddress;

    public string ExtensionsLabel => _localization.Current.BrowsersExtensionsLabel;

    public string CacheControlsLabel => _localization.Current.BrowsersCacheControlsLabel;

    public string AddressLabel => _localization.Current.BrowsersAddressLabel;

    public string CacheAddressLabel => _localization.Current.BrowsersCacheAddressLabel;

    public string CopyLabel => _localization.Current.CommonCopy;

    public string CopyButtonName => _localization.Current.BrowserCopyButtonName(Guide.InternalAddress);

    public string CacheCopyButtonName => _localization.Current.BrowserCopyButtonName(Guide.CacheInternalAddress);

    public ICommand CopyCommand { get; }

    public ICommand CacheCopyCommand { get; }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Menu));
        OnPropertyChanged(nameof(CacheMenu));
        OnPropertyChanged(nameof(ExtensionsLabel));
        OnPropertyChanged(nameof(CacheControlsLabel));
        OnPropertyChanged(nameof(AddressLabel));
        OnPropertyChanged(nameof(CacheAddressLabel));
        OnPropertyChanged(nameof(CopyLabel));
        OnPropertyChanged(nameof(CopyButtonName));
        OnPropertyChanged(nameof(CacheCopyButtonName));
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
    private readonly IClipboard _clipboard;
    private string _copyStatus = string.Empty;
    private bool _copyFailed;

    public BrowsersViewModel(LocalizationService localization, IClipboard clipboard)
        : base(localization)
    {
        _clipboard = clipboard;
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
            _clipboard.SetText(address);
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
