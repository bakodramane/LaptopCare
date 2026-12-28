using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LaptopCare.PackageTool;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class CandidateRecordTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string OtherCommit = "fedcba9876543210fedcba9876543210fedcba98";

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Write_ProducesDeterministicRecordWithEveryCheckUnrun(string newline)
    {
        using var fixture = new CandidateFixture(newline);

        CandidateRecord.Write(fixture.Request);
        var bytes = File.ReadAllBytes(fixture.Request.OutputPath);
        CandidateRecord.Write(fixture.Request);

        Assert.Equal(bytes, File.ReadAllBytes(fixture.Request.OutputPath));
        Assert.NotEqual(0xEF, bytes[0]);
        var record = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain("\r", record);
        Assert.Contains($"- Commit: `{Commit}`\n", record);
        Assert.Contains("- Run number: 7 (attempt 2)\n", record);
        Assert.Contains("- .NET SDK: 10.0.405\n", record);
        Assert.Contains("- Portable tests: 3 passed, 0 failed, 3 executed of 4\n", record);
        Assert.Contains("- Windows tests: 2 passed, 0 failed, 2 executed of 2\n", record);
        Assert.Contains($"| {PortablePackage.InstallerFileName} | `{fixture.InstallerSha256}` |\n", record);
        Assert.Contains("authorises no signing, tag or release", record);
        Assert.Contains("- Tester initials:\n", record);
        Assert.DoesNotContain("Not a release candidate", record);
        Assert.Equal(97, Regex.Matches(record, @"^\| \d+ \| Check \d+ \| Unrun \| \|$", RegexOptions.Multiline).Count);
        Assert.True(record.IndexOf("| 84 |", StringComparison.Ordinal) < record.IndexOf("| 80 |", StringComparison.Ordinal));
        Assert.True(record.IndexOf("| 97 |", StringComparison.Ordinal) < record.IndexOf("| 1 |", StringComparison.Ordinal));

        // Nothing from the machine or the reports' account and path lines may leak into the record.
        Assert.DoesNotContain(fixture.Root, record);
        Assert.DoesNotContain("synthetic-user", record);
        Assert.DoesNotMatch(@"(?i)[A-Za-z]:\\|/home/|/tmp/|/Users/", record);
    }

    [Fact]
    public void Write_PullRequestSaysItIsNotAReleaseCandidate()
    {
        using var fixture = new CandidateFixture();

        CandidateRecord.Write(fixture.Request with { EventName = "pull_request", Ref = "refs/pull/47/merge" });

        var record = File.ReadAllText(fixture.Request.OutputPath);
        Assert.Contains("**Not a release candidate.**", record);
        Assert.Contains("temporary merge commit", record);
    }

    [Fact]
    public void Write_RejectsWrongCommitAndVersion()
    {
        using var fixture = new CandidateFixture();

        AssertFails(fixture, fixture.Request with { Commit = OtherCommit }, "expected commit");
        AssertFails(fixture, fixture.Request with { Version = "0.2.0" }, "expected version");
    }

    [Fact]
    public void Write_RejectsTamperedArtefacts()
    {
        using var zipFixture = new CandidateFixture();
        File.AppendAllText(zipFixture.Request.ZipPath, "x");
        AssertFails(zipFixture, zipFixture.Request, "SHA-256 mismatch for the package ZIP");

        using var installerFixture = new CandidateFixture();
        File.AppendAllText(installerFixture.Request.InstallerPath, "x");
        AssertFails(installerFixture, installerFixture.Request, "SHA-256 mismatch for the installer");
    }

    [Theory]
    [InlineData("manifest", "manifest inside the ZIP differs")]
    [InlineData("sbom", "SBOM inside the ZIP differs")]
    public void Write_RejectsStagedFilesThatDifferFromTheZip(string which, string message)
    {
        using var fixture = new CandidateFixture();
        var manifest = fixture.Request.ManifestPath;
        var path = which == "manifest"
            ? manifest
            : Path.Combine(Path.GetDirectoryName(manifest)!, PortablePackage.SbomFileName);
        File.AppendAllText(path, "\n");

        AssertFails(fixture, fixture.Request, message);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("zip-checksum")]
    [InlineData("installer")]
    [InlineData("installer-checksum")]
    [InlineData("manifest")]
    [InlineData("audit")]
    [InlineData("installer-report")]
    [InlineData("standard-report")]
    [InlineData("startup")]
    [InlineData("scan")]
    [InlineData("portable-trx")]
    [InlineData("windows-trx")]
    [InlineData("manual-checks")]
    public void Write_RejectsEachMissingInput(string input)
    {
        using var fixture = new CandidateFixture();
        var request = fixture.Request;
        File.Delete(input switch
        {
            "zip" => request.ZipPath,
            "zip-checksum" => request.ZipChecksumPath,
            "installer" => request.InstallerPath,
            "installer-checksum" => request.InstallerChecksumPath,
            "manifest" => request.ManifestPath,
            "audit" => request.AuditSummaryPath,
            "installer-report" => request.InstallerReportPath,
            "standard-report" => request.StandardAccountReportPath,
            "startup" => request.StartupReportPath,
            "scan" => request.ScanReportPath,
            "portable-trx" => request.PortableTrxPath,
            "windows-trx" => request.WindowsTrxPath,
            _ => request.ManualChecksPath,
        });

        AssertFails(fixture, request, "was not found");
    }

    [Theory]
    [InlineData("audit", "Result: PASSED", "Result: FAILED")]
    [InlineData("audit", Commit, OtherCommit)]
    [InlineData("audit", "LaptopCare 0.1.0", "LaptopCare 0.2.0")]
    [InlineData("installer-report", "All installer checks passed.", "ERROR: synthetic failure")]
    [InlineData("installer-report", "App version: 0.1.0", "App version: 0.2.0")]
    [InlineData("installer-report", "Installer SHA-256: ", "Installer SHA-256: 0")]
    [InlineData("standard-report", "All standard-account installer checks passed.", "")]
    [InlineData("standard-report", "All installer checks passed.", "")]
    [InlineData("standard-report", "Packaged recovery smoke passed: True", "Packaged recovery smoke passed: False")]
    [InlineData("standard-report", "Cleanup result: passed", "Cleanup result: FAILED")]
    [InlineData("standard-report", "App version: 0.1.0", "App version: 0.2.0")]
    [InlineData("startup", "\"Passed\"", "\"Failed\"")]
    [InlineData("startup", Commit, OtherCommit)]
    [InlineData("startup", "\"unsigned\"", "\"signed\"")]
    [InlineData("startup", "\"passed\":true", "\"passed\":false")]
    [InlineData("scan", "\"Passed\"", "\"Failed\"")]
    [InlineData("scan", Commit, OtherCommit)]
    [InlineData("scan", "\"0.1.0\"", "\"0.2.0\"")]
    [InlineData("scan", "\"summary\"", "\"other\"")]
    [InlineData("portable-trx", "failed=\"0\"", "failed=\"1\"")]
    [InlineData("portable-trx", "executed=\"3\"", "executed=\"0\"")]
    [InlineData("portable-trx", "outcome=\"Completed\"", "outcome=\"Failed\"")]
    [InlineData("windows-trx", "error=\"0\"", "error=\"1\"")]
    [InlineData("windows-trx", "<Counters", "<Other")]
    [InlineData("windows-trx", "</TestRun>", "")]
    public void Write_RejectsReportsThatDoNotShowSuccessForThisRevision(string report, string find, string replacement)
    {
        using var fixture = new CandidateFixture();
        var request = fixture.Request;
        var path = report switch
        {
            "audit" => request.AuditSummaryPath,
            "installer-report" => request.InstallerReportPath,
            "standard-report" => request.StandardAccountReportPath,
            "startup" => request.StartupReportPath,
            "scan" => request.ScanReportPath,
            "portable-trx" => request.PortableTrxPath,
            _ => request.WindowsTrxPath,
        };
        var text = File.ReadAllText(path);
        Assert.Contains(find, text);
        File.WriteAllText(path, text.Replace(find, replacement));

        Assert.Throws<PackageException>(() => CandidateRecord.Write(request));
        Assert.False(File.Exists(request.OutputPath));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ReadManualChecks_RepositoryRunbookHasEveryCheckExactlyOnce(string newline)
    {
        var source = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "MANUAL_CHECKS.md"));
        var highest = Regex.Matches(source, @"^\| *(\d+) *\|", RegexOptions.Multiline)
            .Max(match => int.Parse(match.Groups[1].Value));
        using var fixture = new CandidateFixture(newline);
        File.WriteAllText(fixture.Request.ManualChecksPath, source.ReplaceLineEndings(newline));

        var checks = CandidateRecord.ReadManualChecks(fixture.Request.ManualChecksPath);

        Assert.Equal(97, highest);
        Assert.Equal(Enumerable.Range(1, highest), checks.Select(check => check.Id).Order());
        Assert.All(checks, check => Assert.NotEmpty(check.Title));
        CandidateRecord.Write(fixture.Request);
        var record = File.ReadAllText(fixture.Request.OutputPath);
        Assert.Equal(highest, Regex.Matches(record, @"^\| \d+ \| .+ \| Unrun \| \|$", RegexOptions.Multiline).Count);
    }

    [Theory]
    [InlineData("| 5 | Check 5 |", "| 4 | Check 5 |", "duplicate check ID 4")]
    [InlineData("| 5 | Check 5 |", "| 98 | Check 5 |", "missing check ID 5")]
    [InlineData("| 97 | Check 97 | s | p |", "", "missing check ID 97")]
    [InlineData("| 5 | Check 5 |", "| 5a | Check 5 |", "invalid check ID")]
    [InlineData("| 5 | Check 5 |", "\n| 5 | Check 5 |", "not inside a table")]
    public void ReadManualChecks_FailsRatherThanDropACheck(string find, string replacement, string message)
    {
        using var fixture = new CandidateFixture();
        var path = fixture.Request.ManualChecksPath;
        File.WriteAllText(path, File.ReadAllText(path).Replace(find, replacement));

        var exception = Assert.Throws<PackageException>(() => CandidateRecord.ReadManualChecks(path));

        Assert.Contains(message, exception.Message);
    }

    private static void AssertFails(CandidateFixture fixture, CandidateRecordRequest request, string message)
    {
        var exception = Assert.Throws<PackageException>(() => CandidateRecord.Write(request));
        Assert.Contains(message, exception.Message);
        Assert.False(File.Exists(fixture.Request.OutputPath));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LaptopCare.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private sealed class CandidateFixture : IDisposable
    {
        private readonly PortablePackageTests.PackageFixture _package = new();
        private readonly string _newline;

        public CandidateFixture(string newline = "\n")
        {
            _newline = newline;
            var built = _package.Build();
            var installer = Path.Combine(_package.OutputDir, PortablePackage.InstallerFileName);
            File.WriteAllText(installer, "synthetic installer");
            var checksum = PortablePackage.WriteInstallerChecksum(installer, _package.OutputDir);
            InstallerSha256 = checksum.Sha256;
            // Sidecars may arrive with Windows line endings.
            foreach (var sidecar in new[] { built.ZipChecksumPath, checksum.ChecksumPath })
            {
                File.WriteAllText(sidecar, File.ReadAllText(sidecar).ReplaceLineEndings(newline));
            }

            var audit = Report(
                "audit.txt",
                "LaptopCare dependency and SBOM security audit",
                "Result: PASSED",
                $"- Application metadata: LaptopCare 0.1.0; source commit {Commit}; target win-x64; configuration Release; SDK 10.0.405");
            var installerReport = Report(
                "installer.txt",
                "Validation account mode: AdministratorRunner",
                "CI account: synthetic-host\\synthetic-user",
                @"Installer: C:\synthetic\LaptopCare-win-x64-setup.exe",
                $"Installer SHA-256: {InstallerSha256}",
                "App version: 0.1.0",
                "All installer checks passed.");
            var standardReport = Report(
                "standard.txt",
                "Standard-account installer validation",
                "Validation account mode: StandardAccount",
                $"Installer SHA-256: {InstallerSha256}",
                "App version: 0.1.0",
                "Packaged recovery smoke passed: True",
                "Cleanup result: passed",
                "All installer checks passed.",
                "All standard-account installer checks passed.");
            var startup = Report("startup.json", JsonSerializer.Serialize(new
            {
                kind = "startup-idle-measurement",
                measurementStatus = "Passed",
                application = new
                {
                    version = "0.1.0",
                    sourceCommit = Commit,
                    sdkVersion = "10.0.405",
                    signingStatus = "unsigned",
                    runtimeMicrosoftNetCoreApp = "10.0.16",
                    runtimeMicrosoftWindowsDesktopApp = "10.0.16",
                },
                summary = new { passed = true },
            }));
            var scan = Report("scan.json", JsonSerializer.Serialize(new
            {
                kind = "folder-scan-measurement",
                measurementStatus = "Passed",
                application = new { version = "0.1.0", sourceCommit = Commit, scanServiceAssemblyVersion = "0.1.0" },
                summary = new { passed = true },
            }));
            var manual = Report(
                "MANUAL_CHECKS.md",
                new[] { "# Synthetic runbook", "", "| ID | Check | Steps | Pass criteria |", "|---|---|---|---|" }
                    .Concat(Enumerable.Range(1, 97).Select(id => $"| {id} | Check {id} | s | p |"))
                    .ToArray());

            Request = new CandidateRecordRequest(
                built.ZipPath,
                built.ZipChecksumPath,
                installer,
                checksum.ChecksumPath,
                Path.Combine(_package.StageDir, PortablePackage.ManifestFileName),
                audit,
                installerReport,
                standardReport,
                startup,
                scan,
                Trx("portable.trx", total: 4, executed: 3),
                Trx("windows.trx", total: 2, executed: 2),
                manual,
                Commit,
                "0.1.0",
                "https://github.com/example/example/actions/runs/1",
                "7",
                "2",
                "push",
                "refs/heads/main",
                "Microsoft Windows 10.0.26100 (win25 1.0)",
                Path.Combine(_package.Root, "candidate", "record.md"));
        }

        public CandidateRecordRequest Request { get; }

        public string InstallerSha256 { get; }

        public string Root => _package.Root;

        public void Dispose() => _package.Dispose();

        private string Report(string name, params string[] lines)
        {
            var path = Path.Combine(_package.Root, name);
            File.WriteAllText(path, string.Join(_newline, lines) + _newline);
            return path;
        }

        private string Trx(string name, int total, int executed) => Report(
            name,
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>",
            "<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\">",
            "  <ResultSummary outcome=\"Completed\">",
            $"    <Counters total=\"{total}\" executed=\"{executed}\" passed=\"{executed}\" failed=\"0\" error=\"0\" timeout=\"0\" aborted=\"0\" />",
            "  </ResultSummary>",
            "</TestRun>");
    }
}
