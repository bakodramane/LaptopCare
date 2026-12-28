using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LaptopCare.PackageTool;

/// <summary>Raised when packaging or package verification fails.</summary>
public sealed class PackageException : Exception
{
    public PackageException(string message) : base(message)
    {
    }
}

public sealed record PackageRequest(
    string PublishDirectory,
    string RepositoryRoot,
    string OutputDirectory,
    string StageDirectory,
    string NuGetPackagesDirectory,
    string AssetsFile,
    string Version,
    string SourceCommit,
    string TargetRid,
    string Configuration,
    string SdkVersion);

public sealed record PackageResult(
    string ZipPath,
    string ZipChecksumPath,
    string ZipSha256,
    int PayloadFileCount,
    int TotalFileCount);

public sealed record VerificationResult(int PayloadFileCount, int TotalFileCount);

internal sealed record PackageManifestInfo(
    string Version,
    string SourceCommit,
    string TargetRid,
    string Configuration,
    string SdkVersion,
    IReadOnlyDictionary<string, string> RuntimeVersions);

public sealed record InstallerChecksumResult(string InstallerPath, string ChecksumPath, string Sha256);

/// <summary>
/// Builds and verifies the self-contained win-x64 portable package.
/// </summary>
public static partial class PortablePackage
{
    public const string ApplicationName = "LaptopCare";
    public const string ExpectedRid = "win-x64";
    public const string ExpectedConfiguration = "Release";
    public const string ZipFileName = "LaptopCare-win-x64-portable.zip";
    public const string ZipChecksumFileName = ZipFileName + ".sha256";
    public const string ManifestFileName = "package-manifest.json";
    public const string SbomFileName = "LaptopCare-win-x64.cdx.json";
    public const string SbomSpecVersion = "1.6";
    public const string ChecksumsFileName = "SHA256SUMS.txt";
    public const string LicenceFileName = "LICENSE.txt";
    public const string ThirdPartyNoticesFileName = "THIRD-PARTY-NOTICES.txt";
    public const string PortableReadmeFileName = "PORTABLE-README.txt";
    public const string InstallerFileName = "LaptopCare-win-x64-setup.exe";
    public const string InstallerChecksumFileName = InstallerFileName + ".sha256";

    // Inno Setup creates these files in the installation directory. They are not
    // part of the portable payload and are accepted only by VerifyInstalled.
    private static readonly string[] InstallerOwnedFileNames =
    [
        "unins000.exe",
        "unins000.dat",
    ];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly string[] MetadataFileNames =
    [
        LicenceFileName,
        ThirdPartyNoticesFileName,
        PortableReadmeFileName,
        ManifestFileName,
        SbomFileName,
        ChecksumsFileName,
    ];

