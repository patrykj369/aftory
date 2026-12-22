// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Advisories;

namespace Aftory.Infrastructure.Advisories;

/// <summary>
/// Reads CVE records of the NVD JSON 2.0 feeds (docs/68 §1, §3a) into the shape the advisory cache keeps. Products are
/// taken from the vulnerable CPE names of the configurations. A configuration that also requires something else (an
/// operating system, an edition) gives conditional ranges: the SBOM cannot confirm the condition, so a person decides.
/// Untrusted input: texts are cut and counts are bounded as for OSV.
/// </summary>
public static class NvdRecords
{
    public const string Prefix = "NVD-";
    private const int MaxProducts = 5000;
    private const int MaxEntries = 20000;

    /// <summary>One item of a feed: the record and the CVE object alone, without the feed around it, which is stored as the original.</summary>
    public static (OsvRecord? Record, byte[] Document, string? Error) Parse(byte[] item)
    {
        ArgumentNullException.ThrowIfNull(item);
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(item, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            return (null, [], "Not JSON.");
        }

        using (json)
        {
            if (!json.RootElement.TryGetProperty("cve", out var cve) || cve.ValueKind != JsonValueKind.Object
                || Text(cve, "id") is not { } id || !Findings.ExploitDataFiles.IsCve(id))
            {
                return (null, [], "\"cve.id\" is missing or not a CVE identifier.");
            }

            if (Text(cve, "lastModified") is not { } text || OsvRecords.ParseListedTime(text) is not { } modified)
            {
                return (null, [], $"{id}: \"lastModified\" is missing or not a time.");
            }

            var products = new Dictionary<string, (List<VersionRange> Ranges, List<string> Versions)>(StringComparer.Ordinal);
            var entries = 0;
            foreach (var configuration in Array(cve, "configurations"))
            {
                var nodes = Array(configuration, "nodes").ToList();
                // "AND" joins the product with what it must run on; the SBOM does not say whether that holds.
                var joined = Text(configuration, "operator") == "AND" && nodes.Count > 1;
                foreach (var node in nodes)
                {
                    var conditional = joined || True(configuration, "negate") || True(node, "negate") || Text(node, "operator") == "AND";
                    foreach (var match in Array(node, "cpeMatch").Where(m => True(m, "vulnerable")))
                    {
                        if (Cpe.Parse(Text(match, "criteria")) is not { } cpe)
                        {
                            continue;
                        }

                        if (++entries > MaxEntries || products.Count > MaxProducts)
                        {
                            return (null, [], $"{id}: more than {MaxEntries} product versions.");
                        }

                        if (!products.TryGetValue(cpe.Product, out var product))
                        {
                            products[cpe.Product] = product = ([], []);
                        }

                        Add(product.Ranges, product.Versions, cpe, match, conditional || cpe.Qualified);
                    }
                }
            }

            var (score, vector) = Score(cve);
            var rejected = Text(cve, "vulnStatus") == "Rejected";
            var bytes = Encoding.UTF8.GetBytes(cve.GetRawText());
            return (new OsvRecord($"{Prefix}{id}", modified, Text(cve, "published") is { } p ? OsvRecords.ParseListedTime(p) : null, rejected ? modified : null, [id],
                OsvRecords.Shorten(Array(cve, "descriptions").Where(d => Text(d, "lang") == "en").Select(d => Text(d, "value")).FirstOrDefault()),
                score is { } s ? AdvisoryFacts.Band(s) ?? AdvisorySeverity.Unknown : AdvisorySeverity.Unknown, vector, score, $"https://nvd.nist.gov/vuln/detail/{id}",
                [.. products.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new OsvPackage(Cpe.Ecosystem, x.Key, x.Key, x.Value.Ranges, x.Value.Versions))],
                Convert.ToHexStringLower(SHA256.HashData(bytes))), bytes, null);
        }
    }

    private static void Add(List<VersionRange> ranges, List<string> versions, Cpe cpe, JsonElement match, bool conditional)
    {
        var type = conditional ? PackageVersions.CpeConditionalRange : PackageVersions.CpeRange;
        var events = new List<RangeEvent>();
        void Bound(string property, string kind)
        {
            if (Text(match, property) is { Length: <= 200 } v)
            {
                events.Add(new(kind, v));
            }
        }

        Bound("versionStartIncluding", "introduced");
        Bound("versionStartExcluding", "introduced_after");
        Bound("versionEndExcluding", "fixed");
        Bound("versionEndIncluding", "last_affected");
        if (events.Count > 0)
        {
            if (!events.Any(e => e.Kind is "introduced" or "introduced_after"))
            {
                events.Insert(0, new("introduced", "0"));
            }

            ranges.Add(new(type, events));
        }
        else if (cpe.Version is null)
        {
            if (!ranges.Any(r => r.Events.Count == 0))
            {
                ranges.Add(new(type, [])); // The product without any version: only a person can say what is meant.
            }
        }
        else if (conditional)
        {
            ranges.Add(new(type, [new("introduced", cpe.Version), new("last_affected", cpe.Version)]));
        }
        else if (!versions.Contains(cpe.Version))
        {
            versions.Add(cpe.Version);
        }
    }

    /// <summary>The CVSS v3 score, NVD's own before the submitter's; v4 only when there is no v3.</summary>
    private static (double? Score, string? Vector) Score(JsonElement cve)
    {
        if (!cve.TryGetProperty("metrics", out var metrics) || metrics.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        foreach (var version in new[] { "cvssMetricV31", "cvssMetricV30", "cvssMetricV40" })
        {
            foreach (var metric in Array(metrics, version).OrderBy(m => Text(m, "type") == "Primary" ? 0 : 1))
            {
                if (metric.TryGetProperty("cvssData", out var data) && data.ValueKind == JsonValueKind.Object
                    && data.TryGetProperty("baseScore", out var score) && score.ValueKind == JsonValueKind.Number && score.GetDouble() is >= 0 and <= 10 and var value)
                {
                    return (value, Text(data, "vectorString") is { Length: <= 200 } vector ? vector : null);
                }
            }
        }

        return (null, null);
    }

    internal static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object) : [];

    internal static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && !string.IsNullOrWhiteSpace(s)
            ? s.Trim() : null;

    private static bool True(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
