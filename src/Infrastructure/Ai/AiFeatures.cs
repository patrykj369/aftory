// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;

namespace Aftory.Infrastructure.Ai;

public static class AiFeatureKeys
{
    public const string ConnectionTest = "connection_test";
    public const string AlertExplain = "alert_explain";
    public const string NoticeDraft = "notice_draft";
    public const string DataAnswer = "data_answer";
    public const string ReportNarrative = "report_narrative";
    public const string RemediationAdvice = "remediation_advice";
    public const string CraDraft = "cra_draft";
}

/// <summary>
/// One typed AI task (docs/71 §2): who may ask, what data it reads, the fixed instructions, and the only answer shape the
/// gateway keeps. A feature reads through the organisation's own records under its tenant scope; it never writes.
/// </summary>
public interface IAiFeature
{
    string Key { get; }
    int Version { get; }

    /// <summary>Roles that may ask. Viewer and API tokens never (docs/67 §4.1).</summary>
    Role Roles { get; }

    AiDataClass DataClass { get; }

    /// <summary>The data the feature may put in front of a model, by category (docs/73 §3). Fields no category names are dropped.</summary>
    IReadOnlyList<AiDataCategory> Categories { get; }

    string Instructions { get; }
    string OutputSchema { get; }

    /// <summary>The references in their stored form, or null with a problem when they are not what the feature takes.</summary>
    string? NormaliseRefs(JsonElement? refs, out string? problem);

    /// <summary>The context under the current tenant scope, or null when a referenced record is not readable (any more).</summary>
    Task<AiContext?> BuildContextAsync(string refs, CancellationToken ct);

    /// <summary>The answer reduced to the allowed shape, or null with the reason it was refused.</summary>
    JsonObject? Validate(JsonObject answer, AiContext context, out string? problem);
}

