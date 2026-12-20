using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LaptopCare.PackageTool;

/// <summary>Writes and verifies the CycloneDX 1.6 JSON software bill of materials.</summary>
internal static partial class PackageSbom
{
    private const string HostPackageBaseId = "Microsoft.NETCore.App.Host";
    private const string SupplierStatusProperty = "laptopcare:supplierStatus";
    private const string LicenseStatusProperty = "laptopcare:licenseStatus";
    private const string PayloadDigestScope =
        "All shipped files except LaptopCare-win-x64.cdx.json, SHA256SUMS.txt, unins000.exe and unins000.dat, sorted by relative path";

    private static readonly string[] InstallerOwnedFileNames =
    [
        "unins000.exe",
        "unins000.dat",
    ];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    [GeneratedRegex(@"^\[([^,\]]+),\s*([^\]]+)\]$")]
    private static partial Regex VersionRangeRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex PackageIdRegex();

    [GeneratedRegex(@"(?i)(?:[A-Za-z]:\\|/workspace/|/home/|/Users/)")]
    private static partial Regex AbsolutePathRegex();

    public static void Write(
        string stageDirectory,
        PackageRequest request,
        IReadOnlyDictionary<string, string> runtimeVersions)
    {
        var root = Path.GetFullPath(stageDirectory);
        foreach (var pair in runtimeVersions)
        {
            if (string.IsNullOrWhiteSpace(pair.Value) || !PortablePackage.IsValidVersion(pair.Value))
            {
                throw new PackageException($"Runtime version for {pair.Key} is missing or invalid.");
            }
        }

        var dependencies = ReadDependencies(root, request.Version, runtimeVersions);
        var downloadDependencies = ReadDownloadDependencies(request.AssetsFile);

        var packageComponents = new List<SbomPackageComponent>();
        foreach (var runtimePack in dependencies.RuntimePacks)
        {
            var metadataVersion = GetDownloadDependencyVersion(downloadDependencies, runtimePack.Name);
            if (!string.Equals(metadataVersion, runtimePack.Version, StringComparison.Ordinal))
            {
                throw new PackageException(
                    $"Dependency metadata version for {runtimePack.Name} does not match LaptopCare.deps.json.");
            }

            var package = LoadRestoredPackage(
                request.NuGetPackagesDirectory,
                runtimePack.Name,
                runtimePack.Version,
                requireHostTemplate: false);
            var assetDigest = ComputeAssetSetDigest(root, runtimePack.AllAssets);
            packageComponents.Add(new SbomPackageComponent(
                package,
                "framework",
                "bundled-runtime",
                runtimePack.AllAssets.Count,
                assetDigest));
        }

        var hostPackageId = $"{HostPackageBaseId}.{request.TargetRid}";
        var hostVersion = GetDownloadDependencyVersion(downloadDependencies, hostPackageId);
        var hostPackage = LoadRestoredPackage(
            request.NuGetPackagesDirectory,
            hostPackageId,
            hostVersion,
            requireHostTemplate: true);
        packageComponents.Add(new SbomPackageComponent(
            hostPackage,
            "library",
            "apphost-template",
            0,
            null));

        var projectComponents = dependencies.Projects
            .Where(project => !string.Equals(project.Name, PortablePackage.ApplicationName, StringComparison.Ordinal))
            .OrderBy(project => project.Name, StringComparer.Ordinal)
            .ToList();

        foreach (var project in projectComponents)
        {
            foreach (var asset in project.AllAssets)
            {
                EnsurePayloadFileExists(root, asset, $"{project.Name} dependency metadata");
            }
        }

        foreach (var runtimePack in dependencies.RuntimePacks)
        {
            foreach (var asset in runtimePack.AllAssets)
            {
                EnsurePayloadFileExists(root, asset, $"{runtimePack.Name} dependency metadata");
            }
        }

        var rootRuntimeAsset = SelectPrimaryRuntimeAsset(dependencies.Root);
        EnsurePayloadFileExists(root, rootRuntimeAsset, "LaptopCare dependency metadata");
        var executablePath = Path.Combine(root, "LaptopCare.exe");
        if (!File.Exists(executablePath))
        {
            throw new PackageException("LaptopCare.exe is missing from the staged package.");
        }

        var executableSha256 = ComputeFileSha256(executablePath);
        var managedAssemblySha256 = ComputeFileSha256(Path.Combine(root, rootRuntimeAsset.Replace('/', Path.DirectorySeparatorChar)));
        var licenseExpression = ReadProjectLicenseExpression(root);
        var payloadDigest = ComputePayloadDigest(root);

        var sbomPath = Path.Combine(root, PortablePackage.SbomFileName);
        using var stream = File.Create(sbomPath);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("bomFormat", "CycloneDX");
        writer.WriteString("specVersion", PortablePackage.SbomSpecVersion);
        writer.WriteNumber("version", 1);

        writer.WriteStartObject("metadata");
        writer.WriteStartArray("lifecycles");
        writer.WriteStartObject();
        writer.WriteString("phase", "post-build");
        writer.WriteEndObject();
        writer.WriteEndArray();

        writer.WriteStartObject("tools");
        writer.WriteStartArray("components");
        writer.WriteStartObject();
        writer.WriteString("type", "application");
        writer.WriteString("name", "LaptopCare.PackageTool");
        writer.WriteString("version", request.Version);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();

        writer.WritePropertyName("component");
        WriteRootComponent(
            writer,
            request,
            dependencies.Root.Version,
            executableSha256,
            managedAssemblySha256,
            licenseExpression,
            payloadDigest);

        writer.WriteEndObject();

        writer.WriteStartArray("components");
        foreach (var project in projectComponents)
        {
            var primaryAsset = SelectPrimaryRuntimeAsset(project);
            EnsurePayloadFileExists(root, primaryAsset, $"{project.Name} dependency metadata");
            var assetHash = ComputeFileSha256(Path.Combine(root, primaryAsset.Replace('/', Path.DirectorySeparatorChar)));
            WriteProjectComponent(
                writer,
                project.Name,
                project.Version,
                assetHash,
                licenseExpression);
        }

        foreach (var packageComponent in packageComponents)
        {
            WritePackageComponent(writer, packageComponent);
        }

        writer.WriteEndArray();

        writer.WriteStartArray("dependencies");
        WriteDependencyEntry(writer, PortablePackage.ApplicationName, GetRootDependencies(dependencies, hostPackageId));
        foreach (var project in projectComponents)
        {
            WriteDependencyEntry(writer, project.Name, MapDependencies(dependencies, project.Dependencies));
        }

        foreach (var runtimePack in dependencies.RuntimePacks.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            WriteDependencyEntry(writer, runtimePack.Name, MapDependencies(dependencies, runtimePack.Dependencies));
        }

        WriteDependencyEntry(writer, hostPackageId, []);
        writer.WriteEndArray();

        writer.WriteEndObject();
        writer.Flush();
        stream.WriteByte((byte)'\n');
    }

