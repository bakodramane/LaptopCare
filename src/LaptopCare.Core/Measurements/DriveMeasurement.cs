namespace LaptopCare.Core.Measurements;

/// <summary>
/// Read-only capacity measurement for one fixed drive. Unknown values are null,
/// never guessed from other drives.
/// </summary>
public sealed record DriveMeasurement(
    string Name,
    string? VolumeLabel = null,
    string? FileSystem = null,
    long? TotalBytes = null,
    long? FreeBytes = null)
{
    public bool HasKnownCapacity =>
        TotalBytes is { } total && total > 0 &&
        FreeBytes is { } free && free >= 0;

    /// <summary>
    /// Used bytes are defined as total minus free. Invalid totals or missing values
    /// produce null (unknown).
    /// </summary>
    public long? UsedBytes
    {
        get
        {
            if (TotalBytes is not { } total || total <= 0 || FreeBytes is not { } free || free < 0)
            {
                return null;
            }

            return Math.Clamp(total - free, 0, total);
        }
    }
}
