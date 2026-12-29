// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.CustomerScans;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Reports;

namespace Aftory.Infrastructure.CustomerScans;

/// <summary>
/// The reply as the customer gets it: a workbook with one line per finding, in the order of the customer's own list, or a
/// page for reading and printing with the urgent ones first. Both are written from the kept reply, never from newer data.
/// </summary>
internal static class ReplyDocuments
{
    public static byte[] Workbook(ReplyContent content, ReportWords w)
    {
        (string, int)[] columns =
        [
            (w.T("No.", "Lp."), 7), (w.T("Vulnerability", "Podatność"), 24), (w.T("Library", "Biblioteka"), 28), (w.T("Version found", "Znaleziona wersja"), 18),
            (w.T("Severity", "Ważność"), 13), (w.T("Status", "Stan"), 24), (w.T("Our answer", "Nasza odpowiedź"), 70), (w.T("Comment", "Komentarz"), 50),
        ];
        return Workbooks.Table(w.T("Reply", "Odpowiedź"), columns, [.. content.Rows.OrderBy(r => r.Number).Select(r => new[]
        {
            r.Number.ToString(CultureInfo.InvariantCulture), string.Join(", ", r.Ids), r.Component ?? "", r.Version ?? "", Severity(w, r.Severity), Kind(w, r.Kind),
            w.T(r.En, r.Pl), r.Note ?? "",
        })]);
    }

    public static string Page(ReplyContent content, int number, ReportWords w)
    {
        var title = w.T("Reply to your vulnerability scan", "Odpowiedź na skan podatności");
        var page = new ReportPage(w, $"{title} · {content.Customer}");
        page.Title(title);
        page.Muted(content.Product is null ? content.Organisation : $"{content.Organisation} · {content.Product}");
        page.CoverFacts([(w.T("For", "Dla"), content.Customer), (w.T("Your list", "Państwa lista"), content.Title), (w.T("As of", "Stan na"), ReportWords.Time(content.AsOf)),
            (w.T("Reply no.", "Odpowiedź nr"), number.ToString(CultureInfo.InvariantCulture))]);

        var counts = content.Rows.GroupBy(r => r.Kind).ToDictionary(g => g.Key, g => g.Count());
        int Of(params ScanAnswerKind[] kinds) => kinds.Sum(k => counts.GetValueOrDefault(SnakeEnumPublic.ToWire(k)));
        string Figure(int n) => n.ToString(CultureInfo.InvariantCulture);
        page.Figures([
            new(w.T("findings on your list", "pozycji na liście"), Figure(content.Rows.Count)),
            new(w.T("need an update", "wymaga aktualizacji"), Figure(Of(ScanAnswerKind.UpdateAvailable)), Tone: Of(ScanAnswerKind.UpdateAvailable) > 0 ? ReportTone.Critical : ReportTone.None),
            new(w.T("affected, no fix yet", "podatnych, bez poprawki"), Figure(Of(ScanAnswerKind.Affected)), Tone: Of(ScanAnswerKind.Affected) > 0 ? ReportTone.Critical : ReportTone.None),
            new(w.T("being checked", "sprawdzamy"), Figure(Of(ScanAnswerKind.Checking))),
            new(w.T("fixed or do not affect you", "naprawionych lub Państwa nie dotyczy"), Figure(Of(ScanAnswerKind.Fixed, ScanAnswerKind.NotAffected, ScanAnswerKind.NotIncluded))),
        ]);
        foreach (var update in content.Updates)
        {
            page.Lead(w.T($"Updating to {update.Release} settles {update.Closes} of {update.Affected} affected findings.",
                $"Aktualizacja do {update.Release} zamyka {update.Closes} z {update.Affected} podatnych pozycji."));
        }

        page.Heading(w.T("Answers", "Odpowiedzi"));
        page.Table([new(w.T("No.", "Lp.")), new(w.T("Vulnerability", "Podatność"), Name: true), new(w.T("Library", "Biblioteka"), Name: true), new(w.T("Status", "Stan")), new(w.T("Our answer", "Nasza odpowiedź"))],
            [.. content.Rows.OrderBy(r => KindOf(r.Kind)).ThenBy(r => r.Number).Select(r => new ReportCell[]
            {
                new(r.Number.ToString(CultureInfo.InvariantCulture)), new(string.Join("\n", r.Ids), Severity(w, r.Severity), Strong: true), new(r.Component ?? "", r.Version),
                new(Kind(w, r.Kind), Tone: Tone(r.Kind)), new(r.Note is null ? w.T(r.En, r.Pl) : $"{w.T(r.En, r.Pl)}\n{r.Note}"),
            })]);
        page.Statement(w.T(
            "The answers rest on assessments approved by our team and on the versions we have measured or have on record for you. “Being checked” is not an answer yet, and not a sign that you are safe.",
            "Odpowiedzi opierają się na ocenach zatwierdzonych przez nasz zespół oraz na wersjach zmierzonych lub zapisanych dla Państwa instalacji. „Sprawdzamy” nie jest jeszcze odpowiedzią i nie oznacza, że pozycja Państwa nie dotyczy."));
        page.Footer(w.Footer);
        return page.ToHtml();
    }

    private static ScanAnswerKind KindOf(string wire) => Enum.GetValues<ScanAnswerKind>().Single(k => SnakeEnumPublic.ToWire(k) == wire);

    private static string Kind(ReportWords w, string wire) => ScanAnswerWords.Name(w, KindOf(wire));

    private static ReportTone Tone(string wire) => KindOf(wire) switch
    {
        ScanAnswerKind.UpdateAvailable or ScanAnswerKind.Affected => ReportTone.Critical,
        ScanAnswerKind.Checking => ReportTone.Review,
        ScanAnswerKind.NotIncluded => ReportTone.Info,
        _ => ReportTone.Good,
    };

    private static string Severity(ReportWords w, string severity) => severity switch
    {
        "critical" => w.T("Critical", "Krytyczna"),
        "high" => w.T("High", "Wysoka"),
        "medium" => w.T("Medium", "Średnia"),
        "low" => w.T("Low", "Niska"),
        "none" => w.T("None", "Brak"),
        _ => "",
    };
}
