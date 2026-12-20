using System.Text.Json;
using System.Text.RegularExpressions;

namespace LaptopCare.AuditTool;

/// <summary>Checks the structure and integrity metadata of a CycloneDX 1.6 JSON SBOM.</summary>
public static partial class SbomInspector
{
    private static readonly IReadOnlyDictionary<string, int> HashLengths = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["SHA-256"] = 64,
        ["SHA-384"] = 96,
        ["SHA-512"] = 128,
        ["SHA-1"] = 40,
    };

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex CommitRegex();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Regex();

    [GeneratedRegex("^pkg:nuget/(?<name>[A-Za-z0-9][A-Za-z0-9._-]*)@(?<version>[^@?#\\s]+)$")]
    private static partial Regex NuGetPurlRegex();

    [GeneratedRegex("^[0-9a-fA-F]+$")]
    private static partial Regex HexRegex();

    public static SbomInspection Inspect(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new AuditException("SBOM is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new AuditException("SBOM is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new AuditException("SBOM root is not a JSON object.");
            }

            var bomFormat = RequireString(root, "bomFormat", "SBOM");
            if (!string.Equals(bomFormat, "CycloneDX", StringComparison.Ordinal))
            {
                throw new AuditException($"SBOM bomFormat is '{bomFormat}', not CycloneDX.");
            }

            var specVersion = RequireString(root, "specVersion", "SBOM");
            if (!string.Equals(specVersion, "1.6", StringComparison.Ordinal))
            {
                throw new AuditException($"SBOM specVersion is '{specVersion}', not 1.6.");
            }

            if (!root.TryGetProperty("version", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.Number ||
                !versionElement.TryGetInt32(out var version) ||
                version != 1)
            {
                throw new AuditException("SBOM version metadata is missing or not 1.");
            }

            var metadata = RequireObject(root, "metadata", "SBOM");
            var application = RequireObject(metadata, "component", "SBOM metadata");
            var applicationName = RequireString(application, "name", "SBOM metadata component");
            var applicationVersion = RequireString(application, "version", "SBOM metadata component");
            var applicationRef = RequireString(application, "bom-ref", "SBOM metadata component");
            var applicationType = RequireString(application, "type", "SBOM metadata component");
            if (!string.Equals(applicationType, "application", StringComparison.Ordinal))
            {
                throw new AuditException("SBOM metadata component type is not 'application'.");
            }

            _ = ReadHashes(application, "SBOM metadata component");
            var properties = ReadProperties(application, "SBOM metadata component");
            var sourceCommit = RequireProperty(properties, "laptopcare:sourceCommit", "SBOM metadata component");
            if (!CommitRegex().IsMatch(sourceCommit))
            {
                throw new AuditException("SBOM source commit metadata is missing or invalid.");
            }

            var payloadDigest = RequireProperty(properties, "laptopcare:payloadDigest", "SBOM metadata component");
            if (!Sha256Regex().IsMatch(payloadDigest))
            {
                throw new AuditException("SBOM payload digest metadata is missing or invalid.");
            }

            var targetRid = RequireProperty(properties, "laptopcare:targetRid", "SBOM metadata component");
            var configuration = RequireProperty(properties, "laptopcare:configuration", "SBOM metadata component");
            var sdkVersion = RequireProperty(properties, "laptopcare:sdkVersion", "SBOM metadata component");

            if (!root.TryGetProperty("components", out var componentsElement))
            {
                throw new AuditException("SBOM is missing 'components'.");
            }

            RequireArray(componentsElement, "SBOM components");
            var components = new List<SbomComponent>();
            var knownReferences = new HashSet<string>(StringComparer.Ordinal) { applicationRef };
            knownReferences.Add(RequireString(application, "bom-ref", "SBOM metadata component"));
            var componentNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (var component in componentsElement.EnumerateArray())
            {
                RequireObject(component, "SBOM component");
                var type = RequireString(component, "type", "SBOM component");
                var name = RequireString(component, "name", "SBOM component");
                var componentVersion = RequireString(component, "version", "SBOM component");
                var bomRef = RequireString(component, "bom-ref", $"SBOM component {name}");
                if (!knownReferences.Add(bomRef))
                {
                    throw new AuditException($"SBOM component bom-ref '{bomRef}' is duplicated.");
                }

                if (!componentNames.Add(name))
                {
                    throw new AuditException($"SBOM component name '{name}' is duplicated.");
                }

                var hashes = ReadHashes(component, $"SBOM component {name}");
                string? purl = null;
                if (component.TryGetProperty("purl", out var purlElement) && purlElement.ValueKind != JsonValueKind.Null)
                {
                    if (purlElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(purlElement.GetString()))
                    {
                        throw new AuditException($"SBOM component {name} has an invalid purl.");
                    }

                    purl = purlElement.GetString()!.Trim();
                    var match = NuGetPurlRegex().Match(purl);
                    if (!match.Success)
                    {
                        throw new AuditException($"SBOM component {name} has an unsupported purl.");
                    }

                    if (!string.Equals(match.Groups["name"].Value, name, StringComparison.Ordinal) ||
                        !string.Equals(match.Groups["version"].Value, componentVersion, StringComparison.Ordinal))
                    {
                        throw new AuditException($"SBOM component {name} purl does not match its name and version.");
                    }
                }

                if (string.Equals(type, "framework", StringComparison.Ordinal) && purl is null)
                {
                    throw new AuditException($"SBOM framework component {name} is missing a NuGet purl.");
                }

                components.Add(new SbomComponent(type, name, componentVersion, bomRef, purl, hashes));
            }

            if (components.Count == 0)
            {
                throw new AuditException("SBOM components list is empty.");
            }

            if (!root.TryGetProperty("dependencies", out var dependenciesElement))
            {
                throw new AuditException("SBOM is missing 'dependencies'.");
            }

            RequireArray(dependenciesElement, "SBOM dependencies");
            var dependencyCount = 0;
            var dependencyRefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dependency in dependenciesElement.EnumerateArray())
            {
                dependencyCount++;
                RequireObject(dependency, "SBOM dependency");
                var reference = RequireString(dependency, "ref", "SBOM dependency");
                if (!knownReferences.Contains(reference))
                {
                    throw new AuditException($"SBOM dependency references unknown component '{reference}'.");
                }

                if (!dependencyRefs.Add(reference))
                {
                    throw new AuditException($"SBOM dependency ref '{reference}' is duplicated.");
                }

                if (!dependency.TryGetProperty("dependsOn", out var dependsOn))
                {
                    throw new AuditException($"SBOM dependency '{reference}' is missing 'dependsOn'.");
                }

                RequireArray(dependsOn, $"SBOM dependency {reference} dependsOn");
                foreach (var target in dependsOn.EnumerateArray())
                {
                    if (target.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(target.GetString()))
                    {
                        throw new AuditException($"SBOM dependency '{reference}' has an invalid target.");
                    }

                    var targetRef = target.GetString()!.Trim();
                    if (!knownReferences.Contains(targetRef))
                    {
                        throw new AuditException($"SBOM dependency '{reference}' references unknown component '{targetRef}'.");
                    }
                }
            }

            if (dependencyCount == 0)
            {
                throw new AuditException("SBOM dependencies list is empty.");
            }

            return new SbomInspection(
                applicationName,
                applicationVersion,
                sourceCommit,
                targetRid,
                configuration,
                sdkVersion,
                payloadDigest,
                components,
                dependencyCount);
        }
    }

    public static (string Name, string Version) ParseNuGetPurl(string purl)
    {
        var match = NuGetPurlRegex().Match(purl);
        if (!match.Success)
        {
            throw new AuditException("SBOM component has an unsupported NuGet purl.");
        }

        return (match.Groups["name"].Value, match.Groups["version"].Value);
    }

    private static List<SbomHash> ReadHashes(JsonElement component, string context)
    {
        if (!component.TryGetProperty("hashes", out var hashesElement))
        {
            throw new AuditException($"{context} is missing hashes.");
        }

        RequireArray(hashesElement, $"{context} hashes");
        var hashes = new List<SbomHash>();
        foreach (var hash in hashesElement.EnumerateArray())
        {
            RequireObject(hash, $"{context} hash");
            var algorithm = RequireString(hash, "alg", $"{context} hash");
            var content = RequireString(hash, "content", $"{context} hash");
            if (!HashLengths.TryGetValue(algorithm, out var expectedLength))
            {
                throw new AuditException($"{context} has an unsupported hash algorithm '{algorithm}'.");
            }

            if (content.Length != expectedLength || !HexRegex().IsMatch(content))
            {
                throw new AuditException($"{context} has an invalid {algorithm} hash value.");
            }

            hashes.Add(new SbomHash(algorithm, content.ToLowerInvariant()));
        }

        if (hashes.Count == 0)
        {
            throw new AuditException($"{context} has no hashes.");
        }

        return hashes;
    }

    private static Dictionary<string, string> ReadProperties(JsonElement component, string context)
    {
        if (!component.TryGetProperty("properties", out var propertiesElement))
        {
            throw new AuditException($"{context} is missing properties.");
        }

        RequireArray(propertiesElement, $"{context} properties");
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in propertiesElement.EnumerateArray())
        {
            RequireObject(property, $"{context} property");
            var name = RequireString(property, "name", $"{context} property");
            var value = RequireString(property, "value", $"{context} property");
            if (!properties.TryAdd(name, value))
            {
                throw new AuditException($"{context} has a duplicate property '{name}'.");
            }
        }

        return properties;
    }

    private static string RequireProperty(IReadOnlyDictionary<string, string> properties, string name, string context)
    {
        if (!properties.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new AuditException($"{context} is missing '{name}' metadata.");
        }

        return value;
    }

    private static JsonElement RequireObject(JsonElement parent, string propertyName, string context)
    {
        if (!parent.TryGetProperty(propertyName, out var element))
        {
            throw new AuditException($"{context} is missing '{propertyName}' metadata.");
        }

        RequireObject(element, $"{context} {propertyName}");
        return element;
    }

    private static string RequireString(JsonElement parent, string propertyName, string context)
    {
        if (!parent.TryGetProperty(propertyName, out var element) ||
            element.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(element.GetString()))
        {
            throw new AuditException($"{context} is missing '{propertyName}' metadata.");
        }

        return element.GetString()!.Trim();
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
}
