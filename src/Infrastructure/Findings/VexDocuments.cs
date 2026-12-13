// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Findings;

namespace Aftory.Infrastructure.Findings;

/// <summary>A problem with a VEX document as a whole, by where in the document it is.</summary>
public sealed record VexIssue(string Path, string Message);

/// <summary>
/// One statement of a VEX document as read: the vulnerability, the status as the document wrote it, and the outcome
/// Aftory maps it to. <see cref="Problem"/> is set when the statement cannot be used; the rest of the document still can.
/// </summary>
public sealed record VexStatement(int Index, string? VulnerabilityId, string? Status, AssessmentOutcome? Outcome, string? Justification,
    string? Detail, IReadOnlyList<string> Products, string? Problem);

public sealed record VexDocument(VexFormat Format, string? DocumentId, string? Author, DateTimeOffset? IssuedAt, IReadOnlyList<VexStatement> Statements);

/// <summary>One approved assessment as it goes into an exported VEX document.</summary>
public sealed record VexExportStatement(string VulnerabilityId, AssessmentOutcome Outcome, string Reason, IReadOnlyList<string> EvidenceRefs,
    DateTimeOffset ApprovedAt);

/// <summary>What an exported document is about: one release of one product, issued by one organisation.</summary>
public sealed record VexExportSubject(string Author, string ProductExternalId, string ProductName, string ReleaseExternalId,
    DateTimeOffset ReleaseRegisteredAt);

/// <summary>
/// Reads and writes VEX documents (PSCP-061, FR-035): OpenVEX 0.2.0 and the vulnerabilities section of CycloneDX 1.4 to 1.7.
/// Reading is strict about the document and lenient per statement: a statement Aftory cannot use is reported and
/// skipped. Writing is deterministic: the same approved assessments give the same bytes.
/// </summary>
public static class VexDocuments
{
    public const int MaxStatements = 10_000;
    public const string OpenVexContext = "https://openvex.dev/ns/v0.2.0";
    public const string OpenVexMediaType = "application/json";
    public const string CycloneDxMediaType = "application/vnd.cyclonedx+json";

    private const int MaxText = 2000;

    public static (VexDocument? Document, IReadOnlyList<VexIssue> Issues) Read(ReadOnlySpan<byte> document)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(document.ToArray(), new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException)
        {
            return (null, [new("$", "Not JSON. Upload an OpenVEX or CycloneDX VEX document.")]);
        }

