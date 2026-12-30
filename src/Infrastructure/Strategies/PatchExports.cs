// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using Aftory.Domain.Strategies;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Reports;
using Aftory.Infrastructure.Upgrades;

namespace Aftory.Infrastructure.Strategies;

/// <summary>A saved comparison as a file (PSCP-191). Internal: it holds estimates and capacity.</summary>
internal static class PatchExports
{
    public static PlanFile File(PatchDocument d, PatchComparison row, string format, ReportWords w)
    {
        var name = $"aftory-patch-strategies-{row.Id:N}";
        switch (format)
        {
            case "json":
                return new(Encoding.UTF8.GetBytes(row.Document), "application/json", $"{name}.json");
            case "csv":
                return new(Encoding.UTF8.GetBytes(Csv(d, w)), "text/csv", $"{name}.csv");
            case "html":
                var page = new ReportPage(w, d.Title);
                Write(page, d, row.Sha256, w);
                return new(Encoding.UTF8.GetBytes(page.ToHtml()), "text/html; charset=utf-8", $"{name}.html");
            default:
                var pdf = new PdfReport(d.Title, w.Language);
                Write(pdf, d, row.Sha256, w);
                return new(pdf.ToBytes(), "application/pdf", $"{name}.pdf");
        }
    }

    public static string Name(StrategyView s, ReportWords w) => s.Name ?? (s.Template is { } t ? w.Code("strategy_template", t) : s.Key);

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Hours(decimal d) => d.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>"at least" as long as an estimate is missing.</summary>
    private static string Effort(EffortView e, ReportWords w)
    {
        var sum = e.From == e.To ? $"{Hours(e.From)} h" : $"{Hours(e.From)}–{Hours(e.To)} h";
        return e.Missing.Count == 0 ? sum : w.T("at least ", "co najmniej ") + $"{Hours(e.From)} h\n{w.T("missing: ", "brakuje: ")}{string.Join(", ", e.Missing.Select(m => Item(m, w)))}";
    }

    private static string Item(EffortKeyView k, ReportWords w) => w.Code("effort_item", k.Item) + (k.Branch is null ? "" : w.T($" in {k.Branch}", $" w kanale {k.Branch}"));

    private static string Weeks(StrategyTimeView t, ReportWords w) => t.WeeksFrom is not { } from ? w.T("unknown", "nieznany")
        : from == t.WeeksTo ? w.T($"{Hours(from)} weeks", $"{Hours(from)} tyg.") : w.T($"{Hours(from)}–{Hours(t.WeeksTo!.Value)} weeks", $"{Hours(from)}–{Hours(t.WeeksTo.Value)} tyg.");

    private static readonly string[] Columns =
        ["row", "strategy", "covered", "covered_production", "covered_customers", "in_scope", "effort_from_h", "effort_to_h", "effort_complete", "weeks_from", "weeks_to", "deadline", "fixed_channels", "verdict",
            "installation_external_id", "customer", "group", "reason", "gap", "channel", "target"];

