using System.Collections.Frozen;

namespace LaptopCare.Core.Browsers;

public sealed record BrowserGuide(string Id, string TitleKey, string MenuKey, string InternalAddress);

/// <summary>
/// Fixed offline guidance for supported browsers. Internal addresses are constants,
/// never read from settings or external data.
/// </summary>
public static class BrowserGuides
{
    public static readonly IReadOnlyList<BrowserGuide> All =
    [
        new("edge", "Browsers.Edge.Title", "Browsers.Edge.Menu", "edge://extensions"),
        new("chrome", "Browsers.Chrome.Title", "Browsers.Chrome.Menu", "chrome://extensions"),
        new("firefox", "Browsers.Firefox.Title", "Browsers.Firefox.Menu", "about:addons"),
    ];

    private static readonly FrozenDictionary<string, BrowserGuide> ById =
        All.ToFrozenDictionary(guide => guide.Id, StringComparer.Ordinal);

    public static bool TryGet(string id, out BrowserGuide guide) => ById.TryGetValue(id, out guide!);
}
