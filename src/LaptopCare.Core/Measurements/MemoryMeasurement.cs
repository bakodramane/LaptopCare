namespace LaptopCare.Core.Measurements;

/// <summary>
/// Read-only physical memory measurement. Used memory is total minus available.
/// </summary>
public sealed record MemoryMeasurement(long? TotalBytes = null, long? AvailableBytes = null)
{
    public bool HasKnownMemory =>
        TotalBytes is { } total && total > 0 &&
        AvailableBytes is { } available && available >= 0;

    /// <summary>
    /// Used physical memory is defined as total minus available. Invalid totals or
    /// missing values produce null (unknown).
    /// </summary>
    public long? UsedBytes
    {
        get
        {
            if (TotalBytes is not { } total || total <= 0 || AvailableBytes is not { } available || available < 0)
            {
                return null;
            }

            return Math.Clamp(total - available, 0, total);
        }
    }
}
