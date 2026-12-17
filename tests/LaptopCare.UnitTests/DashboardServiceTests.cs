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
    public async Task QuickScan_CancellationDuringScanIsReportedAsCancelled()
    {
        using var cts = new CancellationTokenSource();
        var memory = new FakeMemoryInfoProvider
        {
            Handler = async token =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(true);
                return new MemoryMeasurement(1, 1);
            },
        };
        var drives = new FakeDriveInfoProvider();
        var service = new DashboardService(new FakeClock(), drives, memory);

        var scanTask = service.QuickScanAsync(cts.Token);
        cts.Cancel();
        var snapshot = await scanTask;

        Assert.Equal(ProviderState.Available, snapshot.Drives.State);
        Assert.Equal(ProviderState.Cancelled, snapshot.Memory.State);
        Assert.True(snapshot.WasCancelled);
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
        Assert.Equal(1, drives.CallCount);

        released.SetResult(new MemoryMeasurement(100, 50));
        var snapshot = await first;

        Assert.Equal(ProviderState.Available, snapshot.Memory.State);
        Assert.False(service.IsRefreshing);

        // A later refresh is allowed again.
        var second = await service.QuickScanAsync(CancellationToken.None);
        Assert.Equal(ProviderState.Available, second.Drives.State);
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
