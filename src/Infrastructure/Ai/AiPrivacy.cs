// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Domain.Ai;

namespace Aftory.Infrastructure.Ai;

/// <summary>
/// One kind of data a feature puts in front of a model (docs/73 §3): which fields of which context items, and whether it
/// may go to an outside service at all. A field no category names never leaves Aftory, so a feature that later adds a
/// field to its context sends nothing new until a category names it.
/// </summary>
public sealed record AiDataCategory(string Key, bool ExternalAllowed, IReadOnlyDictionary<string, string[]> Fields);

/// <summary>The context as it goes to one adapter, with what was left out or masked on the way.</summary>
public sealed record AiPreparedContext(AiContext Context, IReadOnlyList<string> Omitted, int Redactions);

/// <summary>
/// Minimisation and redaction on the server, before any adapter (docs/67 §4.2, FR-093). Only the fields the feature's
/// categories name are kept; for an outside service only the categories allowed outside. Every text is then searched
/// for secrets, credentials, e-mail addresses and private IPv4 addresses, which are replaced. The model is never trusted
/// to leave them alone.
/// </summary>
public static partial class AiContextPolicy
{
    /// <summary>The categories a consent covers: what an outside service would get for this feature.</summary>
    public static IReadOnlyList<string> ExternalCategories(IAiFeature feature) =>
        [.. feature.Categories.Where(c => c.ExternalAllowed).Select(c => c.Key).Order(StringComparer.Ordinal)];

    /// <summary>The categories that never go to an outside service for this feature.</summary>
    public static IReadOnlyList<string> LocalOnlyCategories(IAiFeature feature) =>
        [.. feature.Categories.Where(c => !c.ExternalAllowed).Select(c => c.Key).Order(StringComparer.Ordinal)];

    public static AiPreparedContext Apply(IAiFeature feature, AiContext context, AiProviderLocation location)
    {
        var omitted = new List<string>();
        var redactions = 0;
        var items = new List<AiContextItem>();
        foreach (var item in context.Items)
        {
            var allowed = feature.Categories
                .Where(c => location == AiProviderLocation.Local || c.ExternalAllowed)
                .SelectMany(c => c.Fields.TryGetValue(item.Kind, out var f) ? f : [])
                .ToHashSet(StringComparer.Ordinal);
            var content = new JsonObject();
            foreach (var (name, value) in item.Content)
            {
                if (!allowed.Contains(name))
                {
                    omitted.Add($"{item.Id}.{name}");
                    continue;
                }

                content[name] = Redact(value?.DeepClone(), ref redactions);
            }

            items.Add(item with { Content = content });
        }

        return new AiPreparedContext(context with { Items = items }, omitted, redactions);
    }

    private static JsonNode? Redact(JsonNode? node, ref int count)
    {
        switch (node)
        {
            case JsonValue v when v.TryGetValue<string>(out var s):
                var (text, n) = RedactText(s);
                count += n;
                return n == 0 ? v : JsonValue.Create(text);
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    a[i] = Redact(a[i]?.DeepClone(), ref count);
                }

                return a;
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                {
                    o[key] = Redact(o[key]?.DeepClone(), ref count);
                }

                return o;
            default:
                return node;
        }
    }

    /// <summary>The text with secrets, credentials, e-mail addresses and private IPv4 addresses replaced, and how many.</summary>
    public static (string Text, int Count) RedactText(string text)
    {
        var count = 0;
        string Replace(Regex pattern, string s, MatchEvaluator evaluator) => pattern.Replace(s, m =>
        {
            count++;
            return evaluator(m);
        });

        text = Replace(PrivateKey(), text, _ => "[redacted:private_key]");
        text = Replace(Jwt(), text, _ => "[redacted:token]");
        text = Replace(Bearer(), text, _ => "Bearer [redacted:token]");
        text = Replace(KnownKey(), text, _ => "[redacted:key]");
        text = Replace(Assignment(), text, m => $"{m.Groups[1].Value}=[redacted:secret]");
        text = Replace(UrlCredentials(), text, m => $"{m.Groups[1].Value}[redacted:credentials]@");
        text = Replace(Email(), text, _ => "[redacted:email]");
        text = Replace(PrivateIpv4(), text, _ => "[redacted:ip]");
        return (text, count);
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z ]*PRIVATE KEY-----|$)", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateKey();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"(?i)\bbearer\s+[A-Za-z0-9._~+/-]{12,}=*", RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    [GeneratedRegex(@"\b(?:(?:sk|pk|rk)-[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{30,}|aft_pat_[A-Za-z0-9_-]{8,})",
        RegexOptions.CultureInvariant)]
    private static partial Regex KnownKey();

    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key|client[_-]?secret)\s*[:=]\s*[^\s,;&""']{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"(?i)\b([a-z][a-z0-9+.-]*://)[^/\s:@]+:[^/\s@]+@", RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(?:10\.\d{1,3}|172\.(?:1[6-9]|2\d|3[01])|192\.168)\.\d{1,3}\.\d{1,3}\b", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateIpv4();
}

/// <summary>Outside AI services an organisation may bring its own account for: only at addresses the operator lists.</summary>
public static class AiExternalEndpoints
{
    public static string Normalise(string url) => url.Trim().TrimEnd('/');

    public static bool Allowed(AiOptions options, string url) =>
        options.ExternalEndpoints.Any(e => !string.IsNullOrWhiteSpace(e) && string.Equals(Normalise(e), Normalise(url), StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> List(AiOptions options) =>
        [.. options.ExternalEndpoints.Where(e => !string.IsNullOrWhiteSpace(e)).Select(Normalise).Distinct(StringComparer.OrdinalIgnoreCase)];
}
