using System.Text.Json;

namespace LaptopCare.AuditTool;

/// <summary>Parses the JSON output of <c>dotnet list package</c>.</summary>
public static class NuGetAuditParser
{
    public static VulnerablePackageScanResult ParseVulnerableJson(string json)
    {
        using var document = ParseRoot(json, "NuGet vulnerability output");
        var root = document.RootElement;
        var sources = ReadStringArray(root, "sources", "NuGet vulnerability output", required: true);
        var projects = ReadRequiredArray(root, "projects", "NuGet vulnerability output");

        var projectNames = new List<string>();
        var findings = new List<PackageVulnerabilityFinding>();
        var packageEntryCount = 0;

        foreach (var project in projects.EnumerateArray())
        {
            RequireObject(project, "NuGet vulnerability project");
            var projectName = SafeProjectName(RequireString(project, "path", "NuGet vulnerability project"));
            projectNames.Add(projectName);

            if (!project.TryGetProperty("frameworks", out var frameworks))
            {
                continue;
            }

            RequireArray(frameworks, $"NuGet vulnerability project {projectName} frameworks");
            foreach (var framework in frameworks.EnumerateArray())
            {
                RequireObject(framework, $"NuGet vulnerability framework for {projectName}");
                var frameworkName = RequireString(framework, "framework", $"NuGet vulnerability framework for {projectName}");
                packageEntryCount += ReadVulnerablePackages(
                    projectName,
                    frameworkName,
                    framework,
                    "topLevelPackages",
                    isTransitive: false,
                    findings);
                packageEntryCount += ReadVulnerablePackages(
                    projectName,
                    frameworkName,
                    framework,
                    "transitivePackages",
                    isTransitive: true,
                    findings);
            }
        }

        return new VulnerablePackageScanResult(sources, projectNames, packageEntryCount, findings);
    }

    public static DeprecatedPackageScanResult ParseDeprecatedJson(string json)
    {
        using var document = ParseRoot(json, "NuGet deprecation output");
        var root = document.RootElement;
        var sources = ReadStringArray(root, "sources", "NuGet deprecation output", required: false);
        var projects = ReadRequiredArray(root, "projects", "NuGet deprecation output");

        var projectNames = new List<string>();
        var findings = new List<DeprecatedPackageFinding>();
        var packageEntryCount = 0;

        foreach (var project in projects.EnumerateArray())
        {
            RequireObject(project, "NuGet deprecation project");
            var projectName = SafeProjectName(RequireString(project, "path", "NuGet deprecation project"));
            projectNames.Add(projectName);

            if (!project.TryGetProperty("frameworks", out var frameworks))
            {
                continue;
            }

            RequireArray(frameworks, $"NuGet deprecation project {projectName} frameworks");
            foreach (var framework in frameworks.EnumerateArray())
            {
                RequireObject(framework, $"NuGet deprecation framework for {projectName}");
                var frameworkName = RequireString(framework, "framework", $"NuGet deprecation framework for {projectName}");
                packageEntryCount += ReadDeprecatedPackages(projectName, frameworkName, framework, "topLevelPackages", findings);
                packageEntryCount += ReadDeprecatedPackages(projectName, frameworkName, framework, "transitivePackages", findings);
            }
        }

        return new DeprecatedPackageScanResult(sources, projectNames, packageEntryCount, findings);
    }

