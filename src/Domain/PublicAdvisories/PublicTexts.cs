// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;
using Aftory.Domain.Communications;

namespace Aftory.Domain.PublicAdvisories;

/// <summary>The text a person starts from.</summary>
public sealed record PublicDraft(string Title, string Description, RemediationKind Remediation, string RemediationText);

/// <summary>A customer's name or identifier found in a text that is to become public.</summary>
public sealed record CustomerMention(string Word, string Kind);

/// <summary>
/// Turns an approved customer notice into a starting text for a public advisory and checks that nothing about a customer
/// is left in it (docs/82 §3).
/// </summary>
public static partial class PublicTexts
{
    public const int MaxTitle = 200;
    public const int MaxDescription = 10_000;
    public const int MaxRemediation = 4_000;
    public const int MaxSummary = 300;

    // Sentences of the notice template that speak to one customer, or that the advisory says elsewhere (versions, fix).
    private static readonly string[] LetterLines =
    [
        "Hello ", "Dzień dobry", "We are writing about vulnerability ", "Piszemy w sprawie podatności ", "This updates our earlier message ",
        "Uzupełniamy wcześniejszą wiadomość ", "Your installations:", "Państwa instalacje:", "Versions of ", "Wersje ", "Fix: ", "Poprawka: ",
        "Recommended action: ", "Zalecane działanie: ", "Target date: ", "Planowany termin: ", "Questions: ", "Pytania: ",
        "This message is about your installations only.", "Ta wiadomość dotyczy wyłącznie Państwa instalacji.",
    ];

    /// <summary>
    /// The starting text: what the approved notice says about the vulnerability, without the lines written to a customer,
    /// and a remediation worked out from the fixed version. A person reads and edits it before anything is prepared.
    /// </summary>
    public static PublicDraft Draft(NoticeText approved, string productName, string vulnerabilityId, string? fixedVersion, string language)
    {
        ArgumentNullException.ThrowIfNull(approved);
        var pl = language == "pl";
        var kept = approved.Body.ReplaceLineEndings("\n").Split('\n')
            .Where(line => !line.Contains("{{", StringComparison.Ordinal) && !LetterLines.Any(l => line.StartsWith(l, StringComparison.Ordinal)));
        var description = BlankLines().Replace(string.Join("\n", kept), "\n\n").Trim();
        if (description.Length == 0)
        {
            description = pl ? $"Podatność {vulnerabilityId} w {productName}." : $"Vulnerability {vulnerabilityId} in {productName}.";
        }

        var title = pl ? $"{productName}: podatność {vulnerabilityId}" : $"{productName}: vulnerability {vulnerabilityId}";
        return fixedVersion is { Length: > 0 }
            ? new(Cut(title, MaxTitle), Cut(description, MaxDescription), RemediationKind.VendorFix, pl ? $"Zaktualizuj do wersji {fixedVersion}." : $"Update to version {fixedVersion}.")
            : new(Cut(title, MaxTitle), Cut(description, MaxDescription), RemediationKind.NoneAvailable,
                pl ? "Nie ma jeszcze zweryfikowanej poprawki." : "There is no verified fix yet.");
    }

    /// <summary>Why a text cannot be used, by field, or null.</summary>
    public static (string Field, string Detail)? Problem(string? title, string? description, string? remediation)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaxTitle || title.Any(char.IsControl))
        {
            return ("title", $"One line of at most {MaxTitle} characters.");
        }

        if (string.IsNullOrWhiteSpace(description) || description.Length > MaxDescription || HasControl(description))
        {
            return ("description", $"Required, at most {MaxDescription} characters of plain text.");
        }

        return string.IsNullOrWhiteSpace(remediation) || remediation.Length > MaxRemediation || HasControl(remediation)
            ? ("remediationText", $"Required, at most {MaxRemediation} characters of plain text.")
            : null;
    }

    /// <summary>
    /// Everything in the texts that names a customer: a placeholder, an e-mail address other than the publisher's own
    /// contact, or a customer's, contact's or installation's name as a whole word. Words a person allowed are skipped;
    /// placeholders and addresses cannot be allowed.
    /// </summary>
    public static IReadOnlyList<CustomerMention> Mentions(IEnumerable<string> texts, IEnumerable<(string Word, string Kind)> names, string? publisherContact,
        IReadOnlyCollection<string> allowed)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(allowed);
        var all = string.Join("\n", texts);
        var found = new List<CustomerMention>();
        if (all.Contains("{{", StringComparison.Ordinal))
        {
            found.Add(new("{{", "placeholder"));
        }

        foreach (var address in Email().Matches(all).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (publisherContact is null || !publisherContact.Contains(address, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(new(address, "email"));
            }
        }

        var skip = allowed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (raw, kind) in names)
        {
            var word = raw.Trim();
            if (Recognisable(word, kind) && !skip.Contains(word) && Contains(all, word) && !found.Any(f => string.Equals(f.Word, word, StringComparison.OrdinalIgnoreCase)))
            {
                found.Add(new(word, kind));
            }
        }

        return found;
    }

    /// <summary>Short numbers and codes such as "100" say nothing about a customer and would match everywhere.</summary>
    private static bool Recognisable(string word, string kind) => kind == "customer"
        ? word.Length >= 3
        : word.Length >= 5 && word.Any(char.IsLetter);

    private static bool Contains(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + word.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasControl(string text) => text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9](?:[A-Za-z0-9.\-]*[A-Za-z0-9])?")]
    private static partial Regex Email();
}
