// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Ai;

namespace Aftory.Infrastructure.Assistant;

/// <summary>
/// What of a record an outside assistant gets to read (PSCP-168, docs/111 §3). With names hidden, a name becomes a code
/// that stays the same for the same name, and a field nobody listed as harmless is left out: a new field sends nothing
/// until somebody decides about it. Either way secrets, addresses of people and private network addresses are masked.
/// </summary>
public sealed partial class AssistantNames(AssistantMode mode, string nameKey)
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>Codes, counts and times that Aftory's own rules worked out.</summary>
    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal)
    {
        "environment", "vulnerability", "state", "reason", "evidence", "resolution", "observedAt", "validUntil", "update", "support", "freshness", "dueAt",
        "assessment", "reportedByScanner", "verdict", "severity", "topology", "customersFound", "vulnerabilities", "installations", "nodesInScope", "nodesFresh",
        "status", "closure", "exceptions", "openTasks",
    };

    /// <summary>Named by people: the field and the word its code starts with.</summary>
    private static readonly Dictionary<string, string> Named = new(StringComparer.Ordinal)
    {
        ["customer"] = "customer",
        ["installation"] = "installation",
        ["node"] = "server",
        ["product"] = "product",
        ["campaign"] = "campaign",
        ["known_issue"] = "issue",
    };

    private static readonly HashSet<string> Releases = new(StringComparer.Ordinal) { "release", "fixedRelease", "recommendedRelease", "targetRelease", "version" };

    public bool Hidden => mode != AssistantMode.NamesShown;

    /// <summary>The value of a field as the assistant reads it; null leaves the field out.</summary>
    public string? Field(string field, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (!Hidden || Plain.Contains(field))
        {
            return Clean(value);
        }

        return Named.TryGetValue(field, out var word) ? Code(word, value) : Releases.Contains(field) ? Versions(value) : null;
    }

    /// <summary>The name of a record of this kind, or its code.</summary>
    public string Name(string kind, string name) => kind == "vulnerability" || !Hidden ? Clean(name) : kind == "release" ? Versions(name) : Code(Named.GetValueOrDefault(kind, "record"), name);

    private string Code(string word, string name)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(nameKey), Encoding.UTF8.GetBytes($"{word}|{name}"));
        return $"{word}-{string.Concat(hash.Take(8).Select(b => Alphabet[b % Alphabet.Length]))}";
    }

    /// <summary>
    /// A release keeps its version number, because "update to 2.4.1" is the point of asking. Only a plain number counts as
    /// one: a label with any other word in it could hold a customer's name, so it becomes a code like the rest.
    /// </summary>
    private string Versions(string value)
    {
        var parts = Labelled().Matches(value);
        return parts.Count > 0 && string.Join(", ", parts.Select(p => p.Value)) == value
            ? string.Join(", ", parts.Select(p => p.Groups[1].Value).Distinct(StringComparer.Ordinal))
            : Version().IsMatch(value) ? value : Code("release", value);
    }

    private static string Clean(string value)
    {
        var text = AiContextPolicy.RedactText(string.Concat(value.Select(c => char.IsControl(c) ? ' ' : c))).Text;
        return text.Length > 200 ? text[..200] : text;
    }

    [GeneratedRegex(@"\Av?\d{1,6}(?:\.\d{1,8}){0,4}(?:-(?:alpha|beta|rc|preview)(?:\.?\d{1,4})?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    [GeneratedRegex(@"[^\s,()]+ \((v?\d{1,6}(?:\.\d{1,8}){0,4}(?:-(?:alpha|beta|rc|preview)(?:\.?\d{1,4})?)?)\)", RegexOptions.CultureInvariant)]
    private static partial Regex Labelled();
}
