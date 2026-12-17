using System.Globalization;

namespace LaptopCare.Core.Measurements;

/// <summary>
/// Formats byte counts with binary units (1 KiB = 1024 bytes).
/// </summary>
public static class ByteSizeFormatter
{
    private const long Step = 1024;
    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    public static string Format(long bytes)
    {
        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "Byte counts cannot be negative.");
        }

        if (bytes < Step)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} {Units[0]}");
        }

        double value = bytes;
        var unitIndex = 0;
        while (value >= Step && unitIndex < Units.Length - 1)
        {
            value /= Step;
            unitIndex++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {Units[unitIndex]}");
    }
}
