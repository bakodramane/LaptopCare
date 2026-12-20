using System.Net.Http;
using System.Text;
using LaptopCare.AuditTool;

var options = ParseOptions(args.Skip(1).ToArray());
string? summaryPath = null;
try
{
    if (args.Length == 0 || args[0] != "audit")
    {
        PrintUsage();
        return 2;
    }

    summaryPath = Required(options, "summary");
    var request = new AuditRequest(
        Required(options, "solution"),
        Required(options, "sbom"),
        summaryPath);
    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    var audit = new DependencyAudit(
        new ProcessCommandRunner(),
        new OsvAdvisorySource(httpClient),
        TimeProvider.System);
    var outcome = await audit.RunAsync(request);
    await WriteSummaryAsync(summaryPath, outcome.Summary);
    Console.WriteLine(outcome.Summary);
    return outcome.HasVulnerabilities ? 1 : 0;
}
catch (AuditException exception)
{
    Console.Error.WriteLine($"error: {exception.Message}");
    if (summaryPath is not null)
    {
        await TryWriteFailureSummaryAsync(summaryPath);
    }

    return 2;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"error: unexpected audit failure ({exception.GetType().Name}): {exception.Message}");
    if (summaryPath is not null)
    {
        await TryWriteFailureSummaryAsync(summaryPath);
    }

    return 2;
}

static async Task WriteSummaryAsync(string path, string summary)
{
    var directory = Path.GetDirectoryName(Path.GetFullPath(path));
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

    await File.WriteAllTextAsync(path, summary, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}

static async Task TryWriteFailureSummaryAsync(string path)
{
    try
    {
        await WriteSummaryAsync(
            path,
            "LaptopCare dependency and SBOM security audit\n" +
            "Result: FAILED\n" +
            "The audit did not complete. See the CI log or local console output for the error. No clean result is reported.\n");
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine("error: the failure summary could not be written.");
    }
}

static Dictionary<string, string> ParseOptions(string[] arguments)
{
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    if (arguments.Length == 0)
    {
        return options;
    }

    for (var index = 0; index < arguments.Length; index += 2)
    {
        if (!arguments[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= arguments.Length)
        {
            throw new AuditException($"Invalid argument: {arguments[index]}");
        }

        var name = arguments[index][2..];
        if (!options.TryAdd(name, arguments[index + 1]))
        {
            throw new AuditException($"Duplicate option: --{name}");
        }
    }

    return options;
}

static string Required(Dictionary<string, string> options, string name)
{
    if (!options.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
    {
        throw new AuditException($"Missing required option --{name}.");
    }

    return value;
}

static void PrintUsage()
{
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  LaptopCare.AuditTool audit --solution <LaptopCare.sln> --sbom <LaptopCare-win-x64.cdx.json> --summary <summary.txt>");
}
