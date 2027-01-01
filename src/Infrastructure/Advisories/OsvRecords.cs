// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Domain.Advisories;
using Aftory.Infrastructure.Platform;

namespace Aftory.Infrastructure.Advisories;

/// <summary>One affected package of an OSV record, ready for the package index.</summary>
public sealed record OsvPackage(string Ecosystem, string Name, string DisplayName, IReadOnlyList<VersionRange> Ranges, IReadOnlyList<string> Versions);

/// <summary>The parts of an OSV record Aftory keeps. The original bytes are stored as received; nothing else of them is trusted.</summary>
public sealed record OsvRecord(string Id, DateTimeOffset Modified, DateTimeOffset? Published, DateTimeOffset? Withdrawn, IReadOnlyList<string> Aliases,
    string? Summary, AdvisorySeverity Severity, string? CvssVector, double? CvssScore, string? Url, IReadOnlyList<OsvPackage> Packages, string Sha256);

/// <summary>
/// Reads OSV records (https://ossf.github.io/osv-schema/, PSCP-090). Raw advisories are untrusted: identifiers are checked
/// against the pattern the Finding Registry accepts, texts are cut, links must be https, and sizes are bounded.
/// </summary>
public static partial class OsvRecords
{
    public const int MaxDocumentBytes = 4 * 1024 * 1024;
    private const int MaxPackages = 5000;
    private const int MaxVersions = 20000;
    private const int MaxEvents = 200;

