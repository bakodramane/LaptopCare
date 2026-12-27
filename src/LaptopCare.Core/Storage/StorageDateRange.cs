namespace LaptopCare.Core.Storage;

public static class StorageDateRange
{
    /// <summary>
    /// Converts inclusive calendar dates in the supplied zone to UTC bounds for StorageFileFilter.
    /// The upper bound is exclusive and remains open for 31 December 9999.
    /// </summary>
    public static bool TryGetUtcBounds(DateTime? from, DateTime? through, TimeZoneInfo zone,
        out DateTimeOffset? fromUtc, out DateTimeOffset? beforeUtc)
    {
        fromUtc = null;
        beforeUtc = null;
        if (from?.Date > through?.Date)
        {
            return false;
        }

        if (from is { } first)
        {
            fromUtc = DayStart(first.Date, zone);
        }

        if (through is { } last && last.Date < DateTime.MaxValue.Date)
        {
            beforeUtc = DayStart(last.Date.AddDays(1), zone);
        }

        return true;
    }

    private static DateTimeOffset DayStart(DateTime date, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            // Midnight is in a gap. Locate the first valid instant, including sub-minute transitions.
            DateTime invalid;
            do
            {
                invalid = local;
                local = local.AddMinutes(1);
            }
            while (zone.IsInvalidTime(local));

            while (local.Ticks - invalid.Ticks > 1)
            {
                var middle = invalid.AddTicks((local.Ticks - invalid.Ticks) / 2);
                if (zone.IsInvalidTime(middle))
                {
                    invalid = middle;
                }
                else
                {
                    local = middle;
                }
            }
        }

        // A repeated midnight starts at its first occurrence (the larger UTC offset).
        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        var ticks = Math.Clamp(local.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
        return new DateTimeOffset(ticks, TimeSpan.Zero);
    }
}
