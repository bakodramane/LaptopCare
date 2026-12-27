using System.Diagnostics;
using LaptopCare.Application.Abstractions;
using LaptopCare.Application.Models;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

namespace LaptopCare.Application.Services;

/// <summary>
/// Read-only Quick Scan orchestration. Runs drive and memory providers concurrently
/// with error isolation, supports cancellation and rejects overlapping refreshes.
/// </summary>
public sealed class DashboardService
{
    private readonly IClock _clock;
    private readonly IDriveInfoProvider _drives;
    private readonly IMemoryInfoProvider _memory;
    private int _refreshing;

    public DashboardService(IClock clock, IDriveInfoProvider drives, IMemoryInfoProvider memory)
    {
        _clock = clock;
        _drives = drives;
        _memory = memory;
    }

    public bool IsRefreshing => Volatile.Read(ref _refreshing) == 1;

    /// <exception cref="RefreshInProgressException">A scan is already running.</exception>
    public async Task<DashboardSnapshot> QuickScanAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0)
        {
            throw new RefreshInProgressException();
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            var drivesTask = RunProviderAsync(_drives.GetDrivesAsync, cancellationToken);
            var memoryTask = RunProviderAsync(_memory.GetMemoryAsync, cancellationToken);

            await Task.WhenAll(drivesTask, memoryTask).ConfigureAwait(false);

            var elapsed = Stopwatch.GetElapsedTime(started);
            return new DashboardSnapshot(
                _clock.UtcNow,
                await drivesTask.ConfigureAwait(false),
                await memoryTask.ConfigureAwait(false),
                elapsed);
        }
        finally
        {
            Volatile.Write(ref _refreshing, 0);
        }
    }

    private static async Task<ProviderResult<T>> RunProviderAsync<T>(
        Func<CancellationToken, Task<T>> provider,
        CancellationToken cancellationToken)
        where T : class
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ProviderResult<T>.Cancelled();
        }

        try
        {
            // Both Windows providers can perform all their work before returning a Task.
            // Keep the refresh gate until both workers have actually returned.
            T? value = await Task.Run(() => provider(cancellationToken), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return value is null
                ? ProviderResult<T>.Unavailable(ProviderError.Unavailable())
                : ProviderResult<T>.Available(value);
        }
        catch (OperationCanceledException)
        {
            return ProviderResult<T>.Cancelled();
        }
        catch (ProviderException ex)
        {
            var error = new ProviderError(ex.Category, ex.Code);
            return ex.Category == ErrorCategory.Unavailable
                ? ProviderResult<T>.Unavailable(error)
                : ProviderResult<T>.Failed(error);
        }
        catch (Exception)
        {
            return ProviderResult<T>.Failed(ProviderError.Failed());
        }
    }
}
