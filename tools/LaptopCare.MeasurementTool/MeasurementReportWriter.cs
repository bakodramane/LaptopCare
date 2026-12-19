using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LaptopCare.MeasurementTool;

public static class MeasurementReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static void WriteJson(string path, MeasurementReport report)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(report, JsonOptions);
        File.WriteAllText(path, json + "\n", new UTF8Encoding(false));
    }

    public static void WriteSummary(string path, MeasurementReport report)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, FormatSummary(report), new UTF8Encoding(false));
    }

    public static string FormatSummary(MeasurementReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var invariant = CultureInfo.InvariantCulture;
        var builder = new StringBuilder();
        builder.AppendLine("LaptopCare startup and idle measurement");
        builder.AppendLine($"Status: {report.MeasurementStatus}");
        if (!string.IsNullOrWhiteSpace(report.FailureCode))
        {
            builder.AppendLine($"Failure code: {report.FailureCode}");
            foreach (var detail in report.FailureDetails)
            {
                builder.AppendLine($"Failure detail: {detail}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Application");
        builder.AppendLine($"  Name: {report.Application.Name}");
        builder.AppendLine($"  Version: {report.Application.Version}");
        builder.AppendLine($"  Source commit: {report.Application.SourceCommit}");
        builder.AppendLine($"  Target RID: {report.Application.TargetRid}; configuration: {report.Application.Configuration}");
        builder.AppendLine($"  Signing status: {report.Application.SigningStatus}; build kind: {report.Application.BuildKind}");
        builder.AppendLine($"  Bundled runtime: Microsoft.NETCore.App {report.Application.RuntimeMicrosoftNetCoreApp}; Microsoft.WindowsDesktop.App {report.Application.RuntimeMicrosoftWindowsDesktopApp}");
        builder.AppendLine();
        builder.AppendLine("Runner");
        builder.AppendLine($"  OS: {report.Environment.OsVersion}");
        builder.AppendLine($"  OS architecture: {report.Environment.OsArchitecture}; process architecture: {report.Environment.ProcessArchitecture}");
        builder.AppendLine($"  Measurement tool runtime: {report.Environment.RuntimeVersion}");
        builder.AppendLine($"  Logical processors: {report.Environment.LogicalProcessorCount}");
        builder.AppendLine($"  Total physical memory: {FormatBytes(report.Environment.TotalPhysicalMemoryBytes)}");
        builder.AppendLine($"  Available physical memory at start: {FormatBytes(report.Environment.AvailablePhysicalMemoryBytesAtStart)}");
        builder.AppendLine($"  Available physical memory at end: {FormatBytes(report.Environment.AvailablePhysicalMemoryBytesAtEnd)}");
        builder.AppendLine($"  Privilege context: {report.Environment.PrivilegeContext}");
        builder.AppendLine($"  Administrator role in token: {report.Environment.AdministratorRoleInToken}; token elevated: {report.Environment.TokenElevated}; interactive session: {report.Environment.InteractiveSession}");
        builder.AppendLine($"  Runner is a documented 8 GiB or 32 GiB target configuration: {(report.PerformanceObservations.RunnerIsDocumentedTargetConfiguration ? "yes" : "no")}");
        if (!report.PerformanceObservations.RunnerIsDocumentedTargetConfiguration)
        {
            builder.AppendLine("  These measurements do not satisfy the roadmap's documented 8 GiB or 32 GiB target configurations.");
        }

        builder.AppendLine();
        builder.AppendLine("Methodology");
        builder.AppendLine($"  Readiness: {report.Methodology.ReadinessDefinition}");
        builder.AppendLine($"  Startup timing: {report.Methodology.StartupTimingDefinition}");
        builder.AppendLine($"  Cache state: {report.Methodology.CacheState}");
        builder.AppendLine($"  Idle memory: {report.Methodology.IdleMemoryDefinition}");
        builder.AppendLine($"  Idle CPU: {report.Methodology.IdleCpuDefinition}");
        builder.AppendLine($"  Shutdown: {report.Methodology.ShutdownDefinition}");
        builder.AppendLine($"  Requested samples: {report.Methodology.RequestedSampleCount}; settling interval: {report.Methodology.SettlingIntervalMilliseconds} ms; idle interval: {report.Methodology.IdleIntervalMilliseconds} ms");
        builder.AppendLine($"  Startup timeout: {report.Methodology.StartupTimeoutMilliseconds} ms; close timeout: {report.Methodology.CloseTimeoutMilliseconds} ms");
        builder.AppendLine($"  Failure policy: {report.Methodology.FailurePolicy}");
        builder.AppendLine();
        builder.AppendLine("Samples");
        foreach (var sample in report.Samples)
        {
            if (sample.Outcome == MeasurementKinds.CompletedOutcome)
            {
                var memoryMiB = sample.SettledPrivateMemoryBytes!.Value / (1024.0 * 1024.0);
                builder.AppendLine(
                    $"  {sample.SampleIndex} {sample.LaunchKind}: startup {Format(sample.StartupMilliseconds)} ms; " +
                    $"settled private memory {Format(memoryMiB)} MiB ({sample.SettledPrivateMemoryBytes} bytes); " +
                    $"average idle CPU {Format(sample.AverageIdleCpuPercent)}%; idle window {sample.IdleWindowMilliseconds} ms; exit code {sample.ExitCode}");
            }
            else
            {
                builder.AppendLine(
                    $"  {sample.SampleIndex} {sample.LaunchKind}: FAILED at {sample.FailureStage} ({sample.FailureKind}); exit code {sample.ExitCode?.ToString(invariant) ?? "unknown"}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Summary statistics (completed valid samples)");
        AppendMetric(builder, "Startup, all completed (ms)", report.Summary.StartupMilliseconds);
        builder.AppendLine($"  Startup, first measured launch (ms): {Format(report.Summary.FirstMeasuredStartupMilliseconds)}");
        AppendMetric(builder, "Startup, repeat launches (ms)", report.Summary.RepeatStartupMilliseconds);
        AppendMetric(builder, "Settled private memory (bytes)", report.Summary.SettledPrivateMemoryBytes);
        if (report.Summary.SettledPrivateMemoryBytes is { } memorySummary)
        {
            builder.AppendLine($"  Settled private memory median: {Format(memorySummary.Median / (1024.0 * 1024.0))} MiB");
        }

        AppendMetric(builder, "Average idle CPU (% of logical processor capacity)", report.Summary.AverageIdleCpuPercent);
        builder.AppendLine();
        AppendComparison(builder, "Usable dashboard", report.PerformanceObservations.Comparisons.StartupMilliseconds, "ms", "at or below");
        AppendComparison(builder, "Idle private memory", report.PerformanceObservations.Comparisons.SettledPrivateMemoryMiB, "MiB", "below");
        AppendComparison(builder, "Average idle CPU", report.PerformanceObservations.Comparisons.AverageIdleCpuPercent, "%", "below");
        builder.AppendLine($"Observation note: {report.PerformanceObservations.Note}");
        builder.AppendLine();
        builder.AppendLine("Limitations");
        builder.AppendLine("  The runner is a disposable GitHub-hosted Windows runner with a temporary standard local account and fresh profile; it is not a clean Windows 11 VM or a documented 8 GiB/32 GiB configuration.");
        builder.AppendLine("  OS file-cache state is not controlled and system caches were not flushed. The first measured launch and repeat launches are not cold-cache or warm-cache measurements.");
        builder.AppendLine("  Only the packaged Home dashboard readiness point is observed; interactive GUI, UAC, SmartScreen, scan duration, peak memory and cancellation latency are not measured by this harness.");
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

    private static void AppendComparison(
        StringBuilder builder,
        string label,
        TargetComparison comparison,
        string unit,
        string direction)
    {
        if (comparison.ObservedMedian is null)
        {
            builder.AppendLine($"  {label}: not measured (roadmap target {Format(comparison.RoadmapTarget)} {unit}, informational only)");
            return;
        }

        builder.AppendLine(
            $"  {label}: observed median {Format(comparison.ObservedMedian)} {unit}; " +
            $"roadmap target {direction} {Format(comparison.RoadmapTarget)} {unit}; " +
            $"informational comparison: {comparison.Comparison}");
    }

    private static string Format(double? value) =>
        value is null ? "n/a" : value.Value.ToString("0.###", CultureInfo.InvariantCulture);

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
