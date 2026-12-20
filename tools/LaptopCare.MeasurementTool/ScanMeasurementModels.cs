namespace LaptopCare.MeasurementTool;

public static class ScanMeasurementKinds
{
    public const string ReportKind = "folder-scan-measurement";
    public const string FullScan = "full-scan";
    public const string Cancellation = "cancellation";
    public const string CompletedOutcome = "Completed";
    public const string FailedOutcome = "Failed";

    public const string FailureStageSetup = "Setup";
    public const string FailureStageFixture = "Fixture";
    public const string FailureStageFullScan = "FullScan";
    public const string FailureStageCancellation = "Cancellation";
    public const string FailureStageCleanup = "Cleanup";

    public const string FailureKindInvalidOptions = "InvalidOptions";
    public const string FailureKindPrivilegeContextMissing = "PrivilegeContextMissing";
    public const string FailureKindEnvironmentProbeFailed = "EnvironmentProbeFailed";
    public const string FailureKindFixtureCreationFailed = "FixtureCreationFailed";
    public const string FailureKindFixtureCleanupFailed = "FixtureCleanupFailed";
    public const string FailureKindScanTimeout = "ScanTimeout";
    public const string FailureKindCancellationTimeout = "CancellationTimeout";
    public const string FailureKindCancellationTooLate = "CancellationTooLate";
    public const string FailureKindCancellationDidNotInterruptWork = "CancellationDidNotInterruptWork";
    public const string FailureKindUnexpectedScanResult = "UnexpectedScanResult";
    public const string FailureKindScopeRejected = "ScopeRejected";
    public const string FailureKindUnexpectedCancellation = "UnexpectedCancellation";
    public const string FailureKindIncompleteScan = "IncompleteScan";
    public const string FailureKindEmptyScan = "EmptyScan";
    public const string FailureKindExpectedResultMismatch = "ExpectedResultMismatch";
    public const string FailureKindInvalidMeasurement = "InvalidMeasurement";
    public const string FailureKindResourcesNotReleased = "ResourcesNotReleased";
    public const string FailureKindUnexpectedScanError = "UnexpectedScanError";
}

public sealed record ScanApplicationInfo
{
    public string Name { get; init; } = "LaptopCare";
    public string Version { get; init; } = "Unknown";
    public string SourceCommit { get; init; } = "Unknown";
    public string MeasurementScope { get; init; } = "service-level-folder-scan";
    public string ScopeDescription { get; init; } =
        "Production StorageAnalysisService and WindowsStorageFileSystem in an isolated console benchmark " +
        "process on a synthetic fixture. This is service-level measurement, not packaged-app GUI performance.";
    public string RuntimeVersion { get; init; } = "Unknown";
    public string ScanServiceAssemblyVersion { get; init; } = "Unknown";
}

public sealed record ScanFixtureInfo
{
    public int Seed { get; init; }
    public int GroupCount { get; init; }
    public int LeafDirectoriesPerGroup { get; init; }
    public int FilesPerLeafDirectory { get; init; }
    public int RootFileCount { get; init; }
    public int FileCount { get; init; }
    public int DirectoryCount { get; init; }
    public long TotalLogicalBytes { get; init; }
    public long MinimumFileBytes { get; init; }
    public long MaximumFileBytes { get; init; }
    public int MaximumDepth { get; init; }
    public int MaximumAllowedFileCount { get; init; }
    public int MaximumAllowedDirectoryCount { get; init; }
    public long MaximumAllowedLogicalBytes { get; init; }
}

public sealed record ScanSample
{
    public int SampleIndex { get; init; }
    public string SampleKind { get; init; } = string.Empty;
    public string StartedUtc { get; init; } = string.Empty;
    public string Outcome { get; init; } = ScanMeasurementKinds.CompletedOutcome;
    public string? FailureStage { get; init; }
    public string? FailureKind { get; init; }
    public double? ScanMilliseconds { get; init; }
    public long? BaselinePrivateMemoryBytes { get; init; }
    public long? PeakPrivateMemoryBytes { get; init; }
    public int? MemorySampleCount { get; init; }
    public int? FilesScanned { get; init; }
    public int? DirectoriesScanned { get; init; }
    public long? LogicalBytes { get; init; }
    public int? SkippedTotalCount { get; init; }
    public string? ResultOutcome { get; init; }
    public bool? ScanGateReleased { get; init; }
    public bool CancellationRequested { get; init; }
    public bool ProgressObservedBeforeCancel { get; init; }
    public bool ScanWasActiveAtCancellation { get; init; }
    public double? CancellationLatencyMilliseconds { get; init; }
}

public sealed record ScanMethodologyInfo
{
    public string MeasurementScope { get; init; } = string.Empty;
    public string FixtureGeneration { get; init; } = string.Empty;
    public string ScopeValidation { get; init; } = string.Empty;
    public string ExpectedResultVerification { get; init; } = string.Empty;
    public string ScanTiming { get; init; } = string.Empty;
    public string MemorySampling { get; init; } = string.Empty;
    public string CancellationTiming { get; init; } = string.Empty;
    public string CacheState { get; init; } = string.Empty;
    public string FailurePolicy { get; init; } = string.Empty;
    public int RequestedFullScanSamples { get; init; }
    public int RequestedCancellationSamples { get; init; }
    public int MemorySampleIntervalMilliseconds { get; init; }
    public int ScanTimeoutMilliseconds { get; init; }
    public int CancellationTimeoutMilliseconds { get; init; }
    public int MaxConcurrency { get; init; }
}

public sealed record ScanPerformanceObservations
{
    public bool AcceptanceGate { get; init; }
    public string Note { get; init; } = string.Empty;
    public bool RunnerIsDocumentedTargetConfiguration { get; init; }
}

public sealed record ScanSummaryResult
{
    public bool Passed { get; init; }
    public string? FailureCode { get; init; }
    public IReadOnlyList<string> FailureDetails { get; init; } = [];
    public MetricSummary? FullScanMilliseconds { get; init; }
    public MetricSummary? FullScanPeakPrivateMemoryBytes { get; init; }
    public MetricSummary? CancellationLatencyMilliseconds { get; init; }
    public MetricSummary? CancellationPeakPrivateMemoryBytes { get; init; }
}

public sealed record ScanMeasurementReport
{
    public int SchemaVersion { get; init; } = 1;
    public string Kind { get; init; } = ScanMeasurementKinds.ReportKind;
    public string MeasurementStatus { get; init; } = "Failed";
    public string? FailureCode { get; init; }
    public IReadOnlyList<string> FailureDetails { get; init; } = [];
    public ScanApplicationInfo Application { get; init; } = new();
    public EnvironmentInfo Environment { get; init; } = new();
    public ScanFixtureInfo Fixture { get; init; } = new();
    public ScanMethodologyInfo Methodology { get; init; } = new();
    public bool FixtureCleanupVerified { get; init; }
    public IReadOnlyList<ScanSample> Samples { get; init; } = [];
    public ScanSummaryResult Summary { get; init; } = new();
    public ScanPerformanceObservations Observations { get; init; } = new();
}

public sealed class ScanMeasurementFailureException : Exception
{
    public ScanMeasurementFailureException(string code)
        : base(code)
    {
        Code = code;
    }

    public string Code { get; }
}
