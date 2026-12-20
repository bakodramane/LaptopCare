using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LaptopCare.AuditTool;

public interface IAdvisorySource
{
    string Description { get; }

    Task<IReadOnlyList<OsvAdvisory>> QueryAsync(string packageName, string version, CancellationToken cancellationToken);
}

/// <summary>Queries the OSV.dev API for NuGet package versions. Network errors fail the audit.</summary>
public sealed class OsvAdvisorySource : IAdvisorySource
{
    public const string DefaultEndpoint = "https://api.osv.dev/v1/query";

    private readonly HttpClient _httpClient;
    private readonly Uri _endpoint;

    public OsvAdvisorySource(HttpClient httpClient, Uri? endpoint = null)
    {
        _httpClient = httpClient;
        _endpoint = endpoint ?? new Uri(DefaultEndpoint, UriKind.Absolute);
    }

    public string Description => $"{_endpoint.AbsoluteUri} (OSV.dev API)";

    public async Task<IReadOnlyList<OsvAdvisory>> QueryAsync(
        string packageName,
        string version,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            package = new { ecosystem = "NuGet", name = packageName },
            version,
        });

        try
        {
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(_endpoint, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new AuditException(
                    $"OSV advisory lookup for {packageName} {version} failed with HTTP {(int)response.StatusCode}.");
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return OsvResponseParser.Parse(body);
        }
        catch (AuditException)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new AuditException(
                $"OSV advisory lookup for {packageName} {version} failed ({exception.GetType().Name}). Network or API errors are not treated as a clean result.");
        }
    }
}

public static class OsvResponseParser
{
    public static IReadOnlyList<OsvAdvisory> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new AuditException("OSV response is empty.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new AuditException("OSV response is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new AuditException("OSV response root is not a JSON object.");
            }

            if (!root.TryGetProperty("vulns", out var vulns))
            {
                return [];
            }

            if (vulns.ValueKind != JsonValueKind.Array)
            {
                throw new AuditException("OSV response 'vulns' is not an array.");
            }

            var advisories = new List<OsvAdvisory>();
            foreach (var vuln in vulns.EnumerateArray())
            {
                if (vuln.ValueKind != JsonValueKind.Object)
                {
                    throw new AuditException("OSV response vulnerability is not an object.");
                }

                if (!vuln.TryGetProperty("id", out var idElement) ||
                    idElement.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(idElement.GetString()))
                {
                    throw new AuditException("OSV response vulnerability is missing its id metadata.");
                }

                var id = idElement.GetString()!.Trim();
                var aliases = ReadAliases(vuln, id);
                var severity = ReadSeverity(vuln);
                var modified = ReadOptionalString(vuln, "modified");
                advisories.Add(new OsvAdvisory(id, aliases, severity, modified));
            }

            return advisories;
        }
    }

    private static IReadOnlyList<string> ReadAliases(JsonElement vuln, string id)
    {
        if (!vuln.TryGetProperty("aliases", out var aliasesElement) ||
            aliasesElement.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (aliasesElement.ValueKind != JsonValueKind.Array)
        {
            throw new AuditException($"OSV advisory {id} has invalid aliases metadata.");
        }

        var aliases = new List<string>();
        foreach (var alias in aliasesElement.EnumerateArray())
        {
            if (alias.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(alias.GetString()))
            {
                throw new AuditException($"OSV advisory {id} has an invalid alias entry.");
            }

            aliases.Add(alias.GetString()!.Trim());
        }

        return aliases;
    }

    private static string ReadSeverity(JsonElement vuln)
    {
        if (vuln.TryGetProperty("database_specific", out var databaseSpecific) &&
            databaseSpecific.ValueKind == JsonValueKind.Object &&
            databaseSpecific.TryGetProperty("severity", out var severityElement) &&
            severityElement.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(severityElement.GetString()))
        {
            return severityElement.GetString()!.Trim().ToUpperInvariant();
        }

        return "UNKNOWN";
    }

    private static string? ReadOptionalString(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var element) ||
            element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw new AuditException($"OSV response metadata '{propertyName}' is not a string.");
        }

        var value = element.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