    private static string Csv(PatchDocument d, ReportWords w)
    {
        var csv = new StringBuilder(string.Join(',', Columns)).Append("\r\n");
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Concat(Enumerable.Repeat("", Columns.Length - cells.Length)).Select(ImpactView.Cell))).Append("\r\n");
        foreach (var s in d.Strategies)
        {
            Row("strategy", Name(s, w), N(s.Covered), N(s.CoveredProduction), N(s.CoveredCustomers), N(d.Scope.Installations), Hours(s.Total.From), Hours(s.Total.To), s.Total.Missing.Count == 0 ? "true" : "false",
                s.Time.WeeksFrom is { } f ? Hours(f) : "", s.Time.WeeksTo is { } t ? Hours(t) : "", s.Time.Deadline, N(s.FixedBranches), d.Recommended == s.Key ? "recommended" : s.Dominated ? "worse_than_another" : "");
        }

        foreach (var (s, o) in d.Strategies.SelectMany(s => s.Open.Select(o => (s, o))))
        {
            Row("installation", Name(s, w), "", "", "", "", "", "", "", "", "", "", "", "", o.InstallationExternalId, o.CustomerName, o.Group, o.Reason, o.Gap ?? "", o.Branch ?? "", o.Target ?? "");
        }

        return csv.ToString();
    }

    private static void Write(IReportCanvas c, PatchDocument d, string sha256, ReportWords w)
    {
        c.Title(d.Title);
        c.Muted($"{d.Product.Name} · {d.Subject.Identifier}");
        c.Statement(w.T("This compares possibilities and decides nothing. Hours and capacity were entered by people; Aftory suggests none.",
            "To porównanie możliwości, a nie decyzja. Godziny i moce zespołów wpisali ludzie; Aftory ich nie podpowiada."));
        c.Facts(
        [
            (w.T("Made at", "Utworzono"), ReportWords.Time(d.EvaluatedAt)),
            (w.T("Installations that need the fix", "Instalacje, które potrzebują poprawki"), N(d.Scope.Installations)),
            (w.T("In production", "W produkcji"), N(d.Scope.Production)),
            (w.T("Start of the work", "Początek prac"), d.StartsOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            (w.T("Deadline", "Termin"), d.Deadline is { } due ? ReportWords.Day(due) : w.None),
            (w.T("SHA-256 of the comparison in JSON", "SHA-256 porównania w JSON"), sha256),
        ]);
        c.Heading(w.T("Result", "Wynik"));
        c.Text(d.Recommended is { } best ? w.T("Recommended: ", "Rekomendacja: ") + Name(d.Strategies.Single(s => s.Key == best), w) : w.Code("strategy_verdict", d.Verdict));
        if (d.Missing.Count > 0)
        {
            c.Muted(string.Join(" ", d.Missing.Select(m => w.Code("strategy_missing", m) + ".")));
        }

        c.Table([w.T("Strategy", "Strategia"), w.T("Reached", "Obejmuje"), w.T("Effort", "Nakład"), w.T("Time", "Czas"), w.T("Channels with the fix", "Kanały z poprawką")], [3, 2, 3, 2, 1.4],
            [.. d.Strategies.Select(s => new[]
            {
                Name(s, w) + (s.Dominated ? "\n" + w.T("worse than another one in every respect", "gorsza od innej pod każdym względem") : ""),
                w.T($"{N(s.Covered)} of {N(d.Scope.Installations)}\nproduction: {N(s.CoveredProduction)} of {N(d.Scope.Production)}", $"{N(s.Covered)} z {N(d.Scope.Installations)}\nprodukcja: {N(s.CoveredProduction)} z {N(d.Scope.Production)}"),
                Effort(s.Total, w), Weeks(s.Time, w) + (s.Time.Deadline == "none" ? "" : "\n" + w.Code("strategy_deadline", s.Time.Deadline)), N(s.FixedBranches),
            })]);
        c.Heading(w.T("Channels", "Kanały"));
        c.Table([w.T("Channel", "Kanał"), w.T("Installations", "Instalacje"), w.T("Can the fix be made there", "Czy da się tam zrobić poprawkę"), w.T("Release with the fix", "Wydanie z poprawką")], [2, 1, 3, 3],
            [.. d.Branches.Select(b => new[]
            {
                b.Name, N(b.Installations), w.Code("fix_possibility", b.Fix) + (b.FixNote is null ? "" : "\n" + b.FixNote),
                b.Target is not { } t ? w.None : t.Planned ? w.T($"{t.Label}, planned, like {t.BasedOn!.VersionLabel}", $"{t.Label}, planowane, jak {t.BasedOn!.VersionLabel}") : t.Label,
            })]);
        foreach (var s in d.Strategies)
        {
            c.Heading(Name(s, w));
            c.Table([w.T("Channel", "Kanał"), w.T("What happens", "Co się dzieje")], [2, 6], [.. s.Branches.Select(b => new[]
            {
                b.Branch, b.Action == "move_to" ? w.T($"Customers move to {b.MoveTo}", $"Klienci przechodzą do {b.MoveTo}") : w.Code("branch_action", b.Action) + (b.Reason is null ? "" : $": {b.Reason}"),
            })]);
            c.Facts([.. s.Groups.Select(g => (w.Code("coverage", g.Key), N(g.Value)))]);
            if (s.Open.Count > 0)
            {
                c.Table([w.T("Installation", "Instalacja"), w.T("Customer", "Klient"), w.T("State", "Stan"), w.T("Reason", "Przyczyna")], [2, 2, 2, 4], [.. s.Open.Select(o => new[]
                {
                    o.InstallationExternalId, o.CustomerName, w.Code("coverage", o.Group), w.Code("coverage_reason", o.Reason) + (o.Gap is null ? "" : $": {w.Code("environment_gap", o.Gap)}"),
                })]);
            }
        }

        c.Heading(w.T("Assumptions", "Założenia"));
        foreach (var a in d.Assumptions)
        {
            c.Text(w.Code("strategy_assumption", a));
        }

        c.Footer(w.Footer);
    }
}