    public static void Verify(string root, PackageManifestInfo manifest)
    {
        root = Path.GetFullPath(root);
        var sbomPath = Path.Combine(root, PortablePackage.SbomFileName);
        if (!File.Exists(sbomPath))
        {
            throw new PackageException($"Required package metadata file is missing: {PortablePackage.SbomFileName}");
        }

        var sbomText = File.ReadAllText(sbomPath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(sbomText))
        {
            throw new PackageException($"{PortablePackage.SbomFileName} is empty.");
        }

        if (AbsolutePathRegex().IsMatch(sbomText))
        {
            throw new PackageException($"Absolute filesystem path is not allowed in package metadata: {PortablePackage.SbomFileName}");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(sbomText);
        }
        catch (JsonException exception)
        {
            throw new PackageException($"The SBOM is invalid JSON: {exception.Message}");
        }

        using (document)
        {
            var rootElement = document.RootElement;
            RequireString(rootElement, "bomFormat", "CycloneDX", "SBOM");
            RequireString(rootElement, "specVersion", PortablePackage.SbomSpecVersion, "SBOM");
            if (!rootElement.TryGetProperty("version", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.Number ||
                !versionElement.TryGetInt32(out var bomVersion) ||
                bomVersion != 1)
            {
                throw new PackageException("SBOM version must be 1.");
            }

            var metadata = GetRequiredObject(rootElement, "metadata", "SBOM");
            var metadataComponent = GetRequiredObject(metadata, "component", "SBOM metadata");
            if (!string.Equals(GetRequiredString(metadataComponent, "name", "SBOM metadata component"), PortablePackage.ApplicationName, StringComparison.Ordinal) ||
                !string.Equals(GetRequiredString(metadataComponent, "type", "SBOM metadata component"), "application", StringComparison.Ordinal) ||
                !string.Equals(GetRequiredString(metadataComponent, "bom-ref", "SBOM metadata component"), PortablePackage.ApplicationName, StringComparison.Ordinal))
            {
                throw new PackageException("SBOM metadata component does not identify the LaptopCare application.");
            }

            var rootVersion = GetRequiredString(metadataComponent, "version", "SBOM metadata component");
            if (!string.Equals(rootVersion, manifest.Version, StringComparison.Ordinal))
            {
                throw new PackageException("SBOM metadata component version does not match the package manifest.");
            }

            var rootProperties = ReadProperties(metadataComponent, "SBOM metadata component");
            RequireProperty(rootProperties, "laptopcare:sourceCommit", manifest.SourceCommit, "SBOM metadata component");
            RequireProperty(rootProperties, "laptopcare:targetRid", manifest.TargetRid, "SBOM metadata component");
            RequireProperty(rootProperties, "laptopcare:configuration", manifest.Configuration, "SBOM metadata component");
            RequireProperty(rootProperties, "laptopcare:sdkVersion", manifest.SdkVersion, "SBOM metadata component");

            var expectedPayloadDigest = ComputePayloadDigest(root);
            RequireProperty(rootProperties, "laptopcare:payloadDigest", expectedPayloadDigest, "SBOM metadata component");
            if (!rootProperties.TryGetValue("laptopcare:payloadDigestScope", out var scope) ||
                !string.Equals(scope, PayloadDigestScope, StringComparison.Ordinal))
            {
                throw new PackageException("SBOM payload digest scope is missing or invalid.");
            }

            var licenseExpression = ReadProjectLicenseExpression(root);
            if (licenseExpression is not null &&
                !HasLicenseExpression(metadataComponent, licenseExpression))
            {
                throw new PackageException("SBOM metadata component licence does not match LICENSE.txt.");
            }

            var executableSha256 = ComputeFileSha256(Path.Combine(root, "LaptopCare.exe"));
            if (!HasHash(metadataComponent, "SHA-256", executableSha256))
            {
                throw new PackageException("SBOM metadata component hash does not match LaptopCare.exe.");
            }

            var dependencies = ReadDependencies(root, manifest.Version, manifest.RuntimeVersions);
            var rootRuntimeAsset = SelectPrimaryRuntimeAsset(dependencies.Root);
            EnsurePayloadFileExists(root, rootRuntimeAsset, "LaptopCare dependency metadata");
            var managedAssemblySha256 = ComputeFileSha256(Path.Combine(root, rootRuntimeAsset.Replace('/', Path.DirectorySeparatorChar)));
            RequireProperty(rootProperties, "laptopcare:managedAssemblySha256", managedAssemblySha256, "SBOM metadata component");

            var hostPackageId = $"{HostPackageBaseId}.{manifest.TargetRid}";
            var expectedProjects = dependencies.Projects
                .Where(project => !string.Equals(project.Name, PortablePackage.ApplicationName, StringComparison.Ordinal))
                .OrderBy(project => project.Name, StringComparer.Ordinal)
                .ToList();
            var expectedRuntimePacks = dependencies.RuntimePacks.OrderBy(item => item.Name, StringComparer.Ordinal).ToList();
            ValidateComponents(
                rootElement,
                expectedProjects,
                expectedRuntimePacks,
                hostPackageId,
                root,
                licenseExpression);

            ValidateDependencies(rootElement, dependencies, expectedProjects, expectedRuntimePacks, hostPackageId);
        }
    }

    private static void ValidateComponents(
        JsonElement rootElement,
        IReadOnlyList<DependencyComponent> expectedProjects,
        IReadOnlyList<DependencyComponent> expectedRuntimePacks,
        string hostPackageId,
        string root,
        string? licenseExpression)
    {
        var componentsElement = GetRequiredArray(rootElement, "components", "SBOM");
        var components = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var bomRefs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in componentsElement.EnumerateArray())
        {
            if (component.ValueKind != JsonValueKind.Object)
            {
                throw new PackageException("SBOM component is not a JSON object.");
            }

            var name = GetRequiredString(component, "name", "SBOM component");
            var bomRef = GetRequiredString(component, "bom-ref", $"SBOM component {name}");
            if (!components.TryAdd(name, component))
            {
                throw new PackageException($"SBOM contains a duplicate component: {name}");
            }

            if (!bomRefs.Add(bomRef))
            {
                throw new PackageException($"SBOM contains a duplicate bom-ref: {bomRef}");
            }

            if (!string.Equals(bomRef, name, StringComparison.Ordinal))
            {
                throw new PackageException($"SBOM component bom-ref does not match its name: {name}");
            }
        }

        var expectedNames = expectedProjects.Select(item => item.Name)
            .Concat(expectedRuntimePacks.Select(item => item.Name))
            .Append(hostPackageId)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        var actualNames = components.Keys.OrderBy(name => name, StringComparer.Ordinal).ToList();
        if (!actualNames.SequenceEqual(expectedNames, StringComparer.Ordinal))
        {
            throw new PackageException("SBOM component set does not match the shipped LaptopCare and runtime components.");
        }

        foreach (var project in expectedProjects)
        {
            var component = components[project.Name];
            if (!string.Equals(GetRequiredString(component, "type", $"SBOM component {project.Name}"), "library", StringComparison.Ordinal))
            {
                throw new PackageException($"SBOM component type is invalid for {project.Name}.");
            }

            if (!string.Equals(GetRequiredString(component, "version", $"SBOM component {project.Name}"), project.Version, StringComparison.Ordinal))
            {
                throw new PackageException($"SBOM component version does not match LaptopCare.deps.json for {project.Name}.");
            }

            var primaryAsset = SelectPrimaryRuntimeAsset(project);
            EnsurePayloadFileExists(root, primaryAsset, $"{project.Name} dependency metadata");
            var hash = ComputeFileSha256(Path.Combine(root, primaryAsset.Replace('/', Path.DirectorySeparatorChar)));
            if (!HasHash(component, "SHA-256", hash))
            {
                throw new PackageException($"SBOM component hash does not match its shipped assembly for {project.Name}.");
            }

            ValidateSupplierAndLicense(component, $"SBOM component {project.Name}", licenseExpression);
        }

        foreach (var runtimePack in expectedRuntimePacks)
        {
            var component = components[runtimePack.Name];
            ValidateRuntimePackageComponent(component, runtimePack.Name, runtimePack.Version, "framework", "bundled-runtime");
            var props = ReadProperties(component, $"SBOM component {runtimePack.Name}");
            if (!props.TryGetValue("laptopcare:dependencyAssetsDigest", out var expectedDigest) ||
                !string.Equals(expectedDigest, ComputeAssetSetDigest(root, runtimePack.AllAssets), StringComparison.Ordinal) ||
                !props.TryGetValue("laptopcare:dependencyAssetCount", out var countText) ||
                !int.TryParse(countText, out var count) ||
                count != runtimePack.AllAssets.Count)
            {
                throw new PackageException($"SBOM dependency asset digest does not match shipped files for {runtimePack.Name}.");
            }

            ValidateSupplierAndLicense(component, $"SBOM component {runtimePack.Name}", null);
        }

        var hostComponent = components[hostPackageId];
        var hostVersion = GetRequiredString(hostComponent, "version", $"SBOM component {hostPackageId}");
        if (!PortablePackage.IsValidVersion(hostVersion))
        {
            throw new PackageException($"SBOM component version is invalid for {hostPackageId}.");
        }

        ValidateRuntimePackageComponent(hostComponent, hostPackageId, hostVersion, "library", "apphost-template");
        ValidateSupplierAndLicense(hostComponent, $"SBOM component {hostPackageId}", null);
    }

