using System.Globalization;
using System.Resources;

namespace LaptopCare.Core.Localization;

/// <summary>
/// Resource lookup for British English (neutral resource) and French satellite resources.
/// Unknown keys return the key so a missing resource never crashes the UI.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager =
        new("LaptopCare.Core.Resources.Strings", typeof(Strings).Assembly);

    public static string Get(string key, CultureInfo? culture = null)
    {
        var value = Manager.GetString(key, culture ?? CultureInfo.CurrentUICulture);
        return string.IsNullOrEmpty(value) ? key : value;
    }
}
