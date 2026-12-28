using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LaptopCare.PackageTool;

public sealed record CandidateRecordRequest(
    string ZipPath,
    string ZipChecksumPath,
    string InstallerPath,
    string InstallerChecksumPath,
    string ManifestPath,
    string AuditSummaryPath,
    string InstallerReportPath,
    string StandardAccountReportPath,
    string StartupReportPath,
    string ScanReportPath,
    string PortableTrxPath,
    string WindowsTrxPath,
    string ManualChecksPath,
    string Commit,
    string Version,
    string RunUrl,
    string RunNumber,
    string RunAttempt,
    string EventName,
    string Ref,
    string RunnerOs,
    string OutputPath);

public sealed record ManualCheck(int Id, string Title);

/// <summary>
/// Writes one record that ties the finished outputs of a Windows CI run to a single revision.
/// Every input is required, and nothing is written unless all of them agree.
/// </summary>
public static partial class CandidateRecord
{
    // The runbook's pass order. Every ID named here must exist; later additions follow in numeric order.
    private static readonly (int First, int Last)[] PassOrder = [(84, 88), (80, 83), (75, 79), (89, 97), (1, 74)];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex CommitRegex();

    [GeneratedRegex("^[0-9]+$")]
    private static partial Regex NumberRegex();

    [GeneratedRegex("^[a-z_]+$")]
    private static partial Regex EventRegex();

    [GeneratedRegex(@"^refs/[^\s`]+$")]
    private static partial Regex RefRegex();

    [GeneratedRegex(@"^https://[^\s`<>\\]+$")]
    private static partial Regex RunUrlRegex();

    [GeneratedRegex(@"^[^\p{C}`\\/]+$")]
    private static partial Regex RunnerOsRegex();

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSeparatorRegex();

