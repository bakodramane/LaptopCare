using System.Text.Json;
using LaptopCare.Application.Services;
using LaptopCare.Core.Storage;
using LaptopCare.MeasurementTool;
using LaptopCare.UnitTests.Fakes;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class ScanMeasurementTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string FixtureRoot = "C:\\Scope";
    private static readonly ScanFixtureInfo Fixture = ScanFixturePlan.Create(
        seed: 42,
        groupCount: 1,
        leafDirectoriesPerGroup: 1,
        filesPerLeafDirectory: 2,
        rootFileCount: 1).Info;

    [Fact]
    public void FixturePlan_IsDeterministicBoundedAndSafe()
    {
        var plan = ScanFixturePlan.Default;
        var second = ScanFixturePlan.Default.WithSeed(ScanFixturePlan.DefaultSeed);

        Assert.Equal(plan.FileCount, second.FileCount);
        Assert.Equal(plan.DirectoryCount, second.DirectoryCount);
        Assert.Equal(plan.TotalLogicalBytes, second.TotalLogicalBytes);
        Assert.Equal(plan.Items.Select(item => item.RelativePath), second.Items.Select(item => item.RelativePath));
        Assert.Equal(plan.Items.Select(item => item.SizeBytes), second.Items.Select(item => item.SizeBytes));

        Assert.Equal(6020, plan.FileCount);
        Assert.Equal(129, plan.DirectoryCount);
        Assert.Equal(2, plan.MaximumDepth);
        Assert.InRange(plan.TotalLogicalBytes, 1, ScanFixturePlan.MaximumAllowedLogicalBytes);
        Assert.Equal(plan.FileCount, plan.Items.Count(item => !item.IsDirectory));
        Assert.Equal(plan.DirectoryCount - 1, plan.Items.Count(item => item.IsDirectory));
        Assert.Equal(plan.TotalLogicalBytes, plan.Items.Where(item => !item.IsDirectory).Sum(item => item.SizeBytes));
        Assert.Equal(plan.Items.Count, plan.Items.Select(item => item.RelativePath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(plan.Items, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.RelativePath));
            Assert.DoesNotContain("..", item.RelativePath, StringComparison.Ordinal);
            Assert.DoesNotContain(":", item.RelativePath, StringComparison.Ordinal);
            Assert.False(item.RelativePath.StartsWith('\\'));
            if (!item.IsDirectory)
            {
                Assert.InRange(item.SizeBytes, ScanFixturePlan.MinimumFileBytes, ScanFixturePlan.MaximumFileBytes);
            }
        });
        Assert.NotEqual(plan.TotalLogicalBytes, plan.WithSeed(plan.Seed + 1).TotalLogicalBytes);
        Assert.Equal(plan.FileCount, plan.Info.FileCount);
        Assert.Equal(plan.DirectoryCount, plan.Info.DirectoryCount);
        Assert.Equal(plan.TotalLogicalBytes, plan.Info.TotalLogicalBytes);
    }

    [Fact]
    public void FixturePlan_RejectsLayoutsOutsideResourceLimits()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ScanFixturePlan.Create(1, 0, 1, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScanFixturePlan.Create(1, 1, 1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScanFixturePlan.Create(1, 64, 64, 500, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScanFixturePlan.Create(1, 1, 1, 1, 1001));
    }

    [Fact]
    public void Summary_ComputesIndividualAndSummaryStatistics()
    {
        var samples = new[]
        {
            FullSample(1, scanMs: 100, peakMemory: 2000),
            FullSample(2, scanMs: 300, peakMemory: 4000),
            CancellationSample(3, latencyMs: 10, peakMemory: 1500),
            CancellationSample(4, latencyMs: 30, peakMemory: 2500)
        };

        var result = ScanMeasurementSummary.Evaluate(samples, 2, 2, Fixture, fixtureCleanupVerified: true);

        Assert.True(result.Passed);
        Assert.Null(result.FailureCode);
        Assert.Equal(2, result.FullScanMilliseconds!.Count);
        Assert.Equal(100, result.FullScanMilliseconds.Min);
        Assert.Equal(300, result.FullScanMilliseconds.Max);
        Assert.Equal(200, result.FullScanMilliseconds.Mean);
        Assert.Equal(200, result.FullScanMilliseconds.Median);
        Assert.Equal(141.421356, result.FullScanMilliseconds.StandardDeviation, 6);
        Assert.Equal(2, result.FullScanPeakPrivateMemoryBytes!.Count);
        Assert.Equal(3000, result.FullScanPeakPrivateMemoryBytes.Median);
        Assert.Equal(2, result.CancellationLatencyMilliseconds!.Count);
        Assert.Equal(20, result.CancellationLatencyMilliseconds.Median);
        Assert.Equal(2000, result.CancellationPeakPrivateMemoryBytes!.Median);
    }

    [Fact]
    public void Summary_MissingSamples_FailsAndDoesNotInventValues()
    {
        var result = ScanMeasurementSummary.Evaluate(
            [FullSample(1)],
            1,
            1,
            Fixture,
            fixtureCleanupVerified: true);

        Assert.False(result.Passed);
        Assert.Equal("SampleCountMismatch", result.FailureCode);
        Assert.Contains(result.FailureDetails, detail => detail.Contains("Requested 1 cancellation", StringComparison.Ordinal));
        Assert.Null(result.CancellationLatencyMilliseconds);
    }

    [Fact]
    public void Summary_FailedCancellationTooLateAndTimeouts_Fail()
    {
        var tooLate = CancellationSample(2) with
        {
            Outcome = ScanMeasurementKinds.FailedOutcome,
            FailureStage = ScanMeasurementKinds.FailureStageCancellation,
            FailureKind = ScanMeasurementKinds.FailureKindCancellationTooLate,
            CancellationRequested = false,
            ProgressObservedBeforeCancel = false,
            ScanWasActiveAtCancellation = false,
            CancellationLatencyMilliseconds = null
        };
        var tooLateResult = ScanMeasurementSummary.Evaluate(
            [FullSample(1), tooLate],
            1,
            1,
            Fixture,
            fixtureCleanupVerified: true);
        Assert.False(tooLateResult.Passed);
        Assert.Equal("SampleFailed", tooLateResult.FailureCode);
        Assert.Contains(tooLateResult.FailureDetails, detail => detail.Contains("CancellationTooLate", StringComparison.Ordinal));

        var scanTimeout = FullSample(1) with
        {
            Outcome = ScanMeasurementKinds.FailedOutcome,
            FailureStage = ScanMeasurementKinds.FailureStageFullScan,
            FailureKind = ScanMeasurementKinds.FailureKindScanTimeout,
            ScanMilliseconds = null
        };
        var cancelTimeout = CancellationSample(2) with
        {
            Outcome = ScanMeasurementKinds.FailedOutcome,
            FailureStage = ScanMeasurementKinds.FailureStageCancellation,
            FailureKind = ScanMeasurementKinds.FailureKindCancellationTimeout,
            CancellationLatencyMilliseconds = null
        };
        var timeoutResult = ScanMeasurementSummary.Evaluate(
            [scanTimeout, cancelTimeout],
            1,
            1,
            Fixture,
            fixtureCleanupVerified: true);
        Assert.False(timeoutResult.Passed);
        Assert.Equal("SampleFailed", timeoutResult.FailureCode);
        Assert.Contains(timeoutResult.FailureDetails, detail => detail.Contains("ScanTimeout", StringComparison.Ordinal));
        Assert.Contains(timeoutResult.FailureDetails, detail => detail.Contains("CancellationTimeout", StringComparison.Ordinal));
    }

    [Fact]
    public void Summary_CleanupFailure_FailsEvenWithValidSamples()
    {
        var result = ScanMeasurementSummary.Evaluate(
            [FullSample(1), CancellationSample(2)],
            1,
            1,
            Fixture,
            fixtureCleanupVerified: false);

        Assert.False(result.Passed);
        Assert.Equal("FixtureCleanupFailed", result.FailureCode);
        Assert.Contains(result.FailureDetails, detail => detail.Contains("cleanup", StringComparison.OrdinalIgnoreCase));
    }

    public static IEnumerable<object[]> InvalidFullSamples()
    {
        yield return ["fileCount", FullSample(1) with { FilesScanned = Fixture.FileCount - 1 }];
        yield return ["emptyScan", FullSample(1) with { FilesScanned = 0 }];
        yield return ["directoryCount", FullSample(1) with { DirectoriesScanned = Fixture.DirectoryCount - 1 }];
        yield return ["logicalBytes", FullSample(1) with { LogicalBytes = Fixture.TotalLogicalBytes + 1 }];
        yield return ["skipped", FullSample(1) with { SkippedTotalCount = 1 }];
        yield return ["outcomePartial", FullSample(1) with { ResultOutcome = "Partial" }];
        yield return ["outcomeCompleteMismatch", FullSample(1) with { ResultOutcome = "Inaccessible" }];
        yield return ["zeroScan", FullSample(1) with { ScanMilliseconds = 0 }];
        yield return ["negativeScan", FullSample(1) with { ScanMilliseconds = -1 }];
        yield return ["nanScan", FullSample(1) with { ScanMilliseconds = double.NaN }];
        yield return ["zeroBaseline", FullSample(1) with { BaselinePrivateMemoryBytes = 0 }];
        yield return ["negativePeak", FullSample(1) with { PeakPrivateMemoryBytes = -1 }];
        yield return ["peakBelowBaseline", FullSample(1) with { BaselinePrivateMemoryBytes = 2000, PeakPrivateMemoryBytes = 1000 }];
        yield return ["zeroMemorySamples", FullSample(1) with { MemorySampleCount = 0 }];
        yield return ["gateNotReleased", FullSample(1) with { ScanGateReleased = false }];
        yield return ["badKind", FullSample(1) with { SampleKind = "gui-scan" }];
        yield return ["zeroIndex", FullSample(1) with { SampleIndex = 0 }];
        yield return ["badTimestamp", FullSample(1) with { StartedUtc = "not-a-time" }];
    }

    [Theory]
    [MemberData(nameof(InvalidFullSamples))]
    public void Summary_InvalidOrIncompleteFullSamples_FailAndAreExcluded(string _, ScanSample invalid)
    {
        var result = ScanMeasurementSummary.Evaluate(
            [invalid, CancellationSample(2)],
            1,
            1,
            Fixture,
            fixtureCleanupVerified: true);

        Assert.False(result.Passed);
        Assert.Contains(result.FailureCode, new[] { "InvalidSample", "SampleCountMismatch" });
        Assert.Null(result.FullScanMilliseconds);
        Assert.Null(result.FullScanPeakPrivateMemoryBytes);
    }

    public static IEnumerable<object[]> InvalidCancellationSamples()
    {
        yield return ["notRequested", CancellationSample(2) with { CancellationRequested = false }];
        yield return ["beforeProgress", CancellationSample(2) with { ProgressObservedBeforeCancel = false }];
        yield return ["afterCompletion", CancellationSample(2) with { ScanWasActiveAtCancellation = false }];
        yield return ["zeroLatency", CancellationSample(2) with { CancellationLatencyMilliseconds = 0 }];
        yield return ["negativeLatency", CancellationSample(2) with { CancellationLatencyMilliseconds = -1 }];
        yield return ["nanLatency", CancellationSample(2) with { CancellationLatencyMilliseconds = double.NaN }];
        yield return ["resultComplete", CancellationSample(2) with { ResultOutcome = "Complete" }];
        yield return ["resultPartial", CancellationSample(2) with { ResultOutcome = "Partial" }];
        yield return ["didNotInterruptWork", CancellationSample(2) with
        {
            FilesScanned = Fixture.FileCount,
            DirectoriesScanned = Fixture.DirectoryCount,
            LogicalBytes = Fixture.TotalLogicalBytes
        }];
        yield return ["skipped", CancellationSample(2) with { SkippedTotalCount = 1 }];
        yield return ["gateNotReleased", CancellationSample(2) with { ScanGateReleased = false }];
        yield return ["zeroScan", CancellationSample(2) with { ScanMilliseconds = 0 }];
        yield return ["zeroPeak", CancellationSample(2) with { PeakPrivateMemoryBytes = 0 }];
        yield return ["badKind", CancellationSample(2) with { SampleKind = "startup" }];
    }

    [Theory]
    [MemberData(nameof(InvalidCancellationSamples))]
    public void Summary_InvalidOrCompletedCancellationSamples_FailAndAreExcluded(string _, ScanSample invalid)
    {
        var result = ScanMeasurementSummary.Evaluate(
            [FullSample(1), invalid],
            1,
            1,
            Fixture,
            fixtureCleanupVerified: true);

        Assert.False(result.Passed);
        Assert.Contains(result.FailureCode, new[] { "InvalidSample", "SampleCountMismatch" });
        Assert.Null(result.CancellationLatencyMilliseconds);
        Assert.Null(result.CancellationPeakPrivateMemoryBytes);
    }

    [Fact]
    public void MemorySampler_RecordsBaselineAndSampledPeak()
    {
        var values = new long[] { 1000, 2500, 1800, 1800 };
        var index = 0;
        using var sampler = new PeakMemorySampler(
            () => values[Math.Min(Interlocked.Increment(ref index) - 1, values.Length - 1)],
            intervalMilliseconds: 2);
        var start = sampler.Start();
        Thread.Sleep(10);
        var result = sampler.Stop();

        Assert.Equal(1000, start.BaselinePrivateMemoryBytes);
        Assert.Equal(1000, result.BaselinePrivateMemoryBytes);
        Assert.Equal(2500, result.PeakPrivateMemoryBytes);
        Assert.True(result.SampleCount >= 2);
        Assert.False(result.ReaderFailed);
        Assert.Equal(2, result.IntervalMilliseconds);
    }

    [Fact]
    public void MemorySampler_ReaderFailureIsReported()
    {
        using var sampler = new PeakMemorySampler(static () => 0, intervalMilliseconds: 2);
        sampler.Start();
        var result = sampler.Stop();

        Assert.True(result.ReaderFailed);
        Assert.Equal(0, result.PeakPrivateMemoryBytes);
    }

    [Fact]
    public async Task Runner_ValidFullAndCancellationSamples_PassAndVerifyExpectedResults()
    {
        var plan = SmallPlan();
        var fixture = new FakeScanFixture(plan, FixtureRoot);
        var factory = new FakeScanFixtureFactory(fixture);
        // Keep a full 1 s of slow file work after the first progress report so a
        // loaded CI runner still cancels while the scan is active.
        var fileSystem = BuildFakeFileSystem(plan, FixtureRoot, SlowHandler(1000));
        var options = Options() with
        {
            FixturePlan = plan,
            FullScanSamples = 1,
            CancellationSamples = 1,
            ScanTimeoutMilliseconds = 10000,
            CancellationTimeoutMilliseconds = 5000
        };

        var report = await ScanMeasurementRunner.RunAsync(
            options,
            fileSystem,
            factory,
            "C:\\Temp",
            readPrivateMemoryBytes: static () => 64L * 1024 * 1024);

        Assert.True(report.MeasurementStatus == "Passed");
        Assert.True(report.FixtureCleanupVerified);
        Assert.Equal(2, report.Samples.Count);
        var full = report.Samples.Single(sample => sample.SampleKind == ScanMeasurementKinds.FullScan);
        Assert.Equal(ScanMeasurementKinds.CompletedOutcome, full.Outcome);
        Assert.Equal(plan.FileCount, full.FilesScanned);
        Assert.Equal(plan.DirectoryCount, full.DirectoriesScanned);
        Assert.Equal(plan.TotalLogicalBytes, full.LogicalBytes);
        Assert.Equal("Complete", full.ResultOutcome);
        Assert.True(full.ScanGateReleased);
        Assert.NotNull(report.Summary.FullScanMilliseconds);

        var cancellation = report.Samples.Single(sample => sample.SampleKind == ScanMeasurementKinds.Cancellation);
        Assert.Equal(ScanMeasurementKinds.CompletedOutcome, cancellation.Outcome);
        Assert.True(cancellation.CancellationRequested);
        Assert.True(cancellation.ProgressObservedBeforeCancel);
        Assert.True(cancellation.ScanWasActiveAtCancellation);
        Assert.Equal("Cancelled", cancellation.ResultOutcome);
        Assert.True(cancellation.FilesScanned < plan.FileCount || cancellation.DirectoriesScanned < plan.DirectoryCount);
        Assert.InRange(cancellation.CancellationLatencyMilliseconds!.Value, 0.01, 5000);
        Assert.True(cancellation.ScanGateReleased);
        Assert.NotNull(report.Summary.CancellationLatencyMilliseconds);
        Assert.True(factory.CreatedCount == 1);
        Assert.True(fixture.CleanupSucceeded);
        Assert.Equal(0, fileSystem.ActiveOperations);
    }

    [Fact]
    public async Task Runner_FastScanFinishingBeforeCancellation_FailsAsCancellationTooLate()
    {
        var plan = SmallPlan();
        var fixture = new FakeScanFixture(plan, FixtureRoot);
        var factory = new FakeScanFixtureFactory(fixture);
        var fileSystem = BuildFakeFileSystem(plan, FixtureRoot, metadataHandler: null);
        var options = Options() with
        {
            FixturePlan = plan,
            FullScanSamples = 1,
            CancellationSamples = 1
        };

        var report = await ScanMeasurementRunner.RunAsync(
            options,
            fileSystem,
            factory,
            "C:\\Temp",
            readPrivateMemoryBytes: static () => 64L * 1024 * 1024);

        Assert.Equal("Failed", report.MeasurementStatus);
        Assert.Equal("SampleFailed", report.FailureCode);
        var cancellation = report.Samples.Single(sample => sample.SampleKind == ScanMeasurementKinds.Cancellation);
        Assert.Equal(ScanMeasurementKinds.FailedOutcome, cancellation.Outcome);
        Assert.Equal(ScanMeasurementKinds.FailureStageCancellation, cancellation.FailureStage);
        Assert.Equal(ScanMeasurementKinds.FailureKindCancellationTooLate, cancellation.FailureKind);
        Assert.True(fixture.CleanupSucceeded);
    }

    [Fact]
    public async Task Runner_ScanTimeout_FailsAndPreservesFailureEvidence()
    {
        var plan = SmallPlan();
        var fixture = new FakeScanFixture(plan, FixtureRoot);
        var factory = new FakeScanFixtureFactory(fixture);
        // Keep the scan active well past the timeout so a loaded runner still
        // records a real scan timeout instead of a completed scan.
        var fileSystem = BuildFakeFileSystem(plan, FixtureRoot, SlowHandler(1000));
        var options = Options() with
        {
            FixturePlan = plan,
            FullScanSamples = 1,
            CancellationSamples = 1,
            ScanTimeoutMilliseconds = 50,
            CancellationTimeoutMilliseconds = 2000
        };

        var report = await ScanMeasurementRunner.RunAsync(
            options,
            fileSystem,
            factory,
            "C:\\Temp",
            readPrivateMemoryBytes: static () => 64L * 1024 * 1024);

        Assert.Equal("Failed", report.MeasurementStatus);
        Assert.Equal("SampleFailed", report.FailureCode);
        var full = report.Samples.Single(sample => sample.SampleKind == ScanMeasurementKinds.FullScan);
        Assert.Equal(ScanMeasurementKinds.FailedOutcome, full.Outcome);
        Assert.Equal(ScanMeasurementKinds.FailureStageFullScan, full.FailureStage);
        Assert.Equal(ScanMeasurementKinds.FailureKindScanTimeout, full.FailureKind);
        Assert.Null(report.Summary.FullScanMilliseconds);
        Assert.True(fixture.CleanupSucceeded);
        Assert.DoesNotContain("Exception", JsonSerializer.Serialize(report), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Runner_FixtureCreationFailure_ReturnsStructuredFailure()
    {
        var plan = SmallPlan();
        var fileSystem = BuildFakeFileSystem(plan, FixtureRoot, metadataHandler: null);
        var options = Options() with { FixturePlan = plan };

        var report = await ScanMeasurementRunner.RunAsync(
            options,
            fileSystem,
            new ThrowingScanFixtureFactory(),
            "C:\\Temp",
            readPrivateMemoryBytes: static () => 64L * 1024 * 1024);

        Assert.Equal("Failed", report.MeasurementStatus);
        Assert.Equal(ScanMeasurementKinds.FailureKindFixtureCreationFailed, report.FailureCode);
        Assert.Empty(report.Samples);
        Assert.Contains("could not be created", report.FailureDetails[0], StringComparison.Ordinal);
        Assert.True(report.FixtureCleanupVerified);
    }

    [Fact]
    public void FailureReport_AndSummary_DoNotIncludePathsOrExceptions()
    {
        var failed = CancellationSample(2) with
        {
            Outcome = ScanMeasurementKinds.FailedOutcome,
            FailureStage = ScanMeasurementKinds.FailureStageCancellation,
            FailureKind = ScanMeasurementKinds.FailureKindCancellationTimeout,
            CancellationLatencyMilliseconds = null
        };
        var report = ScanMeasurementRunner.CreateFailureReport(
            ScanMeasurementKinds.FailureKindCancellationTimeout,
            ["Synthetic failure detail without paths."],
            new ScanApplicationInfo
            {
                Name = "LaptopCare",
                Version = "0.1.0",
                SourceCommit = Commit,
                RuntimeVersion = "10.0.0",
                ScanServiceAssemblyVersion = "0.1.0"
            },
            new EnvironmentInfo
            {
                OsVersion = "Microsoft Windows 11",
                LogicalProcessorCount = 4,
                TotalPhysicalMemoryBytes = 16L * 1024 * 1024 * 1024,
                PrivilegeContext = "temporary-standard-local-account"
            },
            Fixture,
            new ScanMethodologyInfo
            {
                MeasurementScope = "Service-level measurement, not packaged-app GUI performance.",
                FixtureGeneration = "Deterministic fixture.",
                ScopeValidation = "Normal scope validation and production adapter.",
                ExpectedResultVerification = "Expected results are verified.",
                ScanTiming = "Stopwatch timing.",
                MemorySampling = "Sampled peak private memory with limitations.",
                CancellationTiming = "Explicit cancellation after progress.",
                CacheState = "Cache state not controlled.",
                FailurePolicy = "Failures fail the measurement.",
                RequestedFullScanSamples = 1,
                RequestedCancellationSamples = 1,
                MemorySampleIntervalMilliseconds = 20,
                ScanTimeoutMilliseconds = 60000,
                CancellationTimeoutMilliseconds = 10000,
                MaxConcurrency = 4
            },
            [FullSample(1), failed],
            fixtureCleanupVerified: false);

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        var summary = ScanMeasurementReportWriter.FormatSummary(report);

        Assert.Equal("Failed", report.MeasurementStatus);
        Assert.Equal(ScanMeasurementKinds.FailureKindCancellationTimeout, report.FailureCode);
        Assert.Contains("Synthetic failure detail without paths.", summary, StringComparison.Ordinal);
        Assert.Contains("service-level", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not packaged-app GUI", summary, StringComparison.Ordinal);
        Assert.Contains("sampled", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("do not satisfy", summary, StringComparison.Ordinal);
        Assert.Contains("All interactive manual checks remain unrun.", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", json, StringComparison.Ordinal);
        Assert.DoesNotContain(FixtureRoot, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(FixtureRoot, summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"acceptanceGate\": false", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"folder-scan-measurement\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportWriter_WritesJsonAndSummary()
    {
        var directory = Path.Combine(Path.GetTempPath(), "LaptopCare-scan-report-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = new ScanMeasurementReport
            {
                MeasurementStatus = "Failed",
                FailureCode = "SyntheticFailure",
                Fixture = Fixture,
                FixtureCleanupVerified = true
            };
            var jsonPath = Path.Combine(directory, "scan-results.json");
            var summaryPath = Path.Combine(directory, "scan-summary.txt");

            ScanMeasurementReportWriter.WriteJson(jsonPath, report);
            ScanMeasurementReportWriter.WriteSummary(summaryPath, report);

            var json = File.ReadAllText(jsonPath);
            var summary = File.ReadAllText(summaryPath);
            Assert.Contains("\"measurementStatus\": \"Failed\"", json, StringComparison.Ordinal);
            Assert.Contains("\"kind\": \"folder-scan-measurement\"", json, StringComparison.Ordinal);
            Assert.Contains("Status: Failed", summary, StringComparison.Ordinal);
            Assert.Contains("Failure code: SyntheticFailure", summary, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static ScanFixturePlan SmallPlan() => ScanFixturePlan.Create(
        seed: 42,
        groupCount: 1,
        leafDirectoriesPerGroup: 1,
        filesPerLeafDirectory: 2,
        rootFileCount: 1);

    private static ScanMeasurementOptions Options() => new()
    {
        SourceCommit = Commit,
        ApplicationVersion = "0.1.0",
        FullScanSamples = 1,
        CancellationSamples = 1,
        MemorySampleIntervalMilliseconds = 5,
        ScanTimeoutMilliseconds = 5000,
        CancellationTimeoutMilliseconds = 2000,
        MaxConcurrency = 4,
        PrivilegeContext = "temporary-standard-local-account"
    };

    private static ScanSample FullSample(
        int index,
        double scanMs = 100,
        long peakMemory = 2000,
        long? baselineMemory = null)
    {
        baselineMemory ??= Math.Min(1000, peakMemory);
        return new ScanSample
        {
            SampleIndex = index,
            SampleKind = ScanMeasurementKinds.FullScan,
            StartedUtc = "2026-12-20T00:00:00.0000000+00:00",
            Outcome = ScanMeasurementKinds.CompletedOutcome,
            ScanMilliseconds = scanMs,
            BaselinePrivateMemoryBytes = baselineMemory,
            PeakPrivateMemoryBytes = peakMemory,
            MemorySampleCount = 3,
            FilesScanned = Fixture.FileCount,
            DirectoriesScanned = Fixture.DirectoryCount,
            LogicalBytes = Fixture.TotalLogicalBytes,
            SkippedTotalCount = 0,
            ResultOutcome = "Complete",
            ScanGateReleased = true
        };
    }

    private static ScanSample CancellationSample(
        int index,
        double latencyMs = 25,
        long peakMemory = 2000)
    {
        return new ScanSample
        {
            SampleIndex = index,
            SampleKind = ScanMeasurementKinds.Cancellation,
            StartedUtc = "2026-12-20T00:00:00.0000000+00:00",
            Outcome = ScanMeasurementKinds.CompletedOutcome,
            ScanMilliseconds = 150,
            BaselinePrivateMemoryBytes = 1000,
            PeakPrivateMemoryBytes = peakMemory,
            MemorySampleCount = 3,
            FilesScanned = 1,
            DirectoriesScanned = Fixture.DirectoryCount,
            LogicalBytes = 64,
            SkippedTotalCount = 0,
            ResultOutcome = "Cancelled",
            ScanGateReleased = true,
            CancellationRequested = true,
            ProgressObservedBeforeCancel = true,
            ScanWasActiveAtCancellation = true,
            CancellationLatencyMilliseconds = latencyMs
        };
    }

    private static FakeStorageFileSystem BuildFakeFileSystem(
        ScanFixturePlan plan,
        string root,
        Func<StorageEntry, CancellationToken, StorageFileMetadata>? metadataHandler)
    {
        var fileSystem = new FakeStorageFileSystem
        {
            RootProbe = new StorageRootProbe(true, true, StorageLocationKind.FixedDrive, false, false, false),
            MetadataHandler = metadataHandler
        };
        fileSystem.AddFolder(root);
        ulong identity = 0;
        foreach (var item in plan.Items.Where(static item => item.IsDirectory))
        {
            fileSystem.AddFolder(WindowsPath.Combine(root, item.RelativePath.Replace('\\', '\\')));
        }

        foreach (var item in plan.Items.Where(static item => !item.IsDirectory))
        {
            fileSystem.AddFile(
                WindowsPath.Combine(root, item.RelativePath),
                item.SizeBytes,
                item.SizeBytes,
                new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
                new FileIdentity(1, 0, ++identity));
        }

        return fileSystem;
    }

    private static Func<StorageEntry, CancellationToken, StorageFileMetadata> SlowHandler(int delayMilliseconds) =>
        (entry, cancellationToken) =>
        {
            Thread.Sleep(delayMilliseconds);
            cancellationToken.ThrowIfCancellationRequested();
            return new StorageFileMetadata(
                entry.SizeHint ?? 0,
                entry.SizeHint ?? 0,
                entry.LastWriteTimeHintUtc ?? new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
                new FileIdentity(1, 0, (ulong)Math.Abs(entry.FullPath.GetHashCode(StringComparison.Ordinal)) + 1));
        };

    private sealed class FakeScanFixtureFactory : IScanFixtureFactory
    {
        private readonly FakeScanFixture _fixture;

        public FakeScanFixtureFactory(FakeScanFixture fixture)
        {
            _fixture = fixture;
        }

        public int CreatedCount { get; private set; }

        public IScanFixture Create(ScanFixturePlan plan, string parentDirectory)
        {
            CreatedCount++;
            return _fixture;
        }
    }

    private sealed class ThrowingScanFixtureFactory : IScanFixtureFactory
    {
        public IScanFixture Create(ScanFixturePlan plan, string parentDirectory) =>
            throw new IOException("synthetic path C:\\Sensitive\\fixture failure");
    }

    private sealed class FakeScanFixture : IScanFixture
    {
        private readonly ScanFixturePlan _plan;

        public FakeScanFixture(ScanFixturePlan plan, string rootPath)
        {
            _plan = plan;
            RootPath = rootPath;
            Info = plan.Info;
            CleanupSucceeded = true;
        }

        public string RootPath { get; }
        public ScanFixtureInfo Info { get; }
        public bool CleanupSucceeded { get; private set; }
        public string? CleanupFailureCode { get; private set; }

        public void Dispose()
        {
            if (_plan.FileCount <= 0)
            {
                CleanupSucceeded = false;
                CleanupFailureCode = ScanMeasurementKinds.FailureKindFixtureCleanupFailed;
            }
        }
    }
}