    private static readonly string[] RequiredPayloadFiles =
    [
        "LaptopCare.exe",
        "LaptopCare.dll",
        "LaptopCare.deps.json",
        "LaptopCare.runtimeconfig.json",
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

    // Explicit published-file sets. Update these only when the publish output changes
    // intentionally; unexpected files fail closed. See docs/PACKAGING.md.
    private static readonly string[] AllowedPublishJsonFiles =
    [
        "LaptopCare.deps.json",
        "LaptopCare.runtimeconfig.json",
    ];

    private static readonly string[] AllowedExecutableFiles =
    [
        "LaptopCare.exe",
        "createdump.exe",
    ];

    private static readonly string[] AllowedFrenchResourceFiles =
    [
        "fr/LaptopCare.Core.resources.dll",
        "fr/PresentationCore.resources.dll",
        "fr/PresentationFramework.resources.dll",
        "fr/PresentationUI.resources.dll",
        "fr/ReachFramework.resources.dll",
        "fr/System.Windows.Controls.Ribbon.resources.dll",
        "fr/System.Windows.Input.Manipulations.resources.dll",
        "fr/System.Xaml.resources.dll",
        "fr/UIAutomationClient.resources.dll",
        "fr/UIAutomationClientSideProviders.resources.dll",
        "fr/UIAutomationProvider.resources.dll",
        "fr/UIAutomationTypes.resources.dll",
        "fr/WindowsBase.resources.dll",
    ];

    private static readonly string[] ForbiddenFileNames =
    [
        "settings.json",
        "activity.json",
        "settings.json.corrupt",
        "activity.json.corrupt",
        ".env",
        ".gitignore",
        ".gitattributes",
        "global.json",
        "Directory.Build.props",
        "testhost.exe",
        "testhost.dll",
    ];

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex FullCommitRegex();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$")]
    private static partial Regex VersionRegex();

    [GeneratedRegex(@"^([0-9a-f]{64})  (.+)$")]
    private static partial Regex ChecksumLineRegex();

    [GeneratedRegex(@"(?i)(?:[A-Za-z]:\\|/workspace/|/home/|/Users/)")]
    private static partial Regex AbsolutePathRegex();

    public static PackageResult Build(PackageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!FullCommitRegex().IsMatch(request.SourceCommit))
        {
            throw new PackageException("Source commit must be a full 40-character lowercase SHA-1 commit id.");
        }

        if (string.IsNullOrWhiteSpace(request.Version) || !VersionRegex().IsMatch(request.Version))
        {
            throw new PackageException("Application version is missing or invalid.");
        }

        if (!string.Equals(request.TargetRid, ExpectedRid, StringComparison.Ordinal))
        {
            throw new PackageException($"Only the {ExpectedRid} target runtime is supported.");
        }

        if (!string.Equals(request.Configuration, ExpectedConfiguration, StringComparison.Ordinal))
        {
            throw new PackageException($"Only the {ExpectedConfiguration} build configuration is packaged.");
        }

        if (string.IsNullOrWhiteSpace(request.SdkVersion) || !VersionRegex().IsMatch(request.SdkVersion))
        {
            throw new PackageException("SDK version is missing or invalid.");
        }

        var publishDirectory = Path.GetFullPath(request.PublishDirectory);
        var repositoryRoot = Path.GetFullPath(request.RepositoryRoot);
        var outputDirectory = Path.GetFullPath(request.OutputDirectory);
        var stageDirectory = Path.GetFullPath(request.StageDirectory);
        var nugetPackages = Path.GetFullPath(request.NuGetPackagesDirectory);

        if (!Directory.Exists(publishDirectory))
        {
            throw new PackageException($"Publish directory was not found: {publishDirectory}");
        }

        if (!Directory.Exists(repositoryRoot))
        {
            throw new PackageException($"Repository root was not found: {repositoryRoot}");
        }

        var licenceSource = Path.Combine(repositoryRoot, "LICENSE");
        var readmeSource = Path.Combine(repositoryRoot, "packaging", "PORTABLE-README.txt");
        if (!File.Exists(licenceSource))
        {
            throw new PackageException("The project LICENSE file is missing.");
        }

        if (!File.Exists(readmeSource))
        {
            throw new PackageException("The portable package README (packaging/PORTABLE-README.txt) is missing.");
        }

        var runtimeVersions = ReadRuntimeVersions(publishDirectory);
        foreach (var pair in runtimeVersions)
        {
            if (!VersionRegex().IsMatch(pair.Value))
            {
                throw new PackageException($"Runtime version for {pair.Key} is missing or invalid.");
            }
        }

        if (Directory.Exists(stageDirectory))
        {
            Directory.Delete(stageDirectory, recursive: true);
        }

        Directory.CreateDirectory(stageDirectory);
        Directory.CreateDirectory(outputDirectory);

        foreach (var sourceFile in Directory.EnumerateFiles(publishDirectory, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(publishDirectory, sourceFile).Replace('\\', '/');
            ValidateRelativePath(relativePath);
            if (!IsAllowedPayloadFile(relativePath))
            {
                throw new PackageException($"Forbidden or unexpected file in the publish output: {relativePath}.{DescribeAllowedFilesHint(relativePath)}");
            }

            var destination = Path.Combine(stageDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(sourceFile, destination, overwrite: true);
        }

        File.Copy(licenceSource, Path.Combine(stageDirectory, LicenceFileName), overwrite: true);
        File.Copy(readmeSource, Path.Combine(stageDirectory, PortableReadmeFileName), overwrite: true);
        WriteThirdPartyNotices(stageDirectory, nugetPackages, runtimeVersions);
        WriteManifest(stageDirectory, request, runtimeVersions);
        PackageSbom.Write(stageDirectory, request, runtimeVersions);
        WriteChecksums(stageDirectory);

        VerifyDirectory(stageDirectory);

        var zipPath = Path.Combine(outputDirectory, ZipFileName);
        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        ZipFile.CreateFromDirectory(stageDirectory, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        var zipSha256 = ComputeFileSha256(zipPath);
        var checksumPath = Path.Combine(outputDirectory, ZipChecksumFileName);
        File.WriteAllText(checksumPath, $"{zipSha256}  {ZipFileName}\n", Utf8NoBom);

        var verified = VerifyZip(zipPath, checksumPath);
        return new PackageResult(zipPath, checksumPath, zipSha256, verified.PayloadFileCount, verified.TotalFileCount);
    }

    public static VerificationResult VerifyDirectory(string packageDirectory)
    {
        return VerifyDirectory(packageDirectory, installedLayout: false);
    }

    public static VerificationResult VerifyInstalled(string installDirectory)
    {
        return VerifyDirectory(installDirectory, installedLayout: true);
    }

    private static VerificationResult VerifyDirectory(string packageDirectory, bool installedLayout)
    {
        var root = Path.GetFullPath(packageDirectory);
        if (!Directory.Exists(root))
        {
            throw new PackageException($"Package directory was not found: {root}");
        }

        var allFiles = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            {
                throw new PackageException($"Reparse points are not allowed in a package: {ToRelative(root, file)}");
            }

            allFiles.Add(ToRelative(root, file));
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                throw new PackageException($"Reparse points are not allowed in a package: {ToRelative(root, directory)}");
            }
        }

        if (allFiles.Count == 0)
        {
            throw new PackageException("The package directory is empty.");
        }

        if (installedLayout)
        {
            foreach (var installerFile in InstallerOwnedFileNames)
            {
                if (!allFiles.Remove(installerFile))
                {
                    throw new PackageException($"Installed package is missing the installer-owned file: {installerFile}");
                }

                var installerFilePath = Path.Combine(root, installerFile);
                if (new FileInfo(installerFilePath).Length == 0)
                {
                    throw new PackageException($"Installer-owned file is empty: {installerFile}");
                }
            }
        }

        allFiles.Sort(StringComparer.Ordinal);

        foreach (var relativePath in allFiles)
        {
            ValidateRelativePath(relativePath);
            if (MetadataFileNames.Contains(relativePath, StringComparer.Ordinal))
            {
                continue;
            }

            if (!IsAllowedPayloadFile(relativePath))
            {
                throw new PackageException($"Unexpected or forbidden file in package: {relativePath}.{DescribeAllowedFilesHint(relativePath)}");
            }
        }

        foreach (var metadataName in MetadataFileNames)
        {
            if (!allFiles.Contains(metadataName, StringComparer.Ordinal))
            {
                throw new PackageException($"Required package metadata file is missing: {metadataName}");
            }
        }

        foreach (var requiredPayload in RequiredPayloadFiles)
        {
            if (!allFiles.Contains(requiredPayload, StringComparer.Ordinal))
            {
                throw new PackageException($"Required package payload file is missing: {requiredPayload}");
            }
        }

        foreach (var requiredPayload in RequiredPayloadFiles)
        {
            var fullPath = Path.Combine(root, requiredPayload.Replace('/', Path.DirectorySeparatorChar));
            if (new FileInfo(fullPath).Length == 0)
            {
                throw new PackageException($"Required package payload file is empty: {requiredPayload}");
            }
        }

        foreach (var metadataName in new[] { ManifestFileName, PortableReadmeFileName, LicenceFileName, ThirdPartyNoticesFileName, SbomFileName })
        {
            var fullPath = Path.Combine(root, metadataName);
            if (new FileInfo(fullPath).Length == 0)
            {
                throw new PackageException($"Package metadata file is empty: {metadataName}");
            }
        }

        VerifyNoAbsolutePaths(Path.Combine(root, ManifestFileName), ManifestFileName);
        VerifyNoAbsolutePaths(Path.Combine(root, PortableReadmeFileName), PortableReadmeFileName);
        VerifyNoAbsolutePaths(Path.Combine(root, SbomFileName), SbomFileName);

        var manifest = ReadManifest(root);
        var runtimeConfigVersions = ReadRuntimeVersions(root);
        foreach (var pair in runtimeConfigVersions)
        {
            if (!manifest.RuntimeVersions.TryGetValue(pair.Key, out var manifestVersion) ||
                !string.Equals(manifestVersion, pair.Value, StringComparison.Ordinal))
            {
                throw new PackageException(
                    $"Manifest runtime version for {pair.Key} does not match LaptopCare.runtimeconfig.json.");
            }
        }

        var checksumPath = Path.Combine(root, ChecksumsFileName);
        var payloadFiles = allFiles
            .Where(file => !string.Equals(file, ManifestFileName, StringComparison.Ordinal) &&
                           !string.Equals(file, ChecksumsFileName, StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        var listedFiles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(checksumPath, Encoding.UTF8))
        {
            if (line.Length == 0)
            {
                throw new PackageException("SHA256SUMS.txt contains a blank line.");
            }

            var match = ChecksumLineRegex().Match(line);
            if (!match.Success)
            {
                throw new PackageException($"Malformed line in SHA256SUMS.txt: {line}");
            }

            var expectedHash = match.Groups[1].Value;
            var relativePath = match.Groups[2].Value;
            ValidateRelativePath(relativePath);

            if (string.Equals(relativePath, ManifestFileName, StringComparison.Ordinal) ||
                string.Equals(relativePath, ChecksumsFileName, StringComparison.Ordinal))
            {
                throw new PackageException(
                    "SHA256SUMS.txt must not list package-manifest.json or SHA256SUMS.txt.");
            }

            if (!listedFiles.Add(relativePath))
            {
                throw new PackageException($"Duplicate entry in SHA256SUMS.txt: {relativePath}");
            }

            if (!payloadFiles.Contains(relativePath))
            {
                throw new PackageException($"SHA256SUMS.txt lists a file that is not in the package: {relativePath}");
            }

            var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                throw new PackageException($"Payload file listed in SHA256SUMS.txt is missing: {relativePath}");
            }

            var actualHash = ComputeFileSha256(fullPath);
            if (!string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
            {
                throw new PackageException($"SHA-256 mismatch for payload file: {relativePath}");
            }
        }

        var unlisted = payloadFiles.Where(file => !listedFiles.Contains(file)).OrderBy(file => file, StringComparer.Ordinal).ToList();
        if (unlisted.Count > 0)
        {
            throw new PackageException($"Payload file is not covered by SHA256SUMS.txt: {unlisted[0]}");
        }

        PackageSbom.Verify(root, manifest);

        return new VerificationResult(payloadFiles.Count, allFiles.Count);
    }

    public static VerificationResult VerifyZip(string zipPath, string checksumFilePath)
    {
        zipPath = Path.GetFullPath(zipPath);
        checksumFilePath = Path.GetFullPath(checksumFilePath);

        if (!File.Exists(zipPath))
        {
            throw new PackageException($"Package ZIP was not found: {zipPath}");
        }

        if (!File.Exists(checksumFilePath))
        {
            throw new PackageException($"ZIP checksum file was not found: {checksumFilePath}");
        }

        var checksumLines = File.ReadAllLines(checksumFilePath, Encoding.UTF8);
        if (checksumLines.Length != 1)
        {
            throw new PackageException("The ZIP checksum file must contain exactly one checksum line.");
        }

        var match = ChecksumLineRegex().Match(checksumLines[0]);
        if (!match.Success)
        {
            throw new PackageException("The ZIP checksum file is malformed.");
        }

        var expectedZipHash = match.Groups[1].Value;
        var expectedZipName = match.Groups[2].Value;
        if (!string.Equals(expectedZipName, Path.GetFileName(zipPath), StringComparison.Ordinal))
        {
            throw new PackageException("The ZIP checksum file names a different archive.");
        }

        var actualZipHash = ComputeFileSha256(zipPath);
        if (!string.Equals(expectedZipHash, actualZipHash, StringComparison.Ordinal))
        {
            throw new PackageException("SHA-256 mismatch for the package ZIP.");
        }

        var seenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasExecutable = false;
        using (var archive = ZipFile.OpenRead(zipPath))
        {
            if (archive.Entries.Count == 0)
            {
                throw new PackageException("The package ZIP is empty.");
            }

            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                var isDirectory = name.EndsWith('/');
                var relativePath = isDirectory ? name.TrimEnd('/') : name;
                ValidateRelativePath(relativePath);
                if (!seenEntries.Add(relativePath))
                {
                    throw new PackageException($"Duplicate or case-conflicting ZIP entry: {relativePath}");
                }

                if (isDirectory)
                {
                    continue;
                }

                if (string.Equals(relativePath, "LaptopCare.exe", StringComparison.Ordinal))
                {
                    hasExecutable = true;
                }

                if (!MetadataFileNames.Contains(relativePath, StringComparer.Ordinal) && !IsAllowedPayloadFile(relativePath))
                {
                    throw new PackageException($"Unexpected or forbidden file in package ZIP: {relativePath}.{DescribeAllowedFilesHint(relativePath)}");
                }
            }
        }

        if (!hasExecutable)
        {
            throw new PackageException("The package ZIP does not contain LaptopCare.exe.");
        }

        var extractionDirectory = Path.Combine(
            Path.GetTempPath(),
            "LaptopCare-package-verify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extractionDirectory);
        try
        {
            ZipFile.ExtractToDirectory(zipPath, extractionDirectory);
            return VerifyDirectory(extractionDirectory);
        }
        finally
        {
            try
            {
                Directory.Delete(extractionDirectory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temporary extraction directory.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort cleanup of the temporary extraction directory.
            }
        }
    }

    public static InstallerChecksumResult WriteInstallerChecksum(string installerPath, string outputDirectory)
    {
        installerPath = Path.GetFullPath(installerPath);
        outputDirectory = Path.GetFullPath(outputDirectory);

        if (!File.Exists(installerPath))
        {
            throw new PackageException($"Installer was not found: {installerPath}");
        }

        if (!string.Equals(Path.GetFileName(installerPath), InstallerFileName, StringComparison.Ordinal))
        {
            throw new PackageException($"Installer file name must be {InstallerFileName}.");
        }

        if (new FileInfo(installerPath).Length == 0)
        {
            throw new PackageException("The installer file is empty.");
        }

        Directory.CreateDirectory(outputDirectory);
        var sha256 = ComputeFileSha256(installerPath);
        var checksumPath = Path.Combine(outputDirectory, InstallerChecksumFileName);
        File.WriteAllText(checksumPath, $"{sha256}  {InstallerFileName}\n", Utf8NoBom);
        return new InstallerChecksumResult(installerPath, checksumPath, sha256);
    }

    public static string VerifyInstaller(string installerPath, string checksumFilePath)
    {
        installerPath = Path.GetFullPath(installerPath);
        checksumFilePath = Path.GetFullPath(checksumFilePath);

        if (!File.Exists(installerPath))
        {
            throw new PackageException($"Installer was not found: {installerPath}");
        }

        if (!File.Exists(checksumFilePath))
        {
            throw new PackageException($"Installer checksum file was not found: {checksumFilePath}");
        }

        if (new FileInfo(installerPath).Length == 0)
        {
            throw new PackageException("The installer file is empty.");
        }

        if (!string.Equals(Path.GetFileName(installerPath), InstallerFileName, StringComparison.Ordinal))
        {
            throw new PackageException($"Installer file name must be {InstallerFileName}.");
        }

        var checksumLines = File.ReadAllLines(checksumFilePath, Encoding.UTF8);
        if (checksumLines.Length != 1)
        {
            throw new PackageException("The installer checksum file must contain exactly one checksum line.");
        }

        var match = ChecksumLineRegex().Match(checksumLines[0]);
        if (!match.Success)
        {
            throw new PackageException("The installer checksum file is malformed.");
        }

        var expectedHash = match.Groups[1].Value;
        var expectedName = match.Groups[2].Value;
        if (!string.Equals(expectedName, InstallerFileName, StringComparison.Ordinal))
        {
            throw new PackageException("The installer checksum file names a different file.");
        }

        var actualHash = ComputeFileSha256(installerPath);
        if (!string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
        {
            throw new PackageException("SHA-256 mismatch for the installer.");
        }

        return actualHash;
    }

    private static void WriteManifest(
        string stageDirectory,
        PackageRequest request,
        IReadOnlyDictionary<string, string> runtimeVersions)
    {
        var manifestPath = Path.Combine(stageDirectory, ManifestFileName);
        using var stream = File.Create(manifestPath);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("application", ApplicationName);
        writer.WriteString("version", request.Version);
        writer.WriteString("sourceCommit", request.SourceCommit);
        writer.WriteString("targetRid", request.TargetRid);
        writer.WriteString("configuration", request.Configuration);
        writer.WriteString("sdkVersion", request.SdkVersion);
        writer.WriteStartObject("runtime");
        foreach (var pair in runtimeVersions.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            writer.WriteString(pair.Key, pair.Value);
        }

        writer.WriteEndObject();
        writer.WriteString("signingStatus", "unsigned");
        writer.WriteString("buildKind", "development-portable");
        writer.WriteEndObject();
        writer.Flush();
        stream.WriteByte((byte)'\n');
    }

    private static void WriteThirdPartyNotices(
        string stageDirectory,
        string nugetPackagesDirectory,
        IReadOnlyDictionary<string, string> runtimeVersions)
    {
        var netCoreVersion = runtimeVersions["Microsoft.NETCore.App"];
        var desktopVersion = runtimeVersions["Microsoft.WindowsDesktop.App"];
        var netCoreDirectory = Path.Combine(
            nugetPackagesDirectory,
            "microsoft.netcore.app.runtime.win-x64",
            netCoreVersion);
        var desktopDirectory = Path.Combine(
            nugetPackagesDirectory,
            "microsoft.windowsdesktop.app.runtime.win-x64",
            desktopVersion);

        var netCoreLicence = ReadRequiredNoticeFile(Path.Combine(netCoreDirectory, "LICENSE.TXT"), "Microsoft.NETCore.App licence");
        var netCoreNotices = ReadRequiredNoticeFile(Path.Combine(netCoreDirectory, "THIRD-PARTY-NOTICES.TXT"), "Microsoft.NETCore.App third-party notices");
        var desktopLicence = ReadRequiredNoticeFile(Path.Combine(desktopDirectory, "LICENSE"), "Microsoft.WindowsDesktop.App licence");

        var builder = new StringBuilder();
        builder.Append("LaptopCare portable package - third-party notices\n");
        builder.Append("=================================================\n\n");
        builder.Append("LaptopCare is licensed under the MIT License; see LICENSE.txt.\n\n");
        builder.Append("This package is an unsigned development build. It is self-contained and bundles\n");
        builder.Append("the .NET runtime components listed in package-manifest.json:\n");
        builder.Append($"- Microsoft.NETCore.App.Runtime.win-x64 {netCoreVersion}\n");
        builder.Append($"- Microsoft.WindowsDesktop.App.Runtime.win-x64 {desktopVersion}\n\n");
        builder.Append("The LaptopCare application projects have no NuGet runtime dependencies. Test-only\n");
        builder.Append("packages used by the repository are not included in this package.\n\n");
        builder.Append("The licence and notice texts below are copied verbatim from the runtime packages\n");
        builder.Append("restored for this build. This file is not a complete legal audit of every bundled\n");
        builder.Append("binary.\n\n");
        ApplySection(builder, $"Microsoft.NETCore.App.Runtime.win-x64 {netCoreVersion} - LICENSE.TXT", netCoreLicence);
        ApplySection(builder, $"Microsoft.NETCore.App.Runtime.win-x64 {netCoreVersion} - THIRD-PARTY-NOTICES.TXT", netCoreNotices);
        ApplySection(builder, $"Microsoft.WindowsDesktop.App.Runtime.win-x64 {desktopVersion} - LICENSE", desktopLicence);

        File.WriteAllText(Path.Combine(stageDirectory, ThirdPartyNoticesFileName), builder.ToString(), Utf8NoBom);
    }

    private static void ApplySection(StringBuilder builder, string title, string content)
    {
        builder.Append("===== ").Append(title).Append(" =====\n\n");
        builder.Append(content);
        if (!content.EndsWith('\n'))
        {
            builder.Append('\n');
        }

        builder.Append('\n');
    }

    private static string ReadRequiredNoticeFile(string path, string description)
    {
        if (!File.Exists(path))
        {
            throw new PackageException(
                $"Required supplied {description} file was not found in the restored runtime package: {path}");
        }

        return File.ReadAllText(path).TrimStart('\uFEFF');
    }

    private static void WriteChecksums(string stageDirectory)
    {
        var root = Path.GetFullPath(stageDirectory);
        var files = Directory
            .EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => ToRelative(root, file))
            .Where(file => !string.Equals(file, ManifestFileName, StringComparison.Ordinal) &&
                           !string.Equals(file, ChecksumsFileName, StringComparison.Ordinal))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();

        var builder = new StringBuilder();
        foreach (var relativePath in files)
        {
            var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            builder.Append(ComputeFileSha256(fullPath)).Append("  ").Append(relativePath).Append('\n');
        }

        File.WriteAllText(Path.Combine(root, ChecksumsFileName), builder.ToString(), Utf8NoBom);
    }

    private static PackageManifestInfo ReadManifest(string root)
    {
        var manifestPath = Path.Combine(root, ManifestFileName);
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            var element = document.RootElement;
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new PackageException("The package manifest is not a JSON object.");
            }

            if (element.GetProperty("schemaVersion").GetInt32() != 1)
            {
                throw new PackageException("Unsupported package manifest schemaVersion.");
            }

            RequireManifestString(element, "application", ApplicationName);
            var version = GetRequiredManifestString(element, "version");
            if (!VersionRegex().IsMatch(version))
            {
                throw new PackageException("The package manifest version is invalid.");
            }

            var sourceCommit = GetRequiredManifestString(element, "sourceCommit");
            if (!FullCommitRegex().IsMatch(sourceCommit))
            {
                throw new PackageException("The package manifest sourceCommit is not a full 40-character lowercase SHA-1 commit id.");
            }

            var targetRid = GetRequiredManifestString(element, "targetRid");
            if (!string.Equals(targetRid, ExpectedRid, StringComparison.Ordinal))
            {
                throw new PackageException($"The package manifest field targetRid must be '{ExpectedRid}'.");
            }

            var configuration = GetRequiredManifestString(element, "configuration");
            if (!string.Equals(configuration, ExpectedConfiguration, StringComparison.Ordinal))
            {
                throw new PackageException($"The package manifest field configuration must be '{ExpectedConfiguration}'.");
            }

            var sdkVersion = GetRequiredManifestString(element, "sdkVersion");
            if (!VersionRegex().IsMatch(sdkVersion))
            {
                throw new PackageException("The package manifest sdkVersion is invalid.");
            }

            RequireManifestString(element, "signingStatus", "unsigned");
            RequireManifestString(element, "buildKind", "development-portable");

            var runtimeElement = element.GetProperty("runtime");
            if (runtimeElement.ValueKind != JsonValueKind.Object)
            {
                throw new PackageException("The package manifest runtime field is invalid.");
            }

            var runtimeVersions = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in runtimeElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String ||
                    !VersionRegex().IsMatch(property.Value.GetString() ?? string.Empty))
                {
                    throw new PackageException($"The package manifest runtime version for {property.Name} is invalid.");
                }

                runtimeVersions[property.Name] = property.Value.GetString()!;
            }

            if (!runtimeVersions.ContainsKey("Microsoft.NETCore.App") ||
                !runtimeVersions.ContainsKey("Microsoft.WindowsDesktop.App"))
            {
                throw new PackageException("The package manifest must list the bundled .NET runtime versions.");
            }

            return new PackageManifestInfo(version, sourceCommit, targetRid, configuration, sdkVersion, runtimeVersions);
        }
        catch (JsonException exception)
        {
            throw new PackageException($"The package manifest is invalid JSON: {exception.Message}");
        }
        catch (KeyNotFoundException exception)
        {
            throw new PackageException($"The package manifest is missing a required field: {exception.Message}");
        }
        catch (InvalidOperationException exception)
        {
            throw new PackageException($"The package manifest has an invalid field: {exception.Message}");
        }
    }

    internal static bool IsValidVersion(string value) => VersionRegex().IsMatch(value);

    private static string GetRequiredManifestString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw new PackageException($"The package manifest is missing string field: {propertyName}");
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new PackageException($"The package manifest field is empty: {propertyName}");
        }

        return text;
    }

    private static void RequireManifestString(JsonElement element, string propertyName, string expectedValue)
    {
        var actualValue = GetRequiredManifestString(element, propertyName);
        if (!string.Equals(actualValue, expectedValue, StringComparison.Ordinal))
        {
            throw new PackageException(
                $"The package manifest field {propertyName} must be '{expectedValue}'.");
        }
    }

    private static IReadOnlyDictionary<string, string> ReadRuntimeVersions(string directory)
    {
        var runtimeConfigPath = Path.Combine(directory, "LaptopCare.runtimeconfig.json");
        if (!File.Exists(runtimeConfigPath))
        {
            throw new PackageException("LaptopCare.runtimeconfig.json was not found in the publish output.");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(runtimeConfigPath, Encoding.UTF8));
            var frameworks = document.RootElement
                .GetProperty("runtimeOptions")
                .GetProperty("includedFrameworks");
            var versions = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var framework in frameworks.EnumerateArray())
            {
                var name = framework.GetProperty("name").GetString();
                var version = framework.GetProperty("version").GetString();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
                {
                    continue;
                }

                versions[name] = version;
            }

            if (!versions.ContainsKey("Microsoft.NETCore.App") ||
                !versions.ContainsKey("Microsoft.WindowsDesktop.App"))
            {
                throw new PackageException("LaptopCare.runtimeconfig.json does not list the bundled .NET runtime versions.");
            }

            return versions;
        }
        catch (JsonException exception)
        {
            throw new PackageException($"LaptopCare.runtimeconfig.json is invalid JSON: {exception.Message}");
        }
        catch (KeyNotFoundException exception)
        {
            throw new PackageException($"LaptopCare.runtimeconfig.json is missing a required field: {exception.Message}");
        }
        catch (InvalidOperationException exception)
        {
            throw new PackageException($"LaptopCare.runtimeconfig.json has an invalid field: {exception.Message}");
        }
    }

    private static void VerifyNoAbsolutePaths(string path, string description)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        if (AbsolutePathRegex().IsMatch(text))
        {
            throw new PackageException($"Absolute filesystem path is not allowed in package metadata: {description}");
        }
    }

    private static bool IsAllowedPayloadFile(string relativePath)
    {
        var segments = relativePath.Split('/');
        if (segments.Length == 1)
        {
            var fileName = segments[0];
            if (ForbiddenFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            if (fileName.Contains(".Tests.", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("LaptopCare.UnitTests.dll", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("LaptopCare.WindowsTests.dll", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (AllowedPublishJsonFiles.Contains(fileName, StringComparer.Ordinal) ||
                AllowedExecutableFiles.Contains(fileName, StringComparer.Ordinal))
            {
                return true;
            }

            // Root assemblies are allowed because the self-contained .NET runtime and
            // application assemblies change with runtime updates. File names and
            // extensions are not a content scan.
            return Path.GetExtension(fileName).Equals(".dll", StringComparison.OrdinalIgnoreCase);
        }

        return segments.Length == 2 &&
               AllowedFrenchResourceFiles.Contains(relativePath, StringComparer.Ordinal);
    }

    private static string DescribeAllowedFilesHint(string relativePath)
    {
        var extension = Path.GetExtension(relativePath);
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return $" Allowed JSON files are: {string.Join(", ", AllowedPublishJsonFiles)}.";
        }

        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return $" Allowed executable files are: {string.Join(", ", AllowedExecutableFiles)}.";
        }

        return string.Empty;
    }

    private static void ValidateRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) ||
            relativePath.StartsWith('/') ||
            relativePath.Contains('\\') ||
            relativePath.Contains(':') ||
            relativePath.Contains('\0'))
        {
            throw new PackageException($"Invalid package path: {relativePath}");
        }

        foreach (var segment in relativePath.Split('/'))
        {
            if (segment.Length == 0 ||
                segment == "." ||
                segment == ".." ||
                segment.StartsWith('.'))
            {
                throw new PackageException($"Invalid or hidden package path: {relativePath}");
            }
        }
    }

    private static string ToRelative(string root, string fullPath)
    {
        return Path.GetRelativePath(root, fullPath).Replace('\\', '/');
    }

    internal static string ComputeFileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    internal static string ComputeSha256(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
}
