// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Aftory.Domain.Findings;

namespace Aftory.Domain.Communications;

/// <summary>
/// One installation of a customer in a notice: its state from the evidence engine and why it is or is not in. The
/// inclusion is affected, potentially_affected or to_verify (in), or evidence_fixed, evidence_not_affected or
/// out_of_scope (suggested out).
/// </summary>
public sealed record RecipientInstallation(Guid InstallationId, string ExternalId, string Environment, string State, string Reason,
    IReadOnlyList<string> Versions, string Inclusion);

/// <summary>A contact a notice goes to: only active contacts a person confirmed recently enough.</summary>
public sealed record RecipientContact(Guid ContactId, string Name, string Role, string Language, string Hint);

/// <summary>
/// A customer in a notice. The reason says why it is in (affected, potentially_affected, to_verify, added_by_person)
/// or out (resolved_by_evidence, excluded_by_person). The contact problem says why an included customer has nobody to
/// write to: no_contact, unverified, stale, do_not_contact or, for a known issue, no_technical_contact. Nobody is guessed.
/// </summary>
public sealed record RecipientCustomer(Guid CustomerId, string ExternalId, string Name, bool Included, string Reason, string? Note,
    IReadOnlyList<RecipientInstallation> Installations, IReadOnlyList<RecipientContact> Contacts, string? ContactProblem);

public sealed record RecipientList(IReadOnlyList<RecipientCustomer> Customers, bool Truncated)
{
    [JsonIgnore]
    public IEnumerable<RecipientCustomer> Included => Customers.Where(c => c.Included);

    [JsonIgnore]
    public int Deliverable => Included.Sum(c => c.Contacts.Count);
}

/// <summary>A person's decision about one customer, always with a reason.</summary>
public sealed record CustomerOverride(Guid CustomerId, string Reason);

public sealed record RecipientOverrides(IReadOnlyList<CustomerOverride> Exclude, IReadOnlyList<CustomerOverride> Include)
{
    public static readonly RecipientOverrides None = new([], []);
}

public sealed record NoticeText(string Subject, string Body);

public sealed record NoticeContent(NoticeText En, NoticeText Pl)
{
    public NoticeText For(string language) => language == "pl" ? Pl : En;
}

/// <summary>What a notice may say, all from verified data: no field is invented when the source or the organisation has none.</summary>
public sealed record NoticeFacts(
    string VulnerabilityId,
    IReadOnlyList<string> Aliases,
    string ProductName,
    string? Summary,
    string? SourceUrl,
    string? Severity,
    double? CvssScore,
    IReadOnlyList<string> AffectedVersions,
    string? FixedVersion,
    DateTimeOffset? DueAt,
    string? ReplyTo,
    bool FollowUp)
{
    /// <summary>Whether an advisory stands behind the notice; a vulnerability a person entered may have none.</summary>
    public bool HasSource { get; init; } = true;
}

/// <summary>
/// Deterministic notice text (docs/70 §3): a template in English and Polish filled with verified fields. Two placeholders
/// stay in the text a person edits and are filled per customer at sending: <c>{{customer}}</c> and
/// <c>{{installations}}</c> (only that customer's installations). Plain text only: nothing is interpreted as HTML.
/// </summary>
public static partial class Notices
{
    public const string CustomerPlaceholder = "{{customer}}";
    public const string InstallationsPlaceholder = "{{installations}}";
    public const int MaxSubject = 200;
    public const int MaxBody = 20_000;

    /// <summary>Installations a customer is written about; the rest are listed in the app, not in the message.</summary>
    public static bool Concerns(RecipientInstallation i) => i.Inclusion is "affected" or "potentially_affected" or "to_verify";

    /// <summary>Where an installation stands for a notice, from its evidence state and whether its release matched the advisory.</summary>
    public static string Inclusion(string state, bool releaseMatched) => state switch
    {
        "affected" => "affected",
        "fixed" => "evidence_fixed",
        "not_affected" => "evidence_not_affected",
        "out_of_scope" => "out_of_scope",
        _ => releaseMatched ? "potentially_affected" : "to_verify",
    };

