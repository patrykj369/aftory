// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text;

namespace Aftory.Infrastructure.Reports;

/// <summary>What a printable report is built from; the same content goes to a page (HTML) or to a PDF.</summary>
public interface IReportCanvas
{
    void Title(string text);

    void Heading(string text);

    void Text(string text);

    void Muted(string text);

    void Statement(string text);

    void Facts(IReadOnlyList<(string Label, string Value)> facts);

    /// <summary>A line break in a cell starts a new line. Widths are relative and only the PDF needs them.</summary>
    void Table(string[] headers, double[] widths, IReadOnlyList<string[]> rows);
}

/// <summary>A printable page with no script, no external resource and every value HTML-encoded (T-SEC-05).</summary>
public sealed class ReportPage : IReportCanvas
{
    private const string Style =
        ":root{color-scheme:light;--ink:#0b1a3a;--muted:#4a5878;--line:#d5ddef;--accent:#1d4ed8;--soft:#eef3ff}" +
        "body{font:14px/1.5 system-ui,-apple-system,'Segoe UI',sans-serif;color:var(--ink);margin:32px auto;max-width:1100px;padding:0 16px}" +
        "h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:28px 0 8px;border-bottom:2px solid var(--accent);padding-bottom:4px}" +
        "table{border-collapse:collapse;width:100%;margin:8px 0}th,td{border:1px solid var(--line);padding:4px 6px;text-align:left;vertical-align:top}" +
        "td,dd{overflow-wrap:anywhere}th{background:var(--soft)}.muted{color:var(--muted)}" +
        ".statement{border-left:4px solid var(--accent);background:var(--soft);padding:8px 12px}dl{display:grid;grid-template-columns:max-content 1fr;gap:2px 16px}" +
        "dt{color:var(--muted)}dd{margin:0}@media print{body{margin:0}h2{break-after:avoid}tr{break-inside:avoid}}";

    private readonly StringBuilder html = new();

    public ReportPage(ReportWords words, string title)
    {
        ArgumentNullException.ThrowIfNull(words);
        html.Append("<!doctype html><html lang=\"").Append(words.Language)
            .Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(E(title)).Append("</title><style>").Append(Style).Append("</style></head><body>");
    }

    public void Title(string text) => html.Append("<h1>").Append(E(text)).Append("</h1>");

    public void Heading(string text) => html.Append("<h2>").Append(E(text)).Append("</h2>");

    public void Text(string text) => html.Append("<p>").Append(E(text)).Append("</p>");

    public void Muted(string text) => html.Append("<p class=\"muted\">").Append(E(text)).Append("</p>");

    public void Statement(string text) => html.Append("<p class=\"statement\">").Append(E(text)).Append("</p>");

    public void Facts(IReadOnlyList<(string Label, string Value)> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        html.Append("<dl>");
        foreach (var (label, value) in facts)
        {
            html.Append("<dt>").Append(E(label)).Append("</dt><dd>").Append(E(value)).Append("</dd>");
        }

        html.Append("</dl>");
    }

    public void Table(string[] headers, double[] widths, IReadOnlyList<string[]> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        html.Append("<table><tr>");
        foreach (var header in headers)
        {
            html.Append("<th>").Append(E(header)).Append("</th>");
        }

        html.Append("</tr>");
        foreach (var row in rows)
        {
            html.Append("<tr>");
            foreach (var cell in row)
            {
                html.Append("<td>").Append(string.Join("<br>", (cell ?? "").Split('\n').Select(E))).Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</table>");
    }

    public string ToHtml() => html + "</body></html>";

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
}
