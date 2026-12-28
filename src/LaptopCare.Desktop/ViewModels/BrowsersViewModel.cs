using System.Windows.Input;
using LaptopCare.Core.Browsers;

namespace LaptopCare.Desktop.ViewModels;

public sealed class BrowserCardViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService _localization;
    private string _copyStatus = string.Empty;

    public BrowserCardViewModel(BrowserGuide guide, LocalizationService localization, Action<BrowserCardViewModel, string> copy)
    {
        Guide = guide;
        _localization = localization;
        CopyCommand = new RelayCommand(() => copy(this, Guide.InternalAddress));
        CacheCopyCommand = new RelayCommand(() => copy(this, Guide.CacheInternalAddress));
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

    /// <summary>The last copy result, shown only on the card whose button was used.</summary>
    public string CopyStatus
    {
        get => _copyStatus;
        internal set => SetProperty(ref _copyStatus, value);
    }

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
    private BrowserCardViewModel? _copyCard;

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
        private set
        {
            if (SetProperty(ref _copyStatus, value) && _copyCard is not null)
            {
                _copyCard.CopyStatus = value;
            }
        }
    }

    private void CopyAddress(BrowserCardViewModel card, string address)
    {
        // Reset first so that a repeated result is announced again.
        CopyStatus = string.Empty;
        _copyCard = card;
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
