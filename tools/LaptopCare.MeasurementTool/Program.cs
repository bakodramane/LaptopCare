using System.Globalization;
using LaptopCare.MeasurementTool;

return MeasurementProgram.Run(args);

internal static class MeasurementProgram
{
    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] != "run")
        {
            Console.Error.WriteLine("MEASUREMENT_ERROR: Expected the 'run' command.");
            return 2;
        }

        if (!TryParseArguments(args.Skip(1).ToArray(), out var options, out var outputJson, out var outputSummary, out var parseError))
        {
            Console.Error.WriteLine($"MEASUREMENT_ERROR: {parseError}");
            return 2;
        }

        MeasurementReport report;
        try
        {
            report = MeasurementRunner.Run(options);
        }
        catch (Exception)
        {
            var emptyOptions = new MeasurementRunOptions
            {
                ExecutablePath = options.ExecutablePath,
                Samples = options.Samples,
                SettleMilliseconds = options.SettleMilliseconds,
                IdleMilliseconds = options.IdleMilliseconds,
                StartupTimeoutMilliseconds = options.StartupTimeoutMilliseconds,
                CloseTimeoutMilliseconds = options.CloseTimeoutMilliseconds,
                PrivilegeContext = options.PrivilegeContext,
                AdministratorRoleInToken = options.AdministratorRoleInToken,
                TokenElevated = options.TokenElevated,
                InteractiveSession = options.InteractiveSession
            };
            report = MeasurementRunner.CreateFailureReport(
                "UnexpectedMeasurementError",
                ["The measurement runner failed unexpectedly."],
                new ApplicationInfo(),
                new EnvironmentInfo
                {
                    PrivilegeContext = options.PrivilegeContext,
                    AdministratorRoleInToken = options.AdministratorRoleInToken,
                    TokenElevated = options.TokenElevated,
                    InteractiveSession = options.InteractiveSession
                },
                new MethodologyInfo { RequestedSampleCount = options.Samples },
                [],
                emptyOptions);
        }

        try
        {
            MeasurementReportWriter.WriteJson(outputJson, report);
            MeasurementReportWriter.WriteSummary(outputSummary, report);
        }
        catch (Exception)
        {
            Console.Error.WriteLine("MEASUREMENT_ERROR: ReportWriteFailed");
            return 3;
        }

        return report.MeasurementStatus == "Passed" ? 0 : 1;
    }

    private static bool TryParseArguments(
        string[] args,
        out MeasurementRunOptions options,
        out string outputJson,
        out string outputSummary,
        out string error)
    {
        options = new MeasurementRunOptions();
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

        if (!values.TryGetValue("executable", out var executable) || string.IsNullOrWhiteSpace(executable) ||
            !values.TryGetValue("output-json", out var jsonPath) || string.IsNullOrWhiteSpace(jsonPath) ||
            !values.TryGetValue("output-summary", out var summaryPath) || string.IsNullOrWhiteSpace(summaryPath) ||
            !values.TryGetValue("privilege-context", out var privilegeContext) || string.IsNullOrWhiteSpace(privilegeContext) ||
            privilegeContext.Length > 100)
        {
            error = "MissingOrInvalidArguments";
            return false;
        }

        if (!TryParseInt(values, "samples", 3, 1, 10, out var samples) ||
            !TryParseInt(values, "settle-ms", 10000, 1000, 120000, out var settleMs) ||
            !TryParseInt(values, "idle-ms", 15000, 1000, 120000, out var idleMs) ||
            !TryParseInt(values, "startup-timeout-ms", 30000, 1000, 120000, out var startupTimeoutMs) ||
            !TryParseInt(values, "close-timeout-ms", 10000, 1000, 60000, out var closeTimeoutMs) ||
            !TryParseBool(values, "administrator-role", false, out var administratorRole) ||
            !TryParseBool(values, "token-elevated", false, out var tokenElevated) ||
            !TryParseBool(values, "interactive", true, out var interactive))
        {
            error = "InvalidNumericOrBooleanArgument";
            return false;
        }

        options = new MeasurementRunOptions
        {
            ExecutablePath = executable,
            Samples = samples,
            SettleMilliseconds = settleMs,
            IdleMilliseconds = idleMs,
            StartupTimeoutMilliseconds = startupTimeoutMs,
            CloseTimeoutMilliseconds = closeTimeoutMs,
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
