using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

namespace LaptopCare.Application.Models;

public sealed record DashboardSnapshot(
    DateTimeOffset RefreshedAtUtc,
    ProviderResult<IReadOnlyList<DriveMeasurement>> Drives,
    ProviderResult<MemoryMeasurement> Memory,
    TimeSpan Duration)
{
    public bool HasIssues =>
        Drives.State != ProviderState.Available || Memory.State != ProviderState.Available;

    public bool WasCancelled =>
        Drives.State == ProviderState.Cancelled || Memory.State == ProviderState.Cancelled;
}

public sealed class RefreshInProgressException : Exception
{
    public RefreshInProgressException()
        : base("A Quick Scan is already running.")
    {
    }
}