    private static readonly string[] CustomerOrder = ["affected", "potentially_affected", "to_verify"];

    /// <summary>A customer's reason before any person's decision: the most serious of its installations, or resolved.</summary>
    public static string CustomerReason(IEnumerable<RecipientInstallation> installations)
    {
        var inclusions = installations.Select(i => i.Inclusion).ToHashSet(StringComparer.Ordinal);
        return CustomerOrder.FirstOrDefault(inclusions.Contains) ?? "resolved_by_evidence";
    }

    public static NoticeContent Render(NoticeFacts facts) => new(Render("en", facts), Render("pl", facts));

    public static NoticeText Render(string language, NoticeFacts f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var pl = language == "pl";
        var subject = pl
            ? $"{(f.FollowUp ? "Aktualizacja komunikatu bezpieczeństwa" : "Komunikat bezpieczeństwa")}: {f.VulnerabilityId} w {f.ProductName}"
            : $"{(f.FollowUp ? "Security notice update" : "Security notice")}: {f.VulnerabilityId} in {f.ProductName}";
        var b = new StringBuilder();
        b.Append(pl ? "Dzień dobry, " : "Hello ").Append(CustomerPlaceholder).AppendLine(",").AppendLine();
        var aliases = f.Aliases.Where(a => a != f.VulnerabilityId).ToList();
        var also = aliases.Count == 0 ? "" : pl ? $" (znanej też jako {string.Join(", ", aliases)})" : $" (also known as {string.Join(", ", aliases)})";
        if (f.FollowUp)
        {
            b.AppendLine(pl
                ? $"Uzupełniamy wcześniejszą wiadomość o podatności {f.VulnerabilityId}{also} w {f.ProductName}."
                : $"This updates our earlier message about vulnerability {f.VulnerabilityId}{also} in {f.ProductName}.");
        }
        else
        {
            b.AppendLine(pl
                ? $"Piszemy w sprawie podatności {f.VulnerabilityId}{also} w {f.ProductName}."
                : $"We are writing about vulnerability {f.VulnerabilityId}{also} in {f.ProductName}.");
        }

        // Without an advisory there is no source to quote, so the customer is not told what a source does not say.
        if (f.HasSource)
        {
            b.AppendLine();
            b.Append(pl ? "Opis według źródła: " : "Description from the source: ")
                .AppendLine(string.IsNullOrWhiteSpace(f.Summary) ? pl ? "źródło nie podaje opisu." : "the source gives no description." : f.Summary.Trim());
            b.Append(pl ? "Waga według źródła: " : "Severity from the source: ").AppendLine(Severity(pl, f.Severity, f.CvssScore));
            if (f.SourceUrl is { Length: > 0 } url)
            {
                b.Append(pl ? "Źródło: " : "Source: ").AppendLine(url);
            }
        }

        b.AppendLine();
        b.Append(pl ? $"Wersje {f.ProductName}, których to dotyczy: " : $"Versions of {f.ProductName} we know are affected: ")
            .AppendLine(f.AffectedVersions.Count == 0
                ? pl ? "jeszcze ustalamy." : "still being established."
                : string.Join(", ", f.AffectedVersions));
        b.AppendLine();
        b.AppendLine(pl ? "Państwa instalacje:" : "Your installations:");
        b.AppendLine(InstallationsPlaceholder);
        b.AppendLine();
        if (f.FixedVersion is { Length: > 0 } fix)
        {
            b.AppendLine(pl ? $"Poprawka: wersja {fix} zawiera zweryfikowaną poprawkę." : $"Fix: version {fix} contains a verified fix.");
            b.AppendLine(f.DueAt is { } due
                ? pl ? $"Zalecane działanie: aktualizacja do wersji {fix} do {Date(due)}." : $"Recommended action: update to version {fix} by {Date(due)}."
                : pl ? $"Zalecane działanie: aktualizacja do wersji {fix}." : $"Recommended action: update to version {fix}.");
        }
        else
        {
            b.AppendLine(pl
                ? "Poprawka: nie ma jeszcze zweryfikowanej poprawki. Napiszemy ponownie, gdy będzie dostępna."
                : "Fix: there is no verified fix yet. We will write again when one is available.");
            if (f.DueAt is { } due)
            {
                b.AppendLine(pl ? $"Planowany termin: {Date(due)}." : $"Target date: {Date(due)}.");
            }
        }

        b.AppendLine();
        b.AppendLine(f.ReplyTo is { Length: > 0 } reply
            ? pl ? $"Pytania: odpowiedz na tę wiadomość albo napisz na {reply}." : $"Questions: reply to this message or write to {reply}."
            : pl ? "Pytania: odpowiedz na tę wiadomość." : "Questions: reply to this message.");
        b.AppendLine(pl
            ? "Ta wiadomość dotyczy wyłącznie Państwa instalacji. Wysłanie jej nie aktualizuje żadnego systemu."
            : "This message is about your installations only. Sending it does not update any system.");
        return new(subject, b.ToString().TrimEnd());
    }

