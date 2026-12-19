using System.Text.Json;

namespace LaptopCare.MeasurementTool;

public sealed record PackageMetadata
{
    public string Application { get; init; } = "Unknown";
    public string Version { get; init; } = "Unknown";
    public string SourceCommit { get; init; } = "Unknown";
    public string TargetRid { get; init; } = "Unknown";
    public string Configuration { get; init; } = "Unknown";
    public string SdkVersion { get; init; } = "Unknown";
    public string SigningStatus { get; init; } = "Unknown";
    public string BuildKind { get; init; } = "Unknown";
    public string RuntimeMicrosoftNetCoreApp { get; init; } = "Unknown";
    public string RuntimeMicrosoftWindowsDesktopApp { get; init; } = "Unknown";
}

public static class PackageMetadataReader
{
    public static PackageMetadata ReadFromPackageDirectory(string packageDirectory)
    {
        if (string.IsNullOrWhiteSpace(packageDirectory))
        {
            throw new MeasurementFailureException("PackageDirectoryMissing");
        }

        var manifestPath = Path.Combine(packageDirectory, "package-manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new MeasurementFailureException("PackageManifestMissing");
        }

        try
        {
            using var stream = File.OpenRead(manifestPath);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new MeasurementFailureException("PackageManifestInvalid");
            }

            var application = RequireString(root, "application");
            var version = RequireString(root, "version");
            var sourceCommit = RequireString(root, "sourceCommit");
            if (application != "LaptopCare" ||
                sourceCommit.Length != 40 ||
                !sourceCommit.All(static character => Uri.IsHexDigit(character)) ||
                sourceCommit.Any(char.IsUpper))
            {
                throw new MeasurementFailureException("PackageManifestInvalid");
            }

            if (!root.TryGetProperty("runtime", out var runtime) || runtime.ValueKind != JsonValueKind.Object)
            {
                throw new MeasurementFailureException("PackageManifestInvalid");
            }

            return new PackageMetadata
            {
                Application = application,
                Version = version,
                SourceCommit = sourceCommit,
                TargetRid = RequireString(root, "targetRid"),
                Configuration = RequireString(root, "configuration"),
                SdkVersion = RequireString(root, "sdkVersion"),
                SigningStatus = RequireString(root, "signingStatus"),
                BuildKind = RequireString(root, "buildKind"),
                RuntimeMicrosoftNetCoreApp = RequireString(runtime, "Microsoft.NETCore.App"),
                RuntimeMicrosoftWindowsDesktopApp = RequireString(runtime, "Microsoft.WindowsDesktop.App")
            };
        }
        catch (MeasurementFailureException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new MeasurementFailureException("PackageManifestInvalid");
        }
    }

    private static string RequireString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String)
        {
            throw new MeasurementFailureException("PackageManifestInvalid");
        }

        var value = property.GetString();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new MeasurementFailureException("PackageManifestInvalid");
        }

        return value;
    }
}
