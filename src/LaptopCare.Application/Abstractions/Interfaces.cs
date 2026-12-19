using LaptopCare.Application.Models;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;
using LaptopCare.Core.Measurements;

namespace LaptopCare.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public interface IDriveInfoProvider
{
    Task<IReadOnlyList<DriveMeasurement>> GetDrivesAsync(CancellationToken cancellationToken);
}

public interface IMemoryInfoProvider
{
    Task<MemoryMeasurement> GetMemoryAsync(CancellationToken cancellationToken);
}

public interface IProcessUsageProvider
{
    Task<IReadOnlyList<ProcessUsage>> GetTopProcessesAsync(int maximumCount, CancellationToken cancellationToken);
}

/// <summary>
/// Launch boundary. Implementations accept only a fixed <see cref="LaunchTarget"/>.
/// </summary>
public interface IPlatformLauncher
{
    Task<LaunchResult> LaunchAsync(LaunchTarget target, CancellationToken cancellationToken);
}

public interface IActivityStore
{
    Task<IReadOnlyList<ActivityRecord>> LoadAsync(CancellationToken cancellationToken);

    Task AppendAsync(ActivityRecord record, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ActivityRecord>> ApplyRetentionAsync(
        int? retentionDays,
        CancellationToken cancellationToken);
}

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
}

/// <summary>
/// Expected failure reported by a measurement provider with a structured category.
/// </summary>
public sealed class ProviderException : Exception
{
    public ProviderException(ErrorCategory category, string code)
        : base(code)
    {
        Category = category;
        Code = code;
    }

    public ErrorCategory Category { get; }

    public string Code { get; }
}