    private static string Severity(bool pl, string? severity, double? cvss)
    {
        var parts = new List<string>();
        if (severity is { Length: > 0 } s && s != "unknown")
        {
            parts.Add(pl ? SeverityPl(s) : s);
        }

        if (cvss is { } score)
        {
            parts.Add("CVSS " + score.ToString("0.0", CultureInfo.InvariantCulture));
        }

        return parts.Count == 0 ? pl ? "źródło nie podaje wagi." : "the source gives no severity." : string.Join(", ", parts);
    }

    private static string SeverityPl(string severity) => severity switch
    {
        "critical" => "krytyczna",
        "high" => "wysoka",
        "medium" => "średnia",
        "low" => "niska",
        "none" => "brak",
        _ => severity,
    };

    private static string Environment(bool pl, string environment) => (pl, environment) switch
    {
        (true, "production") => "produkcja",
        (true, "staging") => "przedprodukcja",
        (true, "other") => "inne",
        (false, "other") => "other environment",
        _ => environment,
    };

    private static string Versions(bool pl, IReadOnlyList<string> versions) => versions.Count switch
    {
        0 => pl ? "wersja nieznana" : "version not known",
        1 => $"{(pl ? "wersja" : "version")} {versions[0]}",
        _ => $"{(pl ? "wersje" : "versions")} {string.Join(", ", versions)}",
    };

    private static string Date(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The message one customer's contact receives: the customer's own name and installations, nothing of others.</summary>
    public static NoticeText Personalise(NoticeText text, RecipientCustomer customer, string language, SubjectKind subject = SubjectKind.Vulnerability)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(customer);
        var pl = language == "pl";
        var lines = customer.Installations.Where(Concerns).Select(i =>
            $"- {i.ExternalId} ({Environment(pl, i.Environment)}): {Versions(pl, i.Versions)}; {(subject == SubjectKind.KnownIssue ? IssueNotices.State(pl, i.Inclusion) : State(pl, i.Inclusion))}");
        var list = string.Join("\n", lines);
        if (list.Length == 0)
        {
            list = pl ? "- brak instalacji wymagających działania" : "- no installation needs action";
        }

        return new(text.Subject.Replace(CustomerPlaceholder, customer.Name, StringComparison.Ordinal),
            text.Body.Replace(CustomerPlaceholder, customer.Name, StringComparison.Ordinal).Replace(InstallationsPlaceholder, list, StringComparison.Ordinal));
    }

    private static string State(bool pl, string inclusion) => inclusion switch
    {
        "affected" => pl ? "podatna" : "affected",
        "potentially_affected" => pl
            ? "działa na wersji z podatnym składnikiem, wpływ nie jest jeszcze potwierdzony"
            : "runs a version with the vulnerable component; impact not confirmed yet",
        _ => pl ? "nie mamy aktualnych informacji o tej instalacji, prosimy o sprawdzenie" : "we have no current information about this installation; please check",
    };

    [GeneratedRegex(@"\{\{[^}]*\}\}")]
    private static partial Regex Placeholder();

