using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Core.Activity;

/// <summary>
/// Focused retention rules for LaptopCare's local activity history. The default has
/// no age limit and keeps the existing record-count bound. Explicit age limits remove
/// records strictly older than the UTC cutoff; a record exactly on the cutoff is kept.
/// Well-formed future records are kept because a clock correction can make legitimate
/// records appear ahead of the local clock; malformed records are discarded.
/// </summary>
public static class ActivityRetentionPolicy
{
    public const int DefaultMaxEntries = 200;

    public static IReadOnlyList<int> SupportedAgeDays { get; } = [7, 30, 90];

    public static int? NormalizeAgeDays(int? days) =>
        days is 7 or 30 or 90 ? days : null;

    public static DateTimeOffset? GetCutoffUtc(DateTimeOffset nowUtc, int? ageDays)
    {
        var normalized = NormalizeAgeDays(ageDays);
        if (normalized is null)
        {
            return null;
        }

        return nowUtc.ToUniversalTime() - TimeSpan.FromDays(normalized.Value);
    }

    public static bool IsWellFormed(ActivityRecord? record) =>
        record is not null &&
        record.Id != Guid.Empty &&
        Enum.IsDefined(record.Action) &&
        Enum.IsDefined(record.Outcome) &&
        Enum.IsDefined(record.ErrorCategory) &&
        record.TimestampUtc != default &&
        record.TimestampUtc.Offset == TimeSpan.Zero;

    public static IReadOnlyList<ActivityRecord> Apply(
        IEnumerable<ActivityRecord> entries,
        DateTimeOffset nowUtc,
        int? ageDays,
        int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (maxEntries < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        }

        var cutoff = GetCutoffUtc(nowUtc, ageDays);
        var retained = entries
            .Where(IsWellFormed)
            .Where(record => cutoff is null || record.TimestampUtc >= cutoff.Value);
        return retained.TakeLast(maxEntries).ToArray();
    }
}
