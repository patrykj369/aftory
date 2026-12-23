// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using Aftory.Domain.Advisories;
using Aftory.Domain.Findings;
using Aftory.Domain.PublicAdvisories;

namespace Aftory.Infrastructure.PublicAdvisories;

/// <summary>The same advisory as a page to read: one file, no scripts, nothing loaded from elsewhere, every value encoded.</summary>
public static class AdvisoryPages
{
    private const string Style = """
        :root{color-scheme:light dark;--line:#c9d2e3;--muted:#55627a;--link:#0047ab}
        @media(prefers-color-scheme:dark){:root{--line:#3a4660;--muted:#a9b4c8;--link:#8fb4ff}}
        body{font:16px/1.55 system-ui,sans-serif;max-width:52rem;margin:0 auto;padding:1.5rem 1rem 3rem}
        h1{font-size:1.6rem;line-height:1.25;margin:0 0 1rem}h2{font-size:1.15rem;margin:2rem 0 .5rem}
        a{color:var(--link);overflow-wrap:anywhere}.text{white-space:pre-wrap;overflow-wrap:anywhere}.muted{color:var(--muted)}
        table{border-collapse:collapse;width:100%}th,td{text-align:left;vertical-align:top;padding:.4rem .75rem .4rem 0;border-bottom:1px solid var(--line)}td{overflow-wrap:anywhere}
        th{font-weight:600}tbody th{width:min(12rem,35%)}code{font-size:.85em;overflow-wrap:anywhere}
        """;

    public static string Html(CsafAdvisory a, string sha256)
    {
        ArgumentNullException.ThrowIfNull(a);
        var pl = a.Language == "pl";
        string T(string en, string polish) => pl ? polish : en;
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        static string Link(string url) => $"<a href=\"{E(url)}\" rel=\"noreferrer\">{E(url)}</a>";
        static string Date(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        var last = a.Revisions[^1];
        var file = CsafDocuments.FileName(a.TrackingId);
        var h = new StringBuilder();
        h.Append("<!doctype html>\n<html lang=\"").Append(a.Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>")
            .Append(E(a.Title)).Append("</title>\n<style>\n").Append(Style).Append("\n</style>\n</head>\n<body>\n<main>\n<h1>").Append(E(a.Title)).Append("</h1>\n");

        void Row(string name, string html) => h.Append("<tr><th scope=\"row\">").Append(E(name)).Append("</th><td>").Append(html).Append("</td></tr>\n");
        h.Append("<table><tbody>\n");
        Row(T("Identifier", "Identyfikator"), E(a.TrackingId));
        Row(T("Published by", "Wydawca"), E(a.Publisher.Name));
        Row(T("First released", "Pierwsze wydanie"), Date(a.Revisions[0].At));
        Row(T("This version", "Ta wersja"), $"{last.Number.ToString(CultureInfo.InvariantCulture)}, {Date(last.At)}");
        Row(T("Vulnerability", "Podatność"), E(string.Join(", ", a.Aliases.Prepend(a.VulnerabilityId).Distinct(StringComparer.OrdinalIgnoreCase))));
        if (Cvss.BaseScore(a.CvssVector) is { } score && a.Products.Any(p => p.Outcome is AssessmentOutcome.Affected or AssessmentOutcome.Unknown))
        {
            Row("CVSS", $"{score.ToString("0.0", CultureInfo.InvariantCulture)} <code>{E(a.CvssVector)}</code>");
        }

        h.Append("</tbody></table>\n");
        void Section(string title, string text) => h.Append("<h2>").Append(E(title)).Append("</h2>\n<p class=\"text\">").Append(E(text.ReplaceLineEndings("\n"))).Append("</p>\n");
        Section(T("Description", "Opis"), a.Description);

        h.Append("<h2>").Append(T("Versions", "Wersje")).Append("</h2>\n<table><thead><tr><th scope=\"col\">").Append(E(a.ProductName)).Append("</th><th scope=\"col\">")
            .Append(T("Status", "Status")).Append("</th></tr></thead><tbody>\n");
        foreach (var p in a.Products)
        {
            h.Append("<tr><td>").Append(E(p.Version)).Append("</td><td>").Append(p.Outcome switch
            {
                AssessmentOutcome.Affected => T("Affected", "Podatna"),
                AssessmentOutcome.Fixed => T("Fixed", "Naprawiona"),
                AssessmentOutcome.NotAffected => T("Not affected", "Niepodatna"),
                _ => T("Under investigation", "W trakcie oceny"),
            }).Append("</td></tr>\n");
        }

        h.Append("</tbody></table>\n");
        if (a.Products.Any(p => p.Outcome == AssessmentOutcome.Affected))
        {
            Section(a.Remediation switch
            {
                RemediationKind.VendorFix => T("Fix", "Poprawka"),
                RemediationKind.Mitigation => T("Mitigation", "Ograniczenie ryzyka"),
                RemediationKind.Workaround => T("Workaround", "Obejście"),
                RemediationKind.NoFixPlanned => T("No fix planned", "Poprawka nie jest planowana"),
                _ => T("No fix available", "Brak poprawki"),
            }, a.RemediationText);
            if (a.RemediationUrl is { } url)
            {
                h.Append("<p>").Append(Link(url)).Append("</p>\n");
            }
        }

        h.Append("<h2>").Append(T("References", "Odnośniki")).Append("</h2>\n<ul>\n<li>").Append(T("Machine-readable document (CSAF 2.0): ", "Dokument do odczytu maszynowego (CSAF 2.0): "))
            .Append(Link(CsafDocuments.Address(a.Publisher.BaseUrl, a.Year, a.TrackingId))).Append("</li>\n");
        if (a.SourceUrl is { } source)
        {
            h.Append("<li>").Append(T("Source of the vulnerability description: ", "Źródło opisu podatności: ")).Append(Link(source)).Append("</li>\n");
        }

        h.Append("</ul>\n<h2>").Append(T("Version history", "Historia wersji")).Append("</h2>\n<table><thead><tr><th scope=\"col\">").Append(T("Version", "Wersja"))
            .Append("</th><th scope=\"col\">").Append(T("Date", "Data")).Append("</th><th scope=\"col\">").Append(T("What changed", "Co się zmieniło")).Append("</th></tr></thead><tbody>\n");
        foreach (var r in a.Revisions.Reverse())
        {
            h.Append("<tr><td>").Append(r.Number.ToString(CultureInfo.InvariantCulture)).Append("</td><td>").Append(Date(r.At)).Append("</td><td>").Append(E(r.Summary)).Append("</td></tr>\n");
        }

        h.Append("</tbody></table>\n");
        if (a.Publisher.ContactDetails is { Length: > 0 } contact)
        {
            Section(T("Contact", "Kontakt"), contact);
        }

        h.Append("<p class=\"muted\">SHA-256 (").Append(E(file)).Append("): <code>").Append(E(sha256)).Append("</code></p>\n</main>\n</body>\n</html>\n");
        return h.ToString();
    }
}
