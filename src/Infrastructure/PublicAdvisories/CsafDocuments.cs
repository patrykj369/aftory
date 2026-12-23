// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Aftory.Domain.Advisories;
using Aftory.Domain.Findings;
using Aftory.Domain.PublicAdvisories;
using NJsonSchema;

namespace Aftory.Infrastructure.PublicAdvisories;

public sealed record CsafPublisher(string Name, string Namespace, string BaseUrl, string? ContactDetails);

/// <summary>One version of the product as readers know it, with the outcome a person approved for it.</summary>
public sealed record CsafProduct(string Version, AssessmentOutcome Outcome);

public sealed record CsafRevision(int Number, DateTimeOffset At, string Summary);

/// <summary>Everything an advisory says. Nothing else reaches the document.</summary>
public sealed record CsafAdvisory(string TrackingId, int Year, string Language, CsafPublisher Publisher, string Title, string Description, string ProductExternalId,
    string ProductName, IReadOnlyList<CsafProduct> Products, string VulnerabilityId, IReadOnlyList<string> Aliases, string? CvssVector, string? SourceUrl,
    RemediationKind Remediation, string RemediationText, string? RemediationUrl, IReadOnlyList<CsafRevision> Revisions);

/// <summary>
/// Writes a CSAF 2.0 security advisory (PSCP-100, profile 4 of the OASIS standard, docs/82 §4). Writing is deterministic:
/// the same facts give the same bytes, so the document people sign can be worked out again before it is published. Keys
/// are sorted, as the standard recommends.
/// </summary>
public static partial class CsafDocuments
{
    private static readonly JsonWriterOptions Format = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    /// <summary>The file name the standard derives from the identifier (§5.1).</summary>
    public static string FileName(string trackingId) => NotInFileName().Replace(trackingId.ToLowerInvariant(), "_") + ".json";

    /// <summary>Where the document will be: a folder per year, which is also what a CSAF provider's directory needs (§7.1.11).</summary>
    public static string Address(string baseUrl, int year, string trackingId) =>
        $"{baseUrl}{year.ToString(CultureInfo.InvariantCulture)}/{FileName(trackingId)}";

    /// <summary>The title of a published document and the address of its page: the document's own address, as a page.</summary>
    public static (string Title, string PageUrl) TitleAndPage(string document)
    {
        var root = JsonNode.Parse(document)!["document"]!;
        var self = root["references"]!.AsArray().First(r => r!["category"]!.GetValue<string>() == "self")!["url"]!.GetValue<string>();
        return (root["title"]!.GetValue<string>(), $"{self[..^".json".Length]}.html");
    }

    /// <summary>
    /// A version name the standard does not take as one version (§6.1.31): a range, or words such as "before" and "all".
    /// </summary>
    public static bool NamesOneVersion(string version) => !RangeWords().IsMatch(version);

