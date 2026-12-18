using LaptopCare.Core.Browsers;
using LaptopCare.Desktop.ViewModels;
using Xunit;

namespace LaptopCare.WindowsTests;

public sealed class BrowsersTests
{
    [Fact]
    public void BrowsersViewModel_CopiesOnlyFixedGuideAddresses()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        var clipboard = new FakeClipboard();
        using var viewModel = new BrowsersViewModel(localization, clipboard);

        Assert.Equal(3, viewModel.Cards.Count);
        Assert.Equal(
            ["edge://extensions", "chrome://extensions", "about:addons"],
            viewModel.Cards.Select(card => card.InternalAddress).ToArray());
        Assert.Equal(
            ["edge://settings/clearBrowserData", "chrome://settings/clearBrowserData", "about:preferences#privacy"],
            viewModel.Cards.Select(card => card.CacheInternalAddress).ToArray());

        foreach (var card in viewModel.Cards)
        {
            card.CopyCommand.Execute(null);
            Assert.Equal(card.InternalAddress, clipboard.Texts[^1]);
            card.CacheCopyCommand.Execute(null);
            Assert.Equal(card.CacheInternalAddress, clipboard.Texts[^1]);
            Assert.Equal(localization.Current.CommonCopied, viewModel.CopyStatus);
        }

        Assert.Equal(6, clipboard.Texts.Count);
        Assert.All(clipboard.Texts, address =>
        {
            Assert.Contains(address, BrowserGuides.All.SelectMany(guide => new[] { guide.InternalAddress, guide.CacheInternalAddress }));
            Assert.DoesNotContain("http://", address, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", address, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(" ", address, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void BrowsersViewModel_ClipboardFailureIsHandledAndStatusFollowsLanguage()
    {
        var localization = new LocalizationService();
        localization.SetLanguagePreference("en-GB");
        var clipboard = new FakeClipboard { Failure = new InvalidOperationException("clipboard is locked") };
        using var viewModel = new BrowsersViewModel(localization, clipboard);

        var edge = Assert.Single(viewModel.Cards, card => card.Guide.Id == "edge");
        edge.CacheCopyCommand.Execute(null);

        Assert.Empty(clipboard.Texts);
        Assert.Equal(localization.Current.CommonCopyFailed, viewModel.CopyStatus);
        Assert.Contains("Ctrl+C", viewModel.CopyStatus, StringComparison.OrdinalIgnoreCase);

        localization.SetLanguagePreference("fr");
        Assert.Equal(localization.Current.CommonCopyFailed, viewModel.CopyStatus);
        Assert.Equal("Adresse des contrôles du cache", edge.CacheAddressLabel);
        Assert.Equal(
            localization.Current.GetBrowserCacheMenu(edge.Guide),
            edge.CacheMenu);
        Assert.Equal(
            localization.Current.BrowserCopyButtonName("edge://settings/clearBrowserData"),
            edge.CacheCopyButtonName);

        clipboard.Failure = null;
        edge.CacheCopyCommand.Execute(null);

        Assert.Equal(["edge://settings/clearBrowserData"], clipboard.Texts);
        Assert.Equal(localization.Current.CommonCopied, viewModel.CopyStatus);

        localization.SetLanguagePreference("en-GB");
        Assert.Equal(localization.Current.CommonCopied, viewModel.CopyStatus);
    }
}
