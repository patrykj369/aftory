// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using Aftory.Domain.KnownIssues;

namespace Aftory.Domain.Communications;

/// <summary>
/// What a message about a known issue may say (docs/114 §8): the approved words of the issue and the approved decisions about
/// releases. The impact on the producer's business, references and notes are not here, so no template can show them.
/// </summary>
public sealed record IssueNoticeFacts(
    string Number,
    string Title,
    string ProductName,
    string Symptoms,
    string? Conditions,
    IReadOnlyList<string> FaultyVersions,
    WorkaroundState Workaround,
    string? WorkaroundText,
    string? FixedVersion,
    DateTimeOffset? DueAt,
    string? ReplyTo,
    bool FollowUp);

/// <summary>
/// The template of a message about a known issue, in English and Polish. It is not a security notice and does not say so
/// anywhere: a customer who reads "vulnerability" in a message about a wrong invoice total stops trusting both kinds.
/// </summary>
public static class IssueNotices
{
    public static NoticeContent Render(IssueNoticeFacts facts) => new(Render("en", facts), Render("pl", facts));

    public static NoticeText Render(string language, IssueNoticeFacts f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var pl = language == "pl";
        var subject = pl
            ? $"{(f.FollowUp ? "Aktualizacja informacji o znanym problemie" : "Znany problem")} {f.Number} w {f.ProductName}"
            : $"{(f.FollowUp ? "Update on known issue" : "Known issue")} {f.Number} in {f.ProductName}";
        var b = new StringBuilder();
        b.Append(pl ? "Dzień dobry, " : "Hello ").Append(Notices.CustomerPlaceholder).AppendLine(",").AppendLine();
        b.AppendLine(f.FollowUp
            ? pl ? $"Uzupełniamy wcześniejszą wiadomość o problemie {f.Number} w {f.ProductName}: {f.Title}."
                : $"This updates our earlier message about issue {f.Number} in {f.ProductName}: {f.Title}."
            : pl ? $"Znaleźliśmy problem w {f.ProductName}: {f.Title} (numer {f.Number})."
                : $"We found a problem in {f.ProductName}: {f.Title} (number {f.Number}).");
        b.AppendLine();
        b.Append(pl ? "Objawy: " : "What you may see: ").AppendLine(f.Symptoms.Trim());
        if (f.Conditions is { Length: > 0 } when)
        {
            b.Append(pl ? "Kiedy występuje: " : "When it happens: ").AppendLine(when.Trim());
        }

        b.AppendLine();
        b.Append(pl ? $"Wersje {f.ProductName} z tym błędem: " : $"Versions of {f.ProductName} with the fault: ")
            .AppendLine(f.FaultyVersions.Count == 0 ? pl ? "jeszcze ustalamy." : "still being established." : string.Join(", ", f.FaultyVersions));
        b.AppendLine();
        b.AppendLine(pl ? "Państwa instalacje:" : "Your installations:");
        b.AppendLine(Notices.InstallationsPlaceholder);
        b.AppendLine();
        // "Nobody has said yet" is not "there is none": only the second is told to a customer as such.
        b.AppendLine(f.Workaround switch
        {
            WorkaroundState.Available when f.WorkaroundText is { Length: > 0 } text => (pl ? "Obejście: " : "Workaround: ") + text.Trim(),
            WorkaroundState.None => pl ? "Obejście: nie ma sposobu na ominięcie problemu bez aktualizacji." : "Workaround: there is no way around the problem without an update.",
            _ => pl ? "Obejście: sprawdzamy, czy jest. Napiszemy, gdy je znajdziemy." : "Workaround: we are checking whether there is one and will write when we find it.",
        });
        if (f.FixedVersion is { Length: > 0 } fix)
        {
            b.AppendLine(pl ? $"Poprawka: jest w wersji {fix}." : $"Fix: it is in version {fix}.");
            b.AppendLine(f.DueAt is { } due
                ? pl ? $"Zalecane działanie: aktualizacja do wersji {fix} do {Date(due)}." : $"Recommended action: update to version {fix} by {Date(due)}."
                : pl ? $"Zalecane działanie: aktualizacja do wersji {fix}." : $"Recommended action: update to version {fix}.");
        }
        else
        {
            b.AppendLine(pl ? "Poprawka: jeszcze jej nie ma. Napiszemy ponownie, gdy będzie dostępna." : "Fix: there is none yet. We will write again when one is available.");
        }

        b.AppendLine();
        b.AppendLine(f.ReplyTo is { Length: > 0 } reply
            ? pl ? $"Pytania: odpowiedz na tę wiadomość albo napisz na {reply}." : $"Questions: reply to this message or write to {reply}."
            : pl ? "Pytania: odpowiedz na tę wiadomość." : "Questions: reply to this message.");
        b.AppendLine(pl
            ? "Ta wiadomość dotyczy wyłącznie Państwa instalacji. Wysłanie jej nie aktualizuje żadnego systemu."
            : "This message is about your installations only. Sending it does not update any system.");
        return new(subject.Length <= Notices.MaxSubject ? subject : subject[..Notices.MaxSubject], b.ToString().TrimEnd());
    }

    /// <summary>Where one installation stands, in the list the customer gets.</summary>
    internal static string State(bool pl, string inclusion) => inclusion switch
    {
        "affected" => pl ? "działa wersja z tym błędem" : "runs a version with the fault",
        "potentially_affected" => pl ? "działa wersja z tym błędem, a błąd zależy od warunków opisanych wyżej" : "runs a version with the fault; whether you see it depends on the conditions above",
        _ => pl ? "nie mamy aktualnych informacji o tej instalacji, prosimy o sprawdzenie wersji" : "we have no current information about this installation; please check its version",
    };

    private static string Date(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
