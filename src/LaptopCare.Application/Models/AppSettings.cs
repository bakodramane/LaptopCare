using LaptopCare.Core.Activity;
using LaptopCare.Core.Localization;

namespace LaptopCare.Application.Abstractions;

/// <summary>
/// Small versioned settings file stored under the current user's local app data.
/// Older files without an activity-retention value load with the default behaviour:
/// no age limit, only the record-count bound.
/// </summary>
public sealed record AppSettings(int SchemaVersion, string Language, int? ActivityRetentionDays = null)
{
    public const int CurrentSchemaVersion = 1;

    public static AppSettings Default { get; } =
        new(CurrentSchemaVersion, SupportedLanguage.Auto, ActivityRetentionDays: null);

    public AppSettings Normalized() =>
        this with
        {
            SchemaVersion = CurrentSchemaVersion,
            Language = SupportedLanguage.NormalizePreference(Language),
            ActivityRetentionDays = ActivityRetentionPolicy.NormalizeAgeDays(ActivityRetentionDays),
        };
}