    public static PackageSeverity ParseSeverity(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number switch
            {
                0 => PackageSeverity.Low,
                1 => PackageSeverity.Moderate,
                2 => PackageSeverity.High,
                3 => PackageSeverity.Critical,
                -1 => PackageSeverity.Unknown,
                _ => throw new AuditException($"NuGet vulnerability output has an unsupported severity number: {number}."),
            };
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString()?.Trim() ?? string.Empty;
            if (text.Equals("low", StringComparison.OrdinalIgnoreCase))
            {
                return PackageSeverity.Low;
            }

            if (text.Equals("moderate", StringComparison.OrdinalIgnoreCase) || text.Equals("medium", StringComparison.OrdinalIgnoreCase))
            {
                return PackageSeverity.Moderate;
            }

            if (text.Equals("high", StringComparison.OrdinalIgnoreCase))
            {
                return PackageSeverity.High;
            }

            if (text.Equals("critical", StringComparison.OrdinalIgnoreCase))
            {
                return PackageSeverity.Critical;
            }

            if (text.Equals("unknown", StringComparison.OrdinalIgnoreCase))
            {
                return PackageSeverity.Unknown;
            }

            throw new AuditException($"NuGet vulnerability output has an unsupported severity value: '{text}'.");
        }

        throw new AuditException("NuGet vulnerability finding is missing a valid severity.");
    }

    public static string SeverityLabel(PackageSeverity severity) => severity.ToString();

    private static int ReadVulnerablePackages(
        string projectName,
        string frameworkName,
        JsonElement framework,
        string propertyName,
        bool isTransitive,
        List<PackageVulnerabilityFinding> findings)
    {
        if (!framework.TryGetProperty(propertyName, out var packages))
        {
            return 0;
        }

        RequireArray(packages, $"NuGet {propertyName} for {projectName} ({frameworkName})");
        var count = 0;
        foreach (var package in packages.EnumerateArray())
        {
            count++;
            RequireObject(package, $"NuGet package entry for {projectName} ({frameworkName})");
            var packageId = RequireString(package, "id", $"NuGet package entry for {projectName} ({frameworkName})");
            var resolvedVersion = RequireString(package, "resolvedVersion", $"NuGet package {packageId}");
            var requestedVersion = ReadOptionalString(package, "requestedVersion");

            if (!package.TryGetProperty("vulnerabilities", out var vulnerabilities))
            {
                continue;
            }

            RequireArray(vulnerabilities, $"NuGet vulnerabilities for {packageId} {resolvedVersion}");
            foreach (var vulnerability in vulnerabilities.EnumerateArray())
            {
                RequireObject(vulnerability, $"NuGet vulnerability entry for {packageId} {resolvedVersion}");
                var severityValue = RequireProperty(vulnerability, "severity", $"NuGet vulnerability entry for {packageId} {resolvedVersion}");
                var severity = ParseSeverity(severityValue);
                var advisoryUrl = RequireStringAny(
                    vulnerability,
                    ["advisoryurl", "advisoryUrl"],
                    $"NuGet vulnerability entry for {packageId} {resolvedVersion}");
                var advisorySource = ReadOptionalStringAny(vulnerability, ["advisorysource", "advisorySource"]) ?? "not reported";
                findings.Add(new PackageVulnerabilityFinding(
                    projectName,
                    frameworkName,
                    packageId,
                    requestedVersion,
                    resolvedVersion,
                    severity,
                    advisoryUrl,
                    advisorySource,
                    isTransitive));
            }
        }

        return count;
    }

    private static int ReadDeprecatedPackages(
        string projectName,
        string frameworkName,
        JsonElement framework,
        string propertyName,
        List<DeprecatedPackageFinding> findings)
    {
        if (!framework.TryGetProperty(propertyName, out var packages))
        {
            return 0;
        }

        RequireArray(packages, $"NuGet {propertyName} for {projectName} ({frameworkName})");
        var count = 0;
        foreach (var package in packages.EnumerateArray())
        {
            count++;
            RequireObject(package, $"NuGet deprecated package entry for {projectName} ({frameworkName})");
            var packageId = RequireString(package, "id", $"NuGet deprecated package entry for {projectName} ({frameworkName})");
            var resolvedVersion = RequireString(package, "resolvedVersion", $"NuGet deprecated package {packageId}");
            var reasons = ReadStringArray(package, "deprecationReasons", $"NuGet deprecated package {packageId}", required: true);
            if (reasons.Count == 0)
            {
                throw new AuditException($"NuGet deprecated package {packageId} {resolvedVersion} is missing deprecation reasons.");
            }

            string? alternative = null;
            if (package.TryGetProperty("alternativePackage", out var alternativeElement) &&
                alternativeElement.ValueKind != JsonValueKind.Null)
            {
                RequireObject(alternativeElement, $"NuGet alternative package for {packageId}");
                var alternativeId = RequireString(alternativeElement, "id", $"NuGet alternative package for {packageId}");
                var versionRange = ReadOptionalString(alternativeElement, "versionRange");
                alternative = string.IsNullOrWhiteSpace(versionRange)
                    ? alternativeId
                    : $"{alternativeId} {versionRange}";
            }

            findings.Add(new DeprecatedPackageFinding(
                projectName,
                frameworkName,
                packageId,
                resolvedVersion,
                reasons,
                alternative));
        }

        return count;
    }

    private static JsonDocument ParseRoot(string json, string context)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new AuditException($"{context} is empty; the scan did not run correctly.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new AuditException($"{context} is not valid JSON.");
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            document.Dispose();
            throw new AuditException($"{context} root is not a JSON object.");
        }

        return document;
    }

    private static List<string> ReadStringArray(
        JsonElement parent,
        string propertyName,
        string context,
        bool required)
    {
        if (!parent.TryGetProperty(propertyName, out var element))
        {
            if (required)
            {
                throw new AuditException($"{context} is missing '{propertyName}' metadata.");
            }

            return [];
        }

        RequireArray(element, $"{context} {propertyName}");
        var values = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
            {
                throw new AuditException($"{context} '{propertyName}' contains a missing or invalid entry.");
            }

            values.Add(item.GetString()!.Trim());
        }

        if (required && values.Count == 0)
        {
            throw new AuditException($"{context} '{propertyName}' is empty.");
        }

        return values;
    }

    private static JsonElement ReadRequiredArray(JsonElement parent, string propertyName, string context)
    {
        if (!parent.TryGetProperty(propertyName, out var element))
        {
            throw new AuditException($"{context} is missing '{propertyName}' metadata.");
        }

        RequireArray(element, $"{context} {propertyName}");
        return element;
    }

    private static JsonElement RequireProperty(JsonElement parent, string propertyName, string context)
    {
        if (!parent.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            throw new AuditException($"{context} is missing '{propertyName}' metadata.");
        }

        return element;
    }

    private static string RequireString(JsonElement parent, string propertyName, string context)
    {
        var element = RequireProperty(parent, propertyName, context);
        if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()))
        {
            throw new AuditException($"{context} has an empty or invalid '{propertyName}'.");
        }

        return element.GetString()!.Trim();
    }

    private static string RequireStringAny(JsonElement parent, string[] propertyNames, string context)
    {
        foreach (var propertyName in propertyNames)
        {
            if (parent.TryGetProperty(propertyName, out var element) &&
                element.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(element.GetString()))
            {
                return element.GetString()!.Trim();
            }
        }

        throw new AuditException($"{context} is missing '{propertyNames[0]}' metadata.");
    }

    private static string? ReadOptionalString(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw new AuditException($"Metadata '{propertyName}' is not a string.");
        }

        var value = element.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string? ReadOptionalStringAny(JsonElement parent, string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            var value = ReadOptionalString(parent, propertyName);
            if (value is not null)
            {
                return value;
            }
        }

        return null;
    }

    private static void RequireObject(JsonElement element, string context)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new AuditException($"{context} is not a JSON object.");
        }
    }

    private static void RequireArray(JsonElement element, string context)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new AuditException($"{context} is not a JSON array.");
        }
    }

    private static string SafeProjectName(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new AuditException("NuGet package scan output has an empty project path.");
        }

        var name = parts[^1];
        if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^".csproj".Length];
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new AuditException("NuGet package scan output has an invalid project path.");
        }

        return name;
    }
}