    private static void ValidateRuntimePackageComponent(
        JsonElement component,
        string expectedName,
        string expectedVersion,
        string expectedType,
        string expectedRole)
    {
        if (!string.Equals(GetRequiredString(component, "type", $"SBOM component {expectedName}"), expectedType, StringComparison.Ordinal))
        {
            throw new PackageException($"SBOM component type is invalid for {expectedName}.");
        }

        if (!string.Equals(GetRequiredString(component, "version", $"SBOM component {expectedName}"), expectedVersion, StringComparison.Ordinal))
        {
            throw new PackageException($"SBOM component version is invalid for {expectedName}.");
        }

        var purl = GetRequiredString(component, "purl", $"SBOM component {expectedName}");
        if (!string.Equals(purl, $"pkg:nuget/{expectedName}@{expectedVersion}", StringComparison.Ordinal))
        {
            throw new PackageException($"SBOM component purl is invalid for {expectedName}.");
        }

        var hashes = GetRequiredArray(component, "hashes", $"SBOM component {expectedName}");
        var hasValidPackageHash = false;
        foreach (var hash in hashes.EnumerateArray())
        {
            if (hash.ValueKind == JsonValueKind.Object &&
                hash.TryGetProperty("alg", out var algorithm) &&
                algorithm.ValueKind == JsonValueKind.String &&
                string.Equals(algorithm.GetString(), "SHA-512", StringComparison.Ordinal) &&
                hash.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String &&
                content.GetString() is { Length: 128 } text &&
                text.All(Uri.IsHexDigit))
            {
                hasValidPackageHash = true;
                break;
            }
        }

        var props = ReadProperties(component, $"SBOM component {expectedName}");
        if (!hasValidPackageHash ||
            !props.TryGetValue("laptopcare:role", out var role) ||
            !string.Equals(role, expectedRole, StringComparison.Ordinal))
        {
            throw new PackageException($"SBOM package metadata is invalid for {expectedName}.");
        }
    }

    private static void ValidateSupplierAndLicense(JsonElement component, string description, string? expectedLicenseExpression)
    {
        var props = ReadProperties(component, description);
        if (component.TryGetProperty("supplier", out var supplier))
        {
            if (supplier.ValueKind != JsonValueKind.Object ||
                !supplier.TryGetProperty("name", out var supplierName) ||
                supplierName.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(supplierName.GetString()))
            {
                throw new PackageException($"{description} has an invalid supplier.");
            }
        }
        else if (!props.ContainsKey(SupplierStatusProperty))
        {
            throw new PackageException($"{description} does not record supplier information or its unknown status.");
        }

        if (expectedLicenseExpression is not null)
        {
            if (!HasLicenseExpression(component, expectedLicenseExpression))
            {
                throw new PackageException($"{description} licence does not match the established licence.");
            }
        }
        else if (!HasAnyLicenseExpression(component) && !props.ContainsKey(LicenseStatusProperty))
        {
            throw new PackageException($"{description} does not record licence information or its unknown status.");
        }
    }

