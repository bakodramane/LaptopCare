using System.Globalization;
using LaptopCare.Core.Localization;
using LaptopCare.Core.Measurements;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class MeasurementTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KiB")]
    [InlineData(1536, "1.5 KiB")]
    [InlineData(1024L * 1024, "1 MiB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5 GiB")]
    [InlineData(2L * 1024 * 1024 * 1024 * 1024, "2 TiB")]
    public void ByteSizeFormatter_UsesBinaryUnits(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSizeFormatter.Format(bytes));
    }

    [Fact]
    public void ByteSizeFormatter_RejectsNegativeValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ByteSizeFormatter.Format(-1));
    }

    [Fact]
    public void DriveMeasurement_UsedIsTotalMinusFree()
    {
        var drive = new DriveMeasurement("C:\\", "System", "NTFS", 1000, 250);

        Assert.True(drive.HasKnownCapacity);
        Assert.Equal(750, drive.UsedBytes);
    }

    [Fact]
    public void DriveMeasurement_InvalidOrMissingValuesAreUnknown()
    {
        Assert.Null(new DriveMeasurement("C:\\").UsedBytes);
        Assert.False(new DriveMeasurement("C:\\").HasKnownCapacity);
        Assert.Null(new DriveMeasurement("C:\\", TotalBytes: 0, FreeBytes: 10).UsedBytes);
        Assert.Null(new DriveMeasurement("C:\\", TotalBytes: 100, FreeBytes: null).UsedBytes);
        Assert.Null(new DriveMeasurement("C:\\", TotalBytes: 100, FreeBytes: -5).UsedBytes);
        Assert.Null(new DriveMeasurement("C:\\", TotalBytes: null, FreeBytes: 10).UsedBytes);
    }

    [Fact]
    public void DriveMeasurement_ClampsInconsistentFreeSpace()
    {
        var drive = new DriveMeasurement("C:\\", TotalBytes: 100, FreeBytes: 150);

        Assert.Equal(0, drive.UsedBytes);
    }

    [Fact]
    public void MemoryMeasurement_UsedIsTotalMinusAvailable()
    {
        var memory = new MemoryMeasurement(1000, 400);

        Assert.True(memory.HasKnownMemory);
        Assert.Equal(600, memory.UsedBytes);
    }

    [Fact]
    public void MemoryMeasurement_InvalidTotalsAreUnknown()
    {
        Assert.Null(new MemoryMeasurement().UsedBytes);
        Assert.False(new MemoryMeasurement().HasKnownMemory);
        Assert.Null(new MemoryMeasurement(0, 10).UsedBytes);
        Assert.Null(new MemoryMeasurement(-1, 10).UsedBytes);
        Assert.Null(new MemoryMeasurement(100, null).UsedBytes);
        Assert.Null(new MemoryMeasurement(100, -1).UsedBytes);
    }

    [Fact]
    public void MemoryMeasurement_ClampsAvailableAboveTotal()
    {
        var memory = new MemoryMeasurement(100, 120);

        Assert.Equal(0, memory.UsedBytes);
        Assert.True(memory.HasKnownMemory);
    }

    [Fact]
    public void Catalog_FormatsUnknownMeasurementsAsUnknown_NotZero()
    {
        var catalog = new StringsCatalog(CultureInfo.GetCultureInfo("en-GB"));
        var drive = new DriveMeasurement("D:\\");
        var memory = new MemoryMeasurement();

        Assert.Equal("Unknown", catalog.FormatBytes(null));
        Assert.Equal("Unknown", catalog.FormatBytes(-1));
        Assert.Equal("0 B", catalog.FormatBytes(0));
        Assert.Equal(catalog.HomeDriveUnavailable, catalog.FormatDriveCapacity(drive));
        Assert.Equal(catalog.HomeMemoryUnavailable, catalog.FormatMemoryAvailable(memory));
        Assert.Equal(string.Empty, catalog.FormatDriveUsed(drive));
    }
}
