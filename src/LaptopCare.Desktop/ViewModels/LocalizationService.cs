using System.Globalization;
using LaptopCare.Core.Localization;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// Holds the resolved language and current string catalog, and notifies every
/// registered view model when the user switches language.
/// </summary>
public sealed class LocalizationService
{
    private static readonly CultureInfo FallbackCulture = SupportedLanguage.ToCulture(SupportedLanguage.English);

    public LocalizationService()
    {
        Current = new StringsCatalog(FallbackCulture);
        ResolvedLanguage = SupportedLanguage.English;
        Preference = SupportedLanguage.Auto;
    }

    public StringsCatalog Current { get; private set; }

    public string Preference { get; private set; }

    public string ResolvedLanguage { get; private set; }

    public event EventHandler? Changed;

    public void SetLanguagePreference(string? preference, CultureInfo? systemUiCulture = null)
    {
        var normalized = SupportedLanguage.NormalizePreference(preference);
        var resolved = SupportedLanguage.Resolve(normalized, systemUiCulture ?? CultureInfo.CurrentUICulture);
        Preference = normalized;
        ResolvedLanguage = resolved;
        Current = new StringsCatalog(SupportedLanguage.ToCulture(resolved));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
