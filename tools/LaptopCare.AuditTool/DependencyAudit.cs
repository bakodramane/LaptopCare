using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace LaptopCare.AuditTool;

public interface ICommandRunner
{
    Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public sealed class ProcessCommandRunner : ICommandRunner
{
    public async Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new AuditException($"Could not start '{fileName}'.");
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new AuditException($"Could not start '{fileName}'. Ensure the .NET SDK is installed and on PATH.");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process already exited.
            }

            return new CommandResult(-1, string.Empty, string.Empty, TimedOut: true);
        }

        var output = await outputTask;
        var error = await errorTask;
        return new CommandResult(process.ExitCode, output, error, TimedOut: false);
    }
}

/// <summary>Runs the dependency and SBOM audit with no shipped runtime changes.</summary>
public sealed class DependencyAudit
{
    private readonly ICommandRunner _commandRunner;
    private readonly IAdvisorySource _advisorySource;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _commandTimeout;

    public DependencyAudit(
        ICommandRunner commandRunner,
        IAdvisorySource advisorySource,
        TimeProvider clock,
        TimeSpan? commandTimeout = null)
    {
        _commandRunner = commandRunner;
        _advisorySource = advisorySource;
        _clock = clock;
        _commandTimeout = commandTimeout ?? TimeSpan.FromMinutes(4);
    }

    public async Task<AuditOutcome> RunAsync(AuditRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.SolutionPath))
        {
            throw new AuditException("A solution path is required.");
        }

        if (string.IsNullOrWhiteSpace(request.SbomPath))
        {
            throw new AuditException("An SBOM path is required.");
        }

        var vulnerableResult = await RunPackageCommandAsync(
            request.SolutionPath,
            ["--vulnerable", "--include-transitive"],
            "NuGet vulnerability scan",
            cancellationToken);
        var vulnerable = NuGetAuditParser.ParseVulnerableJson(vulnerableResult.StandardOutput);

        var deprecatedResult = await RunPackageCommandAsync(
            request.SolutionPath,
            ["--deprecated"],
            "NuGet deprecation scan",
            cancellationToken);
        var deprecated = NuGetAuditParser.ParseDeprecatedJson(deprecatedResult.StandardOutput);

        string sbomText;
        try
        {
            sbomText = await File.ReadAllTextAsync(request.SbomPath, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new AuditException("The CycloneDX SBOM file could not be read.");
        }

        var sbom = SbomInspector.Inspect(sbomText);
        var sbomFindings = new List<SbomVulnerabilityFinding>();
        foreach (var component in sbom.Components)
        {
            if (component.Purl is null)
            {
                continue;
            }

            var identity = SbomInspector.ParseNuGetPurl(component.Purl);
            var advisories = await _advisorySource.QueryAsync(identity.Name, identity.Version, cancellationToken);
            foreach (var advisory in advisories)
            {
                sbomFindings.Add(new SbomVulnerabilityFinding(
                    component.Name,
                    component.Version,
                    component.Purl,
                    advisory));
            }
        }

        var completedUtc = _clock.GetUtcNow();
        var outcome = new AuditOutcome(
            vulnerable,
            deprecated,
            sbom,
            sbomFindings,
            completedUtc,
            string.Empty);
        var summary = AuditSummaryFormatter.Format(
            request,
            outcome,
            _advisorySource.Description,
            completedUtc);
        return outcome with { Summary = summary };
    }

    private async Task<CommandResult> RunPackageCommandAsync(
        string solutionPath,
        IReadOnlyList<string> modeArguments,
        string description,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "list",
            solutionPath,
            "package",
        };
        arguments.AddRange(modeArguments);
        arguments.Add("--format");
        arguments.Add("json");
        arguments.Add("--no-restore");

        var result = await _commandRunner.RunAsync("dotnet", arguments, _commandTimeout, cancellationToken);
        if (result.TimedOut)
        {
            throw new AuditException($"The {description} timed out. No clean result is reported.");
        }

        if (result.ExitCode != 0)
        {
            var detail = FirstLine(result.StandardError);
            var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" Details: {detail}";
            throw new AuditException(
                $"The {description} failed with exit code {result.ExitCode}. Feed, restore or network errors fail the audit.{suffix}");
        }

        return result;
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var line = text.Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Trim())
            .FirstOrDefault(part => part.Length > 0) ?? string.Empty;
        return line.Length <= 300 ? line : line[..300] + "...";
    }
}

