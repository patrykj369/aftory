// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Domain.Advisories;

namespace Aftory.Infrastructure.Advisories;

/// <summary>A monthly document of the Microsoft Security Updates API, as the list of updates names it.</summary>
public sealed record MsrcUpdate(string Id, DateTimeOffset InitialRelease, DateTimeOffset CurrentRelease);

/// <summary>
/// Reads the Microsoft Security Updates API, CVRF 3.0 as JSON (docs/68 §1, §3a). Microsoft names the CPE of each affected
/// product and the build that fixes it, not a version range, so products carry their fixed builds
/// (<see cref="AdvisoryRules.FixedBuilds"/>). One document holds a whole month; each CVE is kept as an extract of the
/// fields used here in a fixed order, so a change elsewhere in the document is not a new revision.
/// </summary>
public static partial class MsrcRecords
{
    public const string Prefix = "MSRC-";
    private const int KnownAffected = 3;
    private const int VendorFix = 2;
    private const int SeverityThreat = 3;
    private const int ExploitThreat = 1;

    public static IReadOnlyList<MsrcUpdate> ReadUpdates(byte[] document)
    {
        using var json = Parse(document);
        var list = new List<MsrcUpdate>();
        foreach (var u in NvdRecords.Array(json.RootElement, "value"))
        {
            if (NvdRecords.Text(u, "ID") is { } id && UpdateId().IsMatch(id)
                && NvdRecords.Text(u, "InitialReleaseDate") is { } a && OsvRecords.ParseListedTime(a) is { } initial
                && NvdRecords.Text(u, "CurrentReleaseDate") is { } b && OsvRecords.ParseListedTime(b) is { } current)
            {
                list.Add(new(id, initial, current));
            }
        }

        return list.Count > 0 ? list : throw new InvalidDataException("The list of updates names no document.");
    }

    private sealed record Affected(string Product, string Label, string? Line, string? FixedBuild);

    /// <summary>Every CVE of a monthly document with the extract to store. <paramref name="wanted"/> decides by CVE and products.</summary>
    public static IEnumerable<(OsvRecord Record, byte[] Document)> Read(byte[] document, Func<string, IEnumerable<string>, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        using var json = Parse(document);
        var root = json.RootElement;
        if (!root.TryGetProperty("ProductTree", out var tree) || !root.TryGetProperty("Vulnerability", out var vulnerabilities) || vulnerabilities.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Not a CVRF document: ProductTree or Vulnerability is missing.");
        }

        var released = root.TryGetProperty("DocumentTracking", out var tracking) && NvdRecords.Text(tracking, "CurrentReleaseDate") is { } r ? OsvRecords.ParseListedTime(r) : null;
        var products = new Dictionary<string, (Cpe Cpe, string Label)>(StringComparer.Ordinal);
        foreach (var p in NvdRecords.Array(tree, "FullProductName"))
        {
            if (NvdRecords.Text(p, "ProductID") is { } id && Cpe.Parse(NvdRecords.Text(p, "CPE")) is { } cpe)
            {
                products[id] = (cpe, NvdRecords.Text(p, "Value") ?? cpe.Product);
            }
        }

        foreach (var v in NvdRecords.Array(root, "Vulnerability"))
        {
            if (NvdRecords.Text(v, "CVE") is not { } cve || !Findings.ExploitDataFiles.IsCve(cve))
            {
                continue;
            }

            var affectedIds = NvdRecords.Array(v, "ProductStatuses").Where(s => Number(s, "Type") == KnownAffected).SelectMany(s => Ids(s)).ToHashSet(StringComparer.Ordinal);
            if (!wanted(cve, affectedIds.Where(products.ContainsKey).Select(id => products[id].Cpe.Product)))
            {
                continue;
            }

            yield return One(v, cve, affectedIds, products, released);
        }
    }

