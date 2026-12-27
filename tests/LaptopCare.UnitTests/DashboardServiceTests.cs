using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Application.Abstractions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class DashboardServiceTests
{
    [Fact]
    public async Task QuickScan_ReturnsRealProviderValuesAndTimestamp()
    {
        var clock = new FakeClock();
        var drives = new FakeDriveInfoProvider();
        var memory = new FakeMemoryInfoProvider();
        var service = new DashboardService(clock, drives, memory);

        var snapshot = await service.QuickScanAsync(CancellationToken.None);

        Assert.Equal(ProviderState.Available, snapshot.Drives.State);
        Assert.Equal(ProviderState.Available, snapshot.Memory.State);
        Assert.Equal(clock.UtcNow, snapshot.RefreshedAtUtc);
        Assert.Single(snapshot.Drives.Value!);
        Assert.Equal(16L * 1024 * 1024 * 1024, snapshot.Memory.Value!.TotalBytes);
        Assert.Equal(8L * 1024 * 1024 * 1024, snapshot.Memory.Value!.UsedBytes);
        Assert.False(snapshot.HasIssues);
        Assert.False(snapshot.WasCancelled);
        Assert.False(service.IsRefreshing);
    }

    [Fact]
    public async Task QuickScan_DriveFailureDoesNotHideMemory()
    {
        var drives = new FakeDriveInfoProvider
        {
            Handler = _ => throw new IOException("simulated"),
        };
        var memory = new FakeMemoryInfoProvider();
        var service = new DashboardService(new FakeClock(), drives, memory);

        var snapshot = await service.QuickScanAsync(CancellationToken.None);

        Assert.Equal(ProviderState.Failed, snapshot.Drives.State);
        Assert.Null(snapshot.Drives.Value);
        Assert.Equal(ErrorCategory.ProviderFailed, snapshot.Drives.Error!.Category);
        Assert.Equal(ProviderState.Available, snapshot.Memory.State);
        Assert.NotNull(snapshot.Memory.Value);
        Assert.True(snapshot.HasIssues);
    }

    [Fact]
    public async Task QuickScan_MemoryFailureDoesNotHideDrives()
    {
        var drives = new FakeDriveInfoProvider();
        var memory = new FakeMemoryInfoProvider
        {
            Handler = _ => throw new ProviderException(ErrorCategory.Unavailable, "Error.ProviderUnavailable"),
        };
        var service = new DashboardService(new FakeClock(), drives, memory);

        var snapshot = await service.QuickScanAsync(CancellationToken.None);

        Assert.Equal(ProviderState.Available, snapshot.Drives.State);
        Assert.Equal(ProviderState.Unavailable, snapshot.Memory.State);
        Assert.Equal(ErrorCategory.Unavailable, snapshot.Memory.Error!.Category);
        Assert.Equal("Error.ProviderUnavailable", snapshot.Memory.Error!.Code);
    }

    [Fact]
    public async Task QuickScan_NullMeasurementIsUnavailableNotZero()
    {
        var drives = new FakeDriveInfoProvider
        {
            Handler = _ => Task.FromResult<IReadOnlyList<DriveMeasurement>>([]),
        };
        var memory = new FakeMemoryInfoProvider
        {
            Handler = _ => Task.FromResult<MemoryMeasurement>(null!),
        };
        var service = new DashboardService(new FakeClock(), drives, memory);

        var snapshot = await service.QuickScanAsync(CancellationToken.None);

        Assert.Equal(ProviderState.Available, snapshot.Drives.State);
        Assert.Empty(snapshot.Drives.Value!);
        Assert.Equal(ProviderState.Unavailable, snapshot.Memory.State);
        Assert.Null(snapshot.Memory.Value);
    }

    [Fact]
    public async Task QuickScan_PreCancelledTokenReturnsCancelledWithoutCallingProviders()
    {
        var drives = new FakeDriveInfoProvider();
        var memory = new FakeMemoryInfoProvider();
        var service = new DashboardService(new FakeClock(), drives, memory);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var snapshot = await service.QuickScanAsync(cts.Token);

        Assert.Equal(ProviderState.Cancelled, snapshot.Drives.State);
        Assert.Equal(ProviderState.Cancelled, snapshot.Memory.State);
        Assert.True(snapshot.WasCancelled);
        Assert.Equal(0, drives.CallCount);
        Assert.Equal(0, memory.CallCount);
        Assert.False(service.IsRefreshing);
    }

    [Fact]
    public async Task QuickScan_IndependentMemoryCancellationPreservesDrives()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var memory = new FakeMemoryInfoProvider
        {
            Handler = async _ =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cts.Token);
                return new MemoryMeasurement(1, 1);
            },
        };
        var drives = new FakeDriveInfoProvider();
        var service = new DashboardService(new FakeClock(), drives, memory);

        var scanTask = service.QuickScanAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();
        var snapshot = await scanTask;

        Assert.Equal(ProviderState.Available, snapshot.Drives.State);
        Assert.Equal(ProviderState.Cancelled, snapshot.Memory.State);
        Assert.True(snapshot.WasCancelled);
    }

    [Fact]
    public async Task QuickScan_CallerCancellationReachesBothActiveProviders()
    {
        using var cts = new CancellationTokenSource();
        var drivesStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var memoryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drives = new FakeDriveInfoProvider
        {
            Handler = async token =>
            {
                drivesStarted.SetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), token);
                return [];
            },
        };
        var memory = new FakeMemoryInfoProvider
        {
            Handler = async token =>
            {
                memoryStarted.SetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), token);
                return new MemoryMeasurement(100, 50);
            },
        };

        var service = new DashboardService(new FakeClock(), drives, memory);
        var scan = service.QuickScanAsync(cts.Token);
        try
        {
            await Task.WhenAll(drivesStarted.Task, memoryStarted.Task).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            cts.Cancel();
        }

        var snapshot = await scan.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ProviderState.Cancelled, snapshot.Drives.State);
        Assert.Equal(ProviderState.Cancelled, snapshot.Memory.State);
        Assert.False(service.IsRefreshing);
    }

    [Fact]
    public async Task QuickScan_RejectsOverlappingRefresh()
    {
        var released = new TaskCompletionSource<MemoryMeasurement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var memory = new FakeMemoryInfoProvider
        {
            Handler = _ => released.Task,
        };
        var drives = new FakeDriveInfoProvider();
        var service = new DashboardService(new FakeClock(), drives, memory);

        var first = service.QuickScanAsync(CancellationToken.None);
        Assert.True(service.IsRefreshing);

        await Assert.ThrowsAsync<RefreshInProgressException>(() => service.QuickScanAsync(CancellationToken.None));

        released.SetResult(new MemoryMeasurement(100, 50));
        var snapshot = await first;
        Assert.Equal(1, drives.CallCount);

        Assert.Equal(ProviderState.Available, snapshot.Memory.State);
        Assert.False(service.IsRefreshing);

        // A later refresh is allowed again.
        var second = await service.QuickScanAsync(CancellationToken.None);
        Assert.Equal(ProviderState.Available, second.Drives.State);
    }

    [Fact]
    public async Task QuickScan_StartsMemoryDuringBlockingDriveEnumeration()
    {
        using var memoryStarted = new ManualResetEventSlim();
        var drives = new FakeDriveInfoProvider
        {
            Handler = _ => memoryStarted.Wait(TimeSpan.FromSeconds(5))
                ? Task.FromResult<IReadOnlyList<DriveMeasurement>>([])
                : throw new TimeoutException("Memory did not start while drive enumeration was blocked."),
        };
        var memory = new FakeMemoryInfoProvider
        {
            Handler = _ =>
            {
                memoryStarted.Set();
                return Task.FromResult(new MemoryMeasurement(100, 50));
            },
        };

        var snapshot = await new DashboardService(new FakeClock(), drives, memory).QuickScanAsync(CancellationToken.None);

        Assert.Equal(ProviderState.Available, snapshot.Drives.State);
        Assert.Equal(ProviderState.Available, snapshot.Memory.State);
    }

    [Fact]
    public async Task QuickScan_DiscardsLateResultAndHoldsGateUntilCancelledReaderReturns()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var memory = new FakeMemoryInfoProvider
        {
            Handler = async _ =>
            {
                started.TrySetResult();
                await release.Task;
                return new MemoryMeasurement(100, 50);
            },
        };
        var service = new DashboardService(new FakeClock(), new FakeDriveInfoProvider(), memory);
        var scan = service.QuickScanAsync(cts.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cts.Cancel();
            Assert.True(service.IsRefreshing);
            await Assert.ThrowsAsync<RefreshInProgressException>(() => service.QuickScanAsync(CancellationToken.None));
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal(ProviderState.Cancelled, (await scan).Memory.State);
        Assert.Equal(ProviderState.Available, (await service.QuickScanAsync(CancellationToken.None)).Memory.State);
    }

    [Fact]
    public void ProviderResults_KeepStatesDistinct()
    {
        var available = ProviderResult<string>.Available("value");
        var unavailable = ProviderResult<string>.Unavailable(ProviderError.Unavailable());
        var failed = ProviderResult<string>.Failed(ProviderError.Failed());
        var cancelled = ProviderResult<string>.Cancelled();

        Assert.True(available.IsAvailable);
        Assert.False(unavailable.IsAvailable);
        Assert.False(failed.IsAvailable);
        Assert.False(cancelled.IsAvailable);
        Assert.Null(unavailable.Value);
        Assert.Null(failed.Value);
        Assert.Null(cancelled.Value);
        Assert.Equal(ProviderState.Cancelled, cancelled.State);
        Assert.Equal(ErrorCategory.Cancelled, cancelled.Error!.Category);
    }
}
