using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class VersionConsistencyTests
{
    private const string ExpectedVersion = "0.1.0";
    private const string ExpectedAppId = "{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}";
    private const string ExpectedMutexName = "LaptopCare.AppMutex";
    private const string ExpectedProductName = "LaptopCare";

    private static string RepoRoot => FindRepositoryRoot();

    private static string ReadRepoFile(string relativePath) =>
        File.ReadAllText(Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)))
            .Replace("\r\n", "\n");

    private static string ExtractFirst(string text, string pattern)
    {
        var match = Regex.Match(text, pattern, RegexOptions.Multiline);
        Assert.True(match.Success, $"Pattern not found: {pattern}");
        return match.Groups[1].Value.Trim();
    }

    [Fact]
    public void ApplicationVersion_IsConsistentAcrossProjectMetadata()
    {
        var props = ReadRepoFile("Directory.Build.props");
        var productInfo = ReadRepoFile("src/LaptopCare.Core/Branding/ProductInfo.cs");

        var propsVersion = ExtractFirst(props, @"<Version>([^<]+)</Version>");
        var infoVersion = ExtractFirst(productInfo, @"public const string Version = ""([^""]+)""");

        Assert.Equal(ExpectedVersion, propsVersion);
        Assert.Equal(propsVersion, infoVersion);
    }

    [Fact]
    public void InstallerAppVersion_MatchesProjectVersion()
    {
        var installer = ReadRepoFile("packaging/installer.iss");

        var defaultAppVersion = ExtractFirst(installer, @"#define AppVersion ""([^""]+)""");

        Assert.Equal(ExpectedVersion, defaultAppVersion);
    }

    [Fact]
    public void ProductDisplayName_IsConsistentAcrossIdentitySources()
    {
        var props = ReadRepoFile("Directory.Build.props");
        var installer = ReadRepoFile("packaging/installer.iss");
        var csproj = ReadRepoFile("src/LaptopCare.Desktop/LaptopCare.Desktop.csproj");
        var productInfo = ReadRepoFile("src/LaptopCare.Core/Branding/ProductInfo.cs");
        var portablePackage = ReadRepoFile("tools/LaptopCare.PackageTool/PortablePackage.cs");

        var propsProduct = ExtractFirst(props, @"<Product>([^<]+)</Product>");
        var installerAppName = ExtractFirst(installer, @"^AppName=(.+)$");
        var assemblyName = ExtractFirst(csproj, @"<AssemblyName>([^<]+)</AssemblyName>");
        var displayName = ExtractFirst(productInfo, @"public const string DisplayName = ""([^""]+)""");
        var packageName = ExtractFirst(portablePackage, @"public const string ApplicationName = ""([^""]+)""");

        Assert.Equal(ExpectedProductName, propsProduct);
        Assert.Equal(ExpectedProductName, installerAppName);
        Assert.Equal(ExpectedProductName, assemblyName);
        Assert.Equal(ExpectedProductName, displayName);
        Assert.Equal(ExpectedProductName, packageName);
    }

    [Fact]
    public void InstallerAppId_MatchesDocumentedContract()
    {
        var installer = ReadRepoFile("packaging/installer.iss");
        var packagingDoc = ReadRepoFile("docs/PACKAGING.md");
        var testInstaller = ReadRepoFile("packaging/test-installer.ps1");

        Assert.Contains("AppId={{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}", installer);
        Assert.Contains("AppId={{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}", packagingDoc);
        Assert.Contains(ExpectedAppId, testInstaller);
        Assert.Contains("{B7C4E2E0-3F5A-4B7E-9C1D-6A2F4D8E9B10}_is1", packagingDoc);
    }

    [Fact]
    public void SessionMutexName_IsConsistentAcrossAppInstallerAndSmoke()
    {
        var app = ReadRepoFile("src/LaptopCare.Desktop/App.xaml.cs");
        var installer = ReadRepoFile("packaging/installer.iss");
        var smoke = ReadRepoFile("packaging/packaged-recovery-smoke.ps1");
        var packagingDoc = ReadRepoFile("docs/PACKAGING.md");

        var mutexConstant = ExtractFirst(app, @"public const string InstanceMutexName = ""([^""]+)""");

        Assert.Equal(ExpectedMutexName, mutexConstant);
        Assert.Contains($"AppMutex={ExpectedMutexName}", installer);
        Assert.Contains($"SetupMutex=LaptopCare.SetupMutex", installer);
        Assert.Contains($"$mutexName = 'LaptopCare.AppMutex'", smoke);
        Assert.Contains(ExpectedMutexName, packagingDoc);
    }

    [Fact]
    public void UnsignedBuildLabels_AreConsistent()
    {
        var portablePackage = ReadRepoFile("tools/LaptopCare.PackageTool/PortablePackage.cs");
        var installer = ReadRepoFile("packaging/installer.iss");
        var readme = ReadRepoFile("packaging/PORTABLE-README.txt");
        var signingPlan = ReadRepoFile("docs/SIGNING_PLAN.md");

        Assert.Contains("writer.WriteString(\"signingStatus\", \"unsigned\")", portablePackage);
        Assert.Contains("RequireManifestString(element, \"signingStatus\", \"unsigned\")", portablePackage);
        Assert.Contains("RequireManifestString(element, \"buildKind\", \"development-portable\")", portablePackage);
        Assert.Contains("writer.WriteString(\"buildKind\", \"development-portable\")", portablePackage);

        Assert.Contains("unsigned development build", installer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not code-signed", readme, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not code-signed", readme, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unsigned development builds", signingPlan, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CiWorkflow_UsesMsBuildVersionAndTracksOnlyMain()
    {
        var ci = ReadRepoFile(".github/workflows/ci.yml");

        Assert.Contains("dotnet msbuild src/LaptopCare.Desktop/LaptopCare.Desktop.csproj -getProperty:Version", ci);
        Assert.Contains("- main", ci);
        Assert.DoesNotContain("freebuff/phase6-release-prep", ci);
        Assert.DoesNotContain("freebuff/phase6-activity-recovery-audit", ci);
    }

    [Fact]
    public void AppSettingsSchemaVersion_IsConsistent()
    {
        var settingsStore = ReadRepoFile("src/LaptopCare.Application/Persistence/JsonSettingsStore.cs");
        var settings = ReadRepoFile("src/LaptopCare.Application/Models/AppSettings.cs");

        // Ensure a single schema version constant is referenced.
        Assert.Contains("CurrentSchemaVersion", settings);
        Assert.Contains("CurrentSchemaVersion", settingsStore);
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
}