    public static (OsvRecord? Record, string? Error) Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxDocumentBytes)
        {
            return (null, $"Larger than {MaxDocumentBytes} bytes.");
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            StrictJson.Check(bytes, 32);
        }
        catch (JsonException)
        {
            return (null, "Not JSON.");
        }

        if (root is not JsonObject o)
        {
            return (null, "Not a JSON object.");
        }

        var id = Text(o, "id");
        if (id is null || id.Length > 100 || !Identifier().IsMatch(id))
        {
            return (null, "\"id\" is missing or not an identifier Aftory accepts.");
        }

        if (Time(o, "modified") is not { } modified)
        {
            return (null, $"{id}: \"modified\" is missing or not a time.");
        }

        var aliases = Strings(o["aliases"]).Where(a => a.Length is > 0 and <= 100 && a != id).Distinct(StringComparer.Ordinal).Take(50).ToList();
        var summary = Shorten(Text(o, "summary") ?? Text(o, "details"));

        string? vector = null;
        if (o["severity"] is JsonArray severities)
        {
            vector = severities.OfType<JsonObject>().Where(s => Text(s, "type") is "CVSS_V3").Select(s => Text(s, "score")).FirstOrDefault(v => v is { Length: <= 200 });
        }

        var score = Cvss.BaseScore(vector);
        var word = o["database_specific"] is JsonObject db ? Text(db, "severity")?.ToUpperInvariant() : null;
        var severity = word switch
        {
            "CRITICAL" => AdvisorySeverity.Critical,
            "HIGH" => AdvisorySeverity.High,
            "MODERATE" or "MEDIUM" => AdvisorySeverity.Medium,
            "LOW" => AdvisorySeverity.Low,
            _ => score is { } s ? Cvss.SeverityOf(s) : AdvisorySeverity.Unknown,
        };

        var url = o["references"] is JsonArray refs
            ? refs.OfType<JsonObject>().OrderBy(r => Text(r, "type") == "ADVISORY" ? 0 : 1).Select(r => Text(r, "url")).FirstOrDefault(SafeUrl)
            : null;
        url ??= $"https://osv.dev/vulnerability/{Uri.EscapeDataString(id)}";

        var packages = new List<OsvPackage>();
        if (o["affected"] is JsonArray affected)
        {
            if (affected.Count > MaxPackages)
            {
                return (null, $"{id}: more than {MaxPackages} affected packages.");
            }

            foreach (var a in affected.OfType<JsonObject>())
            {
                if (a["package"] is not JsonObject p || Text(p, "ecosystem") is not { Length: > 0 and <= 100 } ecosystemText || Text(p, "name") is not { Length: > 0 and <= 300 } name)
                {
                    continue; // An entry about a git repository or without a package names nothing Aftory can match.
                }

                // "Debian:11", "Alpine:v3.18" … carry a release after the colon; those ecosystems are not matched (docs/68 §3).
                var ecosystem = ecosystemText.Split(':')[0];
                var versions = Strings(a["versions"]).Where(v => v.Length is > 0 and <= 100).ToList();
                if (versions.Count > MaxVersions)
                {
                    return (null, $"{id}: more than {MaxVersions} versions for {name}.");
                }

                var ranges = new List<VersionRange>();
                foreach (var r in (a["ranges"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    var events = (r["events"] as JsonArray ?? []).OfType<JsonObject>()
                        .Select(e => e.Select(kv => (kv.Key, Value: kv.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null))
                            .FirstOrDefault(kv => kv.Key is "introduced" or "fixed" or "last_affected" or "limit" && kv.Value is { Length: > 0 and <= 200 }))
                        .Where(kv => kv.Key is not null)
                        .Select(kv => new RangeEvent(kv.Key, kv.Value!)).ToList();
                    if (events.Count > MaxEvents)
                    {
                        return (null, $"{id}: a range with more than {MaxEvents} events.");
                    }

                    if (Text(r, "type") is { } type && events.Count > 0)
                    {
                        ranges.Add(new VersionRange(type, events));
                    }
                }

                packages.Add(new OsvPackage(ecosystem, PackageUrl.NormalizeName(ecosystem, name), name, ranges, versions));
            }
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return (new OsvRecord(id, modified, Time(o, "published"), Time(o, "withdrawn"), aliases, summary, severity, vector, score, url, packages, sha), null);
    }

    /// <summary>The ranges as stored in the package index (OSV shape, only the fields used).</summary>
    public static string RangesJson(IReadOnlyList<VersionRange> ranges) =>
        new JsonArray([.. ranges.Select(r => (JsonNode)new JsonObject
        {
            ["type"] = r.Type,
            ["events"] = new JsonArray([.. r.Events.Select(e => (JsonNode)new JsonObject { [e.Kind] = e.Version })]),
        })]).ToJsonString();

    public static IReadOnlyList<VersionRange> ReadRanges(string json)
    {
        var list = new List<VersionRange>();
        foreach (var r in (JsonNode.Parse(json) as JsonArray ?? []).OfType<JsonObject>())
        {
            var events = (r["events"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(e => e.Select(kv => new RangeEvent(kv.Key, kv.Value!.GetValue<string>()))).ToList();
            list.Add(new VersionRange(Text(r, "type") ?? "", events));
        }

        return list;
    }

    /// <summary>
    /// The identifier a finding is recorded under: the record's single CVE alias when it has exactly one, so the same
    /// vulnerability from Dependency-Track or a scanner lands on the same identifier; otherwise the record's own id.
    /// The other names stay as aliases; nothing is merged (FR-030).
    /// </summary>
    public static (string Id, IReadOnlyList<string> Aliases) FindingIdentity(string id, IReadOnlyList<string> aliases)
    {
        if (id.StartsWith("CVE-", StringComparison.Ordinal))
        {
            return (id, aliases);
        }

        var cves = aliases.Where(a => Cve().IsMatch(a)).ToList();
        return cves.Count == 1 ? (cves[0], [id, .. aliases.Where(a => a != cves[0])]) : (id, aliases);
    }

    /// <summary>One line of at most 300 characters: advisory texts are shown, never trusted as more.</summary>
    internal static string? Shorten(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 300 ? line : line[..299] + "…";
    }

    private static bool SafeUrl(string? url) =>
        url is { Length: <= 500 } && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0;

    private static string? Text(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    private static DateTimeOffset? Time(JsonObject o, string name)
    {
        return Text(o, name) is { } text ? ParseListedTime(text) : null;
    }

    private static List<string> Strings(JsonNode? node) =>
        node is JsonArray a ? [.. a.Select(e => e is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : null).OfType<string>()] : [];

    [GeneratedRegex(@"^(CVE-[0-9]{4}-[0-9]{4,}|GHSA(-[23456789cfghjmpqrvwx]{4}){3}|[A-Z][A-Z0-9]*-[A-Za-z0-9._:-]+)$")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"^CVE-[0-9]{4}-[0-9]{4,}$")]
    private static partial Regex Cve();

    [GeneratedRegex(@"T\d{2}:\d{2}:\d{2}\.(\d+)")]
    private static partial Regex Fraction();

    /// <summary>
    /// An OSV time (RFC 3339, often with nanoseconds). PostgreSQL keeps microseconds, so the time is cut to them here and a
    /// stored time compares equal to the same time read again from a record or from modified_id.csv.
    /// </summary>
    public static DateTimeOffset? ParseListedTime(string text)
    {
        var match = Fraction().Match(text);
        if (match.Success && match.Groups[1].Length > 6)
        {
            text = text.Remove(match.Groups[1].Index + 6, match.Groups[1].Length - 6);
        }

        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t))
        {
            return null;
        }

        var utc = t.ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % 10));
    }
}
