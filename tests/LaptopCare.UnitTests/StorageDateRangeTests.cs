using LaptopCare.Core.Storage;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class StorageDateRangeTests
{
    [Fact]
    public void InclusiveLocalDayUsesCalendarDateAndAnExclusiveNextMidnight()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Fixed", TimeSpan.FromMinutes(330), "Fixed", "Fixed");
        var day = new DateTime(2024, 2, 29, 22, 30, 0, DateTimeKind.Utc);
        Assert.True(StorageDateRange.TryGetUtcBounds(day, day.Date, zone, out var from, out var before));

        var start = new DateTimeOffset(2024, 2, 28, 18, 30, 0, TimeSpan.Zero);
        var end = start.AddDays(1);
        Assert.Equal(start, from);
        Assert.Equal(end, before);
        var filter = new StorageFileFilter(ModifiedFromUtc: from, ModifiedBeforeUtc: before);
        var file = new ScannedFile("file", "file", "file", "", 0, null, start, null);
        Assert.False(filter.Matches(file with { LastModifiedUtc = start.AddTicks(-1) }));
        Assert.True(filter.Matches(file));
        Assert.True(filter.Matches(file with { LastModifiedUtc = end.AddTicks(-1) }));
        Assert.False(filter.Matches(file with { LastModifiedUtc = end }));
    }

    [Fact]
    public void EmptyAndReversedDatesReturnNoBounds()
    {
        Assert.True(StorageDateRange.TryGetUtcBounds(null, null, TimeZoneInfo.Utc, out var from, out var before));
        Assert.Null(from);
        Assert.Null(before);
        Assert.False(StorageDateRange.TryGetUtcBounds(DateTime.MaxValue, DateTime.MinValue,
            TimeZoneInfo.Utc, out from, out before));
        Assert.Null(from);
        Assert.Null(before);
    }

    [Fact]
    public void ExtremesClampAtMinimumUtcAndLeaveMaximumEndOpen()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("East", TimeSpan.FromHours(14), "East", "East");
        Assert.True(StorageDateRange.TryGetUtcBounds(DateTime.MinValue, DateTime.MaxValue,
            zone, out var from, out var before));
        Assert.Equal(DateTimeOffset.MinValue, from);
        Assert.Null(before);
        Assert.True(StorageDateRange.TryGetUtcBounds(null, DateTime.MinValue, zone, out from, out before));
        Assert.Null(from);
        Assert.Equal(DateTimeOffset.MinValue.AddHours(10), before);
        Assert.True(StorageDateRange.TryGetUtcBounds(DateTime.MaxValue, null, zone, out from, out before));
        Assert.Equal(new DateTimeOffset(9999, 12, 30, 10, 0, 0, TimeSpan.Zero), from);
        Assert.Null(before);
    }

    [Theory]
    [InlineData(3, 1, 0, 23)]
    [InlineData(10, 1, -1, 25)]
    public void MidnightGapAndOverlapUseFirstValidInstantForEitherBoundary(
        int month, int day, int startOffsetHours, int durationHours)
    {
        var midnight = new DateTime(1, 1, 1);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2024, 1, 1),
            new DateTime(2024, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(midnight, 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(midnight.AddHours(1), 10, 1));
        var zone = TimeZoneInfo.CreateCustomTimeZone("TestDST", TimeSpan.Zero, "Test", "Standard", "Daylight", [rule]);
        var date = new DateTime(2024, month, day);
        var expectedStart = new DateTimeOffset(date, TimeSpan.Zero).AddHours(startOffsetHours);
        Assert.True(StorageDateRange.TryGetUtcBounds(date, date, zone, out var from, out var before));
        Assert.Equal(expectedStart, from);
        Assert.Equal(expectedStart.AddHours(durationHours), before);
        Assert.True(StorageDateRange.TryGetUtcBounds(null, date.AddDays(-1), zone, out from, out before));
        Assert.Null(from);
        Assert.Equal(expectedStart, before);
    }
}
