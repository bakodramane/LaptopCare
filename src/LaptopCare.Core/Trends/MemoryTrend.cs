namespace LaptopCare.Core.Trends;

public sealed record MemorySample(DateTimeOffset Timestamp, long AvailableBytes, long TotalBytes);

/// <summary>
/// Bounded in-memory trend of available physical memory. Invalid samples are ignored.
/// </summary>
public sealed class MemoryTrend
{
    public const int DefaultCapacity = 30;
    private readonly Queue<MemorySample> _samples = new();
    private readonly int _capacity;

    public MemoryTrend(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    public int Capacity => _capacity;

    public int Count => _samples.Count;

    public bool TryAdd(DateTimeOffset timestamp, long? availableBytes, long? totalBytes)
    {
        if (totalBytes is not { } total || total <= 0 || availableBytes is not { } available || available < 0)
        {
            return false;
        }

        _samples.Enqueue(new MemorySample(timestamp, Math.Min(available, total), total));
        while (_samples.Count > _capacity)
        {
            _samples.Dequeue();
        }

        return true;
    }

    /// <summary>Samples ordered oldest to newest.</summary>
    public IReadOnlyList<MemorySample> Snapshot() => _samples.ToArray();

    public void Clear() => _samples.Clear();
}
