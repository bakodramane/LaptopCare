using System.Globalization;
using System.Text.Json;
using LaptopCare.MeasurementTool;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class StartupIdleMeasurementTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void Evaluate_ComputesIndividualAndSummaryStatistics()
    {
        var samples = new[]
        {
            Sample(1, MeasurementKinds.FirstMeasuredLaunch, startupMs: 100, memoryBytes: 40L * 1024 * 1024, cpuPercent: 0.5),
            Sample(2, MeasurementKinds.RepeatLaunch, startupMs: 200, memoryBytes: 44L * 1024 * 1024, cpuPercent: 0.25),
            Sample(3, MeasurementKinds.RepeatLaunch, startupMs: 300, memoryBytes: 46L * 1024 * 1024, cpuPercent: 0.75)
        };

        var result = MeasurementSummary.Evaluate(samples, 3);

        Assert.True(result.Passed);
        Assert.Null(result.FailureCode);
        Assert.Equal(3, result.StartupMilliseconds!.Count);
        Assert.Equal(100, result.StartupMilliseconds.Min);
        Assert.Equal(300, result.StartupMilliseconds.Max);
        Assert.Equal(200, result.StartupMilliseconds.Mean);
        Assert.Equal(200, result.StartupMilliseconds.Median);
        Assert.Equal(100, result.StartupMilliseconds.StandardDeviation, 6);
        Assert.Equal(100, result.FirstMeasuredStartupMilliseconds);
        Assert.Equal(2, result.RepeatStartupMilliseconds!.Count);
        Assert.Equal(250, result.RepeatStartupMilliseconds.Median);
        Assert.Equal(44L * 1024 * 1024, result.SettledPrivateMemoryBytes!.Median);
        Assert.Equal(0.5, result.AverageIdleCpuPercent!.Median);
    }

    [Fact]
    public void Evaluate_MissingSamples_FailsAndDoesNotInventValues()
    {
        var samples = new[]
        {
            Sample(1, MeasurementKinds.FirstMeasuredLaunch),
            Sample(2, MeasurementKinds.RepeatLaunch)
        };

        var result = MeasurementSummary.Evaluate(samples, 3);

        Assert.False(result.Passed);
        Assert.Equal("SampleCountMismatch", result.FailureCode);
        Assert.Contains(result.FailureDetails, detail => detail.Contains("Requested 3", StringComparison.Ordinal));
        Assert.Equal(2, result.StartupMilliseconds!.Count);
    }

    [Fact]
    public void Evaluate_FailedSample_FailsAndExcludesItFromStatistics()
    {
        var samples = new[]
        {
            Sample(1, MeasurementKinds.FirstMeasuredLaunch, startupMs: 150),
            Sample(2, MeasurementKinds.RepeatLaunch) with
            {
                Outcome = MeasurementKinds.FailedOutcome,
                FailureStage = MeasurementKinds.FailureStageStartup,
                FailureKind = MeasurementKinds.FailureKindStartupTimeout,
                ExitCode = null
            }
        };

        var result = MeasurementSummary.Evaluate(samples, 3);

        Assert.False(result.Passed);
        Assert.Equal("SampleFailed", result.FailureCode);
        Assert.Contains(result.FailureDetails, detail => detail.Contains("Sample 2 failed at Startup (StartupTimeout)", StringComparison.Ordinal));
        Assert.Equal(1, result.StartupMilliseconds!.Count);
        Assert.Equal(150, result.StartupMilliseconds.Median);
        Assert.Null(result.RepeatStartupMilliseconds);
    }

    [Theory]
    [InlineData("negativeStartup")]
    [InlineData("nanStartup")]
    [InlineData("zeroStartup")]
    [InlineData("zeroMemory")]
    [InlineData("negativeMemory")]
    [InlineData("zeroEndMemory")]
    [InlineData("cpuNegative")]
    [InlineData("cpuAboveHundred")]
    [InlineData("cpuNan")]
    [InlineData("idleZero")]
    [InlineData("badLaunchKind")]
    [InlineData("badTimestamp")]
    [InlineData("zeroSampleIndex")]
    public void Evaluate_InvalidValues_FailAndAreExcluded(string caseName)
    {
        var invalid = caseName switch
        {
            "negativeStartup" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { StartupMilliseconds = -1 },
            "nanStartup" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { StartupMilliseconds = double.NaN },
            "zeroStartup" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { StartupMilliseconds = 0 },
            "zeroMemory" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { SettledPrivateMemoryBytes = 0 },
            "negativeMemory" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { SettledPrivateMemoryBytes = -5 },
            "zeroEndMemory" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { EndIdlePrivateMemoryBytes = 0 },
            "cpuNegative" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { AverageIdleCpuPercent = -0.1 },
            "cpuAboveHundred" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { AverageIdleCpuPercent = 100.1 },
            "cpuNan" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { AverageIdleCpuPercent = double.NaN },
            "idleZero" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { IdleWindowMilliseconds = 0 },
            "badLaunchKind" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { LaunchKind = "cold-cache" },
            "badTimestamp" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { StartedUtc = "not-a-time" },
            "zeroSampleIndex" => Sample(1, MeasurementKinds.FirstMeasuredLaunch) with { SampleIndex = 0 },
            _ => throw new InvalidOperationException("Unknown test case.")
        };

        var result = MeasurementSummary.Evaluate([invalid], 1);

        Assert.False(result.Passed);
        Assert.Equal("InvalidSample", result.FailureCode);
        Assert.Null(result.StartupMilliseconds);
        Assert.Null(result.SettledPrivateMemoryBytes);
        Assert.Null(result.AverageIdleCpuPercent);
    }

    [Fact]
    public void IdleCpuCalculator_ComputesAveragePercentOfLogicalProcessorCapacity()
    {
        var percent = IdleCpuCalculator.CalculateAveragePercent(
            TimeSpan.FromMilliseconds(500),
            TimeSpan.FromSeconds(10),
            logicalProcessorCount: 4);

        Assert.Equal(1.25, percent, 6);
        Assert.Equal(0, IdleCpuCalculator.CalculateAveragePercent(TimeSpan.Zero, TimeSpan.FromSeconds(10), 8));
    }

    [Theory]
    [InlineData(-1, 1000, 4)]
    [InlineData(1000, 0, 4)]
    [InlineData(1000, -1, 4)]
    [InlineData(1000, 1000, 0)]
    [InlineData(5000, 1000, 4)]
    public void IdleCpuCalculator_RejectsInvalidSamples(long cpuMs, long elapsedMs, int logicalProcessors)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IdleCpuCalculator.CalculateAveragePercent(
            TimeSpan.FromMilliseconds(cpuMs),
            TimeSpan.FromMilliseconds(elapsedMs),
            logicalProcessors));
    }

    [Fact]
    public void BuildPerformanceObservations_ReportsTargetsSeparatelyAndDoesNotClaimUndocumentedHardware()
    {
        var summary = MeasurementSummary.Evaluate(
            [
                Sample(1, MeasurementKinds.FirstMeasuredLaunch, startupMs: 2500, memoryBytes: 200L * 1024 * 1024, cpuPercent: 2.0),
                Sample(2, MeasurementKinds.RepeatLaunch, startupMs: 2600, memoryBytes: 205L * 1024 * 1024, cpuPercent: 2.5)
            ],
            2);
        var sixteenGiB = 16L * 1024 * 1024 * 1024;

        var observations = MeasurementSummary.BuildPerformanceObservations(summary, sixteenGiB);

        Assert.True(summary.Passed);
        Assert.False(observations.AcceptanceGate);
        Assert.False(observations.RunnerIsDocumentedTargetConfiguration);
        Assert.False(observations.Comparisons.StartupMilliseconds.WithinTarget);
        Assert.Equal("aboveTarget", observations.Comparisons.StartupMilliseconds.Comparison);
        Assert.False(observations.Comparisons.SettledPrivateMemoryMiB.WithinTarget);
        Assert.False(observations.Comparisons.AverageIdleCpuPercent.WithinTarget);
        Assert.Contains("do not gate", observations.Note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildPerformanceObservations_WithinTargetObservationsStillDoNotGate()
    {
        var summary = MeasurementSummary.Evaluate(
            [Sample(1, MeasurementKinds.FirstMeasuredLaunch, startupMs: 1000, memoryBytes: 50L * 1024 * 1024, cpuPercent: 0.2)],
            1);
        var eightGiB = 8L * 1024 * 1024 * 1024;

        var observations = MeasurementSummary.BuildPerformanceObservations(summary, eightGiB);

        Assert.True(summary.Passed);
        Assert.False(observations.AcceptanceGate);
        Assert.True(observations.RunnerIsDocumentedTargetConfiguration);
        Assert.True(observations.Comparisons.StartupMilliseconds.WithinTarget);
        Assert.True(observations.Comparisons.SettledPrivateMemoryMiB.WithinTarget);
        Assert.True(observations.Comparisons.AverageIdleCpuPercent.WithinTarget);
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(16, false)]
    [InlineData(32, true)]
    [InlineData(64, false)]
    [InlineData(0, false)]
    public void IsDocumentedTargetConfiguration_OnlyMatchesEightOrThirtyTwoGiB(long gib, bool expected)
    {
        Assert.Equal(expected, MeasurementSummary.IsDocumentedTargetConfiguration(gib * 1024 * 1024 * 1024));
    }

    [Fact]
    public void CreateFailureReport_PreservesFailureEvidenceWithoutRawExceptions()
    {
        var options = new MeasurementRunOptions
        {
            Samples = 3,
            SettleMilliseconds = 10000,
            IdleMilliseconds = 15000,
            StartupTimeoutMilliseconds = 30000,
            CloseTimeoutMilliseconds = 10000,
            PrivilegeContext = "temporary-standard-local-account"
        };
        var samples = new[]
        {
            Sample(1, MeasurementKinds.FirstMeasuredLaunch),
            Sample(2, MeasurementKinds.RepeatLaunch) with
            {
                Outcome = MeasurementKinds.FailedOutcome,
                FailureStage = MeasurementKinds.FailureStageStartup,
                FailureKind = MeasurementKinds.FailureKindStartupTimeout
            }
        };

        var report = MeasurementRunner.CreateFailureReport(
            "HarnessFailure",
            ["Synthetic failure detail without paths."],
            new ApplicationInfo { Name = "LaptopCare", Version = "0.1.0", SourceCommit = Commit },
            new EnvironmentInfo { PrivilegeContext = "temporary-standard-local-account" },
            new MethodologyInfo { RequestedSampleCount = 3 },
            samples,
            options);

        Assert.Equal("Failed", report.MeasurementStatus);
        Assert.Equal("HarnessFailure", report.FailureCode);
        Assert.Equal(2, report.Samples.Count);
        Assert.Equal("Failed", report.Samples[1].Outcome);
        Assert.Equal("StartupTimeout", report.Samples[1].FailureKind);
        Assert.False(report.PerformanceObservations.AcceptanceGate);
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.Contains("HarnessFailure", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", json, StringComparison.Ordinal);
    }

    [Fact]
    public void PackageMetadataReader_ReadsManifestAndRejectsMissingOrInvalidFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), "LaptopCare-measurement-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var missing = Assert.Throws<MeasurementFailureException>(() => PackageMetadataReader.ReadFromPackageDirectory(directory));
            Assert.Equal("PackageManifestMissing", missing.Code);

            File.WriteAllText(Path.Combine(directory, "package-manifest.json"), "{ not json", new System.Text.UTF8Encoding(false));
            var invalidJson = Assert.Throws<MeasurementFailureException>(() => PackageMetadataReader.ReadFromPackageDirectory(directory));
            Assert.Equal("PackageManifestInvalid", invalidJson.Code);

            File.WriteAllText(Path.Combine(directory, "package-manifest.json"), """
                {
                  "schemaVersion": 1,
                  "application": "LaptopCare",
                  "version": "0.1.0",
                  "sourceCommit": "0123456789abcdef0123456789abcdef01234567",
                  "targetRid": "win-x64",
                  "configuration": "Release",
                  "sdkVersion": "10.0.405",
                  "runtime": {
                    "Microsoft.NETCore.App": "10.0.16",
                    "Microsoft.WindowsDesktop.App": "10.0.16"
                  },
                  "signingStatus": "unsigned",
                  "buildKind": "development-portable"
                }
                """, new System.Text.UTF8Encoding(false));
            var metadata = PackageMetadataReader.ReadFromPackageDirectory(directory);
            Assert.Equal("LaptopCare", metadata.Application);
            Assert.Equal("0.1.0", metadata.Version);
            Assert.Equal(Commit, metadata.SourceCommit);
            Assert.Equal("unsigned", metadata.SigningStatus);
            Assert.Equal("10.0.16", metadata.RuntimeMicrosoftNetCoreApp);

            File.WriteAllText(Path.Combine(directory, "package-manifest.json"), """
                {
                  "application": "LaptopCare",
                  "version": "0.1.0",
                  "sourceCommit": "not-a-commit",
                  "targetRid": "win-x64",
                  "configuration": "Release",
                  "sdkVersion": "10.0.405",
                  "runtime": {
                    "Microsoft.NETCore.App": "10.0.16",
                    "Microsoft.WindowsDesktop.App": "10.0.16"
                  },
                  "signingStatus": "unsigned",
                  "buildKind": "development-portable"
                }
                """, new System.Text.UTF8Encoding(false));
            var badCommit = Assert.Throws<MeasurementFailureException>(() => PackageMetadataReader.ReadFromPackageDirectory(directory));
            Assert.Equal("PackageManifestInvalid", badCommit.Code);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FormatSummary_ReportsStatusMethodologyVariabilityAndLimitations()
    {
        var report = new MeasurementReport
        {
            MeasurementStatus = "Passed",
            Application = new ApplicationInfo
            {
                Name = "LaptopCare",
                Version = "0.1.0",
                SourceCommit = Commit,
                RuntimeMicrosoftNetCoreApp = "10.0.16",
                RuntimeMicrosoftWindowsDesktopApp = "10.0.16"
            },
            Environment = new EnvironmentInfo
            {
                OsVersion = "Microsoft Windows 11",
                LogicalProcessorCount = 4,
                TotalPhysicalMemoryBytes = 16L * 1024 * 1024 * 1024,
                AvailablePhysicalMemoryBytesAtStart = 8L * 1024 * 1024 * 1024,
                PrivilegeContext = "temporary-standard-local-account"
            },
            Methodology = new MethodologyInfo
            {
                ReadinessDefinition = "Synthetic readiness definition.",
                StartupTimingDefinition = "Synthetic timing definition.",
                CacheState = "Cache state not controlled.",
                IdleMemoryDefinition = "Synthetic memory definition.",
                IdleCpuDefinition = "Synthetic CPU definition.",
                ShutdownDefinition = "Synthetic shutdown definition.",
                FailurePolicy = "Synthetic failure policy.",
                RequestedSampleCount = 3,
                SettlingIntervalMilliseconds = 10000,
                IdleIntervalMilliseconds = 15000,
                StartupTimeoutMilliseconds = 30000,
                CloseTimeoutMilliseconds = 10000
            },
            Samples =
            [
                Sample(1, MeasurementKinds.FirstMeasuredLaunch),
                Sample(2, MeasurementKinds.RepeatLaunch),
                Sample(3, MeasurementKinds.RepeatLaunch)
            ],
            Summary = MeasurementSummary.Evaluate(
                [
                    Sample(1, MeasurementKinds.FirstMeasuredLaunch),
                    Sample(2, MeasurementKinds.RepeatLaunch),
                    Sample(3, MeasurementKinds.RepeatLaunch)
                ],
                3),
            PerformanceObservations = MeasurementSummary.BuildPerformanceObservations(
                MeasurementSummary.Evaluate(
                    [
                        Sample(1, MeasurementKinds.FirstMeasuredLaunch),
                        Sample(2, MeasurementKinds.RepeatLaunch),
                        Sample(3, MeasurementKinds.RepeatLaunch)
                    ],
                    3),
                16L * 1024 * 1024 * 1024)
        };

        var summary = MeasurementReportWriter.FormatSummary(report);

        Assert.Contains("Status: Passed", summary, StringComparison.Ordinal);
        Assert.Contains("Synthetic readiness definition.", summary, StringComparison.Ordinal);
        Assert.Contains("sample std dev", summary, StringComparison.Ordinal);
        Assert.Contains("does not satisfy", summary, StringComparison.Ordinal);
        Assert.Contains("OS file-cache state is not controlled", summary, StringComparison.Ordinal);
        Assert.Contains(Commit, summary, StringComparison.Ordinal);
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        Assert.Contains("\"measurementStatus\": \"Passed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"acceptanceGate\": false", json, StringComparison.Ordinal);
    }

    private static StartupIdleSample Sample(
        int index,
        string launchKind,
        double startupMs = 500,
        long? memoryBytes = null,
        double cpuPercent = 0.1)
    {
        memoryBytes ??= 40L * 1024 * 1024;
        return new StartupIdleSample
        {
            SampleIndex = index,
            LaunchKind = launchKind,
            StartedUtc = "2026-12-19T00:00:00.0000000+00:00",
            Outcome = MeasurementKinds.CompletedOutcome,
            ExitCode = 0,
            StartupMilliseconds = startupMs,
            SettledPrivateMemoryBytes = memoryBytes,
            EndIdlePrivateMemoryBytes = memoryBytes,
            AverageIdleCpuPercent = cpuPercent,
            IdleWindowMilliseconds = 15000
        };
    }
}