    public static void Write(CandidateRecordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOption(CommitRegex().IsMatch(request.Commit), "commit");
        RequireOption(PortablePackage.IsValidVersion(request.Version), "version");
        RequireOption(RunUrlRegex().IsMatch(request.RunUrl), "run-url");
        RequireOption(NumberRegex().IsMatch(request.RunNumber), "run-number");
        RequireOption(NumberRegex().IsMatch(request.RunAttempt), "run-attempt");
        RequireOption(EventRegex().IsMatch(request.EventName), "event");
        RequireOption(RefRegex().IsMatch(request.Ref), "ref");
        RequireOption(RunnerOsRegex().IsMatch(request.RunnerOs), "runner-os");

        PortablePackage.VerifyZip(request.ZipPath, request.ZipChecksumPath);
        var installerSha256 = PortablePackage.VerifyInstaller(request.InstallerPath, request.InstallerChecksumPath);
        var zipSha256 = PortablePackage.ComputeFileSha256(request.ZipPath);

        var stagedManifest = ReadRequiredBytes(request.ManifestPath, "Staged package manifest");
        var stagedSbom = ReadRequiredBytes(
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(request.ManifestPath))!, PortablePackage.SbomFileName),
            "Staged SBOM");
        var zipManifest = ReadZipEntry(request.ZipPath, PortablePackage.ManifestFileName);
        var zipSbom = ReadZipEntry(request.ZipPath, PortablePackage.SbomFileName);
        Require(zipManifest.AsSpan().SequenceEqual(stagedManifest), "The package manifest inside the ZIP differs from the staged manifest.");
        Require(zipSbom.AsSpan().SequenceEqual(stagedSbom), "The SBOM inside the ZIP differs from the staged SBOM.");

        // VerifyZip has already validated the manifest's structure and its unsigned status.
        using var manifestDocument = JsonDocument.Parse(zipManifest);
        var manifest = manifestDocument.RootElement;
        var commit = manifest.GetProperty("sourceCommit").GetString()!;
        var version = manifest.GetProperty("version").GetString()!;
        var sdkVersion = manifest.GetProperty("sdkVersion").GetString()!;
        Require(commit == request.Commit, $"The package manifest commit {commit} does not match the expected commit {request.Commit}.");
        Require(version == request.Version, $"The package manifest version {version} does not match the expected version {request.Version}.");

        CheckAuditSummary(request.AuditSummaryPath, commit, version, sdkVersion);
        CheckInstallerReport(
            request.InstallerReportPath,
            "Installer validation report",
            installerSha256,
            version,
            "Validation account mode: AdministratorRunner",
            "All installer checks passed.");
        CheckInstallerReport(
            request.StandardAccountReportPath,
            "Standard-account validation report",
            installerSha256,
            version,
            "Validation account mode: StandardAccount",
            "All installer checks passed.",
            "All standard-account installer checks passed.",
            "Packaged recovery smoke passed: True",
            "Cleanup result: passed");
        CheckStartupReport(request.StartupReportPath, manifest);
        CheckScanReport(request.ScanReportPath, commit, version);
        var portableTests = ReadTestCounts(request.PortableTrxPath, "Portable test results");
        var windowsTests = ReadTestCounts(request.WindowsTrxPath, "Windows test results");
        var checks = ReadManualChecks(request.ManualChecksPath);

        var record = new StringBuilder();
        void Line(string text = "") => record.Append(text).Append('\n');

        Line("# LaptopCare candidate record");
        Line();
        Line("## Build");
        Line();
        Line($"- Commit: `{commit}`");
        Line($"- Version: {version}");
        Line($"- Run: {request.RunUrl}");
        Line($"- Run number: {request.RunNumber} (attempt {request.RunAttempt})");
        Line($"- Event: `{request.EventName}`");
        Line($"- Ref: `{request.Ref}`");
        Line($"- Runner OS: {request.RunnerOs}");
        Line($"- .NET SDK: {sdkVersion}");
        Line();
        if (request.EventName == "pull_request")
        {
            Line("**Not a release candidate.** This is a `pull_request` run, so the commit above is a temporary merge commit made by GitHub (`GITHUB_SHA`), not a commit on the branch or on main.");
            Line();
        }

        Line("## Artefacts (unsigned)");
        Line();
        Line("| File | SHA-256 |");
        Line("|---|---|");
        Line($"| {PortablePackage.ZipFileName} | `{zipSha256}` |");
        Line($"| {PortablePackage.InstallerFileName} | `{installerSha256}` |");
        Line($"| {PortablePackage.SbomFileName} (SBOM inside the ZIP) | `{PortablePackage.ComputeSha256(zipSbom)}` |");
        Line();
        Line("Signing status: unsigned, as declared by the package manifest. No signature was applied or inspected.");
        Line();
        Line("## Automated results");
        Line();
        Line($"- Portable tests: {portableTests}");
        Line($"- Windows tests: {windowsTests}");
        Line("- ZIP and installer checksum sidecars: match");
        Line("- Dependency and SBOM audit: PASSED");
        Line("- Installer validation (administrator runner): passed");
        Line("- Installer validation (temporary standard account) and packaged recovery smoke: passed");
        Line("- Startup and idle measurement: Passed (validity only, not a performance target)");
        Line("- Folder-scan measurement: Passed (validity only, not a performance target)");
        Line();
        Line("## How each result is tied to this revision");
        Line();
        Line("- Portable ZIP and SBOM: checksum verified; the manifest and SBOM inside the ZIP equal the staged copies; manifest commit, version and unsigned status match.");
        Line("- Dependency and SBOM audit: the summary states this commit, version and SDK. It records no SBOM hash.");
        Line("- Installer validation reports: state this installer SHA-256 and version. They record no commit.");
        Line("- Installer: built from the staged package in the same run. The binary itself is not independently bound to the commit.");
        Line("- Startup and idle measurement: states this commit and version. It records no ZIP hash.");
        Line("- Folder-scan measurement: states the commit and version passed to it by the same run. It exercises the built scan service, not the package.");
        Line("- Test results (TRX): carry no commit, version or hash. They were produced in the same run and are not independently bound.");
        Line();
        Line("## Limits");
        Line();
        Line("Automated results do not replace the manual checks in docs/MANUAL_CHECKS.md. This record authorises no signing, tag or release.");
        Line();
        Line("## Manual check worksheet");
        Line();
        Line("- Windows edition/build:");
        Line("- VM:");
        Line("- Account type:");
        Line("- Artefact SHA-256 checked:");
        Line("- Date:");
        Line("- Tester initials:");
        Line();
        Line("| ID | Check | Result | Evidence |");
        Line("|---|---|---|---|");
        foreach (var check in checks)
        {
            Line(string.Create(CultureInfo.InvariantCulture, $"| {check.Id} | {check.Title} | Unrun | |"));
        }

        var outputPath = Path.GetFullPath(request.OutputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(outputPath, record.ToString(), Utf8NoBom);
    }

    /// <summary>Reads every check from the runbook's ID tables, in pass order.</summary>
    public static IReadOnlyList<ManualCheck> ReadManualChecks(string path)
    {
        var titles = new SortedDictionary<int, string>();
        var inCheckTable = false;
        foreach (var rawLine in ReadRequiredLines(path, "Manual checks runbook"))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith('|'))
            {
                inCheckTable = false;
                continue;
            }

            var cells = CellSeparatorRegex().Split(line).Skip(1).Select(cell => cell.Trim()).ToArray();
            if (cells is ["ID", "Check", ..])
            {
                inCheckTable = true;
                continue;
            }

            var first = cells.Length > 0 ? cells[0] : string.Empty;
            var isId = int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var id);
            if (!inCheckTable)
            {
                // A numbered row outside an ID table would silently drop a check.
                Require(!isId, $"Manual check {first} is not inside a table headed '| ID | Check |'.");
                continue;
            }

            if (first.Length > 0 && first.All(character => character is '-' or ':'))
            {
                continue;
            }

            Require(isId && id > 0, $"Manual checks runbook has a row with an invalid check ID: '{first}'.");
            Require(cells.Length > 1 && cells[1].Length > 0, $"Manual check {id} has no title.");
            Require(titles.TryAdd(id, cells[1]), $"Manual checks runbook has duplicate check ID {id}.");
        }

        var highest = Math.Max(titles.Keys.LastOrDefault(), PassOrder.Max(range => range.Last));
        for (var id = 1; id <= highest; id++)
        {
            Require(titles.ContainsKey(id), $"Manual checks runbook is missing check ID {id}.");
        }

        var ordered = PassOrder
            .SelectMany(range => Enumerable.Range(range.First, range.Last - range.First + 1))
            .ToList();
        ordered.AddRange(titles.Keys.Except(ordered));
        return ordered.Select(id => new ManualCheck(id, titles[id])).ToList();
    }

    private static void CheckAuditSummary(string path, string commit, string version, string sdkVersion)
    {
        const string Description = "Dependency and SBOM audit summary";
        var lines = ReadRequiredLines(path, Description);
        var results = lines.Where(line => line.StartsWith("Result:", StringComparison.Ordinal)).ToList();
        Require(results is ["Result: PASSED"], $"{Description} does not record 'Result: PASSED'.");
        var expected = $"- Application metadata: {PortablePackage.ApplicationName} {version}; source commit {commit}; " +
                       $"target {PortablePackage.ExpectedRid}; configuration {PortablePackage.ExpectedConfiguration}; SDK {sdkVersion}";
        RequireEvery(lines, "- Application metadata:", expected, Description);
    }

    private static void CheckInstallerReport(
        string path,
        string description,
        string installerSha256,
        string version,
        params string[] requiredLines)
    {
        var lines = ReadRequiredLines(path, description);
        Require(!lines.Any(line => line.StartsWith("ERROR:", StringComparison.Ordinal)), $"{description} records an error.");
        foreach (var required in requiredLines)
        {
            Require(lines.Contains(required, StringComparer.Ordinal), $"{description} does not record '{required}'.");
        }

        RequireEvery(lines, "Installer SHA-256:", $"Installer SHA-256: {installerSha256}", description);
        RequireEvery(lines, "App version:", $"App version: {version}", description);
    }

    private static void CheckStartupReport(string path, JsonElement manifest)
    {
        const string Description = "Startup and idle measurement report";
        ReadMeasurement(path, Description, "startup-idle-measurement", application =>
        {
            foreach (var name in new[] { "version", "sourceCommit", "sdkVersion", "signingStatus" })
            {
                RequireSame(application, name, manifest.GetProperty(name).GetString()!, Description);
            }

            var runtime = manifest.GetProperty("runtime");
            RequireSame(application, "runtimeMicrosoftNetCoreApp", runtime.GetProperty("Microsoft.NETCore.App").GetString()!, Description);
            RequireSame(application, "runtimeMicrosoftWindowsDesktopApp", runtime.GetProperty("Microsoft.WindowsDesktop.App").GetString()!, Description);
        });
    }

    private static void CheckScanReport(string path, string commit, string version)
    {
        const string Description = "Folder-scan measurement report";
        ReadMeasurement(path, Description, "folder-scan-measurement", application =>
        {
            RequireSame(application, "version", version, Description);
            RequireSame(application, "sourceCommit", commit, Description);
            // The assembly version has no pre-release or build suffix.
            RequireSame(application, "scanServiceAssemblyVersion", version.Split('-', '+')[0], Description);
        });
    }

    private static void ReadMeasurement(string path, string description, string kind, Action<JsonElement> checkApplication)
    {
        var bytes = ReadRequiredBytes(path, description);
        try
        {
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            var root = document.RootElement;
            RequireSame(root, "kind", kind, description);
            RequireSame(root, "measurementStatus", "Passed", description);
            Require(root.GetProperty("summary").GetProperty("passed").GetBoolean(), $"{description} summary did not pass.");
            checkApplication(root.GetProperty("application"));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new PackageException($"{description} is invalid or incomplete: {exception.Message}");
        }
    }

    private static string ReadTestCounts(string path, string description)
    {
        using var stream = new MemoryStream(ReadRequiredBytes(path, description));
        XElement? summary;
        try
        {
            summary = XDocument.Load(stream).Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "ResultSummary");
        }
        catch (Exception exception) when (exception is XmlException or InvalidOperationException)
        {
            throw new PackageException($"{description} are not a readable TRX file: {exception.Message}");
        }

        var counters = summary?.Elements().FirstOrDefault(element => element.Name.LocalName == "Counters")
            ?? throw new PackageException($"{description} have no result counters.");
        int Count(string name) =>
            int.TryParse((string?)counters.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new PackageException($"{description} have no valid '{name}' counter.");

        var total = Count("total");
        var executed = Count("executed");
        var passed = Count("passed");
        var failed = Count("failed");
        var outcome = (string?)summary.Attribute("outcome");
        Require(
            failed == 0 && Count("error") == 0 && Count("timeout") == 0 && Count("aborted") == 0,
            $"{description} record failures.");
        Require(executed > 0 && passed > 0, $"{description} record no executed and passing test.");
        Require(outcome == "Completed", $"{description} outcome is '{outcome}', not 'Completed'.");
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{passed} passed, {failed} failed, {executed} executed of {total}");
    }

    private static byte[] ReadRequiredBytes(string path, string description)
    {
        Require(File.Exists(path), $"{description} was not found: {path}");
        return File.ReadAllBytes(path);
    }

    private static string[] ReadRequiredLines(string path, string description)
    {
        Require(File.Exists(path), $"{description} was not found: {path}");
        return File.ReadAllLines(path, Encoding.UTF8);
    }

    private static byte[] ReadZipEntry(string zipPath, string name)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.GetEntry(name) ?? throw new PackageException($"The package ZIP does not contain {name}.");
        using var content = entry.Open();
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void RequireEvery(string[] lines, string prefix, string expected, string description)
    {
        var found = lines.Where(line => line.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        Require(
            found.Count > 0 && found.All(line => line == expected),
            $"{description} is missing or contradicts '{expected}'.");
    }

    private static void RequireSame(JsonElement element, string name, string expected, string description) =>
        Require(element.GetProperty(name).GetString() == expected, $"{description} field '{name}' is not '{expected}'.");

    private static void RequireOption(bool valid, string name) => Require(valid, $"Option --{name} is not a valid value.");

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new PackageException(message);
        }
    }
}