    public static byte[] Write(CsafAdvisory a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var pl = a.Language == "pl";
        var last = a.Revisions[^1];
        var document = new JsonObject
        {
            ["category"] = "csaf_security_advisory",
            ["csaf_version"] = "2.0",
            ["distribution"] = new JsonObject { ["tlp"] = new JsonObject { ["label"] = "WHITE", ["url"] = "https://www.first.org/tlp/v1/" } },
            ["lang"] = a.Language,
            ["publisher"] = new JsonObject { ["category"] = "vendor", ["name"] = a.Publisher.Name, ["namespace"] = a.Publisher.Namespace },
            ["references"] = new JsonArray(Reference("self", pl ? "Ten dokument" : "This document", Address(a.Publisher.BaseUrl, a.Year, a.TrackingId))),
            ["title"] = a.Title,
            ["tracking"] = new JsonObject
            {
                ["current_release_date"] = Stamp(last.At),
                ["generator"] = new JsonObject { ["date"] = Stamp(last.At), ["engine"] = new JsonObject { ["name"] = "Aftory" } },
                ["id"] = a.TrackingId,
                ["initial_release_date"] = Stamp(a.Revisions[0].At),
                ["revision_history"] = new JsonArray([.. a.Revisions.Select(r => (JsonNode)new JsonObject
                {
                    ["date"] = Stamp(r.At),
                    ["number"] = Number(r.Number),
                    ["summary"] = r.Summary,
                })]),
                ["status"] = "final",
                ["version"] = Number(last.Number),
            },
        };
        if (a.Publisher.ContactDetails is { Length: > 0 } contact)
        {
            document["publisher"]!["contact_details"] = contact;
        }

        var root = new JsonObject
        {
            ["document"] = document,
            ["product_tree"] = new JsonObject
            {
                ["branches"] = new JsonArray(Branch("vendor", a.Publisher.Name, new JsonArray(Branch("product_name", a.ProductName, new JsonArray(
                    [.. a.Products.Select(p => (JsonNode)new JsonObject
                    {
                        ["category"] = "product_version",
                        ["name"] = p.Version,
                        ["product"] = new JsonObject
                        {
                            ["name"] = $"{a.ProductName} {p.Version}",
                            ["product_id"] = ProductId(a, p),
                            ["product_identification_helper"] = new JsonObject
                            {
                                ["purl"] = $"pkg:generic/{Uri.EscapeDataString(a.ProductExternalId)}@{Uri.EscapeDataString(p.Version)}",
                            },
                        },
                    })]))))),
            },
            ["vulnerabilities"] = new JsonArray(Vulnerability(a, pl)),
        };

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, Format))
        {
            WriteSorted(writer, root);
        }

        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    private static JsonObject Vulnerability(CsafAdvisory a, bool pl)
    {
        var v = new JsonObject
        {
            ["notes"] = new JsonArray(new JsonObject
            {
                ["category"] = "description",
                ["text"] = a.Description.ReplaceLineEndings("\n"),
                ["title"] = pl ? "Opis" : "Description",
            }),
        };

        // One CVE is the vulnerability's name; more than one alias would make it a guess, so they are all listed as other ids.
        var known = a.Aliases.Prepend(a.VulnerabilityId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var cves = known.Where(k => Cve().IsMatch(k)).ToList();
        var cve = Cve().IsMatch(a.VulnerabilityId) ? a.VulnerabilityId : cves.Count == 1 ? cves[0] : null;
        if (cve is not null)
        {
            v["cve"] = cve;
        }

        var ids = known.Where(k => k != cve && !Cve().IsMatch(k)).ToList();
        if (ids.Count > 0)
        {
            v["ids"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject
            {
                ["system_name"] = id.StartsWith("GHSA-", StringComparison.OrdinalIgnoreCase) ? "GitHub Security Advisories" : a.Publisher.Name,
                ["text"] = id,
            })]);
        }

        string[] Of(AssessmentOutcome outcome) => [.. a.Products.Where(p => p.Outcome == outcome).Select(p => ProductId(a, p))];
        var (affected, open) = (Of(AssessmentOutcome.Affected), Of(AssessmentOutcome.Unknown));
        var status = new JsonObject();
        foreach (var (key, list) in new[] { ("known_affected", affected), ("fixed", Of(AssessmentOutcome.Fixed)),
            ("known_not_affected", Of(AssessmentOutcome.NotAffected)), ("under_investigation", open) })
        {
            if (list.Length > 0)
            {
                status[key] = Strings(list);
            }
        }

        v["product_status"] = status;
        var remediations = new JsonArray();
        if (affected.Length > 0)
        {
            var action = new JsonObject { ["category"] = Category(a.Remediation), ["details"] = a.RemediationText.ReplaceLineEndings("\n"), ["product_ids"] = Strings(affected) };
            if (a.RemediationUrl is { } url)
            {
                action["url"] = url;
            }

            remediations.Add(action);
        }

        if (open.Length > 0)
        {
            remediations.Add(new JsonObject
            {
                ["category"] = "none_available",
                ["details"] = pl ? "Ocena tych wersji trwa." : "The assessment of these versions is under way.",
                ["product_ids"] = Strings(open),
            });
        }

        if (remediations.Count > 0)
        {
            v["remediations"] = remediations;
        }

        // A score belongs to versions that have the problem; a fixed version has none (§6.2.x).
        string[] scored = [.. affected, .. open];
        if (scored.Length > 0 && Cvss.BaseScore(a.CvssVector) is { } score)
        {
            v["scores"] = new JsonArray(new JsonObject
            {
                ["cvss_v3"] = new JsonObject
                {
                    ["baseScore"] = score,
                    ["baseSeverity"] = score == 0 ? "NONE" : Cvss.SeverityOf(score).ToString().ToUpperInvariant(),
                    ["vectorString"] = a.CvssVector,
                    ["version"] = a.CvssVector!.StartsWith("CVSS:3.0/", StringComparison.Ordinal) ? "3.0" : "3.1",
                },
                ["products"] = Strings(scored),
            });
        }

        if (a.SourceUrl is { } source)
        {
            v["references"] = new JsonArray(Reference("external", pl ? "Źródło opisu podatności" : "Source of the vulnerability description", source));
        }

        return v;
    }

    /// <summary>The wire name of a remediation, the same in the API and in the document.</summary>
    public static string Category(RemediationKind kind) => kind switch
    {
        RemediationKind.VendorFix => "vendor_fix",
        RemediationKind.Mitigation => "mitigation",
        RemediationKind.Workaround => "workaround",
        RemediationKind.NoFixPlanned => "no_fix_planned",
        _ => "none_available",
    };

    private static JsonObject Branch(string category, string name, JsonArray branches) =>
        new() { ["branches"] = branches, ["category"] = category, ["name"] = name };

    private static JsonObject Reference(string category, string summary, string url) => new() { ["category"] = category, ["summary"] = summary, ["url"] = url };

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v)!)]);

    private static string ProductId(CsafAdvisory a, CsafProduct p) => $"{a.ProductExternalId}@{p.Version}";

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static void WriteSorted(Utf8JsonWriter writer, JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                writer.WriteStartObject();
                foreach (var (key, value) in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(key);
                    WriteSorted(writer, value);
                }

                writer.WriteEndObject();
                break;
            case JsonArray list:
                writer.WriteStartArray();
                foreach (var item in list)
                {
                    WriteSorted(writer, item);
                }

                writer.WriteEndArray();
                break;
            case null:
                writer.WriteNullValue();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }

    [GeneratedRegex(@"[^+\-a-z0-9]+")]
    private static partial Regex NotInFileName();

    [GeneratedRegex(@"^CVE-[0-9]{4}-[0-9]{4,}$")]
    private static partial Regex Cve();

    [GeneratedRegex(@"[<>]|=|^vers:|\b(?:after|all|before|earlier|later|prior|versions)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RangeWords();
}

/// <summary>
/// Checks a document against the official CSAF 2.0 schema (contracts/schemas/vendor/csaf), offline. The schema refers to
/// the CVSS schemas by their public addresses; they are put into it from the local copies, so nothing is fetched.
/// </summary>
public sealed class CsafSchema(string? directory = null)
{
    private readonly Lazy<Task<JsonSchema>> _schema = new(() => LoadAsync(directory ?? Path.Combine(AppContext.BaseDirectory, "schemas", "csaf", "2.0")));

    public async Task<IReadOnlyList<string>> ProblemsAsync(byte[] document, CancellationToken ct)
    {
        var schema = await _schema.Value.WaitAsync(ct);
        return [.. schema.Validate(Encoding.UTF8.GetString(document)).Select(e => $"{e.Path}: {e.Kind}").Distinct().Take(10)];
    }

    private static async Task<JsonSchema> LoadAsync(string directory)
    {
        var root = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "csaf_json_schema.json")))!.AsObject();
        // The library reads draft 7; the parts used here mean the same there.
        root.Remove("$schema");
        root.Remove("$id");
        var definitions = root["$defs"]!.DeepClone().AsObject();
        root.Remove("$defs");
        Redirect(root, "#/$defs/", "#/definitions/");
        Redirect(definitions, "#/$defs/", "#/definitions/");
        foreach (var version in new[] { "2.0", "3.0", "3.1" })
        {
            var cvss = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(directory, $"cvss-v{version}.json")))!.AsObject();
            var prefix = $"cvss{version.Replace(".", "", StringComparison.Ordinal)}_";
            foreach (var key in new[] { "$schema", "$id", "license" })
            {
                cvss.Remove(key);
            }

            Redirect(cvss, "#/definitions/", "#/definitions/" + prefix);
            foreach (var (name, type) in cvss["definitions"]!.AsObject())
            {
                definitions[prefix + name] = type!.DeepClone();
            }

            cvss.Remove("definitions");
            definitions[prefix + "root"] = cvss;
            Redirect(root, $"https://www.first.org/cvss/cvss-v{version}.json", $"#/definitions/{prefix}root");
        }

        root["definitions"] = definitions;
        return await JsonSchema.FromJsonAsync(root.ToJsonString());
    }

    private static void Redirect(JsonNode? node, string from, string to)
    {
        if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                Redirect(item, from, to);
            }
        }
        else if (node is JsonObject o)
        {
            if (o["$ref"] is JsonValue reference && reference.TryGetValue<string>(out var target) && target.StartsWith(from, StringComparison.Ordinal))
            {
                o["$ref"] = to + target[from.Length..];
            }

            foreach (var (_, child) in o)
            {
                Redirect(child, from, to);
            }
        }
    }
}
