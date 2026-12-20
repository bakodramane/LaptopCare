using System.Diagnostics;

namespace LaptopCare.MeasurementTool;

public sealed record PeakMemorySamplingResult(
    long BaselinePrivateMemoryBytes,
    long PeakPrivateMemoryBytes,
    int SampleCount,
    int IntervalMilliseconds,
    bool ReaderFailed);

/// <summary>
/// Samples private process memory on a background thread at a fixed interval.
/// This is a sampled peak, not an OS-maintained true peak, so short spikes can be missed.
/// </summary>
public sealed class PeakMemorySampler : IDisposable
{
    private readonly Func<long> _readPrivateMemoryBytes;
    private readonly int _intervalMilliseconds;
    private readonly ManualResetEventSlim _stop = new(false);
    private Thread? _thread;
    private long _baseline;
    private long _peak;
    private long _sampleCount;
    private int _readerFailed;
    private bool _started;

    public PeakMemorySampler(Func<long> readPrivateMemoryBytes, int intervalMilliseconds)
    {
        ArgumentNullException.ThrowIfNull(readPrivateMemoryBytes);
        if (intervalMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalMilliseconds));
        }

        _readPrivateMemoryBytes = readPrivateMemoryBytes;
        _intervalMilliseconds = intervalMilliseconds;
    }

    public PeakMemorySamplingResult Start()
    {
        if (_started)
        {
            throw new InvalidOperationException("The sampler is already started.");
        }

        _started = true;
        var baseline = ReadOne();
        if (baseline < 0)
        {
            Interlocked.Exchange(ref _readerFailed, 1);
            baseline = 0;
        }

        Interlocked.Exchange(ref _baseline, baseline);
        Interlocked.Exchange(ref _peak, baseline);
        Interlocked.Exchange(ref _sampleCount, 1);
        _thread = new Thread(SampleLoop)
        {
            IsBackground = true,
            Name = "LaptopCare.ScanMeasurement.MemorySampler"
        };
        _thread.Start();
        return new PeakMemorySamplingResult(baseline, baseline, 1, _intervalMilliseconds, false);
    }

    public PeakMemorySamplingResult Stop()
    {
        if (!_started)
        {
            throw new InvalidOperationException("The sampler was not started.");
        }

        _stop.Set();
        _thread?.Join();
        _thread = null;
        var final = ReadOne();
        if (final < 0)
        {
            Interlocked.Exchange(ref _readerFailed, 1);
        }
        else
        {
            UpdatePeak(final);
            Interlocked.Increment(ref _sampleCount);
        }

        return new PeakMemorySamplingResult(
            BaselinePrivateMemoryBytes: Math.Max(0, Interlocked.Read(ref _baseline)),
            PeakPrivateMemoryBytes: Math.Max(0, _peak),
            SampleCount: (int)Math.Min(int.MaxValue, Interlocked.Read(ref _sampleCount)),
            IntervalMilliseconds: _intervalMilliseconds,
            ReaderFailed: Volatile.Read(ref _readerFailed) != 0);
    }

    public void Dispose() => _stop.Dispose();

    private void SampleLoop()
    {
        while (!_stop.Wait(_intervalMilliseconds))
        {
            var value = ReadOne();
            if (value < 0)
            {
                Interlocked.Exchange(ref _readerFailed, 1);
                continue;
            }

            UpdatePeak(value);
            Interlocked.Increment(ref _sampleCount);
        }
    }

    private long ReadOne()
    {
        try
        {
            var value = _readPrivateMemoryBytes();
            return value > 0 ? value : -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private void UpdatePeak(long value)
    {
        while (true)
        {
            var observed = Interlocked.Read(ref _peak);
            if (value <= observed)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _peak, value, observed) == observed)
            {
                return;
            }
        }
    }
}

public sealed class CurrentProcessMemoryReader : IDisposable
{
    private readonly Process _process = Process.GetCurrentProcess();

    public long Read()
    {
        _process.Refresh();
        return _process.PrivateMemorySize64;
    }

    public void Dispose() => _process.Dispose();
}
