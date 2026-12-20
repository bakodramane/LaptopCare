using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LaptopCare.PackageTool;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class PortablePackageTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void Build_CreatesVerifiedPackageWithRequiredContentsAndChecksums()
    {
        using var fixture = new PackageFixture();

        var result = fixture.Build();

        Assert.True(File.Exists(result.ZipPath));
        Assert.True(File.Exists(result.ZipChecksumPath));
        Assert.Equal(PortablePackage.ZipFileName, Path.GetFileName(result.ZipPath));
        Assert.Equal(PortablePackage.ZipChecksumFileName, Path.GetFileName(result.ZipChecksumPath));
        Assert.Matches("^[0-9a-f]{64}$", result.ZipSha256);

        var sidecar = File.ReadAllText(result.ZipChecksumPath);
        Assert.Equal($"{result.ZipSha256}  {PortablePackage.ZipFileName}\n", sidecar);

        var verification = PortablePackage.VerifyZip(result.ZipPath, result.ZipChecksumPath);
        Assert.True(verification.PayloadFileCount >= 16);
        Assert.Equal(verification.PayloadFileCount + 2, verification.TotalFileCount);

        var manifestPath = Path.Combine(fixture.StageDir, PortablePackage.ManifestFileName);
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = manifest.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("LaptopCare", root.GetProperty("application").GetString());
        Assert.Equal("0.1.0", root.GetProperty("version").GetString());
        Assert.Equal(Commit, root.GetProperty("sourceCommit").GetString());
        Assert.Equal("win-x64", root.GetProperty("targetRid").GetString());
        Assert.Equal("Release", root.GetProperty("configuration").GetString());
        Assert.Equal("10.0.405", root.GetProperty("sdkVersion").GetString());
        Assert.Equal("10.0.16", root.GetProperty("runtime").GetProperty("Microsoft.NETCore.App").GetString());
        Assert.Equal("10.0.16", root.GetProperty("runtime").GetProperty("Microsoft.WindowsDesktop.App").GetString());
        Assert.Equal("unsigned", root.GetProperty("signingStatus").GetString());
        Assert.Equal("development-portable", root.GetProperty("buildKind").GetString());

        var checksums = File.ReadAllLines(Path.Combine(fixture.StageDir, PortablePackage.ChecksumsFileName));
        Assert.DoesNotContain(checksums, line => line.EndsWith("  package-manifest.json", StringComparison.Ordinal));
        Assert.DoesNotContain(checksums, line => line.EndsWith("  SHA256SUMS.txt", StringComparison.Ordinal));
        Assert.Contains(checksums, line => line.EndsWith("  LICENSE.txt", StringComparison.Ordinal));
        Assert.Contains(checksums, line => line.EndsWith("  THIRD-PARTY-NOTICES.txt", StringComparison.Ordinal));
        Assert.Contains(checksums, line => line.EndsWith("  fr/LaptopCare.Core.resources.dll", StringComparison.Ordinal));
        Assert.Contains(checksums, line => line.EndsWith($"  {PortablePackage.SbomFileName}", StringComparison.Ordinal));

        var notices = File.ReadAllText(Path.Combine(fixture.StageDir, PortablePackage.ThirdPartyNoticesFileName));
        Assert.Contains("NETCORE LICENSE FIXTURE", notices);
        Assert.Contains("NETCORE THIRD PARTY FIXTURE", notices);
        Assert.Contains("WINDOWSDESKTOP LICENSE FIXTURE", notices);
        Assert.DoesNotContain("fixture", File.ReadAllText(Path.Combine(fixture.StageDir, PortablePackage.PortableReadmeFileName)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_WritesValidCycloneDx16SbomWithExpectedShippedComponentsAndDependencies()
    {
        using var fixture = new PackageFixture();
        var result = fixture.Build();
        var sbomPath = Path.Combine(fixture.StageDir, PortablePackage.SbomFileName);
        Assert.True(File.Exists(sbomPath));
        var sbomText = File.ReadAllText(sbomPath);

        var validation = CycloneDX.Json.Validator.Validate(sbomText, CycloneDX.SpecificationVersion.v1_6);
        Assert.True(validation.Valid, string.Join(Environment.NewLine, validation.Messages));

        using (var document = JsonDocument.Parse(sbomText))
        {
            var root = document.RootElement;
            Assert.Equal("CycloneDX", root.GetProperty("bomFormat").GetString());
            Assert.Equal("1.6", root.GetProperty("specVersion").GetString());
            var metadataComponent = root.GetProperty("metadata").GetProperty("component");
            Assert.Equal("application", metadataComponent.GetProperty("type").GetString());
            Assert.Equal("LaptopCare", metadataComponent.GetProperty("bom-ref").GetString());
            Assert.Equal("LaptopCare", metadataComponent.GetProperty("name").GetString());
            Assert.Equal("0.1.0", metadataComponent.GetProperty("version").GetString());
            var rootProperties = ReadSbomProperties(metadataComponent);
            Assert.Equal(Commit, rootProperties["laptopcare:sourceCommit"]);
            Assert.Equal("win-x64", rootProperties["laptopcare:targetRid"]);
            Assert.Equal("Release", rootProperties["laptopcare:configuration"]);
            Assert.Equal("10.0.405", rootProperties["laptopcare:sdkVersion"]);
            Assert.Matches("^[0-9a-f]{64}$", rootProperties["laptopcare:payloadDigest"]);
            Assert.Equal("MIT", metadataComponent.GetProperty("licenses")[0].GetProperty("expression").GetString());
            Assert.Contains(metadataComponent.GetProperty("hashes").EnumerateArray(), hash =>
                hash.GetProperty("alg").GetString() == "SHA-256" &&
                hash.GetProperty("content").GetString() == Sha256OfFile(Path.Combine(fixture.StageDir, "LaptopCare.exe")));
            Assert.Equal(Sha256OfFile(Path.Combine(fixture.StageDir, "LaptopCare.dll")), rootProperties["laptopcare:managedAssemblySha256"]);

            var components = root.GetProperty("components").EnumerateArray().ToList();
            var names = components.Select(component => component.GetProperty("name").GetString()).ToList();
            Assert.Equal(
                [
                    "LaptopCare.Application",
                    "LaptopCare.Core",
                    "LaptopCare.Windows",
                    "Microsoft.NETCore.App.Host.win-x64",
                    "Microsoft.NETCore.App.Runtime.win-x64",
                    "Microsoft.WindowsDesktop.App.Runtime.win-x64",
                ],
                names.OrderBy(name => name, StringComparer.Ordinal).ToList());

            var application = components.Single(component => component.GetProperty("name").GetString() == "LaptopCare.Application");
            Assert.Equal("library", application.GetProperty("type").GetString());
            Assert.Equal("0.1.0", application.GetProperty("version").GetString());
            Assert.Equal("MIT", application.GetProperty("licenses")[0].GetProperty("expression").GetString());
            Assert.Contains(application.GetProperty("hashes").EnumerateArray(), hash =>
                hash.GetProperty("alg").GetString() == "SHA-256" &&
                hash.GetProperty("content").GetString() == Sha256OfFile(Path.Combine(fixture.StageDir, "LaptopCare.Application.dll")));

            var netCore = components.Single(component => component.GetProperty("name").GetString() == "Microsoft.NETCore.App.Runtime.win-x64");
            Assert.Equal("framework", netCore.GetProperty("type").GetString());
            Assert.Equal("10.0.16", netCore.GetProperty("version").GetString());
            Assert.Equal("Microsoft", netCore.GetProperty("supplier").GetProperty("name").GetString());
            Assert.Equal("MIT", netCore.GetProperty("licenses")[0].GetProperty("expression").GetString());
            Assert.Equal("pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@10.0.16", netCore.GetProperty("purl").GetString());
            Assert.Matches("^[0-9a-f]{128}$", netCore.GetProperty("hashes")[0].GetProperty("content").GetString());
            Assert.Equal("bundled-runtime", ReadSbomProperties(netCore)["laptopcare:role"]);
            Assert.Equal("5", ReadSbomProperties(netCore)["laptopcare:dependencyAssetCount"]);
            Assert.Matches("^[0-9a-f]{64}$", ReadSbomProperties(netCore)["laptopcare:dependencyAssetsDigest"]);

            var desktop = components.Single(component => component.GetProperty("name").GetString() == "Microsoft.WindowsDesktop.App.Runtime.win-x64");
            Assert.Equal("framework", desktop.GetProperty("type").GetString());
            Assert.Equal("pkg:nuget/Microsoft.WindowsDesktop.App.Runtime.win-x64@10.0.16", desktop.GetProperty("purl").GetString());
            Assert.Equal("4", ReadSbomProperties(desktop)["laptopcare:dependencyAssetCount"]);

            var host = components.Single(component => component.GetProperty("name").GetString() == "Microsoft.NETCore.App.Host.win-x64");
            Assert.Equal("library", host.GetProperty("type").GetString());
            Assert.Equal("pkg:nuget/Microsoft.NETCore.App.Host.win-x64@10.0.16", host.GetProperty("purl").GetString());
            Assert.Equal("apphost-template", ReadSbomProperties(host)["laptopcare:role"]);

            var dependencies = root.GetProperty("dependencies").EnumerateArray()
                .ToDictionary(entry => entry.GetProperty("ref").GetString()!, entry => entry.GetProperty("dependsOn").EnumerateArray().Select(item => item.GetString()!).ToHashSet());
            Assert.Equal(names.Append("LaptopCare").OrderBy(name => name, StringComparer.Ordinal), dependencies.Keys.OrderBy(name => name, StringComparer.Ordinal));
            Assert.Equal(
                ["LaptopCare.Application", "LaptopCare.Core", "LaptopCare.Windows", "Microsoft.NETCore.App.Host.win-x64", "Microsoft.NETCore.App.Runtime.win-x64", "Microsoft.WindowsDesktop.App.Runtime.win-x64"],
                dependencies["LaptopCare"].OrderBy(name => name, StringComparer.Ordinal));
            Assert.Equal(["LaptopCare.Core"], dependencies["LaptopCare.Application"]);
            Assert.Empty(dependencies["LaptopCare.Core"]);
            Assert.Equal(["LaptopCare.Application"], dependencies["LaptopCare.Windows"]);
            Assert.Empty(dependencies["Microsoft.NETCore.App.Runtime.win-x64"]);
            Assert.Empty(dependencies["Microsoft.NETCore.App.Host.win-x64"]);
        }

        using var archive = ZipFile.OpenRead(result.ZipPath);
        var entry = archive.GetEntry(PortablePackage.SbomFileName);
        Assert.NotNull(entry);
        using var reader = new StreamReader(entry!.Open(), Encoding.UTF8);
        var zipSbom = reader.ReadToEnd();
        Assert.Equal(sbomText, zipSbom);
        var zipValidation = CycloneDX.Json.Validator.Validate(zipSbom, CycloneDX.SpecificationVersion.v1_6);
        Assert.True(zipValidation.Valid, string.Join(Environment.NewLine, zipValidation.Messages));
    }

    [Fact]
    public void Build_SbomExcludesTestAndBuildOnlyDependencies()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture.StageDir, PortablePackage.SbomFileName)));
        var sbomText = document.RootElement.GetRawText();
        foreach (var excluded in new[]
        {
            "xunit",
            "Microsoft.NET.Test.Sdk",
            "Microsoft.AspNetCore.App.Runtime.win-x64",
            "Microsoft.WindowsDesktop.App.Ref",
            "Inno",
            "LaptopCare.UnitTests",
            "LaptopCare.WindowsTests",
        })
        {
            Assert.DoesNotContain(excluded, sbomText, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Build_FailsWhenSbomRestoredPackageMetadataIsMissing()
    {
        using var fixture = new PackageFixture();
        var nuspec = Directory.GetFiles(
            Path.Combine(fixture.NuGetDir, "microsoft.netcore.app.runtime.win-x64"),
            "*.nuspec",
            SearchOption.AllDirectories).Single();
        File.Delete(nuspec);

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("Restored package metadata", exception.Message);
        Assert.Contains("Microsoft.NETCore.App.Runtime.win-x64", exception.Message);
    }

    [Fact]
    public void Build_FailsWhenDependencyMetadataIsMissing()
    {
        using var fixture = new PackageFixture();
        File.Delete(fixture.AssetsFile);

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("project.assets.json", exception.Message);
    }

    [Fact]
    public void Build_FailsWhenRuntimeVersionIsInvalid()
    {
        using var fixture = new PackageFixture();
        var runtimeConfigPath = Path.Combine(fixture.PublishDir, "LaptopCare.runtimeconfig.json");
        File.WriteAllText(
            runtimeConfigPath,
            File.ReadAllText(runtimeConfigPath).Replace("10.0.16", "not-a-version"),
            new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("Runtime version", exception.Message);
        Assert.Contains("invalid", exception.Message);
    }

    [Fact]
    public void Build_FailsWhenApplicationVersionIsInvalid()
    {
        using var fixture = new PackageFixture();
        var invalid = fixture.Request with { Version = "bad" };

        var exception = Assert.Throws<PackageException>(() => fixture.Build(invalid));

        Assert.Contains("Application version is missing or invalid", exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenSbomIsMissing()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        File.Delete(Path.Combine(fixture.StageDir, PortablePackage.SbomFileName));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("Required package metadata file is missing", exception.Message);
        Assert.Contains(PortablePackage.SbomFileName, exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenSbomChecksumDoesNotMatch()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        File.AppendAllText(Path.Combine(fixture.StageDir, PortablePackage.SbomFileName), " ", new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("SHA-256 mismatch", exception.Message);
        Assert.Contains(PortablePackage.SbomFileName, exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenSbomContentIsTamperedWithUpdatedChecksum()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var sbomPath = Path.Combine(fixture.StageDir, PortablePackage.SbomFileName);
        var sbom = JsonNode.Parse(File.ReadAllText(sbomPath))!;
        sbom["metadata"]!["component"]!["version"] = "9.9.9";
        var tampered = sbom.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        File.WriteAllText(sbomPath, tampered, new UTF8Encoding(false));
        RewriteChecksum(fixture.StageDir, PortablePackage.SbomFileName, tampered);

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("SBOM metadata component version", exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenSbomPayloadDigestIsTamperedWithUpdatedChecksum()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var sbomPath = Path.Combine(fixture.StageDir, PortablePackage.SbomFileName);
        var sbom = JsonNode.Parse(File.ReadAllText(sbomPath))!;
        var properties = sbom["metadata"]!["component"]!["properties"]!.AsArray();
        var digest = properties.Single(property => property!["name"]!.GetValue<string>() == "laptopcare:payloadDigest")!;
        digest["value"] = new string('0', 64);
        var tampered = sbom.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        File.WriteAllText(sbomPath, tampered, new UTF8Encoding(false));
        RewriteChecksum(fixture.StageDir, PortablePackage.SbomFileName, tampered);

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("laptopcare:payloadDigest", exception.Message);
    }

    [Fact]
    public void Build_FailsWhenRequiredRuntimeNoticeIsMissing()
    {
        using var fixture = new PackageFixture();
        File.Delete(Path.Combine(fixture.NuGetDir, "microsoft.netcore.app.runtime.win-x64", "10.0.16", "THIRD-PARTY-NOTICES.TXT"));

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("THIRD-PARTY-NOTICES", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_FailsWhenPublishContainsDevelopmentFile()
    {
        using var fixture = new PackageFixture();
        File.WriteAllText(Path.Combine(fixture.PublishDir, "LaptopCare.pdb"), "symbols");

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("Forbidden or unexpected file", exception.Message);
        Assert.Contains("LaptopCare.pdb", exception.Message);
    }

    [Theory]
    [InlineData("credentials.json")]
    [InlineData("secrets.json")]
    [InlineData("environment-dump.json")]
    [InlineData("unexpected.json")]
    public void Build_FailsWhenPublishContainsUnexpectedJson(string fileName)
    {
        using var fixture = new PackageFixture();
        File.WriteAllText(
            Path.Combine(fixture.PublishDir, fileName),
            "{\"marker\":\"harmless synthetic fixture text\"}",
            new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("Forbidden or unexpected file", exception.Message);
        Assert.Contains(fileName, exception.Message);
        Assert.Contains("LaptopCare.deps.json", exception.Message);
        Assert.Contains("LaptopCare.runtimeconfig.json", exception.Message);
    }

    [Theory]
    [InlineData("credentials.exe")]
    [InlineData("secrets.exe")]
    [InlineData("fr/credentials.resources.dll")]
    public void Build_FailsWhenPublishContainsUnexpectedExecutableOrFrenchResource(string relativePath)
    {
        using var fixture = new PackageFixture();
        var fullPath = Path.Combine(fixture.PublishDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, "harmless synthetic fixture text", new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => fixture.Build());

        Assert.Contains("Forbidden or unexpected file", exception.Message);
        Assert.Contains(relativePath, exception.Message);
    }

    [Theory]
    [InlineData("credentials.json")]
    [InlineData("secrets.json")]
    [InlineData("environment-dump.json")]
    [InlineData("unexpected.json")]
    public void VerifyDirectory_FailsWhenUnexpectedJsonIsListedInChecksums(string fileName)
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        const string marker = "{\"marker\":\"harmless synthetic fixture text\"}";
        var fullPath = Path.Combine(fixture.StageDir, fileName);
        File.WriteAllText(fullPath, marker, new UTF8Encoding(false));
        AppendValidChecksum(fixture.StageDir, fileName, marker);

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("Unexpected or forbidden file", exception.Message);
        Assert.Contains(fileName, exception.Message);
        Assert.DoesNotContain("SHA-256 mismatch", exception.Message);
    }

    [Fact]
    public void VerifyZip_FailsWhenUnexpectedJsonIsAddedWithValidChecksumAndSidecar()
    {
        using var fixture = new PackageFixture();
        var result = fixture.Build();
        var extracted = Path.Combine(fixture.Root, "extracted");
        ZipFile.ExtractToDirectory(result.ZipPath, extracted);
        const string marker = "{\"marker\":\"harmless synthetic fixture text\"}";
        File.WriteAllText(Path.Combine(extracted, "credentials.json"), marker, new UTF8Encoding(false));
        AppendValidChecksum(extracted, "credentials.json", marker);
        var contaminatedZip = Path.Combine(fixture.OutputDir, "contaminated.zip");
        ZipFile.CreateFromDirectory(extracted, contaminatedZip, CompressionLevel.Optimal, includeBaseDirectory: false);
        var contaminatedSidecar = contaminatedZip + ".sha256";
        using (var stream = File.OpenRead(contaminatedZip))
        {
            var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            File.WriteAllText(contaminatedSidecar, $"{hash}  {Path.GetFileName(contaminatedZip)}\n", new UTF8Encoding(false));
        }

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyZip(contaminatedZip, contaminatedSidecar));

        Assert.Contains("Unexpected or forbidden file", exception.Message);
        Assert.Contains("credentials.json", exception.Message);
    }

    [Fact]
    public void InstallerChecksum_CreatesAndVerifiesSidecar()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var installerPath = Path.Combine(fixture.OutputDir, PortablePackage.InstallerFileName);
        File.WriteAllText(installerPath, "MZ synthetic installer fixture", new UTF8Encoding(false));

        var result = PortablePackage.WriteInstallerChecksum(installerPath, fixture.OutputDir);

        Assert.Equal(Path.Combine(fixture.OutputDir, PortablePackage.InstallerChecksumFileName), result.ChecksumPath);
        Assert.Matches("^[0-9a-f]{64}$", result.Sha256);
        Assert.Equal(
            $"{result.Sha256}  {PortablePackage.InstallerFileName}\n",
            File.ReadAllText(result.ChecksumPath));
        Assert.Equal(result.Sha256, PortablePackage.VerifyInstaller(installerPath, result.ChecksumPath));

        File.AppendAllText(installerPath, "tampered", new UTF8Encoding(false));
        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyInstaller(installerPath, result.ChecksumPath));
        Assert.Contains("SHA-256 mismatch for the installer", exception.Message);
    }

    [Fact]
    public void InstallerChecksum_RejectsWrongInstallerFileName()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var installerPath = Path.Combine(fixture.OutputDir, "other-name.exe");
        File.WriteAllText(installerPath, "MZ synthetic installer fixture", new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.WriteInstallerChecksum(installerPath, fixture.OutputDir));

        Assert.Contains(PortablePackage.InstallerFileName, exception.Message);
    }

    [Fact]
    public void VerifyInstalled_AcceptsInstallerOwnedFilesAndKeepsPortableAllowlistStrict()
    {
        using var fixture = new PackageFixture();
        var result = fixture.Build();
        File.WriteAllText(Path.Combine(fixture.StageDir, "unins000.exe"), "synthetic uninstaller", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(fixture.StageDir, "unins000.dat"), "synthetic uninstaller data", new UTF8Encoding(false));

        var installed = PortablePackage.VerifyInstalled(fixture.StageDir);

        Assert.Equal(result.PayloadFileCount, installed.PayloadFileCount);
        Assert.Equal(result.TotalFileCount, installed.TotalFileCount);
        var portableException = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));
        Assert.Contains("Unexpected or forbidden file", portableException.Message);
        Assert.Contains("unins000", portableException.Message);
    }

    [Fact]
    public void VerifyInstalled_RejectsMissingUninstallerAndUnexpectedFiles()
    {
        using var fixture = new PackageFixture();
        fixture.Build();

        var missingException = Assert.Throws<PackageException>(() => PortablePackage.VerifyInstalled(fixture.StageDir));
        Assert.Contains("unins000.exe", missingException.Message);

        File.WriteAllText(Path.Combine(fixture.StageDir, "unins000.exe"), "synthetic uninstaller", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(fixture.StageDir, "unins000.dat"), "synthetic uninstaller data", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(fixture.StageDir, "unexpected.txt"), "synthetic extra file", new UTF8Encoding(false));

        var extraException = Assert.Throws<PackageException>(() => PortablePackage.VerifyInstalled(fixture.StageDir));
        Assert.Contains("Unexpected or forbidden file", extraException.Message);
        Assert.Contains("unexpected.txt", extraException.Message);
    }

    [Fact]
    public void Build_FailsWhenSourceCommitIsNotFullSha()
    {
        using var fixture = new PackageFixture();
        var invalid = fixture.Request with { SourceCommit = "0123456" };

        var exception = Assert.Throws<PackageException>(() => PortablePackage.Build(invalid));

        Assert.Contains("40-character", exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenPayloadIsTampered()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        File.AppendAllText(Path.Combine(fixture.StageDir, "System.Xml.dll"), "tampered");

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("SHA-256 mismatch", exception.Message);
        Assert.Contains("System.Xml.dll", exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenRequiredPayloadIsMissing()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        File.Delete(Path.Combine(fixture.StageDir, "LaptopCare.exe"));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("Required package payload file is missing", exception.Message);
        Assert.Contains("LaptopCare.exe", exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenUnlistedPayloadIsMissing()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        File.Delete(Path.Combine(fixture.StageDir, "System.Xml.dll"));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("System.Xml.dll", exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenChecksumFileIsTampered()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var checksumPath = Path.Combine(fixture.StageDir, PortablePackage.ChecksumsFileName);
        var lines = File.ReadAllLines(checksumPath);
        var first = lines[0];
        var replacement = first[0] == '0' ? '1' : '0';
        lines[0] = replacement + first[1..];
        File.WriteAllText(checksumPath, string.Join('\n', lines) + "\n", new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("SHA-256 mismatch", exception.Message);
    }

    [Theory]
    [InlineData("LaptopCare.pdb")]
    [InlineData("settings.json")]
    [InlineData("test-results/run.trx")]
    [InlineData("obj/cache.bin")]
    public void VerifyDirectory_FailsWhenForbiddenDevelopmentFileIsAdded(string relativePath)
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var fullPath = Path.Combine(fixture.StageDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, "unexpected");

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("Unexpected or forbidden file", exception.Message);
        Assert.Contains(relativePath, exception.Message);
    }

    [Fact]
    public void VerifyDirectory_FailsWhenManifestFieldsAreInvalid()
    {
        using var fixture = new PackageFixture();
        fixture.Build();
        var manifestPath = Path.Combine(fixture.StageDir, PortablePackage.ManifestFileName);
        var manifest = File.ReadAllText(manifestPath).Replace("\"version\": \"0.1.0\"", "\"version\": \"bad\"");
        File.WriteAllText(manifestPath, manifest, new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyDirectory(fixture.StageDir));

        Assert.Contains("version is invalid", exception.Message);
    }

    [Fact]
    public void VerifyZip_FailsWhenSidecarChecksumIsTampered()
    {
        using var fixture = new PackageFixture();
        var result = fixture.Build();
        var sidecar = File.ReadAllText(result.ZipChecksumPath);
        var replacement = sidecar[0] == '0' ? '1' : '0';
        File.WriteAllText(result.ZipChecksumPath, replacement + sidecar[1..], new UTF8Encoding(false));

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyZip(result.ZipPath, result.ZipChecksumPath));

        Assert.Contains("SHA-256 mismatch for the package ZIP", exception.Message);
    }

    [Fact]
    public void VerifyZip_FailsWhenZipPayloadIsTampered()
    {
        using var fixture = new PackageFixture();
        var result = fixture.Build();
        using (var stream = new FileStream(result.ZipPath, FileMode.Append, FileAccess.Write))
        {
            stream.WriteByte(0);
        }

        var exception = Assert.Throws<PackageException>(() => PortablePackage.VerifyZip(result.ZipPath, result.ZipChecksumPath));

        Assert.Contains("SHA-256 mismatch for the package ZIP", exception.Message);
    }

    private static void RewriteChecksum(string packageDirectory, string relativePath, string content)
    {
        var fullPath = Path.Combine(packageDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fullPath))).ToLowerInvariant();
        var checksumPath = Path.Combine(packageDirectory, PortablePackage.ChecksumsFileName);
        var lines = File.ReadAllLines(checksumPath);
        var replaced = false;
        for (var index = 0; index < lines.Length; index++)
        {
            if (lines[index].EndsWith($"  {relativePath}", StringComparison.Ordinal))
            {
                lines[index] = $"{hash}  {relativePath}";
                replaced = true;
            }
        }

        Assert.True(replaced, $"Checksum entry was not found for {relativePath}.");
        Assert.Equal(content, File.ReadAllText(fullPath, Encoding.UTF8));
        File.WriteAllText(checksumPath, string.Join('\n', lines) + "\n", new UTF8Encoding(false));
    }

    private static string Sha256OfFile(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static Dictionary<string, string> ReadSbomProperties(JsonElement component) =>
        component.GetProperty("properties").EnumerateArray().ToDictionary(
            property => property.GetProperty("name").GetString()!,
            property => property.GetProperty("value").GetString()!);

    private static void AppendValidChecksum(string packageDirectory, string relativePath, string content)
    {
        var fullPath = Path.Combine(packageDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fullPath))).ToLowerInvariant();
        var checksumPath = Path.Combine(packageDirectory, PortablePackage.ChecksumsFileName);
        File.AppendAllText(checksumPath, $"{hash}  {relativePath}\n", new UTF8Encoding(false));
        Assert.True(File.Exists(fullPath));
        Assert.Equal(content, File.ReadAllText(fullPath, Encoding.UTF8));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LaptopCare.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the test output directory.");
    }

    private sealed class PackageFixture : IDisposable
    {
        private static readonly string[] RequiredPayloadFiles =
        [
            "LaptopCare.exe",
            "LaptopCare.dll",
            "LaptopCare.deps.json",
            "coreclr.dll",
            "hostfxr.dll",
            "hostpolicy.dll",
            "System.Private.CoreLib.dll",
            "PresentationFramework.dll",
            "PresentationCore.dll",
            "PresentationNative_cor3.dll",
            "D3DCompiler_47_cor3.dll",
            "fr/LaptopCare.Core.resources.dll",
        ];

        public PackageFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "LaptopCare-package-tests-" + Guid.NewGuid().ToString("N"));
            PublishDir = Path.Combine(Root, "publish");
            NuGetDir = Path.Combine(Root, "nuget");
            OutputDir = Path.Combine(Root, "output");
            StageDir = Path.Combine(Root, "stage");
            AssetsFile = Path.Combine(Root, "assets", "project.assets.json");
            Directory.CreateDirectory(PublishDir);
            Directory.CreateDirectory(OutputDir);
            Directory.CreateDirectory(Path.GetDirectoryName(AssetsFile)!);

            WritePayload("LaptopCare.runtimeconfig.json", """
                {
                  "runtimeOptions": {
                    "tfm": "net10.0",
                    "includedFrameworks": [
                      { "name": "Microsoft.NETCore.App", "version": "10.0.16" },
                      { "name": "Microsoft.WindowsDesktop.App", "version": "10.0.16" }
                    ]
                  }
                }
                """);

            WritePayload("LaptopCare.deps.json", """
                {
                  "runtimeTarget": { "name": ".NETCoreApp,Version=v10.0/win-x64", "signature": "" },
                  "targets": {
                    ".NETCoreApp,Version=v10.0": {},
                    ".NETCoreApp,Version=v10.0/win-x64": {
                      "LaptopCare/0.1.0": {
                        "dependencies": {
                          "LaptopCare.Application": "0.1.0",
                          "LaptopCare.Core": "0.1.0",
                          "LaptopCare.Windows": "0.1.0",
                          "runtimepack.Microsoft.NETCore.App.Runtime.win-x64": "10.0.16",
                          "runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64": "10.0.16"
                        },
                        "runtime": { "LaptopCare.dll": {} }
                      },
                      "LaptopCare.Application/0.1.0": {
                        "dependencies": { "LaptopCare.Core": "0.1.0" },
                        "runtime": { "LaptopCare.Application.dll": { "assemblyVersion": "0.1.0.0", "fileVersion": "0.1.0.0" } }
                      },
                      "LaptopCare.Core/0.1.0": {
                        "runtime": { "LaptopCare.Core.dll": { "assemblyVersion": "0.1.0.0", "fileVersion": "0.1.0.0" } },
                        "resources": { "fr/LaptopCare.Core.resources.dll": { "locale": "fr" } }
                      },
                      "LaptopCare.Windows/0.1.0": {
                        "dependencies": { "LaptopCare.Application": "0.1.0" },
                        "runtime": { "LaptopCare.Windows.dll": { "assemblyVersion": "0.1.0.0", "fileVersion": "0.1.0.0" } }
                      },
                      "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.16": {
                        "runtime": { "System.Private.CoreLib.dll": {}, "System.Xml.dll": {} },
                        "native": { "coreclr.dll": {}, "hostfxr.dll": {}, "hostpolicy.dll": {} }
                      },
                      "runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16": {
                        "runtime": { "PresentationFramework.dll": {}, "PresentationCore.dll": {} },
                        "native": { "PresentationNative_cor3.dll": {}, "D3DCompiler_47_cor3.dll": {} }
                      }
                    }
                  },
                  "libraries": {
                    "LaptopCare/0.1.0": { "type": "project", "serviceable": false, "sha512": "" },
                    "LaptopCare.Application/0.1.0": { "type": "project", "serviceable": false, "sha512": "" },
                    "LaptopCare.Core/0.1.0": { "type": "project", "serviceable": false, "sha512": "" },
                    "LaptopCare.Windows/0.1.0": { "type": "project", "serviceable": false, "sha512": "" },
                    "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/10.0.16": { "type": "runtimepack", "serviceable": false, "sha512": "" },
                    "runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16": { "type": "runtimepack", "serviceable": false, "sha512": "" }
                  }
                }
                """);

            foreach (var relativePath in RequiredPayloadFiles)
            {
                if (relativePath is "LaptopCare.runtimeconfig.json" or "LaptopCare.deps.json")
                {
                    continue;
                }

                WritePayload(relativePath, $"fixture payload for {relativePath}");
            }

            WritePayload("LaptopCare.Application.dll", "fixture application assembly");
            WritePayload("LaptopCare.Core.dll", "fixture core assembly");
            WritePayload("LaptopCare.Windows.dll", "fixture windows assembly");
            WritePayload("System.Xml.dll", "fixture extra runtime file");
            WritePayload("fr/PresentationFramework.resources.dll", "fixture French resources");

            WriteNuGetFile("microsoft.netcore.app.runtime.win-x64", "10.0.16", "LICENSE.TXT", "NETCORE LICENSE FIXTURE\n");
            WriteNuGetFile("microsoft.netcore.app.runtime.win-x64", "10.0.16", "THIRD-PARTY-NOTICES.TXT", "NETCORE THIRD PARTY FIXTURE\n");
            WriteNuGetFile("microsoft.windowsdesktop.app.runtime.win-x64", "10.0.16", "LICENSE", "WINDOWSDESKTOP LICENSE FIXTURE\n");
            WriteRestoredPackage("Microsoft.NETCore.App.Runtime.win-x64", "10.0.16", requireAppHost: false);
            WriteRestoredPackage("Microsoft.WindowsDesktop.App.Runtime.win-x64", "10.0.16", requireAppHost: false);
            WriteRestoredPackage("Microsoft.NETCore.App.Host.win-x64", "10.0.16", requireAppHost: true);
            WriteAssetsFile();

            Request = new PackageRequest(
                PublishDir,
                FindRepositoryRoot(),
                OutputDir,
                StageDir,
                NuGetDir,
                AssetsFile,
                "0.1.0",
                Commit,
                "win-x64",
                "Release",
                "10.0.405");
        }

        public string Root { get; }
        public string PublishDir { get; }
        public string NuGetDir { get; }
        public string OutputDir { get; }
        public string StageDir { get; }
        public string AssetsFile { get; }
        public PackageRequest Request { get; }

        public PackageResult Build() => PortablePackage.Build(Request);

        public PackageResult Build(PackageRequest request) => PortablePackage.Build(request);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temporary test fixture.
            }
        }

        private void WritePayload(string relativePath, string content)
        {
            var fullPath = Path.Combine(PublishDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content, new UTF8Encoding(false));
        }

        private void WriteNuGetFile(string packageId, string version, string fileName, string content)
        {
            var directory = Path.Combine(NuGetDir, packageId, version);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, fileName), content, new UTF8Encoding(false));
        }

        private void WriteRestoredPackage(string packageId, string version, bool requireAppHost)
        {
            var directory = Path.Combine(NuGetDir, packageId.ToLowerInvariant(), version);
            Directory.CreateDirectory(directory);
            var nuspec = $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2011/08/nuspec.xsd">
                  <metadata>
                    <id>{packageId}</id>
                    <version>{version}</version>
                    <authors>Microsoft</authors>
                    <license type="expression">MIT</license>
                    <projectUrl>https://dot.net/</projectUrl>
                    <repository type="git" url="https://github.com/dotnet/dotnet" commit="{Commit}" />
                  </metadata>
                </package>
                """;
            File.WriteAllText(Path.Combine(directory, packageId.ToLowerInvariant() + ".nuspec"), nuspec, new UTF8Encoding(false));
            var hash = Convert.ToBase64String(SHA512.HashData(Encoding.UTF8.GetBytes(packageId + "/" + version)));
            File.WriteAllText(Path.Combine(directory, packageId.ToLowerInvariant() + "." + version + ".nupkg.sha512"), hash, new UTF8Encoding(false));
            if (requireAppHost)
            {
                var template = Path.Combine(directory, "runtimes", "win-x64", "native", "apphost.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(template)!);
                File.WriteAllText(template, "fixture apphost template", new UTF8Encoding(false));
            }
        }

        private void WriteAssetsFile()
        {
            var assets = """
                {
                  "project": {
                    "frameworks": {
                      "net10.0-windows": {
                        "downloadDependencies": [
                          { "name": "Microsoft.AspNetCore.App.Runtime.win-x64", "version": "[10.0.16, 10.0.16]" },
                          { "name": "Microsoft.NETCore.App.Host.win-x64", "version": "[10.0.16, 10.0.16]" },
                          { "name": "Microsoft.NETCore.App.Runtime.win-x64", "version": "[10.0.16, 10.0.16]" },
                          { "name": "Microsoft.WindowsDesktop.App.Ref", "version": "[10.0.16, 10.0.16]" },
                          { "name": "Microsoft.WindowsDesktop.App.Runtime.win-x64", "version": "[10.0.16, 10.0.16]" },
                          { "name": "Microsoft.NET.Test.Sdk", "version": "[17.13.0, 17.13.0]" },
                          { "name": "xunit", "version": "[2.9.3, 2.9.3]" }
                        ]
                      }
                    }
                  }
                }
                """;
            File.WriteAllText(AssetsFile, assets, new UTF8Encoding(false));
        }
    }
}
