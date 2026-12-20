namespace LaptopCare.AuditTool;

public sealed class AuditException : Exception
{
    public AuditException(string message)
        : base(message)
    {
    }
}

public enum PackageSeverity
{
    Unknown,
    Low,
    Moderate,
    High,
    Critical,
}

public sealed record PackageVulnerabilityFinding(
    string Project,
    string Framework,
    string PackageId,
    string? RequestedVersion,
    string ResolvedVersion,
    PackageSeverity Severity,
    string AdvisoryUrl,
    string AdvisorySource,
    bool IsTransitive);

public sealed record DeprecatedPackageFinding(
    string Project,
    string Framework,
    string PackageId,
    string ResolvedVersion,
    IReadOnlyList<string> Reasons,
    string? AlternativePackage);

public sealed record VulnerablePackageScanResult(
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> ProjectNames,
    int PackageEntryCount,
    IReadOnlyList<PackageVulnerabilityFinding> Findings);

public sealed record DeprecatedPackageScanResult(
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> ProjectNames,
    int PackageEntryCount,
    IReadOnlyList<DeprecatedPackageFinding> Findings);

public sealed record SbomHash(string Algorithm, string Content);

public sealed record SbomComponent(
    string Type,
    string Name,
    string Version,
    string BomReference,
    string? Purl,
    IReadOnlyList<SbomHash> Hashes);

public sealed record SbomInspection(
    string ApplicationName,
    string ApplicationVersion,
    string SourceCommit,
    string TargetRid,
    string Configuration,
    string SdkVersion,
    string PayloadDigest,
    IReadOnlyList<SbomComponent> Components,
    int DependencyEntryCount);

public sealed record OsvAdvisory(
    string Id,
    IReadOnlyList<string> Aliases,
    string Severity,
    string? ModifiedUtc);

public sealed record SbomVulnerabilityFinding(
    string ComponentName,
    string Version,
    string Purl,
    OsvAdvisory Advisory);

public sealed record CommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut);

public sealed record AuditRequest(
    string SolutionPath,
    string SbomPath,
    string SummaryPath);

public sealed record AuditOutcome(
    VulnerablePackageScanResult VulnerablePackages,
    DeprecatedPackageScanResult DeprecatedPackages,
    SbomInspection Sbom,
    IReadOnlyList<SbomVulnerabilityFinding> SbomFindings,
    DateTimeOffset CompletedUtc,
    string Summary)
{
    public bool HasVulnerabilities =>
        VulnerablePackages.Findings.Count > 0 || SbomFindings.Count > 0;
}
