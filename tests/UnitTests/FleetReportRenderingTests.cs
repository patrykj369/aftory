// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Reports;

namespace Aftory.UnitTests;

/// <summary>The printable installation report (PSCP-157, docs/45): what it says for a mixed, a clean and an empty scope.</summary>
public class FleetReportRenderingTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 26, 12, 46, 0, TimeSpan.Zero);
    private static readonly string Sha = new('b', 64);

    private static FleetReportRow Row(string id, string customer, string update, string support, string freshness, string consistency, int fresh, int nodes,
        string[] reasons, DateTimeOffset? deadline = null, DateTimeOffset? until = null) =>
        new(Guid.NewGuid(), id, customer, "Medilink Server", "stable", freshness, consistency, support, update, reasons, nodes, fresh, At.AddDays(3), deadline, until,
            "medilink-5.4.2 (5.4.2)", 4);

    private static readonly FleetReportRow[] Mixed =
    [
        Row("szpital-poludnie-prod", "Szpital Południowy w Łodzi", "overdue", "eol", "fresh", "consistent", 4, 4,
            ["all_nodes_fresh", "single_release", "support_ended", "deadline_passed"], At.AddDays(-12), At.AddDays(-40)),
        Row("klinika-nova-prod", "Klinika Nova", "update_due", "supported", "stale", "divergent", 2, 3,
            ["node_stale", "mixed_outside_policy", "before_deadline"], At.AddDays(9), At.AddDays(300)),
        Row("przychodnia-lesna", "Przychodnia <b>Leśna</b>", "unknown", "unknown", "missing", "incomplete", 0, 2, ["node_missing", "release_unknown"]),
        Row("centrum-med-gdynia", "Centrum Medyczne Gdynia", "current", "supported", "fresh", "consistent", 6, 6,
            ["all_nodes_fresh", "single_release", "recommended_release"], null, At.AddDays(300)),
        Row("sanatorium-test", "Sanatorium Zdrój", "excepted", "supported", "conflict", "rollout", 1, 2, ["node_conflict", "exception_active"], null, At.AddDays(90)),
    ];

    private static FleetReportDocument Document(params FleetReportRow[] rows)
    {
        Dictionary<string, int> Count(Func<FleetReportRow, string> of, params string[] states) => states.ToDictionary(s => s, s => rows.Count(r => of(r) == s));
        var gaps = rows.Where(r => r.Freshness != "fresh").ToList();
        var totals = new FleetReportTotals(rows.Length, rows.Sum(r => r.NodesInScope), rows.Sum(r => r.NodesFresh),
            Count(r => r.Freshness, "fresh", "stale", "conflict", "unverified", "missing"), Count(r => r.Consistency, "consistent", "rollout", "divergent", "incomplete"),
            Count(r => r.Support, "supported", "eol", "unknown"), Count(r => r.Update, "current", "allowed", "excepted", "update_due", "overdue", "unknown"));
        return new FleetReportDocument(1, Guid.Parse("01a2b263-0fe5-7b6d-ba1c-82ac3618d3cd"), At, null, "manual", null, new FleetReportScope(null, null),
            new FleetReportBasis(At, "fleet-v1", 2, rows.Length == 0 ? [] : [new FleetReportPolicy(Guid.NewGuid(), "Medilink Server", 4)], false, 5000),
            FleetReports.Statement, totals,
            new FleetReportUncertainty(gaps.Count, totals.NodesInScope - totals.NodesFresh, totals.Update["unknown"], totals.Support["unknown"],
                gaps.SelectMany(r => r.Reasons).Where(Aftory.Domain.InstalledBase.FleetReasons.IsGap).GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count())),
            rows.Length == 0 ? [] :
            [
                new FleetReportAdoption("Medilink Server", "stable", rows.Length, totals.NodesInScope, totals.NodesFresh, "medilink-5.4.2 (5.4.2)", At.AddDays(9), 4,
                [
                    new FleetReportAdoptionRelease("medilink-5.4.2 (5.4.2)", totals.NodesFresh - 4, 3, "supported", At.AddDays(300), true),
                    new FleetReportAdoptionRelease("medilink-5.1.0 (5.1.0)", 4, 1, "eol", At.AddDays(-40), false),
                ]),
            ],
            [.. rows.Where(r => r.Update is "overdue" or "update_due" || r.Support == "eol")], gaps, rows);
    }

    private static string Page(FleetReportDocument d, string language)
    {
        var html = FleetReports.Html(d, Sha, language);
        if (Environment.GetEnvironmentVariable("AFTORY_HTML_SAMPLES") is { Length: > 0 } folder)
        {
            File.WriteAllText(Path.Combine(folder, $"fleet-{d.Installations.Count}-{language}.html"), html); // for a look in a browser; not part of the assertion
        }

        return html;
    }

    [Fact]
    public void The_page_leads_with_the_numbers_and_keeps_the_limits_the_unknown_and_the_basis()
    {
        var pl = WebUtility.HtmlDecode(Page(Document(Mixed), "pl"));
        Assert.Contains("Raport obejmuje 5 instalacji i 17 serwerów. Dla 1 instalacji nie wiadomo, czy wymagają aktualizacji.", pl, StringComparison.Ordinal);
        Assert.Contains("<dd class=\"critical\">1<small>z 5</small>", pl, StringComparison.Ordinal);
        Assert.Contains(FleetReports.StatementPl, pl, StringComparison.Ordinal);
        Assert.Contains("Któryś serwer nie ma pomiaru", pl, StringComparison.Ordinal);
        Assert.Contains(Sha, pl, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"aftory\"", pl, StringComparison.Ordinal);
        Assert.DoesNotMatch(">[a-z]+(_[a-z]+)+<", pl);

        var en = WebUtility.HtmlDecode(Page(Document(Mixed), "en"));
        Assert.Contains("The report covers 5 installations and 17 servers.", en, StringComparison.Ordinal);
        Assert.Contains(FleetReports.Statement, en, StringComparison.Ordinal);
        Assert.DoesNotMatch(">[a-z]+(_[a-z]+)+<", en);
    }

    [Fact]
    public void An_empty_scope_confirms_nothing_and_prints_no_reassuring_sentence()
    {
        var pl = WebUtility.HtmlDecode(Page(Document(), "pl"));
        Assert.Contains("W tym zakresie nie ma żadnej instalacji, więc raport niczego nie potwierdza.", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("Każdy serwer w zakresie", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("nic nie wymaga aktualizacji", pl, StringComparison.Ordinal);
        Assert.Contains(FleetReports.StatementPl, pl, StringComparison.Ordinal);
        Assert.Contains(Sha, pl, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_to_update_is_said_only_when_every_state_is_known()
    {
        var clean = WebUtility.HtmlDecode(Page(Document(Mixed[3]), "pl"));
        Assert.Contains("Według obowiązującej polityki nic nie wymaga aktualizacji.", clean, StringComparison.Ordinal);
        Assert.Contains("Każdy serwer w zakresie ma aktualny zweryfikowany dowód.", clean, StringComparison.Ordinal);
        Assert.Contains("Raport obejmuje 1 instalację i 6 serwerów.", clean, StringComparison.Ordinal);

        var partly = WebUtility.HtmlDecode(Page(Document(Mixed[3], Mixed[2]), "pl"));
        Assert.Contains("Żadna instalacja o znanym stanie nie wymaga aktualizacji. Stan nieznany: 1.", partly, StringComparison.Ordinal);
        Assert.DoesNotContain("nic nie wymaga aktualizacji.", partly, StringComparison.Ordinal);

        var nothingKnown = WebUtility.HtmlDecode(FleetReports.Html(Document(Mixed[2]), Sha, "pl"));
        Assert.Contains("nie da się powiedzieć, czy coś wymaga aktualizacji", nothingKnown, StringComparison.Ordinal);
    }

    [Fact]
    public void Values_are_encoded_and_the_page_loads_nothing()
    {
        var html = Page(Document(Mixed), "pl");
        Assert.Contains("Przychodnia &lt;b&gt;Le", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<script|<link|<img|url\\((?!#c)|@import|href=|src=", html);
    }

    [Theory]
    [InlineData(0, 0, "0%")]
    [InlineData(0, 5, "0%")]
    [InlineData(1, 1000, "<1%")]
    [InlineData(999, 1000, ">99%")]
    [InlineData(1, 3, "33%")]
    [InlineData(5, 5, "100%")]
    public void A_share_never_rounds_to_nothing_or_to_everything(int part, int whole, string expected) => Assert.Equal(expected, ReportPage.Percent(part, whole));

    [Theory]
    [InlineData(1, "1 serwer")]
    [InlineData(3, "3 serwery")]
    [InlineData(12, "12 serwerów")]
    [InlineData(22, "22 serwery")]
    [InlineData(0, "0 serwerów")]
    public void Polish_counts_use_the_right_form(int n, string expected) =>
        Assert.Equal(expected, new ReportWords("pl").Count(n, ("server", "servers"), ("serwer", "serwery", "serwerów")));
}
