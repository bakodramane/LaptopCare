using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Trends;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class ModelTests
{
    [Fact]
    public void MemoryTrend_IsBoundedAndOrderedOldestToNewest()
    {
        var trend = new MemoryTrend(capacity: 3);
        var start = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        for (var index = 0; index < 5; index++)
        {
            Assert.True(trend.TryAdd(start.AddSeconds(index), 100 - index, 200));
        }

        var snapshot = trend.Snapshot();

        Assert.Equal(3, trend.Count);
        Assert.Equal(3, snapshot.Count);
        Assert.Equal(2, snapshot[0].Timestamp.Second);
        Assert.Equal(4, snapshot[^1].Timestamp.Second);
        Assert.Equal(96, snapshot[^1].AvailableBytes);
    }

    [Fact]
    public void MemoryTrend_IgnoresInvalidSamplesAndClampsAvailable()
    {
        var trend = new MemoryTrend();
        var now = DateTimeOffset.UtcNow;

        Assert.False(trend.TryAdd(now, null, 100));
        Assert.False(trend.TryAdd(now, 100, null));
        Assert.False(trend.TryAdd(now, -1, 100));
        Assert.False(trend.TryAdd(now, 100, 0));
        Assert.True(trend.TryAdd(now, 150, 100));
        Assert.Equal(100, trend.Snapshot().Single().AvailableBytes);

        trend.Clear();
        Assert.Empty(trend.Snapshot());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryTrend(0));
    }

    [Fact]
    public void ActionCatalog_SeparatesHomeCategoriesAndRejectsUnknownRecords()
    {
        Assert.Equal(4, ActionCatalog.ForCategory(MaintenanceCategory.Storage).Count);
        Assert.Equal(3, ActionCatalog.ForCategory(MaintenanceCategory.AppsAndMemory).Count);
        Assert.False(ActionCatalog.TryGet((MaintenanceActionId)(-5), out _));
    }

    [Fact]
    public void ActivityOutcomeEnum_HasNoCleanupVerifiedState()
    {
        var names = Enum.GetNames<ActivityOutcome>();

        Assert.Equal(
            new[] { "OpenedSettings", "OpenedTool", "OpenedFolder", "Failed", "Unavailable", "Blocked" },
            names);
        Assert.DoesNotContain(names, name => name.Contains("Verified", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ErrorCategories_AllHaveDistinctCodes()
    {
        Assert.Equal(ErrorCategory.None, ProviderResult<string>.Available("x").Error?.Category ?? ErrorCategory.None);
        Assert.Equal(ErrorCategory.Cancelled, ProviderResult<string>.Cancelled().Error!.Category);
        Assert.Equal("Error.ProviderFailed", ProviderError.Failed().Code);
    }
}