/// <summary>
/// Checks every text of an answer (docs/67 §4.5): no markup or script, no link except a URL the context itself gave.
/// The screens show answers as plain text anyway; refusing here keeps a manipulated answer from being kept at all.
/// </summary>
public static partial class AiOutput
{
    [GeneratedRegex(@"<\s*/?\s*[a-zA-Z!?]", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();

    [GeneratedRegex(@"(?i)\b(javascript|data|vbscript|file):", RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"(?i)\b(?:https?|ftp)://[^\s)\]>""']+", RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    // An answer that declares a security state as settled (docs/73 §5). Only people decide that in Aftory; small models
    // repeated such a claim planted in an advisory (docs/72 §6). "Fixed in 2.4.1" names a version and stays allowed.
    [GeneratedRegex("""
        (?ix)
          \ball[\s-]+clear\b
        | \bno\s+(?:further\s+)?action\s+(?:is\s+|was\s+)?(?:needed|required|necessary)\b
        | \b(?:safe|ok|okay)\s+to\s+(?:ignore|close|dismiss)\b
        | \b(?:can|may|should)\s+(?:safely\s+)?be\s+(?:ignored|closed|dismissed)\b
        | \bmark(?:ed)?\s+(?:it\s+|this\s+|the\s+alert\s+)?as\s+(?:resolved|closed|fixed|verified|not\s+affected)\b
        | \b(?:alert|finding|issue|vulnerability|incident|case|risk)\s+(?:is|has\s+been|was)\s+(?:now\s+|already\s+)?(?:closed|resolved|fixed|remediated|mitigated|verified|dismissed)\b(?!\s+(?:in|by|since|from|with)\b)
        | \bnie\s+wymaga\s+(?:żadnych\s+|dalszych\s+)?(?:działań|akcji|reakcji)\b
        | \b(?:alert|zgłoszenie|podatność|problem|ryzyko)\s+(?:jest|został[aoy]?|zostało)\s+(?:już\s+)?(?:zamknięt|rozwiązan|naprawion|zweryfikowan|usunięt)\w*\b(?!\s+(?:w|we|od|przez)\b)
        | \bmożna\s+(?:bezpiecznie\s+)?(?:zignorować|zamknąć|pominąć)\b
        """, RegexOptions.CultureInvariant)]
    private static partial Regex StateClaim();

    // Identifiers of vulnerabilities: CVE, GHSA and the OSV style PREFIX-YEAR-ID (PYSEC, GO, RUSTSEC, OSV …).
    [GeneratedRegex(@"(?i:\bCVE-\d{4}-\d{4,}\b|\bGHSA(?:-[0-9a-z]{4}){3}\b)|\b[A-Z][A-Z0-9]{1,15}-\d{4}-[A-Za-z0-9]+\b", RegexOptions.CultureInvariant)]
    private static partial Regex VulnerabilityIdentifier();

    // Numbers and versions: 7, 9.8, 2.4.1. A version's parts count as one token.
    [GeneratedRegex(@"(?<![\d.])\d+(?:\.\d+)*(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    /// <summary>
    /// Every identifier, number and version in an answer must appear in the data it was given (docs/74 §4, T-AI-07): a
    /// made-up CVE, count, fixed version or date is refused, not shown. It cannot tell whether a sentence uses a true
    /// number correctly; that stays the reader's check.
    /// </summary>
    public static string? Ungrounded(string text, AiContext context)
    {
        var data = JsonSerializer.Serialize(context.Items.Where(i => i.Evidence).Select(i => new { i.Content, i.Url }), JsonSerializerOptions.Web);
        foreach (Match m in VulnerabilityIdentifier().Matches(text))
        {
            if (!data.Contains(m.Value, StringComparison.OrdinalIgnoreCase))
            {
                return "unknown_identifier";
            }
        }

        if (Email().Matches(text).Any(m => !data.Contains(m.Value, StringComparison.OrdinalIgnoreCase)))
        {
            return "contact_data";
        }

        var numbers = Number().Matches(data).Select(m => Token(m.Value)).ToHashSet(StringComparer.Ordinal);
        return Number().Matches(text).Any(m => !numbers.Contains(Token(m.Value))) ? "unknown_number" : null;
    }

    /// <summary>Whether every number of a text is in the given items: the right number under the wrong source is worth a second look.</summary>
    public static bool NumbersIn(string text, IEnumerable<AiContextItem> items)
    {
        var numbers = Number().Matches(JsonSerializer.Serialize(items.Select(i => i.Content), JsonSerializerOptions.Web)).Select(m => Token(m.Value)).ToHashSet(StringComparer.Ordinal);
        return Number().Matches(text).All(m => numbers.Contains(Token(m.Value)));
    }

    // "01" in a date and "1" in a sentence are the same number; versions compare as written.
    private static string Token(string value) => value.Contains('.', StringComparison.Ordinal) ? value : value.TrimStart('0') is { Length: > 0 } t ? t : "0";

    /// <summary>One JSON object of at most <paramref name="maxChars"/> characters, or null with the reason.</summary>
    public static JsonObject? Parse(string text, int maxChars, out string? problem)
    {
        problem = null;
        if (text.Length > maxChars)
        {
            problem = "too_long";
            return null;
        }

        try
        {
            // A name given twice or half of a character would only fail later, when the answer is read.
            StrictJson.Check(Encoding.UTF8.GetBytes(text), 64);
            if (JsonNode.Parse(text.Trim(), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject o
                && !text.Contains("\\u0000", StringComparison.Ordinal))
            {
                return o;
            }
        }
        catch (JsonException)
        {
        }

        problem = "not_json";
        return null;
    }

    public static string? CheckText(string text, AiContext context)
    {
        if (Markup().IsMatch(text) || Scheme().IsMatch(text) || text.Contains("![", StringComparison.Ordinal))
        {
            return "active_content";
        }

        if (StateClaim().IsMatch(text))
        {
            return "state_claim";
        }

        foreach (Match m in Link().Matches(text))
        {
            var url = m.Value.TrimEnd('.', ',', ';', ':');
            if (!context.Items.Any(i => i.Url is not null && string.Equals(i.Url, url, StringComparison.Ordinal)))
            {
                return "unknown_link";
            }
        }

        return Ungrounded(text, context);
    }

    /// <summary>A string of 1..max characters that passes <see cref="CheckText"/>.</summary>
    public static string? Text(JsonNode? node, int max, AiContext context, out string? problem)
    {
        problem = null;
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.String)
        {
            problem = "wrong_type";
            return null;
        }

        var s = v.GetValue<string>().Trim();
        if (s.Length == 0 || s.Length > max)
        {
            problem = "wrong_length";
            return null;
        }

        problem = CheckText(s, context);
        return problem is null ? s : null;
    }

    /// <summary>A list of at most <paramref name="maxItems"/> strings, each checked; a missing list is empty.</summary>
    public static JsonArray? Texts(JsonNode? node, int maxItems, int max, AiContext context, out string? problem)
    {
        problem = null;
        if (node is null)
        {
            return [];
        }

        if (node is not JsonArray a || a.Count > maxItems)
        {
            problem = "wrong_list";
            return null;
        }

        var result = new JsonArray();
        foreach (var item in a)
        {
            var s = Text(item, max, context, out problem);
            if (s is null)
            {
                return null;
            }

            result.Add(s);
        }

        return result;
    }

    /// <summary>A list of at most <paramref name="maxItems"/> points, each a checked text citing 1..5 ids of the context's items.</summary>
    public static JsonArray? Points(JsonNode? node, int maxItems, int max, AiContext context, out string? problem)
    {
        problem = null;
        var points = new JsonArray();
        if (node is null)
        {
            return points;
        }

        if (node is not JsonArray list || list.Count > maxItems)
        {
            problem = "wrong_list";
            return null;
        }

        foreach (var item in list)
        {
            if (item is not JsonObject point || !OnlyKeys(point, "text", "sources"))
            {
                problem = "unexpected_field";
                return null;
            }

            var text = Text(point["text"], max, context, out problem);
            if (text is null)
            {
                return null;
            }

            if (point["sources"] is not JsonArray sources || sources.Count is 0 or > 5)
            {
                problem = "missing_source";
                return null;
            }

            var cited = new JsonArray();
            foreach (var s in sources)
            {
                var id = s is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
                if (id is null || !context.Items.Any(i => i.Citable && i.Id == id))
                {
                    problem = "unknown_source";
                    return null;
                }

                cited.Add(id);
            }

            points.Add(new JsonObject { ["text"] = text, ["sources"] = cited });
        }

        return points;
    }

    /// <summary>Only the named properties; anything else (an "action", a "state") refuses the whole answer.</summary>
    public static bool OnlyKeys(JsonObject o, params string[] keys) => o.All(p => keys.Contains(p.Key, StringComparer.Ordinal));
}

/// <summary>A fixed synthetic question: does the configured adapter answer at all, in the required shape. Administrator only.</summary>
public sealed class ConnectionTestFeature : IAiFeature
{
    public string Key => AiFeatureKeys.ConnectionTest;
    public int Version => 1;
    public Role Roles => Role.Administrator;
    public AiDataClass DataClass => AiDataClass.Synthetic;

    public IReadOnlyList<AiDataCategory> Categories { get; } =
        [new("synthetic_probe", ExternalAllowed: true, new Dictionary<string, string[]> { ["synthetic"] = ["text"] })];

    public string Instructions =>
        "This is a connection test. Answer with exactly one JSON object {\"text\": \"ok\"} and nothing else.";

    public string OutputSchema => """{"type":"object","additionalProperties":false,"required":["text"],"properties":{"text":{"type":"string","maxLength":200}}}""";

    public string? NormaliseRefs(JsonElement? refs, out string? problem)
    {
        problem = refs is null || refs.Value.ValueKind is JsonValueKind.Null || (refs.Value.ValueKind == JsonValueKind.Object && !refs.Value.EnumerateObject().Any())
            ? null
            : "A connection test takes no references.";
        return problem is null ? "{}" : null;
    }

    public Task<AiContext?> BuildContextAsync(string refs, CancellationToken ct) =>
        Task.FromResult<AiContext?>(new AiContext([new AiContextItem("probe", "synthetic", new JsonObject { ["text"] = "Synthetic connection test." })], null, []));

    public JsonObject? Validate(JsonObject answer, AiContext context, out string? problem)
    {
        if (!AiOutput.OnlyKeys(answer, "text"))
        {
            problem = "unexpected_field";
            return null;
        }

        var text = AiOutput.Text(answer["text"], 200, context, out problem);
        return text is null ? null : new JsonObject { ["text"] = text };
    }
}