        using (json)
        {
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, [new("$", "Not an object: this is not a VEX document.")]);
            }

            if (Text(root, "@context") is { } context)
            {
                return context.StartsWith("https://openvex.dev/ns", StringComparison.Ordinal)
                    ? ReadOpenVex(root)
                    : (null, [new("$.@context", "Unknown context: expected https://openvex.dev/ns/v0.2.0.")]);
            }

            if (Text(root, "bomFormat") == "CycloneDX")
            {
                return ReadCycloneDx(root);
            }

            return (null, [new("$", "Neither OpenVEX (@context https://openvex.dev/ns/…) nor CycloneDX (bomFormat CycloneDX).")]);
        }
    }

    private static (VexDocument?, IReadOnlyList<VexIssue>) ReadOpenVex(JsonElement root)
    {
        if (!root.TryGetProperty("statements", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return (null, [new("$.statements", "Missing: an OpenVEX document needs a statements array.")]);
        }

        if (list.GetArrayLength() is 0 or > MaxStatements)
        {
            return (null, [new("$.statements", $"Expected 1 to {MaxStatements} statements.")]);
        }

        var statements = new List<VexStatement>();
        var index = 0;
        foreach (var s in list.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object)
            {
                statements.Add(new(index++, null, null, null, null, null, [], "Not an object."));
                continue;
            }

            // OpenVEX 0.0.x wrote the vulnerability as a string; 0.2.0 writes { name, aliases }.
            var vulnerability = s.TryGetProperty("vulnerability", out var v)
                ? v.ValueKind == JsonValueKind.String ? v.GetString() : Text(v, "name")
                : null;
            var status = Text(s, "status");
            var products = new List<string>();
            if (s.TryGetProperty("products", out var ps) && ps.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in ps.EnumerateArray())
                {
                    if ((p.ValueKind == JsonValueKind.String ? p.GetString() : Text(p, "@id")) is { Length: > 0 } id)
                    {
                        products.Add(Cut(id, 500));
                    }
                }
            }

            var outcome = status switch
            {
                "not_affected" => AssessmentOutcome.NotAffected,
                "affected" => AssessmentOutcome.Affected,
                "fixed" => AssessmentOutcome.Fixed,
                "under_investigation" => AssessmentOutcome.Unknown,
                _ => (AssessmentOutcome?)null,
            };
            var detail = Join(Text(s, "impact_statement"), Text(s, "action_statement"), Text(s, "status_notes"));
            statements.Add(new(index++, vulnerability?.Trim(), status, outcome, Text(s, "justification"), detail, products,
                Problem(vulnerability, status, outcome, "not_affected, affected, fixed or under_investigation")));
        }

        return (new VexDocument(VexFormat.Openvex, Clip(Text(root, "@id"), 300), Clip(Text(root, "author"), 300), Time(root, "timestamp"), statements), []);
    }

    private static (VexDocument?, IReadOnlyList<VexIssue>) ReadCycloneDx(JsonElement root)
    {
        if (Text(root, "specVersion") is not ("1.4" or "1.5" or "1.6" or "1.7"))
        {
            return (null, [new("$.specVersion", "CycloneDX 1.4 to 1.7 carries VEX in vulnerabilities[].analysis.")]);
        }

        if (!root.TryGetProperty("vulnerabilities", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return (null, [new("$.vulnerabilities", "Missing: a CycloneDX VEX document needs a vulnerabilities array.")]);
        }

        if (list.GetArrayLength() is 0 or > MaxStatements)
        {
            return (null, [new("$.vulnerabilities", $"Expected 1 to {MaxStatements} vulnerabilities.")]);
        }

        var statements = new List<VexStatement>();
        var index = 0;
        foreach (var s in list.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object)
            {
                statements.Add(new(index++, null, null, null, null, null, [], "Not an object."));
                continue;
            }

            var id = Text(s, "id");
            var analysis = s.TryGetProperty("analysis", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
            var state = analysis.ValueKind == JsonValueKind.Object ? Text(analysis, "state") : null;
            var outcome = state switch
            {
                "not_affected" or "false_positive" => AssessmentOutcome.NotAffected,
                "exploitable" => AssessmentOutcome.Affected,
                "resolved" or "resolved_with_pedigree" => AssessmentOutcome.Fixed,
                "in_triage" => AssessmentOutcome.Unknown,
                _ => (AssessmentOutcome?)null,
            };
            var products = new List<string>();
            if (s.TryGetProperty("affects", out var affects) && affects.ValueKind == JsonValueKind.Array)
            {
                foreach (var target in affects.EnumerateArray())
                {
                    if (Text(target, "ref") is { Length: > 0 } reference)
                    {
                        products.Add(Cut(reference, 500));
                    }
                }
            }

            string? responses = null;
            if (analysis.ValueKind == JsonValueKind.Object && analysis.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.Array)
            {
                responses = string.Join(", ", r.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
            }

            var detail = analysis.ValueKind == JsonValueKind.Object
                ? Join(Text(analysis, "detail"), responses is { Length: > 0 } ? $"Response: {responses}" : null)
                : null;
            statements.Add(new(index++, id?.Trim(), state, outcome,
                analysis.ValueKind == JsonValueKind.Object ? Text(analysis, "justification") : null, detail, products,
                analysis.ValueKind != JsonValueKind.Object
                    ? "No analysis: a CycloneDX vulnerability without analysis.state is not a VEX statement."
                    : Problem(id, state, outcome, "not_affected, false_positive, exploitable, resolved, resolved_with_pedigree or in_triage")));
        }

        string? author = null;
        string? issued = null;
        if (root.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object)
        {
            issued = Text(metadata, "timestamp");
            if (metadata.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array)
            {
                author = authors.EnumerateArray().Select(x => Text(x, "name")).FirstOrDefault(x => x is { Length: > 0 });
            }

            author ??= metadata.TryGetProperty("manufacturer", out var m) ? Text(m, "name") : null;
            author ??= metadata.TryGetProperty("supplier", out var sup) ? Text(sup, "name") : null;
        }

        return (new VexDocument(VexFormat.Cyclonedx, Clip(Text(root, "serialNumber"), 300), Clip(author, 300), Parse(issued), statements), []);
    }

    private static string? Problem(string? vulnerability, string? status, AssessmentOutcome? outcome, string expected)
    {
        if (vulnerability is null || !ReleaseAssessments.IsVulnerabilityId(vulnerability.Trim()))
        {
            return "Expected a vulnerability identifier such as CVE-2026-1234 or GHSA-xxxx-xxxx-xxxx.";
        }

        return outcome is null ? $"Unknown status \"{Clip(status, 50)}\": expected {expected}." : null;
    }

    /// <summary>OpenVEX 0.2.0 for the approved assessments of one release.</summary>
    public static byte[] WriteOpenVex(VexExportSubject subject, IReadOnlyList<VexExportStatement> statements)
    {
        var product = ProductRef(subject);
        var issued = statements.Count == 0 ? subject.ReleaseRegisteredAt : statements.Max(s => s.ApprovedAt);
        var body = Write(w =>
        {
            w.WriteStartArray("statements");
            foreach (var s in statements)
            {
                w.WriteStartObject();
                w.WriteStartObject("vulnerability");
                w.WriteString("name", s.VulnerabilityId);
                w.WriteEndObject();
                w.WriteString("timestamp", Stamp(s.ApprovedAt));
                w.WriteStartArray("products");
                w.WriteStartObject();
                w.WriteString("@id", product);
                w.WriteEndObject();
                w.WriteEndArray();
                var evidence = s.EvidenceRefs.Count == 0 ? null : $"Evidence: {string.Join("; ", s.EvidenceRefs)}";
                switch (s.Outcome)
                {
                    case AssessmentOutcome.NotAffected:
                        w.WriteString("status", "not_affected");
                        w.WriteString("impact_statement", s.Reason);
                        break;
                    case AssessmentOutcome.Affected:
                        w.WriteString("status", "affected");
                        w.WriteString("action_statement", s.Reason);
                        break;
                    default:
                        w.WriteString("status", s.Outcome == AssessmentOutcome.Fixed ? "fixed" : "under_investigation");
                        evidence = evidence is null ? s.Reason : $"{s.Reason}\n{evidence}";
                        break;
                }

                if (evidence is not null)
                {
                    w.WriteString("status_notes", evidence);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
        });

        return Write(w =>
        {
            w.WriteString("@context", OpenVexContext);
            w.WriteString("@id", $"urn:aftory:vex:{DigestId(product, body)}");
            w.WriteString("author", subject.Author);
            w.WriteString("timestamp", Stamp(issued));
            w.WriteNumber("version", 1);
            w.WriteString("tooling", "Aftory");
            using var parsed = JsonDocument.Parse(body);
            parsed.RootElement.GetProperty("statements").WriteTo(w.WithName("statements"));
        });
    }

    /// <summary>CycloneDX 1.6 VEX (vulnerabilities with analysis) for the approved assessments of one release.</summary>
    public static byte[] WriteCycloneDx(VexExportSubject subject, IReadOnlyList<VexExportStatement> statements)
    {
        var product = ProductRef(subject);
        var issued = statements.Count == 0 ? subject.ReleaseRegisteredAt : statements.Max(s => s.ApprovedAt);
        var body = Write(w =>
        {
            w.WriteStartArray("vulnerabilities");
            foreach (var s in statements)
            {
                w.WriteStartObject();
                w.WriteString("id", s.VulnerabilityId);
                w.WriteStartObject("analysis");
                w.WriteString("state", s.Outcome switch
                {
                    AssessmentOutcome.NotAffected => "not_affected",
                    AssessmentOutcome.Affected => "exploitable",
                    AssessmentOutcome.Fixed => "resolved",
                    _ => "in_triage",
                });
                w.WriteString("detail", s.EvidenceRefs.Count == 0 ? s.Reason : $"{s.Reason}\nEvidence: {string.Join("; ", s.EvidenceRefs)}");
                w.WriteString("lastUpdated", Stamp(s.ApprovedAt));
                w.WriteEndObject();
                w.WriteStartArray("affects");
                w.WriteStartObject();
                w.WriteString("ref", product);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();
        });

        return Write(w =>
        {
            w.WriteString("bomFormat", "CycloneDX");
            w.WriteString("specVersion", "1.6");
            w.WriteString("serialNumber", $"urn:uuid:{DigestId(product, body)}");
            w.WriteNumber("version", 1);
            w.WriteStartObject("metadata");
            w.WriteString("timestamp", Stamp(issued));
            w.WriteStartObject("tools");
            w.WriteStartArray("components");
            w.WriteStartObject();
            w.WriteString("type", "application");
            w.WriteString("name", "Aftory");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteStartArray("authors");
            w.WriteStartObject();
            w.WriteString("name", subject.Author);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteStartObject("component");
            w.WriteString("type", "application");
            w.WriteString("bom-ref", product);
            w.WriteString("name", subject.ProductName);
            w.WriteString("version", subject.ReleaseExternalId);
            w.WriteEndObject();
            w.WriteEndObject();
            using var parsed = JsonDocument.Parse(body);
            parsed.RootElement.GetProperty("vulnerabilities").WriteTo(w.WithName("vulnerabilities"));
        });
    }

    /// <summary>A package URL naming the release: pkg:generic/&lt;product id&gt;@&lt;release id&gt;.</summary>
    public static string ProductRef(VexExportSubject subject) =>
        $"pkg:generic/{Uri.EscapeDataString(subject.ProductExternalId)}@{Uri.EscapeDataString(subject.ReleaseExternalId)}";

    /// <summary>A UUID-shaped identifier from the content, so the same statements always give the same document id.</summary>
    private static string DigestId(string product, byte[] body)
    {
        var hash = SHA256.HashData([.. Encoding.UTF8.GetBytes(product), .. body]);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80); // version 8: custom
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80); // RFC 4122 variant
        var hex = Convert.ToHexStringLower(hash.AsSpan(0, 16));
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..32]}";
    }

    private static byte[] Write(Action<Utf8JsonWriter> properties)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            properties(w);
            w.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static Utf8JsonWriter WithName(this Utf8JsonWriter w, string name)
    {
        w.WritePropertyName(name);
        return w;
    }

    private static string Stamp(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTimeOffset? Time(JsonElement element, string name) => Parse(Text(element, name));

    private static DateTimeOffset? Parse(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUniversalTime() : null;

    private static string? Join(params string?[] parts)
    {
        var text = string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));
        return text.Length == 0 ? null : Clip(text, MaxText);
    }

    private static string? Clip(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
