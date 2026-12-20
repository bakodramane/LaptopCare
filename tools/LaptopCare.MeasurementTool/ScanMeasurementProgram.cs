using System.Globalization;
using LaptopCare.Application.Abstractions;
using LaptopCare.MeasurementTool;

namespace LaptopCare.MeasurementTool;

public static class ScanMeasurementProgram
{
    public static int Run(
        string[] args,
        Func<IStorageFileSystem> fileSystemFactory,
        IScanFixtureFactory fixtureFactory,
        string? temporaryParentDirectory = null)
    {
        if (args.Length == 0 || args[0] != "run")
        {
            Console.Error.WriteLine("SCAN_MEASUREMENT_ERROR: Expected the 'run' command.");
            return 2;
        }

        if (!TryParseArguments(
                args.Skip(1).ToArray(),
                out var options,
                out var outputJson,
                out var outputSummary,
                out var parseError))
        {
            Console.Error.WriteLine($"SCAN_MEASUREMENT_ERROR: {parseError}");
            return 2;
        }

        ScanMeasurementReport report;
        try
        {
            report = ScanMeasurementRunner.RunAsync(
                    options,
                    fileSystemFactory(),
                    fixtureFactory,
                    temporaryParentDirectory ?? Path.GetTempPath())
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception)
        {
            var plan = options.FixturePlan ?? ScanFixturePlan.Default.WithSeed(options.FixtureSeed);
            report = ScanMeasurementRunner.CreateFailureReport(
                "UnexpectedMeasurementError",
                ["The scan measurement runner failed unexpectedly."],
                ScanMeasurementRunner.BuildApplicationInfo(options),
                new EnvironmentInfo
                {
                    PrivilegeContext = options.PrivilegeContext,
                    AdministratorRoleInToken = options.AdministratorRoleInToken,
                    TokenElevated = options.TokenElevated,
                    InteractiveSession = options.InteractiveSession
                },
                plan.Info,
                new ScanMethodologyInfo
                {
                    RequestedFullScanSamples = options.FullScanSamples,
                    RequestedCancellationSamples = options.CancellationSamples
                },
                [],
                fixtureCleanupVerified: false);
        }

        try
        {
            ScanMeasurementReportWriter.WriteJson(outputJson, report);
            ScanMeasurementReportWriter.WriteSummary(outputSummary, report);
        }
        catch (Exception)
        {
            Console.Error.WriteLine("SCAN_MEASUREMENT_ERROR: ReportWriteFailed");
            return 3;
        }

        return report.MeasurementStatus == "Passed" ? 0 : 1;
    }

    private static bool TryParseArguments(
        string[] args,
        out ScanMeasurementOptions options,
        out string outputJson,
        out string outputSummary,
        out string error)
    {
        options = new ScanMeasurementOptions();
        outputJson = string.Empty;
        outputSummary = string.Empty;
        error = string.Empty;

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length || !args[index].StartsWith("--", StringComparison.Ordinal))
            {
                error = "InvalidArguments";
                return false;
            }

            values[args[index][2..]] = args[index + 1];
        }

        if (!values.TryGetValue("source-commit", out var sourceCommit) ||
            sourceCommit.Length != 40 ||
            sourceCommit.Any(static character => !Uri.IsHexDigit(character)) ||
            sourceCommit.Any(char.IsUpper) ||
            !values.TryGetValue("application-version", out var applicationVersion) ||
            string.IsNullOrWhiteSpace(applicationVersion) ||
            applicationVersion.Length > 100 ||
            applicationVersion.Any(char.IsControl) ||
            !values.TryGetValue("output-json", out var jsonPath) ||
            string.IsNullOrWhiteSpace(jsonPath) ||
            !values.TryGetValue("output-summary", out var summaryPath) ||
            string.IsNullOrWhiteSpace(summaryPath) ||
            !values.TryGetValue("privilege-context", out var privilegeContext) ||
            string.IsNullOrWhiteSpace(privilegeContext) ||
            privilegeContext.Length > 100)
        {
            error = "MissingOrInvalidArguments";
            return false;
        }

        if (!TryParseInt(values, "full-samples", 3, 1, 10, out var fullSamples) ||
            !TryParseInt(values, "cancellation-samples", 3, 1, 10, out var cancellationSamples) ||
            !TryParseInt(values, "memory-interval-ms", 20, 1, 1000, out var memoryIntervalMs) ||
            !TryParseInt(values, "scan-timeout-ms", 60000, 1000, 300000, out var scanTimeoutMs) ||
            !TryParseInt(values, "cancellation-timeout-ms", 10000, 1000, 60000, out var cancellationTimeoutMs) ||
            !TryParseInt(values, "max-concurrency", 4, 2, 8, out var maxConcurrency) ||
            !TryParseSignedInt(values, "fixture-seed", ScanFixturePlan.DefaultSeed, out var fixtureSeed) ||
            !TryParseBool(values, "administrator-role", false, out var administratorRole) ||
            !TryParseBool(values, "token-elevated", false, out var tokenElevated) ||
            !TryParseBool(values, "interactive", true, out var interactive))
        {
            error = "InvalidNumericOrBooleanArgument";
            return false;
        }

        options = new ScanMeasurementOptions
        {
            SourceCommit = sourceCommit,
            ApplicationVersion = applicationVersion,
            FullScanSamples = fullSamples,
            CancellationSamples = cancellationSamples,
            MemorySampleIntervalMilliseconds = memoryIntervalMs,
            ScanTimeoutMilliseconds = scanTimeoutMs,
            CancellationTimeoutMilliseconds = cancellationTimeoutMs,
            MaxConcurrency = maxConcurrency,
            FixtureSeed = fixtureSeed,
            PrivilegeContext = privilegeContext,
            AdministratorRoleInToken = administratorRole,
            TokenElevated = tokenElevated,
            InteractiveSession = interactive
        };
        outputJson = jsonPath;
        outputSummary = summaryPath;
        return true;
    }

    private static bool TryParseInt(
        IReadOnlyDictionary<string, string> values,
        string name,
        int defaultValue,
        int minimum,
        int maximum,
        out int result)
    {
        if (!values.TryGetValue(name, out var text))
        {
            result = defaultValue;
            return true;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out result) ||
            result < minimum ||
            result > maximum)
        {
            result = 0;
            return false;
        }

        return true;
    }

    private static bool TryParseSignedInt(
        IReadOnlyDictionary<string, string> values,
        string name,
        int defaultValue,
        out int result)
    {
        if (!values.TryGetValue(name, out var text))
        {
            result = defaultValue;
            return true;
        }

        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
        {
            result = 0;
            return false;
        }

        return true;
    }

    private static bool TryParseBool(
        IReadOnlyDictionary<string, string> values,
        string name,
        bool defaultValue,
        out bool result)
    {
        if (!values.TryGetValue(name, out var text))
        {
            result = defaultValue;
            return true;
        }

        if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }

        if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }

        result = false;
        return false;
    }
}
