// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Reports;

namespace Aftory.UnitTests;

/// <summary>Renderings of a customer evidence pack (PSCP-084): CSV, HTML and the PDF written without third-party libraries.</summary>
public partial class EvidencePackRenderingTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    internal static PackDocument Sample(int rows = 3, string customer = "Szpital Południowy — Łódź")
    {
        var evidence = new ReportEvidence(Guid.Parse("0193b7a0-0000-7000-8000-000000000001"), "runtime", "Collector SDK", "collector_sdk",
            "b1", At.AddHours(-2), At.AddHours(-2), "runtime", "lab-app-b102", "valid", new string('a', 64));
        var results = Enumerable.Range(1, rows).Select(i => new PackResult(Guid.NewGuid(), $"=cmd|' /C calc'!A{i}", "production", At.AddDays(-3),
            i % 3 == 0 ? "unknown" : "fixed", i % 3 == 0 ? "node_unknown" : "all_nodes_resolved", At.AddDays(1), i % 3 == 0 ? null : At.AddHours(-2),
            i % 3 == 0 ? "blocking" : "verified", null, [new ReportNode(Guid.NewGuid(), "b1", "fixed", "all_nodes_resolved", "lab-app-b102 (1.0.2)", At.AddDays(1), null, [evidence.Id])],
            i % 3 == 0 ? [new ReportGap(Guid.NewGuid(), "b1", "no_evidence", "Send a heartbeat.")] : [], i % 3 == 0 ? [] : [evidence.Id])).ToList();
        var campaign = new PackCampaign(
            new ReportCampaign(Guid.NewGuid(), "CVE-2099-0001 in Lab App", "open", "lab-app", "Lab App", "CVE-2099-0001", "security-lead", null, "lab-app-b102 (1.0.2)", At.AddDays(-3)),
            new ReportBasis(At, 4, 2, "node-engine/3"), results.Count, results.Count(r => r.State == "fixed"), results.Count(r => r.State != "fixed"),
            new Dictionary<string, int> { ["affected"] = 0, ["fixed"] = results.Count(r => r.State == "fixed"), ["unknown"] = results.Count(r => r.State == "unknown") },
            results, [new ReportScopeEntry(Guid.NewGuid(), "c9", customer, "decommissioned")], [], [], []);
        return new PackDocument(1, Guid.Parse("0193b7a0-0000-7000-8000-0000000000aa"), At, null, new PackCustomer(Guid.NewGuid(), "hospital-south", customer),
            EvidencePacks.Statement, new PackDenominator(rows + 1, rows, 1, 1, 0),
            [.. results.Select(r => new PackInstallation(r.InstallationId, r.ExternalId, "Lab App", "production", "active", 1)),
                new PackInstallation(Guid.NewGuid(), "d1", "Lab App", "test", "active", 0)],
            [campaign], [evidence]);
    }

    [Fact]
    public void Csv_has_a_row_per_result_and_per_installation_no_campaign_reached_with_formulas_guarded()
    {
        var csv = EvidencePacks.Csv(Sample(), "f".PadLeft(64, 'f'));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(',', EvidencePacks.CsvColumns), lines[0]);
        Assert.Equal(5, lines.Length);
        Assert.Contains("not_evaluated", lines[4], StringComparison.Ordinal);
        Assert.DoesNotContain(lines.Skip(1), l => l.Split(',')[6].StartsWith('='));
    }

    [Fact]
    public void Html_encodes_every_value_and_carries_no_script()
    {
        var html = EvidencePacks.Html(Sample(), "f".PadLeft(64, 'f'));
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("=cmd|&#39; /C calc&#39;!A1", html, StringComparison.Ordinal);
        Assert.Contains("Szpital Południowy — Łódź", System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Contains("Installations not evaluated", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_printed_pack_speaks_the_customers_language_and_shows_no_codes()
    {
        var sha = "f".PadLeft(64, 'f');
        var en = System.Net.WebUtility.HtmlDecode(EvidencePacks.Html(Sample(), sha));
        var pl = System.Net.WebUtility.HtmlDecode(EvidencePacks.Html(Sample(), sha, "pl"));

        Assert.Contains("<html lang=\"pl\">", pl, StringComparison.Ordinal);
        Assert.Contains("Pakiet dowodowy: ", pl, StringComparison.Ordinal);
        Assert.Contains(EvidencePacks.StatementPl, pl, StringComparison.Ordinal);
        Assert.Contains("Instalacje nieocenione", pl, StringComparison.Ordinal);
        Assert.DoesNotContain("Installation", pl, StringComparison.Ordinal);
        Assert.Contains(sha, pl, StringComparison.Ordinal);
        foreach (var page in new[] { en, pl })
        {
            Assert.DoesNotMatch("<td[^>]*><div[^>]*>[a-z]+(_[a-z]+)+</div>", page);
        }

        var pdf = Encoding.Latin1.GetString(EvidencePacks.Pdf(Sample(), sha, "pl"));
        Assert.Contains("/Lang (pl)", pdf, StringComparison.Ordinal);
    }

    [Fact]
    public void Pdf_is_well_formed_deterministic_and_embeds_only_a_font_subset()
    {
        var document = Sample();
        var pdf = EvidencePacks.Pdf(document, "f".PadLeft(64, 'f'));
        Assert.Equal(pdf, EvidencePacks.Pdf(document, "f".PadLeft(64, 'f')));
        var text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-1.7", text, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/JavaScript", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/URI", text, StringComparison.Ordinal);

        // The cross-reference table points at every object.
        var startxref = int.Parse(StartXref().Match(text).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref", text[startxref..], StringComparison.Ordinal);
        var entries = XrefEntry().Matches(text[startxref..]).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        Assert.NotEmpty(entries);
        for (var i = 0; i < entries.Count; i++)
        {
            Assert.StartsWith($"{i + 1} 0 obj", text[entries[i]..], StringComparison.Ordinal);
        }

        // Two subset fonts; each well under the 400 KB of the full face.
        Assert.Equal(2, Regex.Count(text, "/FontFile2"));
        Assert.True(pdf.Length < 120_000, $"PDF is {pdf.Length} bytes.");

        // Polish letters map back to Unicode, so the text can be searched and copied.
        var unicode = string.Concat(Streams(pdf).Where(s => s.Contains("beginbfchar", StringComparison.Ordinal)));
        Assert.Contains("<0141>", unicode, StringComparison.Ordinal); // Ł
        Assert.Contains("<0142>", unicode, StringComparison.Ordinal); // ł
    }

    [Fact]
    public void Long_tables_continue_on_new_pages()
    {
        var bytes = EvidencePacks.Pdf(Sample(rows: 120), "f".PadLeft(64, 'f'));
        if (Environment.GetEnvironmentVariable("AFTORY_PDF_SAMPLE") is { Length: > 0 } sample)
        {
            File.WriteAllBytes(sample, bytes); // for a look with a PDF viewer; not part of the assertion
        }

        var pdf = Encoding.Latin1.GetString(bytes);
        var pages = int.Parse(PageCount().Match(pdf).Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.True(pages >= 4, $"{pages} pages");
    }

    [Fact]
    public void Font_subset_is_a_valid_truetype_file()
    {
        var font = TrueTypeFont.FromResource("Aftory.Fonts.Inter-Regular.ttf", "Inter-Regular");
        var glyphs = "Łódź Aą".EnumerateRunes().Select(r => font.Glyph(r.Value)).ToList();
        Assert.DoesNotContain((ushort)0, glyphs);
        var subset = new TrueTypeFont(font.Subset(glyphs), "subset");
        Assert.Equal(font.NumGlyphs, subset.NumGlyphs);
        Assert.Equal(font.Advance(glyphs[0]), subset.Advance(glyphs[0]));
        Assert.True(font.Width("Łódź", 10) > 0);
    }

    private static IEnumerable<string> Streams(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        foreach (Match m in StreamBody().Matches(text))
        {
            var start = m.Index + m.Length;
            var length = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            using var z = new ZLibStream(new MemoryStream(pdf, start, length), CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            yield return Encoding.Latin1.GetString(output.ToArray());
        }
    }

    [GeneratedRegex(@"startxref\n(\d+)\n%%EOF")]
    private static partial Regex StartXref();

    [GeneratedRegex(@"(\d{10}) 00000 n ")]
    private static partial Regex XrefEntry();

    [GeneratedRegex(@"/Type /Pages /Kids \[[^\]]*\] /Count (\d+)")]
    private static partial Regex PageCount();

    [GeneratedRegex(@"/Length (\d+) >>\nstream\n")]
    private static partial Regex StreamBody();
}
