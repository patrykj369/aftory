// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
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

    /// <summary>The closing line of the document.</summary>
    void Footer(string text) => Muted(text);
}

/// <summary>What a state means to the reader, with the colours of the application (docs/63 §13). The word always stands next to it.</summary>
public enum ReportTone
{
    None,
    Good,
    Info,
    Review,
    Critical,
    Unknown,
}

/// <summary>A cell with an optional second line and an optional state mark. A line break in the text starts a new line.</summary>
public sealed record ReportCell(string Text, string? Detail = null, ReportTone Tone = ReportTone.None, bool Strong = false);

/// <param name="Header">The words over the column.</param>
/// <param name="Number">Numbers stand to the right.</param>
/// <param name="Name">Holds identifiers or names, which need room to stay in one piece beside a long text.</param>
public sealed record ReportColumn(string Header, bool Number = false, bool Name = false);

/// <summary>A headline number. The tone colours it only when there is something to act on.</summary>
public sealed record ReportFigure(string Label, string Value, string? Detail = null, ReportTone Tone = ReportTone.None);

/// <summary>One part of a whole, drawn as a bar next to its number.</summary>
public sealed record ReportShare(string Label, int Count, ReportTone Tone);

/// <summary>
/// A printable page with no script, no external resource and every value HTML-encoded (T-SEC-05). It opens with a cover
/// that holds the logo, the title and the first muted line after it; anything else starts the body of the document.
/// </summary>
public sealed class ReportPage : IReportCanvas
{
    private const string Style =
        ":root{color-scheme:light;--ink:#0b1220;--muted:#4a5873;--line:#d9e0ec;--rule:#0b1220;--accent:#2968e8;--cover:#0b1a36;" +
        "--good:#0b7a55;--info:#2968e8;--review:#b06a00;--critical:#cb1f2d;--unknown:#7d8ca6}" +
        "*,:before{box-sizing:border-box}" +
        "body{font:14px/1.5 Inter,'Segoe UI',system-ui,-apple-system,Roboto,sans-serif;color:var(--ink);background:#e8ecf3;margin:0;padding:32px 16px;" +
        "font-variant-numeric:tabular-nums;-webkit-print-color-adjust:exact;print-color-adjust:exact}" +
        ".sheet{max-width:1120px;margin:0 auto;background:#fff}" +
        // Cover
        ".cover{background:var(--cover);color:#fff;padding:36px 56px 40px}.logo svg{display:block;height:46px;width:auto;margin-left:-2px}" +
        ".cover h1{font-size:36px;line-height:1.15;font-weight:600;letter-spacing:-.015em;margin:44px 0 0;text-wrap:balance;overflow-wrap:anywhere}" +
        ".cover p{font-size:17px;color:#c5d3ec;margin:8px 0 0;overflow-wrap:anywhere}" +
        ".cover dl{display:flex;flex-wrap:wrap;gap:16px 48px;margin:32px 0 0}.cover dt{font-size:13px;color:#a3b5d6}.cover dd{margin:2px 0 0;font-weight:600;overflow-wrap:anywhere}" +
        // Body
        "main{padding:16px 56px 40px}p{margin:0 0 12px;max-width:80ch}.muted,.statement{color:var(--muted)}" +
        ".lead{font-size:18px;line-height:1.5;margin-bottom:20px}.figures+.lead{margin-top:20px}.statement{font-size:13px;margin:20px 0}" +
        "h2{font-size:21px;line-height:1.3;font-weight:600;letter-spacing:-.01em;margin:44px 0 14px;overflow-wrap:anywhere}main>:first-child{margin-top:24px}" +
        "h3{font-size:15px;line-height:1.4;font-weight:600;margin:24px 0 4px;overflow-wrap:anywhere}" +
        ".figures{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));margin:0;border-top:2px solid var(--rule);border-bottom:1px solid var(--line)}" +
        ".figures div{padding:14px 16px 16px 0;display:flex;flex-direction:column}.figures dt{font-size:13px;line-height:1.35;color:var(--muted);order:2}" +
        ".figures dd{margin:0;font-size:34px;line-height:1.2;font-weight:600;letter-spacing:-.02em}.figures dd small{font-size:14px;font-weight:400;letter-spacing:0;color:var(--muted);margin-left:6px}" +
        ".figures .critical{color:var(--critical)}" +
        ".pair{display:grid;grid-template-columns:1fr 1fr;gap:8px 48px}.pair h3{margin-top:12px}" +
        // Tables
        "table{border-collapse:collapse;width:100%;margin:8px 0 16px;font-size:13px;line-height:1.45}" +
        "th{font-weight:600;color:var(--muted);text-align:left;vertical-align:bottom;padding:6px 14px 6px 0;border-bottom:1.5px solid var(--rule)}" +
        "td{padding:8px 14px 8px 0;border-bottom:1px solid var(--line);text-align:left;vertical-align:top;overflow-wrap:anywhere}" +
        "th:last-child,td:last-child{padding-right:0}.n{text-align:right;white-space:nowrap}td small{display:block;font-size:12px;font-weight:400;color:var(--muted)}" +
        "th.name{width:19%}.strong{font-weight:600}.shares td{padding-top:6px;padding-bottom:6px}.shares .bar{width:34%}.shares .zero{color:var(--muted)}" +
        ".bar i{display:block;height:8px;margin-top:6px;background:#edf1f7}.bar b{display:block;height:8px;min-width:2px;background:var(--accent)}" +
        ".tone,td small{overflow-wrap:break-word}.tone+small{white-space:nowrap;padding-left:15px}.tone{position:relative;display:block;padding-left:15px}.tone:before{content:'';position:absolute;left:0;top:.42em;width:8px;height:8px;border-radius:50%;background:currentColor}" +
        ".tone.good:before,.bar b.good{background:var(--good)}.tone.info:before,.bar b.info{background:var(--info)}.tone.review:before,.bar b.review{background:var(--review)}" +
        ".tone.critical:before,.bar b.critical{background:var(--critical)}td .tone.critical{color:var(--critical);font-weight:600}" +
        ".tone.unknown:before{background:none;border:2px solid var(--unknown)}.bar b.unknown{background:var(--unknown)}" +
        // Facts and footer
        ".facts{display:grid;grid-template-columns:1fr 1fr;gap:0 48px;margin:0 0 16px;border-top:1.5px solid var(--rule)}" +
        ".facts div{display:grid;grid-template-columns:minmax(0,2fr) minmax(0,3fr);gap:16px;padding:8px 0;border-bottom:1px solid var(--line);font-size:13px}" +
        ".facts dt{color:var(--muted)}.facts dd{margin:0;overflow-wrap:anywhere}" +
        "footer{margin:0 56px;padding:16px 0 28px;border-top:1px solid var(--line);font-size:12px;color:var(--muted)}" +
        // A table row becomes a block of labelled lines on a phone.
        "@media screen and (max-width:760px){body{padding:0}.cover{padding:24px 20px 28px}.cover h1{font-size:28px;margin-top:32px}.cover dl{gap:14px 32px}main{padding:8px 20px 28px}footer{margin:0 20px}" +
        ".pair,.facts{grid-template-columns:minmax(0,1fr)}.figures{grid-template-columns:1fr 1fr}.lead{font-size:16px}" +
        ".rows,.rows tbody,.rows tr,.rows td{display:block}.rows thead{display:none}.rows tbody{border-top:1.5px solid var(--rule)}.rows tr{padding:10px 0;border-bottom:1px solid var(--line)}" +
        ".rows td{display:grid;grid-template-columns:minmax(0,2fr) minmax(0,3fr);gap:12px;border:0;padding:3px 0;text-align:left;white-space:normal}" +
        ".rows td:before{content:attr(data-label);color:var(--muted)}.rows td:empty{display:none}}" +
        "@page{size:A4 landscape;margin:13mm 12mm 15mm;@bottom-right{content:counter(page) ' / ' counter(pages);font:8pt 'Segoe UI',sans-serif;color:#4a5873}}" +
        "@media print{body{padding:0;background:none;font-size:9.5pt}.sheet{max-width:none}.cover{padding:9mm 9mm 10mm}.cover h1{font-size:24pt;margin-top:12mm}.cover p{font-size:12pt}main{padding:2mm 0 0}footer{margin:0}" +
        ".lead{font-size:12pt}h2{font-size:14pt;margin-top:9mm}h3{font-size:10.5pt}table,.facts div,.statement{font-size:8pt}.rows td,.rows th{padding-right:6px}.tone{padding-left:11px}.tone+small{padding-left:11px}.tone:before{width:6px;height:6px}td small{font-size:7.5pt}.figures{grid-template-columns:repeat(5,1fr)}.figures dd{font-size:21pt}.figures dt{font-size:8pt}" +
        "h2,h3,h3+p,thead{break-after:avoid}tr,.figures,.facts div,.pair>div{break-inside:avoid}}";

