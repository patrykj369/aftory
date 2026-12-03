// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Aftory.Infrastructure.Integrations;

/// <summary>
/// Where Aftory may connect (docs/06 §5, SSRF): only to base URLs the operator of the installation listed in
/// configuration (<c>DependencyTrack:AllowedBaseUrls</c>). An organisation administrator picks one of them; a URL
/// typed into the API is never fetched just because someone typed it.
/// </summary>
public sealed class DependencyTrackOptions
{
    public List<string> AllowedBaseUrls { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 30;
    public long MaxResponseBytes { get; init; } = 50 * 1024 * 1024;
    /// <summary>How often the worker looks for mappings due for a synchronisation.</summary>
    public int SchedulerMinutes { get; init; } = 5;

    /// <summary>Scheme, host, port and path without a trailing slash, or null when the URL is not a plain http(s) base.</summary>
    public static string? Normalise(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return null;
        }

        return $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}:{uri.Port.ToString(CultureInfo.InvariantCulture)}{uri.AbsolutePath.TrimEnd('/')}";
    }

    public bool IsAllowed(string normalised) =>
        AllowedBaseUrls.Select(Normalise).Any(a => a is not null && string.Equals(a, normalised, StringComparison.Ordinal));
}

/// <summary>The HTTP stack for Dependency-Track. A singleton so tests can put a recorded server behind it.</summary>
public sealed class DependencyTrackTransport : IDisposable
{
    public DependencyTrackTransport() : this(new SocketsHttpHandler
    {
        // A redirect could lead anywhere; the allow-list is about the URL actually requested.
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
    }

    public DependencyTrackTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

/// <summary>A failure talking to Dependency-Track, with a stable code for the integration status (FR-071).</summary>
public sealed class DependencyTrackException(string code, string detail) : Exception(detail)
{
    public string Code { get; } = code;
}

public sealed record DtVersion(string? Version, string? Application);

public sealed record DtProject(Guid Uuid, string Name, string? Version, long? LastBomImport, long? LastVulnerabilityAnalysis, bool? Active);

public sealed record DtProjectPage(IReadOnlyList<DtProject> Items, int Total);

public sealed record DtComponent(Guid Uuid, string? Name, string? Group, string? Version, string? Purl);

public sealed record DtVulnerability(Guid Uuid, string? Source, string? VulnId, string? Severity, List<Dictionary<string, JsonElement>>? Aliases);

public sealed record DtAnalysis(bool? IsSuppressed, string? State);

public sealed record DtFinding(DtComponent Component, DtVulnerability Vulnerability, DtAnalysis? Analysis);

/// <summary>
/// The few read-only calls of the Dependency-Track REST API v1 (4.x) the adapter needs. The key goes in
/// <c>X-Api-Key</c>; the team behind it needs only VIEW_PORTFOLIO and VIEW_VULNERABILITY (lab/dtrack.sh).
/// </summary>
public sealed class DependencyTrackClient(DependencyTrackTransport transport, DependencyTrackOptions options)
{
    public const int PageSize = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public async Task<DtVersion> VersionAsync(string baseUrl, string apiKey, CancellationToken ct) =>
        (await GetAsync<DtVersion>(baseUrl, apiKey, "/api/version", ct)).Value;

    public async Task<DtProjectPage> ProjectsAsync(string baseUrl, string apiKey, int page, CancellationToken ct)
    {
        var (items, total) = await GetAsync<List<DtProject>>(baseUrl, apiKey,
            $"/api/v1/project?pageSize={PageSize}&pageNumber={page.ToString(CultureInfo.InvariantCulture)}&excludeInactive=true", ct);
        return new DtProjectPage(items, total ?? items.Count);
    }

    public async Task<DtProject> ProjectAsync(string baseUrl, string apiKey, Guid uuid, CancellationToken ct) =>
        (await GetAsync<DtProject>(baseUrl, apiKey, $"/api/v1/project/{uuid}", ct)).Value;

    /// <summary>All findings of a project, suppressed ones included: suppression is Dependency-Track's analysis, not Aftory's.</summary>
    public async Task<List<DtFinding>> FindingsAsync(string baseUrl, string apiKey, Guid uuid, CancellationToken ct) =>
        (await GetAsync<List<DtFinding>>(baseUrl, apiKey, $"/api/v1/finding/project/{uuid}?suppressed=true", ct)).Value;

    private async Task<(T Value, int? Total)> GetAsync<T>(string baseUrl, string apiKey, string path, CancellationToken ct)
    {
        using var client = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
        using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
        request.Headers.Add("X-Api-Key", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DependencyTrackException("timeout", $"No answer within {options.TimeoutSeconds} s.");
        }
        catch (HttpRequestException ex)
        {
            throw new DependencyTrackException("unreachable", Short(ex.Message));
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                throw new DependencyTrackException("redirected", "The server answered with a redirect, which is not followed.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => new DependencyTrackException("unauthorized", "The API key was not accepted."),
                    HttpStatusCode.Forbidden => new DependencyTrackException("forbidden", "The API key lacks VIEW_PORTFOLIO or VIEW_VULNERABILITY."),
                    HttpStatusCode.NotFound => new DependencyTrackException("not_found", "The project or endpoint does not exist on this server."),
                    _ => new DependencyTrackException("server_error", $"HTTP {status.ToString(CultureInfo.InvariantCulture)}."),
                };
            }

            var body = await ReadLimitedAsync(response, ct);
            int? total = response.Headers.TryGetValues("X-Total-Count", out var values)
                && int.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : null;
            try
            {
                return (JsonSerializer.Deserialize<T>(body, Json) ?? throw new JsonException("empty"), total);
            }
            catch (JsonException)
            {
                throw new DependencyTrackException("unexpected_response", "The answer is not the JSON Dependency-Track 4.x returns.");
            }
        }
    }

    private async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > options.MaxResponseBytes)
        {
            throw new DependencyTrackException("too_large", $"The answer is larger than {options.MaxResponseBytes} bytes.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > options.MaxResponseBytes)
            {
                throw new DependencyTrackException("too_large", $"The answer is larger than {options.MaxResponseBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string Short(string s) => s.Length <= 200 ? s : s[..200];
}

public sealed record MappedReport(byte[] Document, string ImportId, DateTimeOffset ScannedAt, int Findings, int Suppressed, int Skipped);

/// <summary>
/// Converts Dependency-Track findings into a findings report v1 (PSCP-014) for one release. Only what the contract
/// holds is carried over: identifier, aliases, component, severity. Dependency-Track's analysis state (for example
/// NOT_AFFECTED) is left out on purpose: assessments are made in Aftory (FR-031), and a missing finding never means fixed.
/// </summary>
public static partial class DependencyTrackMapper
{
    public const string ScannerName = "Dependency-Track";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [GeneratedRegex(@"^(CVE-[0-9]{4}-[0-9]{4,}|GHSA(-[23456789cfghjmpqrvwx]{4}){3}|[A-Z][A-Z0-9]*-[A-Za-z0-9._:-]+)$")]
    private static partial Regex VulnerabilityId();

    [GeneratedRegex(@"^pkg:[a-z]+/")]
    private static partial Regex Purl();

    private sealed record Component(string? Purl, string Name, string Version);

    private sealed record Finding(string VulnerabilityId, IReadOnlyList<string>? Aliases, Component Component, string Severity, string? AdvisoryUrl,
        string SourceFindingId);

    private sealed record Scanner(string Name, string? Version, string? Database);

    private sealed record Report(int SchemaVersion, string ImportId, string ReleaseExternalId, Scanner Scanner, string ScannedAt, IReadOnlyList<Finding> Findings);

    /// <summary>Null when Dependency-Track has not analysed the project yet: an empty list would then mean nothing.</summary>
    public static MappedReport? Map(string releaseExternalId, DtProject project, string? serverVersion, IReadOnlyList<DtFinding> findings)
    {
        if (project.LastVulnerabilityAnalysis is not { } analysedMs)
        {
            return null;
        }

        var scannedAt = DateTimeOffset.FromUnixTimeMilliseconds(analysedMs);
        var skipped = 0;
        var suppressed = 0;
        var mapped = new List<Finding>();
        foreach (var f in findings)
        {
            var id = f.Vulnerability.VulnId?.Trim();
            var name = f.Component.Name?.Trim();
            var version = f.Component.Version?.Trim();
            if (id is null || !VulnerabilityId().IsMatch(id) || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(version) || version.Length > 100)
            {
                skipped++;
                continue;
            }

            // Counted among what is imported: a skipped finding is in neither number twice.
            suppressed += f.Analysis?.IsSuppressed == true ? 1 : 0;
            var fullName = string.IsNullOrWhiteSpace(f.Component.Group) ? name : $"{f.Component.Group.Trim()}/{name}";
            var purl = f.Component.Purl is { Length: <= 500 } p && Purl().IsMatch(p) ? p : null;
            var aliases = (f.Vulnerability.Aliases ?? [])
                .SelectMany(a => a.Where(kv => kv.Key.EndsWith("Id", StringComparison.Ordinal) && kv.Value.ValueKind == JsonValueKind.String)
                    .Select(kv => kv.Value.GetString()!.Trim()))
                .Where(a => a.Length is > 0 and <= 100 && a != id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(50).ToList();
            mapped.Add(new Finding(id, aliases.Count > 0 ? aliases : null, new Component(purl, fullName.Length <= 300 ? fullName : fullName[..300], version),
                Severity(f.Vulnerability.Severity), Advisory(id), $"{f.Component.Uuid}:{f.Vulnerability.Uuid}"));
        }

        mapped = [.. mapped.OrderBy(f => f.VulnerabilityId, StringComparer.Ordinal).ThenBy(f => f.Component.Purl ?? f.Component.Name, StringComparer.Ordinal)
            .ThenBy(f => f.Component.Version, StringComparer.Ordinal).ThenBy(f => f.SourceFindingId, StringComparer.Ordinal)];

        // The same analysis of the same project gives the same import id and the same bytes, so a repeated
        // synchronisation is recognised as a duplicate by the findings import instead of piling up observations.
        var importId = $"dtrack:{project.Uuid:N}:{scannedAt.UtcDateTime:yyyyMMdd'T'HHmmssfff'Z'}";
        var database = $"project {project.Name}{(project.Version is null ? "" : "@" + project.Version)}";
        var report = new Report(1, importId, releaseExternalId,
            new Scanner(ScannerName, serverVersion is { Length: <= 50 } ? serverVersion : null, database.Length <= 100 ? database : database[..100]),
            scannedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), mapped);
        var document = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(report, Json));
        return new MappedReport(document, importId, scannedAt, mapped.Count, suppressed, skipped);
    }

    private static string Severity(string? s) => s?.ToUpperInvariant() switch
    {
        "CRITICAL" => "critical",
        "HIGH" => "high",
        "MEDIUM" => "medium",
        "LOW" => "low",
        "INFO" => "none",
        _ => "unknown",
    };

    private static string? Advisory(string id) =>
        id.StartsWith("GHSA-", StringComparison.Ordinal) ? $"https://github.com/advisories/{id}"
        : id.StartsWith("CVE-", StringComparison.Ordinal) ? $"https://nvd.nist.gov/vuln/detail/{id}"
        : null;
}
