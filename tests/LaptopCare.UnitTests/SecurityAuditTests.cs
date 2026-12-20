using System.Net;
using System.Net.Http;
using System.Text.Json;
using LaptopCare.AuditTool;
using Xunit;

namespace LaptopCare.UnitTests;

public sealed class SecurityAuditTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private const string CleanVulnerableJson = """
        {
          "version": 1,
          "parameters": "--vulnerable --include-transitive",
          "sources": [ "https://api.nuget.org/v3/index.json" ],
          "projects": [
            { "path": "/home/secretuser/repo/src/LaptopCare.Core/LaptopCare.Core.csproj" },
            {
              "path": "/home/secretuser/repo/tests/LaptopCare.UnitTests/LaptopCare.UnitTests.csproj",
              "frameworks": [
                {
                  "framework": "net10.0",
                  "topLevelPackages": [
                    { "id": "xunit", "requestedVersion": "2.9.3", "resolvedVersion": "2.9.3" }
                  ],
                  "transitivePackages": [
                    { "id": "xunit.core", "resolvedVersion": "2.9.3" }
                  ]
                }
              ]
            }
          ]
        }
        """;

    private const string CleanDeprecatedJson = """
        {
          "version": 1,
          "parameters": "--deprecated",
          "sources": [ "https://api.nuget.org/v3/index.json" ],
          "projects": [
            {
              "path": "C:\\Users\\secretuser\\repo\\tests\\LaptopCare.UnitTests\\LaptopCare.UnitTests.csproj",
              "frameworks": [
                {
                  "framework": "net10.0",
                  "topLevelPackages": [
                    {
                      "id": "xunit",
                      "requestedVersion": "2.9.3",
                      "resolvedVersion": "2.9.3",
                      "deprecationReasons": [ "Legacy" ],
                      "alternativePackage": { "id": "xunit.v3", "versionRange": ">= 0.0.0" }
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

    private const string VulnerableJson = """
        {
          "version": 1,
          "parameters": "--vulnerable --include-transitive",
          "sources": [ "https://api.nuget.org/v3/index.json" ],
          "projects": [
            {
              "path": "/home/secretuser/repo/tests/Tests.csproj",
              "frameworks": [
                {
                  "framework": "net10.0",
                  "topLevelPackages": [
                    {
                      "id": "Example.Package",
                      "requestedVersion": "1.0.0",
                      "resolvedVersion": "1.0.0",
                      "vulnerabilities": [
                        {
                          "severity": 2,
                          "advisoryurl": "https://github.com/advisories/GHSA-test",
                          "advisorysource": "GitHub Advisory Database"
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

    private const string NoProjectsVulnerableJson = """
        {
          "version": 1,
          "parameters": "--vulnerable --include-transitive",
          "sources": [ "https://api.nuget.org/v3/index.json" ],
          "projects": []
        }
        """;

    private static string DefaultSbom => ($$"""
        {
          "bomFormat": "CycloneDX",
          "specVersion": "1.6",
          "version": 1,
          "metadata": {
            "component": {
              "type": "application",
              "bom-ref": "LaptopCare",
              "name": "LaptopCare",
              "version": "0.1.0",
              "hashes": [
                { "alg": "SHA-256", "content": "{{new string('a', 64)}}" }
              ],
              "properties": [
                { "name": "laptopcare:sourceCommit", "value": "{{Commit}}" },
                { "name": "laptopcare:payloadDigest", "value": "{{new string('b', 64)}}" },
                { "name": "laptopcare:targetRid", "value": "win-x64" },
                { "name": "laptopcare:configuration", "value": "Release" },
                { "name": "laptopcare:sdkVersion", "value": "10.0.405" }
              ]
            }
          },
          "components": [
            {
              "type": "library",
              "bom-ref": "LaptopCare.Core",
              "name": "LaptopCare.Core",
              "version": "0.1.0",
              "hashes": [
                { "alg": "SHA-256", "content": "{{new string('c', 64)}}" }
              ]
            },
            {
              "type": "framework",
              "bom-ref": "Microsoft.NETCore.App.Runtime.win-x64",
              "name": "Microsoft.NETCore.App.Runtime.win-x64",
              "version": "10.0.16",
              "hashes": [
                { "alg": "SHA-512", "content": "{{new string('d', 128)}}" }
              ],
              "purl": "pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@10.0.16"
            }
          ],
          "dependencies": [
            {
              "ref": "LaptopCare",
              "dependsOn": [ "LaptopCare.Core", "Microsoft.NETCore.App.Runtime.win-x64" ]
            },
            { "ref": "LaptopCare.Core", "dependsOn": [] },
            { "ref": "Microsoft.NETCore.App.Runtime.win-x64", "dependsOn": [] }
          ]
        }
        """).Replace("\r\n", "\n");

    [Fact]
    public async Task RunAsync_CleanScan_ProducesPassingSanitisedSummary()
    {
        using var sbom = new TemporarySbom(DefaultSbom);
        var runner = new FakeCommandRunner(CleanVulnerableJson, CleanDeprecatedJson);
        var advisories = new FakeAdvisorySource();
        var audit = new DependencyAudit(runner, advisories, new FixedTimeProvider(FixedNow));

        var outcome = await audit.RunAsync(new AuditRequest(
            "/home/secretuser/repo/LaptopCare.sln",
            sbom.Path,
            "/tmp/not-used-by-core/summary.txt"));

        Assert.False(outcome.HasVulnerabilities);
        var summary = outcome.Summary;
        Assert.Contains("Result: PASSED", summary);
        Assert.Contains("Package vulnerabilities (gating)\n- None reported", summary);
        Assert.Contains("SBOM component vulnerabilities (gating)\n- None reported", summary);
        Assert.Contains("LaptopCare.Core", summary);
        Assert.Contains("Microsoft.NETCore.App.Runtime.win-x64 10.0.16", summary);
        Assert.Contains("- xunit 2.9.3 in LaptopCare.UnitTests (net10.0): Legacy; alternative: xunit.v3 >= 0.0.0", summary);
        Assert.Contains("database version or snapshot date", summary);
        Assert.Contains("Not covered / limits", summary);
        Assert.Contains("Not a penetration test", summary);
        Assert.Contains("native DLLs", summary);
        Assert.Contains("licence/legal audit", summary);
        Assert.Contains("code-signing/Authenticode", summary);
        Assert.Contains("VEX", summary);
        Assert.DoesNotContain("/home/secretuser", summary);
        Assert.DoesNotContain("C:\\Users\\secretuser", summary);
        Assert.DoesNotContain(sbom.Path, summary);
        Assert.DoesNotContain(Environment.MachineName, summary);

        Assert.Equal(2, runner.Calls.Count);
        var vulnerableArgs = runner.Calls[0];
        Assert.Equal("dotnet", runner.FileNames[0]);
        Assert.Equal("list", vulnerableArgs[0]);
        Assert.Contains("--vulnerable", vulnerableArgs);
        Assert.Contains("--include-transitive", vulnerableArgs);
        Assert.Contains("--format", vulnerableArgs);
        Assert.Contains("json", vulnerableArgs);
        Assert.Contains("--no-restore", vulnerableArgs);
        var deprecatedArgs = runner.Calls[1];
        Assert.Contains("--deprecated", deprecatedArgs);
        Assert.Equal(2, outcome.VulnerablePackages.PackageEntryCount);
        Assert.Single(outcome.DeprecatedPackages.Findings);
        Assert.Equal(1, advisorySourceQueryCount(advisories));
        Assert.Equal(("Microsoft.NETCore.App.Runtime.win-x64", "10.0.16"), advisories.Queries[0]);
    }

    [Fact]
    public async Task RunAsync_ReportsHighSeverityNuGetAndOsvFindings_AndFails()
    {
        using var sbom = new TemporarySbom(DefaultSbom);
        var runner = new FakeCommandRunner(VulnerableJson, CleanDeprecatedJson);
        var advisories = new FakeAdvisorySource
        {
            Handler = (_, _) =>
            [
                new OsvAdvisory("GHSA-runtime-test", ["CVE-2026-0001"], "HIGH", "2026-12-19T00:00:00Z"),
            ],
        };
        var audit = new DependencyAudit(runner, advisories, new FixedTimeProvider(FixedNow));

        var outcome = await audit.RunAsync(new AuditRequest(
            "LaptopCare.sln",
            sbom.Path,
            "summary.txt"));

        Assert.True(outcome.HasVulnerabilities);
        Assert.Single(outcome.VulnerablePackages.Findings);
        Assert.Equal(PackageSeverity.High, outcome.VulnerablePackages.Findings[0].Severity);
        Assert.Single(outcome.SbomFindings);
        var summary = outcome.Summary;
        Assert.Contains("Result: FINDINGS (CI fail)", summary);
        Assert.Contains("[High] Example.Package 1.0.0 in Tests (net10.0, top-level)", summary);
        Assert.Contains("GitHub Advisory Database", summary);
        Assert.Contains("https://github.com/advisories/GHSA-test", summary);
        Assert.Contains("[HIGH] Microsoft.NETCore.App.Runtime.win-x64 10.0.16: GHSA-runtime-test", summary);
        Assert.Contains("CVE-2026-0001", summary);
        Assert.Contains("2026-12-19T00:00:00Z", summary);
        Assert.DoesNotContain("/home/secretuser", summary);
        Assert.DoesNotContain(sbom.Path, summary);
    }

    [Theory]
    [InlineData("0", PackageSeverity.Low)]
    [InlineData("1", PackageSeverity.Moderate)]
    [InlineData("2", PackageSeverity.High)]
    [InlineData("3", PackageSeverity.Critical)]
    [InlineData("-1", PackageSeverity.Unknown)]
    [InlineData("\"high\"", PackageSeverity.High)]
    [InlineData("\"Critical\"", PackageSeverity.Critical)]
    [InlineData("\"medium\"", PackageSeverity.Moderate)]
    public void ParseSeverity_MapsSupportedValues(string json, PackageSeverity expected)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Equal(expected, NuGetAuditParser.ParseSeverity(document.RootElement));
    }

    [Fact]
    public void ParseSeverity_RejectsUnsupportedOrMissingValues()
    {
        using var numberDocument = JsonDocument.Parse("99");
        using var missingDocument = JsonDocument.Parse("null");
        Assert.Throws<AuditException>(() => NuGetAuditParser.ParseSeverity(numberDocument.RootElement));
        Assert.Throws<AuditException>(() => NuGetAuditParser.ParseSeverity(missingDocument.RootElement));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":1,"sources":["https://api.nuget.org/v3/index.json"]}""")]
    [InlineData("""{"version":1,"projects":[]}""")]
    [InlineData("""{"version":1,"projects":"bad"}""")]
    public void ParseVulnerableJson_RejectsMalformedOrMissingMetadata(string json)
    {
        Assert.Throws<AuditException>(() => NuGetAuditParser.ParseVulnerableJson(json));
    }

    [Theory]
    [InlineData("""{"version":1,"sources":[],"projects":[{"path":""}]}""")]
    [InlineData("""{"version":1,"sources":[],"projects":[{"path":"/x/A.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[{"resolvedVersion":"1.0.0"}]}]}]}""")]
    [InlineData("""{"version":1,"sources":[],"projects":[{"path":"/x/A.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"P","resolvedVersion":"1.0.0","vulnerabilities":[{"severity":2}]}]}]}]}""")]
    [InlineData("""{"version":1,"sources":[],"projects":[{"path":"/x/A.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"P","resolvedVersion":"1.0.0","vulnerabilities":[{"severity":9,"advisoryurl":"https://example.test/a"}]}]}]}]}""")]
    public void ParseVulnerableJson_RejectsInvalidEntries(string json)
    {
        Assert.Throws<AuditException>(() => NuGetAuditParser.ParseVulnerableJson(json));
    }

    [Fact]
    public void ParseVulnerableJson_SanitisesProjectPathsAndParsesTransitiveFindings()
    {
        const string json = """
            {
              "version": 1,
              "sources": [ "https://api.nuget.org/v3/index.json" ],
              "projects": [
                {
                  "path": "C:\\Users\\private\\repo\\src\\App.csproj",
                  "frameworks": [
                    {
                      "framework": "net10.0",
                      "transitivePackages": [
                        {
                          "id": "Transitive.Package",
                          "resolvedVersion": "2.0.0",
                          "vulnerabilities": [
                            { "severity": "critical", "advisoryurl": "https://example.test/advisory" }
                          ]
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        var result = NuGetAuditParser.ParseVulnerableJson(json);

        Assert.Equal(["App"], result.ProjectNames);
        var finding = Assert.Single(result.Findings);
        Assert.Equal(PackageSeverity.Critical, finding.Severity);
        Assert.True(finding.IsTransitive);
        Assert.Null(finding.RequestedVersion);
        Assert.Equal("not reported", finding.AdvisorySource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"version":1,"projects":[{"path":"/x/A.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"P","resolvedVersion":"1.0.0"}]}]}]}""")]
    [InlineData("""{"version":1,"projects":[{"path":"/x/A.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"P","resolvedVersion":"1.0.0","deprecationReasons":[]}]}]}]}""")]
    [InlineData("""{"version":1,"projects":[{"path":"/x/A.csproj","frameworks":[{"framework":"net10.0","topLevelPackages":[{"id":"P","resolvedVersion":"1.0.0","deprecationReasons":["Legacy"],"alternativePackage":{}}]}]}]}""")]
    public void ParseDeprecatedJson_RejectsMalformedOrMissingMetadata(string json)
    {
        Assert.Throws<AuditException>(() => NuGetAuditParser.ParseDeprecatedJson(json));
    }

    [Fact]
    public void Inspect_ValidSbom_ReturnsComponentsAndMetadata()
    {
        var inspection = SbomInspector.Inspect(DefaultSbom);

        Assert.Equal("LaptopCare", inspection.ApplicationName);
        Assert.Equal("0.1.0", inspection.ApplicationVersion);
        Assert.Equal(Commit, inspection.SourceCommit);
        Assert.Equal("win-x64", inspection.TargetRid);
        Assert.Equal(2, inspection.Components.Count);
        Assert.Equal(3, inspection.DependencyEntryCount);
        var framework = inspection.Components.Single(component => component.Type == "framework");
        Assert.Equal("pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@10.0.16", framework.Purl);
        Assert.Equal("SHA-512", framework.Hashes.Single().Algorithm);
    }

    [Fact]
    public void Inspect_MalformedSbom_RejectsInvalidJsonAndMissingMetadata()
    {
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(string.Empty));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect("not json"));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect("[]"));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect("""{"bomFormat":"CycloneDX","specVersion":"1.6","version":1}"""));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace("\"bomFormat\": \"CycloneDX\"", "\"bomFormat\": \"Other\"")));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace("\"specVersion\": \"1.6\"", "\"specVersion\": \"1.5\"")));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            $"{{ \"name\": \"laptopcare:sourceCommit\", \"value\": \"{Commit}\" }},",
            string.Empty)));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            "{ \"name\": \"laptopcare:payloadDigest\", \"value\": \"" + new string('b', 64) + "\" },",
            string.Empty)));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            ",\n      \"purl\": \"pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@10.0.16\"",
            string.Empty)));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            "pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@10.0.16",
            "pkg:nuget/Microsoft.NETCore.App.Runtime.win-x64@10.0.17")));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            new string('c', 64),
            "not-a-hash")));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            "\"bom-ref\": \"LaptopCare.Core\"",
            "\"bom-ref\": \"LaptopCare\"")));
        Assert.Throws<AuditException>(() => SbomInspector.Inspect(DefaultSbom.Replace(
            "\"dependsOn\": []",
            "\"dependsOn\": [ \"Missing.Component\" ]")));
    }

    [Fact]
    public async Task RunAsync_FailsWhenScanOrAdvisoryLookupFails()
    {
        using var sbom = new TemporarySbom(DefaultSbom);

        var failingRunner = new FakeCommandRunner(
            new CommandResult(1, string.Empty, "NuGet service index is unavailable.", false),
            new CommandResult(0, CleanDeprecatedJson, string.Empty, false));
        var audit = new DependencyAudit(failingRunner, new FakeAdvisorySource(), new FixedTimeProvider(FixedNow));
        var exception = await Assert.ThrowsAsync<AuditException>(() => audit.RunAsync(
            new AuditRequest("LaptopCare.sln", sbom.Path, "summary.txt")));
        Assert.Contains("failed with exit code 1", exception.Message);

        var timedOutRunner = new FakeCommandRunner(
            new CommandResult(-1, string.Empty, string.Empty, true),
            new CommandResult(0, CleanDeprecatedJson, string.Empty, false));
        audit = new DependencyAudit(timedOutRunner, new FakeAdvisorySource(), new FixedTimeProvider(FixedNow));
        exception = await Assert.ThrowsAsync<AuditException>(() => audit.RunAsync(
            new AuditRequest("LaptopCare.sln", sbom.Path, "summary.txt")));
        Assert.Contains("timed out", exception.Message);

        var malformedRunner = new FakeCommandRunner(
            new CommandResult(0, "not json", string.Empty, false),
            new CommandResult(0, CleanDeprecatedJson, string.Empty, false));
        audit = new DependencyAudit(malformedRunner, new FakeAdvisorySource(), new FixedTimeProvider(FixedNow));
        exception = await Assert.ThrowsAsync<AuditException>(() => audit.RunAsync(
            new AuditRequest("LaptopCare.sln", sbom.Path, "summary.txt")));
        Assert.Contains("not valid JSON", exception.Message);

        var deprecatedFailingRunner = new FakeCommandRunner(
            new CommandResult(0, CleanVulnerableJson, string.Empty, false),
            new CommandResult(1, string.Empty, "Deprecated feed failure.", false));
        audit = new DependencyAudit(deprecatedFailingRunner, new FakeAdvisorySource(), new FixedTimeProvider(FixedNow));
        exception = await Assert.ThrowsAsync<AuditException>(() => audit.RunAsync(
            new AuditRequest("LaptopCare.sln", sbom.Path, "summary.txt")));
        Assert.Contains("NuGet deprecation scan", exception.Message);

        var advisoryFailure = new FakeAdvisorySource
        {
            Handler = (_, _) => throw new AuditException("OSV service unavailable."),
        };
        audit = new DependencyAudit(
            new FakeCommandRunner(CleanVulnerableJson, CleanDeprecatedJson),
            advisoryFailure,
            new FixedTimeProvider(FixedNow));
        exception = await Assert.ThrowsAsync<AuditException>(() => audit.RunAsync(
            new AuditRequest("LaptopCare.sln", sbom.Path, "summary.txt")));
        Assert.Contains("OSV service unavailable", exception.Message);
    }

    [Fact]
    public async Task RunAsync_RejectsUnreadableSbom()
    {
        var audit = new DependencyAudit(
            new FakeCommandRunner(CleanVulnerableJson, CleanDeprecatedJson),
            new FakeAdvisorySource(),
            new FixedTimeProvider(FixedNow));

        var exception = await Assert.ThrowsAsync<AuditException>(() => audit.RunAsync(
            new AuditRequest("LaptopCare.sln", "/nonexistent/path/LaptopCare-win-x64.cdx.json", "summary.txt")));
        Assert.Contains("SBOM file could not be read", exception.Message);
    }

    [Fact]
    public void OsvResponseParser_ParsesCleanAndAdvisoryResponses()
    {
        Assert.Empty(OsvResponseParser.Parse("{}"));
        Assert.Empty(OsvResponseParser.Parse("""{"vulns":[]}"""));

        var advisory = Assert.Single(OsvResponseParser.Parse("""
            {
              "vulns": [
                {
                  "id": "GHSA-test-0001",
                  "aliases": [ "CVE-2026-0001" ],
                  "modified": "2026-12-19T00:00:00Z",
                  "database_specific": { "severity": "high" }
                }
              ]
            }
            """));

        Assert.Equal("GHSA-test-0001", advisory.Id);
        Assert.Equal(["CVE-2026-0001"], advisory.Aliases);
        Assert.Equal("HIGH", advisory.Severity);
        Assert.Equal("2026-12-19T00:00:00Z", advisory.ModifiedUtc);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"vulns":{}}""")]
    [InlineData("""{"vulns":[{}]}""")]
    [InlineData("""{"vulns":[{"id":"GHSA-x","aliases":"bad"}]}""")]
    public void OsvResponseParser_RejectsMalformedOrMissingMetadata(string json)
    {
        Assert.Throws<AuditException>(() => OsvResponseParser.Parse(json));
    }

    [Fact]
    public async Task OsvAdvisorySource_ReportsHttpAndResponseFailures()
    {
        using var okClient = new HttpClient(new StubHandler(HttpStatusCode.OK, """{"vulns":[]}"""));
        var okSource = new OsvAdvisorySource(okClient, new Uri("https://api.osv.dev/v1/query"));
        Assert.Empty(await okSource.QueryAsync("Example.Package", "1.0.0", CancellationToken.None));

        using var failingClient = new HttpClient(new StubHandler(HttpStatusCode.ServiceUnavailable, "unavailable"));
        var failingSource = new OsvAdvisorySource(failingClient, new Uri("https://api.osv.dev/v1/query"));
        var httpException = await Assert.ThrowsAsync<AuditException>(() =>
            failingSource.QueryAsync("Example.Package", "1.0.0", CancellationToken.None));
        Assert.Contains("HTTP 503", httpException.Message);

        using var invalidClient = new HttpClient(new StubHandler(HttpStatusCode.OK, "not json"));
        var invalidSource = new OsvAdvisorySource(invalidClient, new Uri("https://api.osv.dev/v1/query"));
        var invalidException = await Assert.ThrowsAsync<AuditException>(() =>
            invalidSource.QueryAsync("Example.Package", "1.0.0", CancellationToken.None));
        Assert.Contains("not valid JSON", invalidException.Message);
    }

    private static int advisorySourceQueryCount(FakeAdvisorySource source) => source.Queries.Count;

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class FakeCommandRunner : ICommandRunner
    {
        private readonly CommandResult _vulnerableResult;
        private readonly CommandResult _deprecatedResult;

        public FakeCommandRunner(string vulnerableJson, string deprecatedJson)
            : this(
                new CommandResult(0, vulnerableJson, string.Empty, false),
                new CommandResult(0, deprecatedJson, string.Empty, false))
        {
        }

        public FakeCommandRunner(CommandResult vulnerableResult, CommandResult deprecatedResult)
        {
            _vulnerableResult = vulnerableResult;
            _deprecatedResult = deprecatedResult;
        }

        public List<string> FileNames { get; } = [];
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<CommandResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            FileNames.Add(fileName);
            Calls.Add(arguments.ToArray());
            if (arguments.Contains("--vulnerable"))
            {
                return Task.FromResult(_vulnerableResult);
            }

            if (arguments.Contains("--deprecated"))
            {
                return Task.FromResult(_deprecatedResult);
            }

            throw new InvalidOperationException("Unexpected command arguments.");
        }
    }

    private sealed class FakeAdvisorySource : IAdvisorySource
    {
        public string Description => "https://api.osv.dev/v1/query (test)";
        public Func<string, string, IReadOnlyList<OsvAdvisory>> Handler { get; init; } = (_, _) => [];
        public List<(string Name, string Version)> Queries { get; } = [];

        public Task<IReadOnlyList<OsvAdvisory>> QueryAsync(
            string packageName,
            string version,
            CancellationToken cancellationToken)
        {
            Queries.Add((packageName, version));
            return Task.FromResult(Handler(packageName, version));
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;

        public StubHandler(HttpStatusCode statusCode, string body)
        {
            _statusCode = statusCode;
            _body = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body),
            });
        }
    }

    private sealed class TemporarySbom : IDisposable
    {
        private readonly string _directory;

        public TemporarySbom(string content)
        {
            _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LaptopCare-audit-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            Path = System.IO.Path.Combine(_directory, "LaptopCare-win-x64.cdx.json");
            File.WriteAllText(Path, content);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup of the temporary test fixture.
            }
        }
    }
}
