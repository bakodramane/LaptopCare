using LaptopCare.Core.Localization;

namespace LaptopCare.Application.Abstractions;

/// <summary>
/// Small versioned settings file stored under the current user's local app data.
/// </summary>
public sealed record AppSettings(int SchemaVersion, string Language)
{
    public const int CurrentSchemaVersion = 1;

    public static AppSettings Default { get; } =
        new(CurrentSchemaVersion, SupportedLanguage.Auto);

    public AppSettings Normalized() =>
        this with
        {
            SchemaVersion = CurrentSchemaVersion,
            Language = SupportedLanguage.NormalizePreference(Language),
        };
}