    /// <summary>Why a text cannot be used, or null: a one-line subject, a bounded body and only the two known placeholders.</summary>
    public static string? Problem(NoticeText? text)
    {
        if (text is null || string.IsNullOrWhiteSpace(text.Subject) || string.IsNullOrWhiteSpace(text.Body))
        {
            return "Subject and body are required.";
        }

        if (text.Subject.Length > MaxSubject || text.Subject.Contains('\r', StringComparison.Ordinal) || text.Subject.Contains('\n', StringComparison.Ordinal))
        {
            return $"The subject is one line of at most {MaxSubject} characters.";
        }

        if (text.Body.Length > MaxBody)
        {
            return $"The body has at most {MaxBody} characters.";
        }

        foreach (Match m in Placeholder().Matches(text.Subject + "\n" + text.Body))
        {
            if (m.Value is not (CustomerPlaceholder or InstallationsPlaceholder))
            {
                return $"Unknown placeholder {m.Value}: only {CustomerPlaceholder} and {InstallationsPlaceholder}.";
            }
        }

        return text.Subject.Contains(InstallationsPlaceholder, StringComparison.Ordinal) ? $"{InstallationsPlaceholder} belongs in the body." : null;
    }

    // ---- recipients ----------------------------------------------------------------------------------------------------

    /// <summary>Applies a person's decisions to the suggested list. A decision about a customer that is no longer listed is kept and has no effect.</summary>
    public static IReadOnlyList<RecipientCustomer> Apply(IEnumerable<RecipientCustomer> suggested, RecipientOverrides overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        var exclude = overrides.Exclude.ToDictionary(o => o.CustomerId, o => o.Reason);
        var include = overrides.Include.ToDictionary(o => o.CustomerId, o => o.Reason);
        return [.. suggested.Select(c =>
        {
            if (exclude.TryGetValue(c.CustomerId, out var why))
            {
                return c with { Included = false, Reason = "excluded_by_person", Note = why };
            }

            if (!c.Included && include.TryGetValue(c.CustomerId, out var because))
            {
                return c with { Included = true, Reason = "added_by_person", Note = because };
            }

            return c;
        })];
    }

    /// <summary>
    /// What an approval stands on, as a hash: included customers, their installations with the kind of state, and the
    /// contacts written to. A change in any of them makes an earlier approval stale.
    /// </summary>
    public static string Fingerprint(RecipientList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var b = new StringBuilder();
        b.Append(list.Truncated ? "truncated\n" : "");
        foreach (var c in list.Included.OrderBy(c => c.CustomerId))
        {
            b.Append(c.CustomerId.ToString("N")).Append('|');
            foreach (var i in c.Installations.OrderBy(i => i.InstallationId))
            {
                b.Append(i.InstallationId.ToString("N")).Append(':').Append(Concerns(i) ? i.Inclusion == "affected" ? 'a' : 'v' : 'x').Append(',');
            }

            b.Append('|');
            foreach (var contact in c.Contacts.OrderBy(x => x.ContactId))
            {
                b.Append(contact.ContactId.ToString("N")).Append(':').Append(contact.Language).Append(',');
            }

            b.Append('\n');
        }

        return Sha256(b.ToString());
    }

    /// <summary>Included customers and installations of <paramref name="now"/> that <paramref name="before"/> did not cover.</summary>
    public static bool Widens(RecipientList now, RecipientList before)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(before);
        var known = before.Included.SelectMany(c => c.Installations.Where(Concerns).Select(i => i.InstallationId)).ToHashSet();
        var customers = before.Included.Select(c => c.CustomerId).ToHashSet();
        return now.Included.Any(c => !customers.Contains(c.CustomerId) || c.Installations.Where(Concerns).Any(i => !known.Contains(i.InstallationId)));
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    public static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidOperationException("Empty notice document.");

    /// <summary>The hash an approval names: the text, the person's decisions and the recipient list, as stored.</summary>
    public static string RevisionHash(string content, string overrides, string recipients) => Sha256($"{content}\n{overrides}\n{recipients}");

    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
