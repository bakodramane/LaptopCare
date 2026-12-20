using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LaptopCare.MeasurementTool;

public static class ScanMeasurementReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static void WriteJson(string path, ScanMeasurementReport report)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(report, JsonOptions);
        File.WriteAllText(path, json + "\n", new UTF8Encoding(false));
    }

    public static void WriteSummary(string path, ScanMeasurementReport report)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, FormatSummary(report), new UTF8Encoding(false));
    }

    public static string FormatSummary(ScanMeasurementReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var builder = new StringBuilder();
        builder.AppendLine("LaptopCare folder-scan measurement (service-level)");
        builder.AppendLine($"Status: {report.MeasurementStatus}");
        if (!string.IsNullOrWhiteSpace(report.FailureCode))
        {
            builder.AppendLine($"Failure code: {report.FailureCode}");
            foreach (var detail in report.FailureDetails)
            {
                builder.AppendLine($"Failure detail: {detail}");
            }
        }

        builder.AppendLine($"Fixture cleanup verified: {(report.FixtureCleanupVerified ? "yes" : "no")}");
        builder.AppendLine();
        builder.AppendLine("Scope");
        builder.AppendLine($"  Measurement scope: {report.Application.MeasurementScope}");
        builder.AppendLine($"  {report.Application.ScopeDescription}");
        builder.AppendLine("  This is service-level performance, not packaged-app GUI performance.");
        builder.AppendLine();
        builder.AppendLine("Application and runtime");
        builder.AppendLine($"  Name: {report.Application.Name}");
        builder.AppendLine($"  Version: {report.Application.Version}");
        builder.AppendLine($"  Source commit: {report.Application.SourceCommit}");
        builder.AppendLine($"  Measurement tool runtime: {report.Application.RuntimeVersion}");
        builder.AppendLine($"  Scan service assembly version: {report.Application.ScanServiceAssemblyVersion}");
        builder.AppendLine();
        builder.AppendLine("Runner");
        builder.AppendLine($"  OS: {report.Environment.OsVersion}");
        builder.AppendLine($"  OS architecture: {report.Environment.OsArchitecture}; process architecture: {report.Environment.ProcessArchitecture}");
        builder.AppendLine($"  Logical processors: {report.Environment.LogicalProcessorCount}");
        builder.AppendLine($"  Total physical memory: {FormatBytes(report.Environment.TotalPhysicalMemoryBytes)}");
        builder.AppendLine($"  Available physical memory at start: {FormatBytes(report.Environment.AvailablePhysicalMemoryBytesAtStart)}");
        builder.AppendLine($"  Available physical memory at end: {FormatBytes(report.Environment.AvailablePhysicalMemoryBytesAtEnd)}");
        builder.AppendLine($"  Privilege context: {report.Environment.PrivilegeContext}");
        builder.AppendLine($"  Administrator role in token: {report.Environment.AdministratorRoleInToken}; token elevated: {report.Environment.TokenElevated}; interactive session: {report.Environment.InteractiveSession}");
        builder.AppendLine($"  Runner is a documented 8 GiB or 32 GiB target configuration: {(report.Observations.RunnerIsDocumentedTargetConfiguration ? "yes" : "no")}");
        if (!report.Observations.RunnerIsDocumentedTargetConfiguration)
        {
            builder.AppendLine("  These measurements do not satisfy the roadmap's documented 8 GiB or 32 GiB target configurations.");
        }

        builder.AppendLine();
        builder.AppendLine("Synthetic fixture");
        builder.AppendLine($"  Seed: {report.Fixture.Seed}");
        builder.AppendLine($"  Files: {report.Fixture.FileCount}; directories including root: {report.Fixture.DirectoryCount}; maximum depth: {report.Fixture.MaximumDepth}");
        builder.AppendLine($"  Logical bytes: {report.Fixture.TotalLogicalBytes} ({FormatMiB(report.Fixture.TotalLogicalBytes)} MiB)");
        builder.AppendLine($"  File size range: {report.Fixture.MinimumFileBytes}..{report.Fixture.MaximumFileBytes} bytes");
        builder.AppendLine($"  Layout: {report.Fixture.GroupCount} groups x {report.Fixture.LeafDirectoriesPerGroup} leaf directories x {report.Fixture.FilesPerLeafDirectory} files plus {report.Fixture.RootFileCount} root files");
        builder.AppendLine($"  Resource limits: files <= {report.Fixture.MaximumAllowedFileCount}; directories <= {report.Fixture.MaximumAllowedDirectoryCount}; logical bytes <= {report.Fixture.MaximumAllowedLogicalBytes}");
        builder.AppendLine();
        builder.AppendLine("Methodology");
        builder.AppendLine($"  Scope: {report.Methodology.MeasurementScope}");
        builder.AppendLine($"  Fixture generation: {report.Methodology.FixtureGeneration}");
        builder.AppendLine($"  Scope validation: {report.Methodology.ScopeValidation}");
        builder.AppendLine($"  Expected result verification: {report.Methodology.ExpectedResultVerification}");
        builder.AppendLine($"  Scan timing: {report.Methodology.ScanTiming}");
        builder.AppendLine($"  Memory sampling: {report.Methodology.MemorySampling}");
        builder.AppendLine($"  Cancellation timing: {report.Methodology.CancellationTiming}");
        builder.AppendLine($"  Cache state: {report.Methodology.CacheState}");
        builder.AppendLine($"  Requested samples: {report.Methodology.RequestedFullScanSamples} full-scan, {report.Methodology.RequestedCancellationSamples} cancellation");
        builder.AppendLine($"  Memory sample interval: {report.Methodology.MemorySampleIntervalMilliseconds} ms; scan timeout: {report.Methodology.ScanTimeoutMilliseconds} ms; cancellation timeout: {report.Methodology.CancellationTimeoutMilliseconds} ms; max concurrency: {report.Methodology.MaxConcurrency}");
        builder.AppendLine($"  Failure policy: {report.Methodology.FailurePolicy}");
        builder.AppendLine();
        builder.AppendLine("Samples");
        foreach (var sample in report.Samples)
        {
            if (sample.Outcome == ScanMeasurementKinds.CompletedOutcome)
            {
                var peakMiB = sample.PeakPrivateMemoryBytes!.Value / (1024.0 * 1024.0);
                var common =
                    $"{sample.SampleIndex} {sample.SampleKind}: scan {Format(sample.ScanMilliseconds)} ms; " +
                    $"peak private memory {Format(sample.PeakPrivateMemoryBytes)} bytes ({Format(peakMiB)} MiB); " +
                    $"baseline {Format(sample.BaselinePrivateMemoryBytes)} bytes; memory samples {sample.MemorySampleCount}; " +
                    $"files {sample.FilesScanned}; directories {sample.DirectoriesScanned}; logical bytes {sample.LogicalBytes}; " +
                    $"result {sample.ResultOutcome}; gate released {sample.ScanGateReleased}";
                if (sample.SampleKind == ScanMeasurementKinds.Cancellation)
                {
                    common +=
                        $"; cancellation latency {Format(sample.CancellationLatencyMilliseconds)} ms; " +
                        $"progress before cancel {sample.ProgressObservedBeforeCancel}; " +
                        $"active at cancel {sample.ScanWasActiveAtCancellation}";
                }

                builder.AppendLine($"  {common}");
            }
            else
            {
                builder.AppendLine(
                    $"  {sample.SampleIndex} {sample.SampleKind}: FAILED at {sample.FailureStage} ({sample.FailureKind}); " +
                    $"scan {Format(sample.ScanMilliseconds)} ms; peak private memory {Format(sample.PeakPrivateMemoryBytes)} bytes; " +
                    $"files {Format(sample.FilesScanned)}; directories {Format(sample.DirectoriesScanned)}; result {sample.ResultOutcome ?? "unknown"}; " +
                    $"progress before cancel {sample.ProgressObservedBeforeCancel}; active at cancel {sample.ScanWasActiveAtCancellation}; " +
                    $"cancellation latency {Format(sample.CancellationLatencyMilliseconds)} ms");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Summary statistics (completed valid samples)");
        AppendMetric(builder, "Full scan duration (ms)", report.Summary.FullScanMilliseconds);
        AppendMetric(builder, "Full scan sampled peak private memory (bytes)", report.Summary.FullScanPeakPrivateMemoryBytes);
        if (report.Summary.FullScanPeakPrivateMemoryBytes is { } memorySummary)
        {
            builder.AppendLine($"  Full scan sampled peak private memory median: {Format(memorySummary.Median / (1024.0 * 1024.0))} MiB");
        }

        AppendMetric(builder, "Cancellation latency (ms)", report.Summary.CancellationLatencyMilliseconds);
        AppendMetric(builder, "Cancellation sampled peak private memory (bytes)", report.Summary.CancellationPeakPrivateMemoryBytes);
        builder.AppendLine();
        builder.AppendLine($"Observation note: {report.Observations.Note}");
        builder.AppendLine();
        builder.AppendLine("Limitations");
        builder.AppendLine("  The runner is a disposable GitHub-hosted Windows runner with a temporary standard local account and fresh profile; it is not a clean Windows 11 VM or a documented 8 GiB/32 GiB configuration.");
        builder.AppendLine("  Measurements exercise the production scan service and Windows adapter on a synthetic fixture only. Packaged-app GUI scan behaviour, interactive cancellation, memory pressure, real user folders and hardware variation are not measured.");
        builder.AppendLine("  Peak private memory is sampled at the recorded interval, not an OS-maintained true peak, and includes the benchmark process runtime and tool overhead.");
        builder.AppendLine("  OS file-cache state is not controlled and system caches were not flushed. Repeated samples are not cold-cache or warm-cache measurements.");
        builder.AppendLine("  No roadmap numeric scan target exists; all observed values are informational. All interactive manual checks remain unrun.");
        return builder.ToString();
    }

    private static void AppendMetric(StringBuilder builder, string label, MetricSummary? summary)
    {
        if (summary is null)
        {
            builder.AppendLine($"  {label}: not measured");
            return;
        }

        builder.AppendLine(
            $"  {label}: count {summary.Count}; min {Format(summary.Min)}; max {Format(summary.Max)}; " +
            $"mean {Format(summary.Mean)}; median {Format(summary.Median)}; sample std dev {Format(summary.StandardDeviation)}");
    }

    private static string Format(double? value) =>
        value is null ? "n/a" : value.Value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string FormatMiB(long bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.###", CultureInfo.InvariantCulture);

    private static string FormatBytes(long? bytes)
    {
        if (bytes is null)
        {
            return "unknown";
        }

        var gib = bytes.Value / (1024.0 * 1024.0 * 1024.0);
        return $"{bytes.Value.ToString(CultureInfo.InvariantCulture)} bytes ({gib.ToString("0.##", CultureInfo.InvariantCulture)} GiB)";
    }
}