    private static void ValidateDependencies(
        JsonElement rootElement,
        DependencyInfo dependencies,
        IReadOnlyList<DependencyComponent> expectedProjects,
        IReadOnlyList<DependencyComponent> expectedRuntimePacks,
        string hostPackageId)
    {
        var expected = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [PortablePackage.ApplicationName] = GetRootDependencies(dependencies, hostPackageId)
                .ToHashSet(StringComparer.Ordinal)
        };
        foreach (var project in expectedProjects)
        {
            expected[project.Name] = MapDependencies(dependencies, project.Dependencies).ToHashSet(StringComparer.Ordinal);
        }

        foreach (var runtimePack in expectedRuntimePacks)
        {
            expected[runtimePack.Name] = MapDependencies(dependencies, runtimePack.Dependencies).ToHashSet(StringComparer.Ordinal);
        }

        expected[hostPackageId] = new HashSet<string>(StringComparer.Ordinal);

        var dependenciesElement = GetRequiredArray(rootElement, "dependencies", "SBOM");
        var actual = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var dependency in dependenciesElement.EnumerateArray())
        {
            if (dependency.ValueKind != JsonValueKind.Object)
            {
                throw new PackageException("SBOM dependency entry is not a JSON object.");
            }

            var reference = GetRequiredString(dependency, "ref", "SBOM dependency");
            var dependsOn = new HashSet<string>(StringComparer.Ordinal);
            if (dependency.TryGetProperty("dependsOn", out var dependsOnElement))
            {
                if (dependsOnElement.ValueKind != JsonValueKind.Array)
                {
                    throw new PackageException($"SBOM dependency list is invalid for {reference}.");
                }

                foreach (var item in dependsOnElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(item.GetString()) ||
                        !dependsOn.Add(item.GetString()!))
                    {
                        throw new PackageException($"SBOM dependency list is invalid for {reference}.");
                    }
                }
            }

            if (!actual.TryAdd(reference, dependsOn))
            {
                throw new PackageException($"SBOM contains a duplicate dependency entry: {reference}");
            }
        }

        if (actual.Count != expected.Count ||
            !actual.Keys.OrderBy(key => key, StringComparer.Ordinal)
                .SequenceEqual(expected.Keys.OrderBy(key => key, StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new PackageException("SBOM dependency references do not match the component inventory.");
        }

        foreach (var pair in expected)
        {
            if (!actual[pair.Key].SetEquals(pair.Value))
            {
                throw new PackageException($"SBOM dependency relationships are invalid for {pair.Key}.");
            }
        }
    }

    private static void WriteRootComponent(
        Utf8JsonWriter writer,
        PackageRequest request,
        string version,
        string executableSha256,
        string managedAssemblySha256,
        string? licenseExpression,
        string payloadDigest)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "application");
        writer.WriteString("bom-ref", PortablePackage.ApplicationName);
        writer.WriteString("name", PortablePackage.ApplicationName);
        writer.WriteString("version", version);
        writer.WriteStartArray("hashes");
        writer.WriteStartObject();
        writer.WriteString("alg", "SHA-256");
        writer.WriteString("content", executableSha256);
        writer.WriteEndObject();
        writer.WriteEndArray();
        if (licenseExpression is not null)
        {
            WriteLicenseExpression(writer, licenseExpression);
        }

        var properties = new List<(string Name, string Value)>
        {
            ("laptopcare:sourceCommit", request.SourceCommit),
            ("laptopcare:targetRid", request.TargetRid),
            ("laptopcare:configuration", request.Configuration),
            ("laptopcare:sdkVersion", request.SdkVersion),
            ("laptopcare:payloadDigest", payloadDigest),
            ("laptopcare:payloadDigestScope", PayloadDigestScope),
            ("laptopcare:executableFile", "LaptopCare.exe"),
            ("laptopcare:managedAssemblySha256", managedAssemblySha256),
            (SupplierStatusProperty, "unknown: repository metadata has no author or supplier field"),
            ("laptopcare:thirdPartyDependencyStatus",
                "No separate third-party runtime NuGet package is listed in LaptopCare.deps.json. Supplied runtime notices are in THIRD-PARTY-NOTICES.txt; bundled native components are not individually audited."),
            ("laptopcare:auditStatus",
                "Inventory from build metadata only; checksums and this SBOM do not establish security, vulnerability status or publisher identity."),
        };
        if (licenseExpression is null)
        {
            properties.Add((LicenseStatusProperty, "unknown: LICENSE.txt does not start with the MIT License text used by this build"));
        }

        WriteProperties(writer, properties);
        writer.WriteEndObject();
    }

    private static void WriteProjectComponent(
        Utf8JsonWriter writer,
        string name,
        string version,
        string assemblySha256,
        string? licenseExpression)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "library");
        writer.WriteString("bom-ref", name);
        writer.WriteString("name", name);
        writer.WriteString("version", version);
        writer.WriteStartArray("hashes");
        writer.WriteStartObject();
        writer.WriteString("alg", "SHA-256");
        writer.WriteString("content", assemblySha256);
        writer.WriteEndObject();
        writer.WriteEndArray();
        if (licenseExpression is not null)
        {
            WriteLicenseExpression(writer, licenseExpression);
        }

        var properties = new List<(string Name, string Value)>
        {
            ("laptopcare:role", "project-library"),
            (SupplierStatusProperty, "unknown: repository metadata has no author or supplier field"),
        };
        if (licenseExpression is null)
        {
            properties.Add((LicenseStatusProperty, "unknown: LICENSE.txt does not start with the MIT License text used by this build"));
        }

        WriteProperties(writer, properties);
        writer.WriteEndObject();
    }

    private static void WritePackageComponent(Utf8JsonWriter writer, SbomPackageComponent component)
    {
        var package = component.Package;
        writer.WriteStartObject();
        writer.WriteString("type", component.ComponentType);
        writer.WriteString("bom-ref", package.Id);
        if (package.Supplier is not null)
        {
            writer.WriteStartObject("supplier");
            writer.WriteString("name", package.Supplier);
            writer.WriteEndObject();
        }

        writer.WriteString("name", package.Id);
        writer.WriteString("version", package.Version);
        writer.WriteStartArray("hashes");
        writer.WriteStartObject();
        writer.WriteString("alg", "SHA-512");
        writer.WriteString("content", package.PackageSha512Hex);
        writer.WriteEndObject();
        writer.WriteEndArray();
        if (package.LicenseExpression is not null)
        {
            WriteLicenseExpression(writer, package.LicenseExpression);
        }

        writer.WriteString("purl", $"pkg:nuget/{package.Id}@{package.Version}");

        var externalReferences = new List<(string Type, string Url, string? Comment)>();
        if (!string.IsNullOrWhiteSpace(package.ProjectUrl))
        {
            externalReferences.Add(("website", package.ProjectUrl, null));
        }

        if (!string.IsNullOrWhiteSpace(package.RepositoryUrl))
        {
            var comment = string.IsNullOrWhiteSpace(package.RepositoryCommit)
                ? null
                : $"commit {package.RepositoryCommit}";
            externalReferences.Add(("vcs", package.RepositoryUrl, comment));
        }

        if (externalReferences.Count > 0)
        {
            writer.WriteStartArray("externalReferences");
            foreach (var reference in externalReferences)
            {
                writer.WriteStartObject();
                writer.WriteString("type", reference.Type);
                writer.WriteString("url", reference.Url);
                if (!string.IsNullOrWhiteSpace(reference.Comment))
                {
                    writer.WriteString("comment", reference.Comment);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        var properties = new List<(string Name, string Value)>
        {
            ("laptopcare:role", component.Role),
            ("laptopcare:packageHashSource", "restored NuGet .nupkg.sha512 (SHA-512, hex)"),
        };
        if (package.Supplier is null)
        {
            properties.Add((SupplierStatusProperty, "unknown: not established by restored NuGet package metadata"));
        }

        if (package.LicenseExpression is null)
        {
            properties.Add((LicenseStatusProperty, "unknown: not established as an SPDX expression by restored NuGet package metadata"));
        }

        if (component.DependencyAssetCount > 0)
        {
            properties.Add(("laptopcare:dependencyAssetCount", component.DependencyAssetCount.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            properties.Add(("laptopcare:dependencyAssetsDigest", component.DependencyAssetsDigest!));
        }

        WriteProperties(writer, properties);
        writer.WriteEndObject();
    }

    private static void WriteLicenseExpression(Utf8JsonWriter writer, string expression)
    {
        writer.WriteStartArray("licenses");
        writer.WriteStartObject();
        writer.WriteString("expression", expression);
        writer.WriteEndObject();
        writer.WriteEndArray();
    }

    private static void WriteProperties(Utf8JsonWriter writer, IEnumerable<(string Name, string Value)> properties)
    {
        writer.WriteStartArray("properties");
        foreach (var property in properties)
        {
            writer.WriteStartObject();
            writer.WriteString("name", property.Name);
            writer.WriteString("value", property.Value);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteDependencyEntry(Utf8JsonWriter writer, string reference, IEnumerable<string> dependsOn)
    {
        writer.WriteStartObject();
        writer.WriteString("ref", reference);
        writer.WriteStartArray("dependsOn");
        foreach (var dependency in dependsOn.OrderBy(item => item, StringComparer.Ordinal))
        {
            writer.WriteStringValue(dependency);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static IEnumerable<string> GetRootDependencies(DependencyInfo dependencies, string hostPackageId) =>
        MapDependencies(dependencies, dependencies.Root.Dependencies)
            .Append(hostPackageId)
            .Distinct(StringComparer.Ordinal);

    private static IEnumerable<string> MapDependencies(
        DependencyInfo dependencies,
        IReadOnlyList<(string Name, string Version)> projectDependencies)
    {
        var names = new List<string>();
        foreach (var dependency in projectDependencies)
        {
            var mappedName = dependency.Name.StartsWith("runtimepack.", StringComparison.Ordinal)
                ? dependency.Name["runtimepack.".Length..]
                : dependency.Name;
            if (!dependencies.ComponentsByName.ContainsKey(mappedName))
            {
                throw new PackageException(
                    $"LaptopCare.deps.json contains an unsupported dependency relationship: {dependency.Name}");
            }

            names.Add(mappedName);
        }

        return names.Distinct(StringComparer.Ordinal);
    }

    private static DependencyInfo ReadDependencies(
        string root,
        string expectedRootVersion,
        IReadOnlyDictionary<string, string> runtimeVersions)
    {
        var depsPath = Path.Combine(root, "LaptopCare.deps.json");
        if (!File.Exists(depsPath))
        {
            throw new PackageException("LaptopCare.deps.json was not found in the package.");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(depsPath, Encoding.UTF8));
            var rootElement = document.RootElement;
            var runtimeTargetName = GetRequiredString(GetRequiredObject(rootElement, "runtimeTarget", "LaptopCare.deps.json"), "name", "LaptopCare.deps.json runtimeTarget");
            if (!runtimeTargetName.EndsWith("/" + PortablePackage.ExpectedRid, StringComparison.Ordinal))
            {
                throw new PackageException("LaptopCare.deps.json does not target win-x64.");
            }

            var targets = GetRequiredObject(rootElement, "targets", "LaptopCare.deps.json");
            var target = GetRequiredObject(targets, runtimeTargetName, "LaptopCare.deps.json");
            var libraries = GetRequiredObject(rootElement, "libraries", "LaptopCare.deps.json");

            var components = new List<DependencyComponent>();
            foreach (var property in target.EnumerateObject())
            {
                var componentNameWithVersion = property.Name;
                var separator = componentNameWithVersion.LastIndexOf('/');
                if (separator <= 0 || separator == componentNameWithVersion.Length - 1)
                {
                    throw new PackageException($"LaptopCare.deps.json contains an invalid library key: {componentNameWithVersion}");
                }

                var rawName = componentNameWithVersion[..separator];
                var version = componentNameWithVersion[(separator + 1)..];
                if (!PortablePackage.IsValidVersion(version))
                {
                    throw new PackageException($"LaptopCare.deps.json contains an invalid version for {rawName}.");
                }

                var library = GetRequiredObject(libraries, componentNameWithVersion, "LaptopCare.deps.json");
                var libraryType = GetRequiredString(library, "type", $"LaptopCare.deps.json library {componentNameWithVersion}");
                var libraryElement = property.Value;
                if (libraryElement.ValueKind != JsonValueKind.Object)
                {
                    throw new PackageException($"LaptopCare.deps.json target entry is invalid for {componentNameWithVersion}.");
                }

                string componentName;
                string kind;
                if (string.Equals(libraryType, "project", StringComparison.Ordinal))
                {
                    componentName = rawName;
                    kind = "project";
                }
                else if (string.Equals(libraryType, "runtimepack", StringComparison.Ordinal) &&
                         rawName.StartsWith("runtimepack.", StringComparison.Ordinal))
                {
                    componentName = rawName["runtimepack.".Length..];
                    kind = "runtimepack";
                }
                else
                {
                    throw new PackageException(
                        $"LaptopCare.deps.json contains an unsupported dependency type for {rawName}: {libraryType}");
                }

                var runtimeAssets = ReadAssetNames(libraryElement, "runtime", componentNameWithVersion);
                var nativeAssets = ReadAssetNames(libraryElement, "native", componentNameWithVersion);
                var resourceAssets = ReadAssetNames(libraryElement, "resources", componentNameWithVersion);
                var dependencies = ReadDependencyNames(libraryElement, componentNameWithVersion);
                components.Add(new DependencyComponent(
                    componentName,
                    version,
                    kind,
                    runtimeAssets,
                    nativeAssets,
                    resourceAssets,
                    dependencies));
            }

            var projects = components.Where(component => component.Kind == "project").ToList();
            var rootProject = projects.SingleOrDefault(project => string.Equals(project.Name, PortablePackage.ApplicationName, StringComparison.Ordinal))
                ?? throw new PackageException("LaptopCare.deps.json does not list the LaptopCare project.");
            if (!string.Equals(rootProject.Version, expectedRootVersion, StringComparison.Ordinal))
            {
                throw new PackageException("LaptopCare.deps.json version does not match the package manifest.");
            }

            var runtimePacks = components.Where(component => component.Kind == "runtimepack").ToList();
            foreach (var runtimePack in runtimePacks)
            {
                var suffix = $".Runtime.{PortablePackage.ExpectedRid}";
                if (!runtimePack.Name.EndsWith(suffix, StringComparison.Ordinal))
                {
                    throw new PackageException($"Unsupported runtime pack in LaptopCare.deps.json: {runtimePack.Name}");
                }

                var framework = runtimePack.Name[..^suffix.Length];
                if (!runtimeVersions.TryGetValue(framework, out var runtimeVersion) ||
                    !string.Equals(runtimeVersion, runtimePack.Version, StringComparison.Ordinal))
                {
                    throw new PackageException($"Runtime pack {runtimePack.Name} does not match LaptopCare.runtimeconfig.json.");
                }
            }

            if (runtimePacks.Count == 0)
            {
                throw new PackageException("LaptopCare.deps.json does not list bundled runtime packages.");
            }

            var componentsByName = new Dictionary<string, DependencyComponent>(StringComparer.Ordinal);
            foreach (var component in components)
            {
                if (!componentsByName.TryAdd(component.Name, component))
                {
                    throw new PackageException($"LaptopCare.deps.json contains duplicate component: {component.Name}");
                }
            }

            foreach (var component in components)
            {
                foreach (var dependency in component.Dependencies)
                {
                    var mappedName = dependency.Name.StartsWith("runtimepack.", StringComparison.Ordinal)
                        ? dependency.Name["runtimepack.".Length..]
                        : dependency.Name;
                    if (!componentsByName.ContainsKey(mappedName))
                    {
                        throw new PackageException(
                            $"LaptopCare.deps.json contains an unsupported dependency relationship: {dependency.Name}");
                    }
                }
            }

            return new DependencyInfo(rootProject, projects, runtimePacks, componentsByName);
        }
        catch (JsonException exception)
        {
            throw new PackageException($"LaptopCare.deps.json is invalid JSON: {exception.Message}");
        }
    }

    private static IReadOnlyList<string> ReadAssetNames(JsonElement library, string propertyName, string description)
    {
        if (!library.TryGetProperty(propertyName, out var assets))
        {
            return [];
        }

        if (assets.ValueKind != JsonValueKind.Object)
        {
            throw new PackageException($"LaptopCare.deps.json {propertyName} assets are invalid for {description}.");
        }

        return assets.EnumerateObject()
            .Select(asset => asset.Name.Replace('\\', '/'))
            .OrderBy(asset => asset, StringComparer.Ordinal)
            .ToList();
    }

    private static IReadOnlyList<(string Name, string Version)> ReadDependencyNames(JsonElement library, string description)
    {
        if (!library.TryGetProperty("dependencies", out var dependencies))
        {
            return [];
        }

        if (dependencies.ValueKind != JsonValueKind.Object)
        {
            throw new PackageException($"LaptopCare.deps.json dependencies are invalid for {description}.");
        }

        var result = new List<(string Name, string Version)>();
        foreach (var dependency in dependencies.EnumerateObject())
        {
            if (dependency.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(dependency.Value.GetString()))
            {
                throw new PackageException($"LaptopCare.deps.json dependency version is invalid for {dependency.Name}.");
            }

            result.Add((dependency.Name, dependency.Value.GetString()!));
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string> ReadDownloadDependencies(string assetsFile)
    {
        var path = Path.GetFullPath(assetsFile);
        if (!File.Exists(path))
        {
            throw new PackageException("Dependency metadata file project.assets.json was not found.");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var project = GetRequiredObject(document.RootElement, "project", "project.assets.json");
            var frameworks = GetRequiredObject(project, "frameworks", "project.assets.json");
            var versions = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var framework in frameworks.EnumerateObject())
            {
                if (framework.Value.ValueKind != JsonValueKind.Object ||
                    !framework.Value.TryGetProperty("downloadDependencies", out var downloadDependencies))
                {
                    continue;
                }

                if (downloadDependencies.ValueKind != JsonValueKind.Array)
                {
                    throw new PackageException("project.assets.json downloadDependencies are invalid.");
                }

                foreach (var entry in downloadDependencies.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object)
                    {
                        throw new PackageException("project.assets.json downloadDependencies entry is invalid.");
                    }

                    var name = GetRequiredString(entry, "name", "project.assets.json downloadDependencies");
                    var rangeText = GetRequiredString(entry, "version", "project.assets.json downloadDependencies");
                    if (!PackageIdRegex().IsMatch(name))
                    {
                        throw new PackageException($"Invalid package name in project.assets.json: {name}");
                    }

                    var version = ParseVersionRange(rangeText, name);
                    if (versions.TryGetValue(name, out var existing) &&
                        !string.Equals(existing, version, StringComparison.Ordinal))
                    {
                        throw new PackageException($"Inconsistent dependency metadata versions for {name}.");
                    }

                    versions[name] = version;
                }
            }

            return versions;
        }
        catch (JsonException exception)
        {
            throw new PackageException($"project.assets.json is invalid JSON: {exception.Message}");
        }
    }

    private static string ParseVersionRange(string rangeText, string packageId)
    {
        var text = rangeText.Trim();
        var match = VersionRangeRegex().Match(text);
        if (match.Success)
        {
            var minimum = match.Groups[1].Value.Trim();
            var maximum = match.Groups[2].Value.Trim();
            if (!string.Equals(minimum, maximum, StringComparison.Ordinal) ||
                !PortablePackage.IsValidVersion(minimum))
            {
                throw new PackageException($"Invalid dependency metadata version for {packageId}.");
            }

            return minimum;
        }

        if (PortablePackage.IsValidVersion(text))
        {
            return text;
        }

        throw new PackageException($"Invalid dependency metadata version for {packageId}.");
    }

    private static string GetDownloadDependencyVersion(IReadOnlyDictionary<string, string> dependencies, string packageId)
    {
        if (!dependencies.TryGetValue(packageId, out var version))
        {
            throw new PackageException(
                $"project.assets.json does not list the restored package {packageId}. " +
                "Run a RID-specific restore (for example dotnet restore ... --runtime win-x64) before packaging.");
        }

        return version;
    }

    private static SbomPackageMetadata LoadRestoredPackage(
        string nugetPackagesDirectory,
        string packageId,
        string expectedVersion,
        bool requireHostTemplate)
    {
        if (!PackageIdRegex().IsMatch(packageId) || !PortablePackage.IsValidVersion(expectedVersion))
        {
            throw new PackageException($"Invalid restored package identity: {packageId} {expectedVersion}");
        }

        var packageRoot = Path.Combine(Path.GetFullPath(nugetPackagesDirectory), packageId.ToLowerInvariant());
        if (!Directory.Exists(packageRoot))
        {
            throw new PackageException($"Restored package metadata directory was not found for {packageId}.");
        }

        var matches = new List<(string NuspecPath, SbomPackageMetadata Metadata)>();
        foreach (var nuspecPath in Directory.EnumerateFiles(packageRoot, "*.nuspec", SearchOption.AllDirectories))
        {
            var metadata = ReadNuspec(nuspecPath, packageId, expectedVersion);
            if (metadata is not null)
            {
                matches.Add((nuspecPath, metadata));
            }
        }

        if (matches.Count != 1)
        {
            throw new PackageException($"Restored package metadata for {packageId} {expectedVersion} was not found exactly once.");
        }

        var packageDirectory = Path.GetDirectoryName(matches[0].NuspecPath)!;
        if (requireHostTemplate)
        {
            var templatePath = Path.Combine(
                packageDirectory,
                "runtimes",
                PortablePackage.ExpectedRid,
                "native",
                "apphost.exe");
            if (!File.Exists(templatePath))
            {
                throw new PackageException($"Restored host package {packageId} does not contain the win-x64 apphost template.");
            }
        }

        var hashFiles = Directory.EnumerateFiles(packageDirectory, "*.nupkg.sha512", SearchOption.TopDirectoryOnly).ToList();
        if (hashFiles.Count != 1)
        {
            throw new PackageException($"Restored package hash metadata is missing for {packageId} {expectedVersion}.");
        }

        byte[] hashBytes;
        try
        {
            hashBytes = Convert.FromBase64String(File.ReadAllText(hashFiles[0], Encoding.UTF8).Trim());
        }
        catch (FormatException)
        {
            throw new PackageException($"Restored package hash metadata is invalid for {packageId} {expectedVersion}.");
        }

        if (hashBytes.Length != 64)
        {
            throw new PackageException($"Restored package hash metadata is invalid for {packageId} {expectedVersion}.");
        }

        return matches[0].Metadata with { PackageSha512Hex = Convert.ToHexString(hashBytes).ToLowerInvariant() };
    }

    private static SbomPackageMetadata? ReadNuspec(string nuspecPath, string packageId, string expectedVersion)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var reader = XmlReader.Create(nuspecPath, settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException exception)
        {
            throw new PackageException($"Restored package metadata for {packageId} is invalid XML: {exception.Message}");
        }

        var root = document.Root;
        if (root is null)
        {
            throw new PackageException($"Restored package metadata for {packageId} is empty.");
        }

        var ns = root.Name.Namespace;
        var metadata = root.Element(ns + "metadata")
            ?? throw new PackageException($"Restored package metadata for {packageId} has no metadata element.");
        var id = metadata.Element(ns + "id")?.Value.Trim();
        var version = metadata.Element(ns + "version")?.Value.Trim();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(version))
        {
            throw new PackageException($"Restored package metadata for {packageId} is missing its id or version.");
        }

        if (!PortablePackage.IsValidVersion(version))
        {
            throw new PackageException($"Restored package metadata version is invalid for {packageId}: {version}");
        }

        if (!string.Equals(id, packageId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(version, expectedVersion, StringComparison.Ordinal))
        {
            return null;
        }

        var authors = metadata.Element(ns + "authors")?.Value.Trim();
        var supplier = string.IsNullOrWhiteSpace(authors) ? null : authors;
        string? licenseExpression = null;
        var licenseElement = metadata.Element(ns + "license");
        if (licenseElement is not null &&
            string.Equals(licenseElement.Attribute("type")?.Value, "expression", StringComparison.OrdinalIgnoreCase))
        {
            var expression = licenseElement.Value.Trim();
            if (!string.IsNullOrWhiteSpace(expression))
            {
                licenseExpression = expression;
            }
        }

        var projectUrl = metadata.Element(ns + "projectUrl")?.Value.Trim();
        var repository = metadata.Element(ns + "repository");
        var repositoryUrl = repository?.Attribute("url")?.Value.Trim();
        var repositoryCommit = repository?.Attribute("commit")?.Value.Trim();
        return new SbomPackageMetadata(
            id,
            version,
            supplier,
            licenseExpression,
            string.IsNullOrWhiteSpace(projectUrl) ? null : projectUrl,
            string.IsNullOrWhiteSpace(repositoryUrl) ? null : repositoryUrl,
            string.IsNullOrWhiteSpace(repositoryCommit) ? null : repositoryCommit,
            string.Empty);
    }

    private static string ComputeAssetSetDigest(string root, IReadOnlyList<string> assets)
    {
        var builder = new StringBuilder();
        foreach (var asset in assets.OrderBy(item => item, StringComparer.Ordinal))
        {
            var fullPath = Path.Combine(root, asset.Replace('/', Path.DirectorySeparatorChar));
            builder.Append(asset).Append('\n').Append(ComputeFileSha256(fullPath)).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static string ComputePayloadDigest(string root)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal)
        {
            PortablePackage.SbomFileName,
            PortablePackage.ChecksumsFileName,
        };
        foreach (var installerFile in InstallerOwnedFileNames)
        {
            excluded.Add(installerFile);
        }

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !excluded.Contains(file))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        var builder = new StringBuilder();
        foreach (var relativePath in files)
        {
            var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            builder.Append(relativePath).Append('\n').Append(ComputeFileSha256(fullPath)).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Utf8NoBom.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static string SelectPrimaryRuntimeAsset(DependencyComponent component)
    {
        if (component.RuntimeAssets.Count == 0)
        {
            throw new PackageException($"LaptopCare.deps.json has no runtime assembly for {component.Name}.");
        }

        return component.RuntimeAssets[0];
    }

    private static string? ReadProjectLicenseExpression(string root)
    {
        var licencePath = Path.Combine(root, PortablePackage.LicenceFileName);
        if (!File.Exists(licencePath))
        {
            return null;
        }

        var text = File.ReadAllText(licencePath, Encoding.UTF8);
        return text.Contains("MIT License", StringComparison.OrdinalIgnoreCase) ? "MIT" : null;
    }

    private static void EnsurePayloadFileExists(string root, string relativePath, string description)
    {
        ValidateRelativePath(relativePath);
        var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
        {
            throw new PackageException($"{description} lists a file missing from the package: {relativePath}");
        }
    }

    private static void ValidateRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) ||
            relativePath.StartsWith('/') ||
            relativePath.Contains('\\') ||
            relativePath.Contains(':') ||
            relativePath.Contains('\0'))
        {
            throw new PackageException($"Invalid package path in dependency metadata: {relativePath}");
        }

        foreach (var segment in relativePath.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == ".." || segment.StartsWith('.'))
            {
                throw new PackageException($"Invalid or hidden package path in dependency metadata: {relativePath}");
            }
        }
    }

    private static Dictionary<string, string> ReadProperties(JsonElement component, string description)
    {
        if (!component.TryGetProperty("properties", out var propertiesElement))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (propertiesElement.ValueKind != JsonValueKind.Array)
        {
            throw new PackageException($"{description} properties are invalid.");
        }

        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in propertiesElement.EnumerateArray())
        {
            if (property.ValueKind != JsonValueKind.Object ||
                !property.TryGetProperty("name", out var name) ||
                name.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(name.GetString()) ||
                !property.TryGetProperty("value", out var value) ||
                value.ValueKind != JsonValueKind.String ||
                value.GetString() is null ||
                !properties.TryAdd(name.GetString()!, value.GetString()!))
            {
                throw new PackageException($"{description} property is invalid.");
            }
        }

        return properties;
    }

    private static void RequireProperty(
        IReadOnlyDictionary<string, string> properties,
        string name,
        string expectedValue,
        string description)
    {
        if (!properties.TryGetValue(name, out var actual) ||
            !string.Equals(actual, expectedValue, StringComparison.Ordinal))
        {
            throw new PackageException($"{description} field {name} does not match the package metadata.");
        }
    }

    private static bool HasLicenseExpression(JsonElement component, string expectedExpression)
    {
        return TryGetLicenseExpressions(component, out var expressions) &&
               expressions.Any(expression => string.Equals(expression, expectedExpression, StringComparison.Ordinal));
    }

    private static bool HasAnyLicenseExpression(JsonElement component) =>
        TryGetLicenseExpressions(component, out var expressions) && expressions.Count > 0;

    private static bool TryGetLicenseExpressions(JsonElement component, out List<string> expressions)
    {
        expressions = [];
        if (!component.TryGetProperty("licenses", out var licenses) || licenses.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var license in licenses.EnumerateArray())
        {
            if (license.ValueKind == JsonValueKind.Object &&
                license.TryGetProperty("expression", out var expression) &&
                expression.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(expression.GetString()))
            {
                expressions.Add(expression.GetString()!);
            }
        }

        return true;
    }

    private static bool HasHash(JsonElement component, string algorithm, string expectedContent)
    {
        if (!component.TryGetProperty("hashes", out var hashes) || hashes.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var hash in hashes.EnumerateArray())
        {
            if (hash.ValueKind == JsonValueKind.Object &&
                hash.TryGetProperty("alg", out var alg) &&
                alg.ValueKind == JsonValueKind.String &&
                string.Equals(alg.GetString(), algorithm, StringComparison.Ordinal) &&
                hash.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String &&
                string.Equals(content.GetString(), expectedContent, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void RequireString(JsonElement element, string propertyName, string expectedValue, string description)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.String ||
            !string.Equals(value.GetString(), expectedValue, StringComparison.Ordinal))
        {
            throw new PackageException($"{description} field {propertyName} must be '{expectedValue}'.");
        }
    }

    private static JsonElement GetRequiredObject(JsonElement element, string propertyName, string description)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Object)
        {
            throw new PackageException($"{description} is missing object field {propertyName}.");
        }

        return value;
    }

    private static JsonElement GetRequiredArray(JsonElement element, string propertyName, string description)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Array)
        {
            throw new PackageException($"{description} is missing array field {propertyName}.");
        }

        return value;
    }

    private static string GetRequiredString(JsonElement element, string propertyName, string description)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new PackageException($"{description} is missing string field {propertyName}.");
        }

        return value.GetString()!;
    }

    private static string ComputeFileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private sealed record DependencyComponent(
        string Name,
        string Version,
        string Kind,
        IReadOnlyList<string> RuntimeAssets,
        IReadOnlyList<string> NativeAssets,
        IReadOnlyList<string> ResourceAssets,
        IReadOnlyList<(string Name, string Version)> Dependencies)
    {
        public IReadOnlyList<string> AllAssets { get; } =
            RuntimeAssets.Concat(NativeAssets).Concat(ResourceAssets)
                .OrderBy(asset => asset, StringComparer.Ordinal)
                .ToList();
    }

    private sealed record DependencyInfo(
        DependencyComponent Root,
        IReadOnlyList<DependencyComponent> Projects,
        IReadOnlyList<DependencyComponent> RuntimePacks,
        IReadOnlyDictionary<string, DependencyComponent> ComponentsByName);

    private sealed record SbomPackageMetadata(
        string Id,
        string Version,
        string? Supplier,
        string? LicenseExpression,
        string? ProjectUrl,
        string? RepositoryUrl,
        string? RepositoryCommit,
        string PackageSha512Hex);

    private sealed record SbomPackageComponent(
        SbomPackageMetadata Package,
        string ComponentType,
        string Role,
        int DependencyAssetCount,
        string? DependencyAssetsDigest);
}
