namespace LaptopCare.MeasurementTool;

public static class MeasurementKinds
{
    public const string ReportKind = "startup-idle-measurement";
    public const string FirstMeasuredLaunch = "first-measured";
    public const string RepeatLaunch = "repeat";
    public const string CompletedOutcome = "Completed";
    public const string FailedOutcome = "Failed";

    public const string FailureStageStartup = "Startup";
    public const string FailureStageSettling = "Settling";
    public const string FailureStageIdle = "Idle";
    public const string FailureStageShutdown = "Shutdown";

    public const string FailureKindStartupTimeout = "StartupTimeout";
    public const string FailureKindProcessExitedBeforeReadiness = "ProcessExitedBeforeReadiness";
    public const string FailureKindProcessExitedAfterReadiness = "ProcessExitedAfterReadiness";
    public const string FailureKindProcessExitedDuringSettling = "ProcessExitedDuringSettling";
    public const string FailureKindProcessExitedDuringIdle = "ProcessExitedDuringIdle";
    public const string FailureKindInvalidMeasurement = "InvalidMeasurement";
    public const string FailureKindCloseRequestFailed = "CloseRequestFailed";
    public const string FailureKindCloseTimeout = "CloseTimeout";
    public const string FailureKindNonZeroExit = "NonZeroExit";
    public const string FailureKindProcessStartFailed = "ProcessStartFailed";
    public const string FailureKindUnexpectedProcessError = "UnexpectedProcessError";
}

public sealed record StartupIdleSample
{
    public int SampleIndex { get; init; }
    public string LaunchKind { get; init; } = string.Empty;
    public string StartedUtc { get; init; } = string.Empty;
    public string Outcome { get; init; } = MeasurementKinds.CompletedOutcome;
    public string? FailureStage { get; init; }
    public string? FailureKind { get; init; }
    public int? ExitCode { get; init; }
    public double? StartupMilliseconds { get; init; }
    public long? SettledPrivateMemoryBytes { get; init; }
    public long? EndIdlePrivateMemoryBytes { get; init; }
    public double? AverageIdleCpuPercent { get; init; }
    public long? IdleWindowMilliseconds { get; init; }
}

public sealed record MetricSummary
{
    public int Count { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double Mean { get; init; }
    public double Median { get; init; }
    public double StandardDeviation { get; init; }
}

public sealed record MeasurementSummaryResult
{
    public bool Passed { get; init; }
    public string? FailureCode { get; init; }
    public IReadOnlyList<string> FailureDetails { get; init; } = [];
    public MetricSummary? StartupMilliseconds { get; init; }
    public double? FirstMeasuredStartupMilliseconds { get; init; }
    public MetricSummary? RepeatStartupMilliseconds { get; init; }
    public MetricSummary? SettledPrivateMemoryBytes { get; init; }
    public MetricSummary? AverageIdleCpuPercent { get; init; }
}

public sealed record ApplicationInfo
{
    public string Name { get; init; } = "Unknown";
    public string Version { get; init; } = "Unknown";
    public string SourceCommit { get; init; } = "Unknown";
    public string TargetRid { get; init; } = "Unknown";
    public string Configuration { get; init; } = "Unknown";
    public string SdkVersion { get; init; } = "Unknown";
    public string SigningStatus { get; init; } = "Unknown";
    public string BuildKind { get; init; } = "Unknown";
    public string RuntimeMicrosoftNetCoreApp { get; init; } = "Unknown";
    public string RuntimeMicrosoftWindowsDesktopApp { get; init; } = "Unknown";
}

public sealed record EnvironmentInfo
{
    public string OsVersion { get; init; } = "Unknown";
    public string OsArchitecture { get; init; } = "Unknown";
    public string ProcessArchitecture { get; init; } = "Unknown";
    public string RuntimeVersion { get; init; } = "Unknown";
    public int LogicalProcessorCount { get; init; }
    public long? TotalPhysicalMemoryBytes { get; init; }
    public long? AvailablePhysicalMemoryBytesAtStart { get; init; }
    public long? AvailablePhysicalMemoryBytesAtEnd { get; init; }
    public string PrivilegeContext { get; init; } = "Unknown";
    public bool AdministratorRoleInToken { get; init; }
    public bool TokenElevated { get; init; }
    public bool InteractiveSession { get; init; }
}

public sealed record MethodologyInfo
{
    public string ReadinessDefinition { get; init; } = string.Empty;
    public string StartupTimingDefinition { get; init; } = string.Empty;
    public string CacheState { get; init; } = string.Empty;
    public string IdleMemoryDefinition { get; init; } = string.Empty;
    public string IdleCpuDefinition { get; init; } = string.Empty;
    public string ShutdownDefinition { get; init; } = string.Empty;
    public string FailurePolicy { get; init; } = string.Empty;
    public int RequestedSampleCount { get; init; }
    public int SettlingIntervalMilliseconds { get; init; }
    public int IdleIntervalMilliseconds { get; init; }
    public int StartupTimeoutMilliseconds { get; init; }
    public int CloseTimeoutMilliseconds { get; init; }
}

public sealed record RoadmapTargets
{
    public double UsableDashboardMilliseconds { get; init; } = 2000;
    public double IdlePrivateMemoryMiB { get; init; } = 120;
    public double AverageIdleCpuPercent { get; init; } = 1.0;
    public IReadOnlyList<int> DocumentedConfigurationsGiB { get; init; } = [8, 32];
}

public sealed record TargetComparison
{
    public double? ObservedMedian { get; init; }
    public double? RoadmapTarget { get; init; }
    public string Comparison { get; init; } = "notMeasured";
    public bool? WithinTarget { get; init; }
}

public sealed record TargetComparisons
{
    public TargetComparison StartupMilliseconds { get; init; } = new();
    public TargetComparison SettledPrivateMemoryMiB { get; init; } = new();
    public TargetComparison AverageIdleCpuPercent { get; init; } = new();
}

public sealed record PerformanceObservations
{
    public bool AcceptanceGate { get; init; }
    public string Note { get; init; } = string.Empty;
    public RoadmapTargets RoadmapTargets { get; init; } = new();
    public bool RunnerIsDocumentedTargetConfiguration { get; init; }
    public TargetComparisons Comparisons { get; init; } = new();
}

public sealed record MeasurementReport
{
    public int SchemaVersion { get; init; } = 1;
    public string Kind { get; init; } = MeasurementKinds.ReportKind;
    public string MeasurementStatus { get; init; } = "Failed";
    public string? FailureCode { get; init; }
    public IReadOnlyList<string> FailureDetails { get; init; } = [];
    public ApplicationInfo Application { get; init; } = new();
    public EnvironmentInfo Environment { get; init; } = new();
    public MethodologyInfo Methodology { get; init; } = new();
    public IReadOnlyList<StartupIdleSample> Samples { get; init; } = [];
    public MeasurementSummaryResult Summary { get; init; } = new();
    public PerformanceObservations PerformanceObservations { get; init; } = new();
}

public sealed class MeasurementFailureException : Exception
{
    public MeasurementFailureException(string code)
        : base(code)
    {
        Code = code;
    }

    public string Code { get; }
}