    private static (OsvRecord Record, byte[] Document) One(JsonElement v, string cve, HashSet<string> affectedIds, Dictionary<string, (Cpe Cpe, string Label)> products,
        DateTimeOffset? released)
    {
        var builds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var fix in NvdRecords.Array(v, "Remediations").Where(x => Number(x, "Type") == VendorFix))
        {
            if (NvdRecords.Text(fix, "FixedBuild") is { Length: <= 100 } build)
            {
                foreach (var id in Ids(fix))
                {
                    (builds.TryGetValue(id, out var set) ? set : builds[id] = new(StringComparer.Ordinal)).Add(build);
                }
            }
        }

        var affected = affectedIds.Where(products.ContainsKey)
            .SelectMany(id => (builds.TryGetValue(id, out var set) ? set.Cast<string?>() : [null])
                .Select(b => new Affected(products[id].Cpe.Product, products[id].Label, products[id].Cpe.Version, b)))
            .Distinct().OrderBy(a => a.Product, StringComparer.Ordinal).ThenBy(a => a.Label, StringComparer.Ordinal).ThenBy(a => a.FixedBuild, StringComparer.Ordinal).ToList();

        var best = NvdRecords.Array(v, "CVSSScoreSets")
            .Select(s => (Score: s.TryGetProperty("BaseScore", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetDouble() : -1, Vector: NvdRecords.Text(s, "Vector")))
            .Where(s => s.Score is >= 0 and <= 10).OrderByDescending(s => s.Score).ThenBy(s => s.Vector, StringComparer.Ordinal).FirstOrDefault((-1, null));
        double? score = best.Score >= 0 ? best.Score : null;
        var rating = NvdRecords.Array(v, "Threats").Where(t => Number(t, "Type") == SeverityThreat).Select(Description).OfType<string>()
            .OrderBy(w => Rating(w)).FirstOrDefault();
        var exploit = NvdRecords.Array(v, "Threats").Where(t => Number(t, "Type") == ExploitThreat).Select(Description).FirstOrDefault(d => d is not null);
        var revisions = NvdRecords.Array(v, "RevisionHistory")
            .Select(h => (Number: NvdRecords.Text(h, "Number") ?? "", Date: NvdRecords.Text(h, "Date") is { } d ? OsvRecords.ParseListedTime(d) : null))
            .Where(h => h.Date is not null).OrderBy(h => h.Date).ThenBy(h => h.Number, StringComparer.Ordinal).ToList();
        var modified = revisions.Count > 0 ? revisions[^1].Date!.Value : released ?? throw new InvalidDataException($"{cve}: no revision and no release date.");
        var title = v.TryGetProperty("Title", out var t) ? NvdRecords.Text(t, "Value") : null;
        var url = $"https://msrc.microsoft.com/update-guide/vulnerability/{cve}";

        var extract = new JsonObject
        {
            ["extractOf"] = "Microsoft Security Updates API, CVRF 3.0",
            ["cve"] = cve,
            ["title"] = title,
            ["url"] = url,
            ["severity"] = rating,
            ["exploitability"] = exploit,
            ["cvss"] = score is null ? null : new JsonObject { ["baseScore"] = score, ["vector"] = best.Vector },
            ["revisions"] = new JsonArray([.. revisions.Select(h => (JsonNode)new JsonObject { ["number"] = h.Number, ["date"] = h.Date!.Value.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) })]),
            ["affected"] = new JsonArray([.. affected.Select(a => (JsonNode)new JsonObject { ["product"] = a.Product, ["name"] = a.Label, ["version"] = a.Line, ["fixedBuild"] = a.FixedBuild })]),
        };
        var bytes = Encoding.UTF8.GetBytes(extract.ToJsonString());
        var severity = (score is { } s ? AdvisoryFacts.Band(s) : null) ?? Rating(rating);
        return (new OsvRecord($"{Prefix}{cve}", modified, revisions.Count > 0 ? revisions[0].Date : null, null, [cve], OsvRecords.Shorten(title), severity,
            best.Vector is { Length: <= 200 } ? best.Vector : null, score, url,
            [.. affected.GroupBy(a => a.Product).Select(g => new OsvPackage(Cpe.Ecosystem, g.Key, g.Key, Ranges([.. g]), []))],
            Convert.ToHexStringLower(SHA256.HashData(bytes))), bytes);
    }

    /// <summary>
    /// The fixed builds of one product. Lines Microsoft lists only for some platforms ("installed on Windows", "on Windows
    /// Server 2016", "for ARM64-based Systems") are conditional, unless Linux, macOS and Windows are all listed with the build.
    /// </summary>
    private static List<VersionRange> Ranges(List<Affected> rows)
    {
        var plain = new List<RangeEvent>();
        var conditional = new List<RangeEvent>();
        foreach (var group in rows.GroupBy(r => (r.FixedBuild, r.Line)))
        {
            var platforms = group.Select(r => Platform().Match(r.Label) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null).ToList();
            var everywhere = platforms.Contains("windows") && platforms.Contains("linux") && platforms.Any(p => p is "macos" or "macoc" or "mac os");
            var some = group.All(r => Limited().IsMatch(r.Label)) && !everywhere;
            var target = some ? conditional : plain;
            if (group.Key.FixedBuild is { } build && PackageVersions.Numbers(build) is { Length: >= 2 })
            {
                target.Add(new("fixed", build));
            }
            else if (group.Key.Line is { } line && PackageVersions.Numbers(line) is { Length: >= 2 } numbers)
            {
                // Affected and no build that fixes it: versions of that line wait for a person.
                target.Add(new("affected", string.Join('.', numbers.Take(2))));
            }
            else if (!plain.Contains(new("unknown", "")))
            {
                plain.Add(new("unknown", ""));
            }
        }

        var ranges = new List<VersionRange>();
        // A row that names neither a build nor a version says nothing that could be compared.
        if (plain.Remove(new RangeEvent("unknown", "")) && plain.Count == 0 && conditional.Count == 0)
        {
            ranges.Add(new(PackageVersions.FixedBuildsRange, []));
        }

        if (plain.Count > 0)
        {
            ranges.Add(new(PackageVersions.FixedBuildsRange, [.. plain.Distinct()]));
        }

        if (conditional.Count > 0)
        {
            ranges.Add(new(PackageVersions.FixedBuildsConditionalRange, [.. conditional.Distinct()]));
        }

        return ranges;
    }

    private static AdvisorySeverity Rating(string? word) => word switch
    {
        "Critical" => AdvisorySeverity.Critical,
        "Important" => AdvisorySeverity.High,
        "Moderate" => AdvisorySeverity.Medium,
        "Low" => AdvisorySeverity.Low,
        _ => AdvisorySeverity.Unknown,
    };

    private static JsonDocument Parse(byte[] document)
    {
        try
        {
            return JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            throw new InvalidDataException("The answer is not JSON.");
        }
    }

    private static string? Description(JsonElement e) => e.TryGetProperty("Description", out var d) && NvdRecords.Text(d, "Value") is { } s ? (s.Length <= 300 ? s : s[..300]) : null;

    private static int Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : -1;

    private static IEnumerable<string> Ids(JsonElement e) =>
        e.TryGetProperty("ProductID", out var ids) && ids.ValueKind == JsonValueKind.Array ? ids.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!) : [];

    [GeneratedRegex("^[A-Za-z0-9]{3,4}-[A-Za-z0-9]{3,4}$")]
    private static partial Regex UpdateId();

    [GeneratedRegex(@" installed on (Windows|Linux|MacO[SC]|Mac OS)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Platform();

    [GeneratedRegex(@" (installed on|on Windows|on Linux|on Mac|for .*[Ss]ystems?|for Mac|for iOS|for Android)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Limited();
}
