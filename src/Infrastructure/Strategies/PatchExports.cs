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

    /// <summary>The same number for a reader: Polish writes a comma.</summary>
    private static string Said(decimal d, ReportWords w) => w.T(Hours(d), Hours(d).Replace('.', ','));

    /// <summary>"at least" as long as an estimate is missing.</summary>
    private static string Effort(EffortView e, ReportWords w)
    {
        var sum = e.From == e.To ? $"{Said(e.From, w)} h" : $"{Said(e.From, w)}–{Said(e.To, w)} h";
        return e.Missing.Count == 0 ? sum : w.T("at least ", "co najmniej ") + $"{Said(e.From, w)} h\n{w.T("missing: ", "brakuje: ")}{string.Join(", ", e.Missing.Select(m => Item(m, w)))}";
    }

    private static string Item(EffortKeyView k, ReportWords w) => w.Code("effort_item", k.Item) + (k.Branch is null ? "" : w.T($" in {k.Branch}", $" w kanale {k.Branch}"));

    private static string Weeks(StrategyTimeView t, ReportWords w) => t.WeeksFrom is not { } from ? w.T("unknown", "nieznany")
        : from == t.WeeksTo ? w.T($"{Said(from, w)} weeks", $"{Said(from, w)} tyg.") : w.T($"{Said(from, w)}–{Said(t.WeeksTo!.Value, w)} weeks", $"{Said(from, w)}–{Said(t.WeeksTo.Value, w)} tyg.");

    private static string Estimate(EstimateInput? e, ReportWords w) => e is null ? "" : (Range(e.From ?? e.To ?? 0, e.To ?? e.From ?? 0, w)) + (string.IsNullOrWhiteSpace(e.Source) ? "" : $" ({e.Source})");

    private static string Range(decimal from, decimal to, ReportWords w) => from == to ? $"{Said(from, w)} h" : $"{Said(from, w)}–{Said(to, w)} h";

    /// <summary>Every estimate and capacity a person entered, in the order of the form: without them nobody can tell later what the hours stand on (FR-124).</summary>
    private static IEnumerable<(string Item, string? Channel, string Value)> Inputs(PatchDocument d, ReportWords w)
    {
        foreach (var b in (d.Request.Branches ?? []).OfType<PatchBranchInput>())
        {
            yield return (w.Code("effort_item", "development"), b.Name, Estimate(b.Development, w));
            yield return (w.Code("effort_item", "testing"), b.Name, Estimate(b.Testing, w));
            yield return (w.Code("effort_item", "release"), b.Name, Estimate(b.Release, w));
            yield return (w.Code("effort_item", "maintenance") + w.T(", a month", ", miesięcznie"), b.Name,
                b.Maintenance is null ? "" : Estimate(b.Maintenance, w) + (b.MaintenanceMonths is { } m ? w.T($", for {N(m)} months", $", liczba miesięcy: {N(m)}") : ""));
        }

        var one = w.T(", one installation", ", jedna instalacja");
        yield return (w.Code("effort_item", "rollout_direct") + one, null, Estimate(d.Request.Costs?.RolloutDirect, w));
        yield return (w.Code("effort_item", "rollout_via_intermediate") + one, null, Estimate(d.Request.Costs?.RolloutViaIntermediate, w));
        yield return (w.Code("effort_item", "rollout_with_environment") + one, null, Estimate(d.Request.Costs?.RolloutWithEnvironment, w));
        yield return (w.Code("effort_item", "customer_service") + w.T(", one customer", ", jeden klient"), null, Estimate(d.Request.Costs?.CustomerService, w));
        foreach (var (team, hours) in new[] { ("development", d.Request.Capacity?.Development), ("testing", d.Request.Capacity?.Testing), ("rollout", d.Request.Capacity?.Rollout), ("service", d.Request.Capacity?.Service) })
        {
            yield return (w.Code("team", team) + w.T(", hours a week", ", godziny w tygodniu"), null, hours is { } h ? $"{Said(h, w)} h" : "");
        }
    }

    private static readonly string[] Columns =
        ["row", "strategy", "covered", "covered_production", "covered_customers", "in_scope", "effort_from_h", "effort_to_h", "effort_complete", "weeks_from", "weeks_to", "deadline", "fixed_channels", "verdict",
            "installation_external_id", "customer", "group", "reason", "gap", "channel", "target", "input", "value"];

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

        foreach (var (item, channel, value) in Inputs(d, w).Where(i => i.Value.Length > 0))
        {
            Row([.. Enumerable.Repeat("", Columns.Length - 4).Prepend("input").SkipLast(1), channel ?? "", "", item, value]);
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
            (w.T("Customers", "Klienci"), N(d.Scope.Customers)),
            (w.T("Taken out of the campaign, not counted", "Wyłączone z kampanii, nieliczone"), N(d.Scope.LeftOut)),
            (w.T("Start of the work", "Początek prac"), d.StartsOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            (w.T("Deadline", "Termin"), d.Deadline is { } due ? ReportWords.Day(due) : w.None),
            (w.T("Most installations not known", "Najwięcej instalacji, o których nie wiadomo"), $"{N(d.UndecidedLimitPercent)}%"),
            (w.T("SHA-256 of the comparison in JSON", "SHA-256 porównania w JSON"), sha256),
        ]);
        if (d.Scope.Truncated)
        {
            c.Statement(w.T("There are more installations than one comparison takes. The rest is not counted here.", "Instalacji jest więcej, niż mieści jedno porównanie. Pozostałe nie są tu policzone."));
        }

        c.Heading(w.T("Result", "Wynik"));
        c.Text(d.Recommended is { } best ? w.T("Recommended: ", "Rekomendacja: ") + Name(d.Strategies.Single(s => s.Key == best), w) : w.Code("strategy_verdict", d.Verdict));
        if (d.Missing.Count > 0)
        {
            c.Muted(string.Join(" ", d.Missing.Select(m => w.Code("strategy_missing", m) + ".")));
        }

        c.Table([w.T("Strategy", "Strategia"), w.T("Reached", "Obejmuje"), w.T("Effort", "Nakład"), w.T("Time", "Czas"), w.T("Channels with the fix", "Kanały z poprawką")], [3, 2, 3, 2, 1.4],
            [.. d.Strategies.Select(s => new[]
            {
                Name(s, w) + (s.Dominated ? "\n" + w.T("never better than another one", "w niczym nie lepsza od innej") : ""),
                w.T($"{N(s.Covered)} of {N(d.Scope.Installations)}\nproduction: {N(s.CoveredProduction)} of {N(d.Scope.Production)}\ncustomers: {N(s.CoveredCustomers)} of {N(d.Scope.Customers)}", $"{N(s.Covered)} z {N(d.Scope.Installations)}\nprodukcja: {N(s.CoveredProduction)} z {N(d.Scope.Production)}\nklienci: {N(s.CoveredCustomers)} z {N(d.Scope.Customers)}")
                    + (s.CoveredDeclared == 0 ? "" : "\n" + w.T($"from data entered by hand: {N(s.CoveredDeclared)}", $"z danych podanych ręcznie: {N(s.CoveredDeclared)}")),
                Effort(s.Total, w), Weeks(s.Time, w) + (s.Time.Deadline == "none" ? "" : "\n" + w.Code("strategy_deadline", s.Time.Deadline)), N(s.FixedBranches),
            })]);
        foreach (var n in d.NotBuilt)
        {
            c.Muted($"{w.Code("strategy_template", n.Template)}: " + (n.SameAs is null ? w.Code("strategy_not_built", n.Reason) : w.T("the same as ", "to samo co ") + (d.Strategies.FirstOrDefault(s => s.Key == n.SameAs) is { } twin ? Name(twin, w) : n.SameAs)) + ".");
        }

        var pairs = d.Strategies.SelectMany((a, i) => d.Strategies.Skip(i + 1).Select(b => (A: a, B: b))).ToList();
        if (pairs.Count > 0 && d.Comparisons.Count > 0)
        {
            c.Heading(w.T("What each strategy gains and loses", "Co każda strategia zyskuje i traci"));
            c.Table([w.T("Strategy", "Strategia"), w.T("Compared with", "W porównaniu z"), w.T("Difference", "Różnica")], [2, 2, 5], [.. pairs.Select(p => new[]
            {
                Name(p.A, w), Name(p.B, w),
                string.Join("\n", d.Comparisons.Where(x => x.Key == p.A.Key && x.Other == p.B.Key).Select(x => $"{w.Code("strategy_aspect", x.Aspect)}: {w.Code("aspect_answer", x.Answer)}")),
            })]);
        }

        c.Heading(w.T("Channels", "Kanały"));
        c.Table([w.T("Channel", "Kanał"), w.T("Installations", "Instalacje"), w.T("Can the fix be made there", "Czy da się tam zrobić poprawkę"), w.T("Release with the fix", "Wydanie z poprawką")], [2, 1, 3, 3],
            [.. d.Branches.Select(b => new[]
            {
                b.Name, N(b.Installations), w.Code("fix_possibility", b.Fix) + (b.FixNote is null ? "" : "\n" + b.FixNote),
                b.Target is not { } t ? w.None : t.Planned ? w.T($"{t.Label}, planned, like {t.BasedOn!.VersionLabel}", $"{t.Label}, planowane, jak {t.BasedOn!.VersionLabel}") : t.Label,
            })]);
        c.Heading(w.T("What people entered", "Co podali ludzie"));
        c.Table([w.T("Channel", "Kanał"), w.T("Item", "Pozycja"), w.T("Hours", "Godziny")], [2, 4, 4], [.. Inputs(d, w).Select(i => new[] { i.Channel ?? "", i.Item, i.Value.Length == 0 ? w.None : i.Value })]);
        foreach (var s in d.Strategies)
        {
            c.Heading(Name(s, w));
            c.Table([w.T("Channel", "Kanał"), w.T("What happens", "Co się dzieje")], [2, 6], [.. s.Branches.Select(b => new[]
            {
                b.Branch, b.Action == "move_to" ? w.T($"Customers move to {b.MoveTo}", $"Klienci przechodzą do {b.MoveTo}") : w.Code("branch_action", b.Action) + (b.Reason is null ? "" : $": {b.Reason}"),
            })]);
            c.Facts([.. s.Groups.Select(g => (w.Code("coverage", g.Key), N(g.Value)))]);
            c.Facts(
            [
                (w.T("Making the fix", "Zrobienie poprawki"), Effort(s.Engineering, w)), (w.T("Keeping the channels", "Utrzymanie kanałów"), Effort(s.Maintenance, w)),
                (w.T("Rollout", "Wdrożenia"), Effort(s.Rollout, w)), (w.T("Contact with customers", "Kontakt z klientami"), Effort(s.Service, w)),
            ]);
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