    private static readonly Lazy<string> Logo = new(() =>
    {
        using var stream = typeof(ReportPage).Assembly.GetManifestResourceStream("Aftory.Brand.wordmark-on-dark.svg")
            ?? throw new InvalidOperationException("The logo is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Trim();
    });

    private readonly StringBuilder html = new();
    private bool inBody;
    private string? footer;

    public ReportPage(ReportWords words, string title)
    {
        ArgumentNullException.ThrowIfNull(words);
        html.Append("<!doctype html><html lang=\"").Append(words.Language)
            .Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
            .Append(E(title)).Append("</title><style>").Append(Style).Append("</style></head><body><div class=\"sheet\"><header class=\"cover\"><div class=\"logo\">")
            .Append(Logo.Value).Append("</div>");
    }

    public void Title(string text) => html.Append("<h1>").Append(E(text)).Append("</h1>");

    /// <summary>Facts a reader needs before the first page is turned; only before the body starts.</summary>
    public void CoverFacts(IReadOnlyList<(string Label, string Value)> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (inBody)
        {
            throw new InvalidOperationException("The cover is already closed.");
        }

        List("", facts);
    }

    public void Heading(string text) => Body().Append("<h2>").Append(E(text)).Append("</h2>");

    public void Subheading(string text) => Body().Append("<h3>").Append(E(text)).Append("</h3>");

    public void Lead(string text) => Body().Append("<p class=\"lead\">").Append(E(text)).Append("</p>");

    public void Text(string text) => Body().Append("<p>").Append(E(text)).Append("</p>");

    public void Muted(string text) => html.Append("<p class=\"muted\">").Append(E(text)).Append("</p>");

    public void Statement(string text) => Body().Append("<p class=\"statement\">").Append(E(text)).Append("</p>");

    public void Facts(IReadOnlyList<(string Label, string Value)> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        Body();
        List("facts", facts);
    }

    public void Figures(IReadOnlyList<ReportFigure> figures)
    {
        ArgumentNullException.ThrowIfNull(figures);
        Body().Append("<dl class=\"figures\">");
        foreach (var f in figures)
        {
            html.Append("<div><dt>").Append(E(f.Label)).Append("</dt><dd class=\"").Append(Class(f.Tone)).Append("\">").Append(E(f.Value));
            if (f.Detail is not null)
            {
                html.Append("<small>").Append(E(f.Detail)).Append("</small>");
            }

            html.Append("</dd></div>");
        }

        html.Append("</dl>");
    }

    /// <summary>Groups of parts of a whole, two next to each other. A part of zero stays in the list, so nothing looks left out.</summary>
    public void Shares(IReadOnlyList<(string Title, IReadOnlyList<ReportShare> Parts)> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        Body().Append("<div class=\"pair\">");
        foreach (var (title, parts) in groups)
        {
            var total = parts.Sum(p => p.Count);
            html.Append("<div><h3>").Append(E(title)).Append("</h3><table class=\"shares\"><tbody>");
            foreach (var p in parts)
            {
                html.Append(p.Count == 0 ? "<tr class=\"zero\">" : "<tr>").Append("<td>");
                Mark(p.Tone, E(p.Label));
                html.Append("</td><td class=\"bar\">");
                Bar(p.Count, total, p.Tone);
                html.Append("</td><td class=\"n strong\">").Append(p.Count.ToString(CultureInfo.InvariantCulture))
                    .Append("</td><td class=\"n\">").Append(Percent(p.Count, total)).Append("</td></tr>");
            }

            html.Append("</tbody></table></div>");
        }

        html.Append("</div>");
    }

    public void Table(string[] headers, double[] widths, IReadOnlyList<string[]> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        Table([.. headers.Select(h => new ReportColumn(h))], [.. rows.Select(r => r.Select(c => new ReportCell(c)).ToArray())]);
    }

    public void Table(IReadOnlyList<ReportColumn> columns, IReadOnlyList<ReportCell[]> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        Body().Append("<table class=\"rows\"><thead><tr>");
        foreach (var c in columns)
        {
            html.Append(c.Number ? "<th class=\"n\">" : c.Name ? "<th class=\"name\">" : "<th>").Append(E(c.Header)).Append("</th>");
        }

        html.Append("</tr></thead><tbody>");
        foreach (var row in rows)
        {
            html.Append("<tr>");
            for (var i = 0; i < row.Length; i++)
            {
                var cell = row[i];
                html.Append("<td data-label=\"").Append(E(columns[i].Header)).Append('"').Append(columns[i].Number ? " class=\"n\">" : ">");
                if (!string.IsNullOrEmpty(cell.Text) || cell.Detail is not null)
                {
                    html.Append(cell.Strong ? "<div class=\"strong\">" : "<div>");
                    Mark(cell.Tone, string.Join("<br>", (cell.Text ?? "").Split('\n').Select(E)));
                    if (cell.Detail is not null)
                    {
                        html.Append("<small>").Append(E(cell.Detail)).Append("</small>");
                    }

                    html.Append("</div>");
                }

                html.Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</tbody></table>");
    }

    public void Footer(string text) => footer = text;

    public string ToHtml() => Body() + "</main>" + (footer is null ? "" : $"<footer>{E(footer)}</footer>") + "</div></body></html>";

    /// <summary>A share in whole percent: something is never shown as 0% and a part is never shown as 100%.</summary>
    public static string Percent(int part, int whole)
    {
        if (whole <= 0 || part <= 0)
        {
            return "0%";
        }

        var percent = (int)Math.Round(100d * part / whole, MidpointRounding.AwayFromZero);
        return percent == 0 ? "<1%" : percent == 100 && part < whole ? ">99%" : $"{percent.ToString(CultureInfo.InvariantCulture)}%";
    }

    private StringBuilder Body()
    {
        if (!inBody)
        {
            inBody = true;
            html.Append("</header><main>");
        }

        return html;
    }

    private void List(string css, IReadOnlyList<(string Label, string Value)> facts)
    {
        html.Append("<dl class=\"").Append(css).Append("\">");
        foreach (var (label, value) in facts)
        {
            html.Append("<div><dt>").Append(E(label)).Append("</dt><dd>").Append(E(value)).Append("</dd></div>");
        }

        html.Append("</dl>");
    }

    /// <summary>Writes text that is HTML-encoded already, with the mark of its state.</summary>
    private void Mark(ReportTone tone, string encoded)
    {
        if (tone == ReportTone.None)
        {
            html.Append(encoded);
            return;
        }

        html.Append("<span class=\"tone ").Append(Class(tone)).Append("\">").Append(encoded).Append("</span>");
    }

    private void Bar(int part, int whole, ReportTone tone)
    {
        html.Append("<i>");
        if (part > 0 && whole > 0)
        {
            html.Append("<b class=\"").Append(Class(tone)).Append("\" style=\"width:")
                .Append((100d * part / whole).ToString("0.##", CultureInfo.InvariantCulture)).Append("%\"></b>");
        }

        html.Append("</i>");
    }

    private static string Class(ReportTone tone) => tone switch
    {
        ReportTone.Good => "good",
        ReportTone.Info => "info",
        ReportTone.Review => "review",
        ReportTone.Critical => "critical",
        ReportTone.Unknown => "unknown",
        _ => "",
    };

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
}
