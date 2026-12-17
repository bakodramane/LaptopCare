using System.Globalization;

namespace LaptopCare.Core.Localization;

/// <summary>
/// Fixed set of supported display languages. "auto" follows the system UI language.
/// </summary>
public static class SupportedLanguage
{
    public const string Auto = "auto";
    public const string English = "en-GB";
    public const string French = "fr";

    public static IReadOnlyList<string> Preferences { get; } = [Auto, English, French];

    public static string NormalizePreference(string? preference) =>
        preference is not null && Preferences.Contains(preference, StringComparer.Ordinal)
            ? preference
            : Auto;

    /// <summary>
    /// Resolves a language preference to a supported culture. "auto" uses the system
    /// UI language when it is French, otherwise British English.
    /// </summary>
    public static string Resolve(string? preference, CultureInfo uiCulture)
    {
        var normalized = NormalizePreference(preference);
        if (normalized != Auto)
        {
            return normalized;
        }

        return uiCulture.TwoLetterISOLanguageName.Equals("fr", StringComparison.OrdinalIgnoreCase)
            ? French
            : English;
    }

    public static CultureInfo ToCulture(string resolvedLanguage) =>
        CultureInfo.GetCultureInfo(resolvedLanguage == French ? French : English);
}