public static class AuditSummaryFormatter
{
    public static string Format(
        AuditRequest request,
        AuditOutcome outcome,
        string advisorySourceDescription,
        DateTimeOffset completedUtc)
    {
        var sb = new StringBuilder();
        sb.Append("LaptopCare dependency and SBOM security audit\n");
        sb.Append("Result: ").Append(outcome.HasVulnerabilities ? "FINDINGS (CI fail)" : "PASSED").Append('\n');
        sb.Append("Generated (UTC): ")
            .Append(completedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            .Append('\n');
        sb.Append("Tool: LaptopCare.AuditTool (CI-only helper; not shipped and not a production dependency)\n\n");

        sb.Append("Scope scanned\n");
        sb.Append("- Solution package graph: ")
            .Append(outcome.VulnerablePackages.ProjectNames.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" project(s): ")
            .Append(SafeList(outcome.VulnerablePackages.ProjectNames))
            .Append('\n');
        sb.Append("- Package entries listed by the .NET SDK: ")
            .Append(outcome.VulnerablePackages.PackageEntryCount.ToString(CultureInfo.InvariantCulture))
            .Append(" in vulnerability output; ")
            .Append(outcome.DeprecatedPackages.PackageEntryCount.ToString(CultureInfo.InvariantCulture))
            .Append(" in deprecation output\n");
        sb.Append("- Commands: dotnet list package --vulnerable --include-transitive --format json --no-restore; dotnet list package --deprecated --format json --no-restore\n");
        sb.Append("- Package sources reported by the .NET SDK: ")
            .Append(outcome.VulnerablePackages.Sources.Count > 0 ? SafeList(outcome.VulnerablePackages.Sources) : "(none reported)")
            .Append('\n');
        sb.Append("- Shipped SBOM: ")
            .Append(SafeFileName(request.SbomPath))
            .Append(" (CycloneDX 1.6 JSON)\n");
        sb.Append("- Application metadata: ")
            .Append(SafeToken(outcome.Sbom.ApplicationName))
            .Append(' ')
            .Append(SafeToken(outcome.Sbom.ApplicationVersion))
            .Append("; source commit ")
            .Append(SafeToken(outcome.Sbom.SourceCommit))
            .Append("; target ")
            .Append(SafeToken(outcome.Sbom.TargetRid))
            .Append("; configuration ")
            .Append(SafeToken(outcome.Sbom.Configuration))
            .Append("; SDK ")
            .Append(SafeToken(outcome.Sbom.SdkVersion))
            .Append('\n');
        sb.Append("- SBOM structural integrity: passed (")
            .Append(outcome.Sbom.Components.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" components, ")
            .Append(outcome.Sbom.DependencyEntryCount.ToString(CultureInfo.InvariantCulture))
            .Append(" dependency entries, metadata and hash formats valid)\n");
        sb.Append("- SBOM components inspected (")
            .Append(outcome.Sbom.Components.Count.ToString(CultureInfo.InvariantCulture))
            .Append("):\n");
        foreach (var component in outcome.Sbom.Components)
        {
            sb.Append("  - ")
                .Append(SafeToken(component.Type))
                .Append(' ')
                .Append(SafeToken(component.Name))
                .Append(' ')
                .Append(SafeToken(component.Version))
                .Append(component.Purl is null ? " (internal, no purl; no advisory lookup)" : $" ({SafeToken(component.Purl)})")
                .Append('\n');
        }

        sb.Append('\n');
        sb.Append("Package vulnerabilities (gating)\n");
        if (outcome.VulnerablePackages.Findings.Count == 0)
        {
            sb.Append("- None reported for the solution package graph.\n");
        }
        else
        {
            sb.Append("- ")
                .Append(outcome.VulnerablePackages.Findings.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" finding(s):\n");
            foreach (var finding in outcome.VulnerablePackages.Findings)
            {
                sb.Append("  - [")
                    .Append(NuGetAuditParser.SeverityLabel(finding.Severity))
                    .Append("] ")
                    .Append(SafeToken(finding.PackageId))
                    .Append(' ')
                    .Append(SafeToken(finding.ResolvedVersion))
                    .Append(" in ")
                    .Append(SafeToken(finding.Project))
                    .Append(" (")
                    .Append(SafeToken(finding.Framework))
                    .Append(", ")
                    .Append(finding.IsTransitive ? "transitive" : "top-level")
                    .Append("); source: ")
                    .Append(SafeToken(finding.AdvisorySource))
                    .Append("; advisory: ")
                    .Append(SafeToken(finding.AdvisoryUrl))
                    .Append('\n');
            }
        }

        sb.Append('\n');
        sb.Append("SBOM component vulnerabilities (gating)\n");
        if (outcome.SbomFindings.Count == 0)
        {
            sb.Append("- None reported by the advisory lookup for SBOM NuGet components.\n");
        }
        else
        {
            sb.Append("- ")
                .Append(outcome.SbomFindings.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" finding(s):\n");
            foreach (var finding in outcome.SbomFindings)
            {
                sb.Append("  - [")
                    .Append(SafeToken(finding.Advisory.Severity))
                    .Append("] ")
                    .Append(SafeToken(finding.ComponentName))
                    .Append(' ')
                    .Append(SafeToken(finding.Version))
                    .Append(": ")
                    .Append(SafeToken(finding.Advisory.Id));
                if (finding.Advisory.Aliases.Count > 0)
                {
                    sb.Append(" (aliases: ")
                        .Append(SafeList(finding.Advisory.Aliases))
                        .Append(')');
                }

                if (finding.Advisory.ModifiedUtc is not null)
                {
                    sb.Append("; modified ")
                        .Append(SafeToken(finding.Advisory.ModifiedUtc));
                }

                sb.Append('\n');
            }
        }

        sb.Append('\n');
        sb.Append("Deprecated packages (informational, non-gating)\n");
        if (outcome.DeprecatedPackages.Findings.Count == 0)
        {
            sb.Append("- None reported.\n");
        }
        else
        {
            foreach (var finding in outcome.DeprecatedPackages.Findings)
            {
                sb.Append("  - ")
                    .Append(SafeToken(finding.PackageId))
                    .Append(' ')
                    .Append(SafeToken(finding.ResolvedVersion))
                    .Append(" in ")
                    .Append(SafeToken(finding.Project))
                    .Append(" (")
                    .Append(SafeToken(finding.Framework))
                    .Append("): ")
                    .Append(SafeList(finding.Reasons));
                if (!string.IsNullOrWhiteSpace(finding.AlternativePackage))
                {
                    sb.Append("; alternative: ")
                        .Append(SafeToken(finding.AlternativePackage));
                }

                sb.Append('\n');
            }
        }

        sb.Append('\n');
        sb.Append("Advisory sources and dates\n");
        sb.Append("- NuGet vulnerability and deprecation data: returned by the .NET SDK from the package sources above at scan time (UTC ")
            .Append(completedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            .Append("). The SDK output does not include an advisory database version or snapshot date.\n");
        sb.Append("- SBOM component advisory lookup: ")
            .Append(SafeToken(advisorySourceDescription))
            .Append(", queried at UTC ")
            .Append(completedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            .Append(". OSV query responses do not include a database version or snapshot date; finding modified dates are shown when returned.\n");
        sb.Append("- Both checks use live online sources. A network, feed or API failure, malformed response or timeout fails the audit and is never treated as a clean result.\n");

        sb.Append('\n');
        sb.Append("Not covered / limits\n");
        sb.Append("- Not a penetration test, secure-code review, vulnerability-free guarantee, security certification or release approval.\n");
        sb.Append("- Does not audit individual native DLLs inside the .NET or Windows Desktop runtime packs, Windows OS components, drivers, the Inno Setup installer engine, the .NET SDK/build tools, apphost template, or packages outside the solution and shipped SBOM.\n");
        sb.Append("- No VEX, reachability or exploitability analysis, CVSS rescoring, licence/legal audit, secret scan, malware scan, code-signing/Authenticode check or publisher identity verification.\n");
        sb.Append("- Does not replace LaptopCare.PackageTool verify-dir, verify-zip, verify-installed or checksum verification; this report checks SBOM structure and hash formats only and does not recompute payload hashes.\n");
        sb.Append("- Does not cover runtime behaviour, dynamic testing, 0-day or unpublished advisories, or release approval. Deprecated packages are reported but do not fail CI; any reported vulnerability (any severity) fails CI.\n");
        return sb.ToString();
    }

    private static string SafeFileName(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? "(unknown)" : SafeToken(parts[^1]);
    }

    private static string SafeList(IReadOnlyList<string> values)
    {
        return values.Count == 0
            ? "(none)"
            : string.Join(", ", values.Select(value => SafeToken(value)));
    }

    private static string SafeToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "(unknown)";
        }

        var cleaned = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return cleaned.Length <= 240 ? cleaned : cleaned[..240] + "...";
    }
}
