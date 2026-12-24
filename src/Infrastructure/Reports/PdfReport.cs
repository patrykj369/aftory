// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Aftory.Infrastructure.Reports;

/// <summary>
/// A small PDF writer for reports (PSCP-084, docs/53): A4 landscape pages with headings, wrapped text, a statement box,
/// a list of facts and tables that repeat their header on every page. Text is set in the vendored Inter font, embedded
/// as a subset (Type0/CIDFontType2, Identity-H) with a ToUnicode map, so any script Inter covers prints and can be
/// copied. No third-party library, no script, no link, no external resource. The same input gives the same bytes.
/// </summary>
public sealed class PdfReport : IReportCanvas
{
    private const double PageWidth = 841.89;
    private const double PageHeight = 595.28;
    private const double Margin = 36;
    private const double Bottom = 48;
    private const double Width = PageWidth - (2 * Margin);
    private const double Body = 9;
    private const double Small = 8;
    private const double CellPad = 3;

    private static readonly Lazy<TrueTypeFont> InterRegular = new(() => TrueTypeFont.FromResource("Aftory.Fonts.Inter-Regular.ttf", "Inter-Regular"));
    private static readonly Lazy<TrueTypeFont> InterBold = new(() => TrueTypeFont.FromResource("Aftory.Fonts.Inter-Bold.ttf", "Inter-Bold"));

    private readonly string title;
    private readonly FontUse regular = new(InterRegular.Value, "F1", "AFTRYA");
    private readonly FontUse bold = new(InterBold.Value, "F2", "AFTRYB");
    private readonly string language;
    private readonly List<StringBuilder> pages = [];
    private StringBuilder page = null!;
    private double y;

    public PdfReport(string title, string language = ReportWords.DefaultLanguage)
    {
        this.language = language;
        this.title = title;
        NewPage();
    }

    private sealed class FontUse(TrueTypeFont font, string resource, string tag)
    {
        public TrueTypeFont Font { get; } = font;
        public string Resource { get; } = resource;
        public string Tag { get; } = tag;
        public SortedDictionary<ushort, int> Used { get; } = [];
    }

    public void Title(string text) => Paragraph(text, bold, 18, 22, Ink);

    public void Heading(string text)
    {
        Space(10);
        EnsureRoom(14 + 4 + (Body * 3));
        Paragraph(text, bold, 12, 15, Ink);
        Rule(Accent, 1.2);
        Space(4);
    }

    public void Text(string text) => Paragraph(text, regular, Body, 12, Ink);

    public void Muted(string text) => Paragraph(text, regular, Small, 10, MutedInk);

    /// <summary>A shaded paragraph with an accent bar, for what the report does and does not claim.</summary>
    public void Statement(string text)
    {
        var lines = Wrap(text, regular, Body, Width - 16);
        var height = (lines.Count * 12) + 8;
        EnsureRoom(height + 4);
        Fill(Soft, Margin, y - height, Width, height);
        Fill(Accent, Margin, y - height, 3, height);
        var lineY = y - 4;
        foreach (var line in lines)
        {
            Show(line, regular, Body, Margin + 10, lineY - 9, Ink);
            lineY -= 12;
        }

        y -= height + 6;
    }

    /// <summary>Label and value pairs in two columns.</summary>
    public void Facts(IReadOnlyList<(string Label, string Value)> facts)
    {
        var labelWidth = Math.Min(220, facts.Max(f => regular.Font.Width(f.Label, Body)) + 12);
        foreach (var (label, value) in facts)
        {
            var lines = Wrap(value, regular, Body, Width - labelWidth);
            EnsureRoom(lines.Count * 12);
            Show(label, regular, Body, Margin, y - 9, MutedInk);
            foreach (var line in lines)
            {
                Show(line, regular, Body, Margin + labelWidth, y - 9, Ink);
                y -= 12;
            }
        }

        Space(4);
    }

    /// <summary>A table with relative column widths. Cells wrap (and break inside long words such as hashes); rows never split across pages.</summary>
    public void Table(string[] headers, double[] widths, IReadOnlyList<string[]> rows)
    {
        var total = widths.Sum();
        var columns = widths.Select(w => w / total * Width).ToArray();
        var header = Layout(headers, columns, bold, Small);
        var headerHeight = Height(header, Small);
        DrawRow(header, columns, bold, Small, headerHeight, Soft);
        foreach (var row in rows)
        {
            var cells = Layout(row, columns, regular, Small);
            var height = Height(cells, Small);
            if (y - height < Bottom)
            {
                NewPage();
                DrawRow(header, columns, bold, Small, headerHeight, Soft);
            }

            DrawRow(cells, columns, regular, Small, height, null);
        }

        Space(6);
    }

    public byte[] ToBytes()
    {
        // Page numbers go on last, once the number of pages is known.
        var words = new ReportWords(language);
        for (var i = 0; i < pages.Count; i++)
        {
            page = pages[i];
            var footer = $"{title} · {words.PageNumber(i + 1, pages.Count)}";
            Show(footer, regular, 7, Margin, 24, MutedInk);
        }

        var objects = new List<byte[]>();
        int Add(byte[] content)
        {
            objects.Add(content);
            return objects.Count;
        }

        int AddText(string content) => Add(Encoding.ASCII.GetBytes(content));

        int Stream(string dictionary, byte[] content)
        {
            var packed = Deflate(content);
            using var s = new MemoryStream();
            s.Write(Encoding.ASCII.GetBytes($"<< {dictionary} /Filter /FlateDecode /Length {packed.Length} >>\nstream\n"));
            s.Write(packed);
            s.Write("\nendstream"u8);
            return Add(s.ToArray());
        }

        var fontRefs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in new[] { regular, bold })
        {
            fontRefs[f.Resource] = WriteFont(f, AddText, Stream);
        }

        var pagesId = objects.Count + 1 + (pages.Count * 2);
        var pageIds = new List<int>();
        var fonts = string.Join(' ', fontRefs.Select(r => $"/{r.Key} {r.Value} 0 R"));
        foreach (var p in pages)
        {
            var content = Stream("", Encoding.ASCII.GetBytes(p.ToString()));
            pageIds.Add(AddText($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {N(PageWidth)} {N(PageHeight)}] " +
                $"/Resources << /Font << {fonts} >> >> /Contents {content} 0 R >>"));
        }

        var pagesObject = AddText($"<< /Type /Pages /Kids [{string.Join(' ', pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>");
        if (pagesObject != pagesId)
        {
            throw new InvalidOperationException("PDF object numbering went wrong.");
        }

        var catalog = AddText($"<< /Type /Catalog /Lang ({language}) /Pages {pagesId} 0 R >>");
        var info = AddText($"<< /Title {TextString(title)} /Producer (Aftory) >>");

        using var pdf = new MemoryStream();
        pdf.Write("%PDF-1.7\n%âãÏÓ\n"u8);
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = pdf.Position;
            pdf.Write(Encoding.ASCII.GetBytes($"{i + 1} 0 obj\n"));
            pdf.Write(objects[i]);
            pdf.Write("\nendobj\n"u8);
        }

        var xref = pdf.Position;
        var table = new StringBuilder();
        table.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            table.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        }

        table.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        pdf.Write(Encoding.ASCII.GetBytes(table.ToString()));
        return pdf.ToArray();
    }

    private static int WriteFont(FontUse f, Func<string, int> addText, Func<string, byte[], int> stream)
    {
        var font = f.Font;
        var scale = 1000.0 / font.UnitsPerEm;
        var name = $"{f.Tag}+{font.Name}";
        var subset = font.Subset(f.Used.Keys);
        var file = stream($"/Length1 {subset.Length}", subset);
        var descriptor = addText($"<< /Type /FontDescriptor /FontName /{name} /Flags 32 " +
            $"/FontBBox [{N(font.Box.XMin * scale)} {N(font.Box.YMin * scale)} {N(font.Box.XMax * scale)} {N(font.Box.YMax * scale)}] " +
            $"/ItalicAngle 0 /Ascent {N(font.Ascender * scale)} /Descent {N(font.Descender * scale)} /CapHeight {N(font.CapHeight * scale)} " +
            $"/StemV 80 /FontFile2 {file} 0 R >>");
        var widths = string.Join(' ', f.Used.Keys.Select(g => $"{g} [{N(font.Advance(g) * scale)}]"));
        var cid = addText($"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} " +
            $"/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {descriptor} 0 R " +
            $"/DW 500 /W [{widths}] /CIDToGIDMap /Identity >>");
        var cmap = new StringBuilder();
        cmap.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        cmap.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n");
        cmap.Append("1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        foreach (var chunk in f.Used.Where(u => u.Key != 0).Chunk(100))
        {
            cmap.Append(CultureInfo.InvariantCulture, $"{chunk.Length} beginbfchar\n");
            foreach (var (glyph, codePoint) in chunk)
            {
                var utf16 = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(codePoint)));
                cmap.Append(CultureInfo.InvariantCulture, $"<{glyph:X4}> <{utf16}>\n");
            }

            cmap.Append("endbfchar\n");
        }

        cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        var toUnicode = stream("", Encoding.ASCII.GetBytes(cmap.ToString()));
        return addText($"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H " +
            $"/DescendantFonts [{cid} 0 R] /ToUnicode {toUnicode} 0 R >>");
    }

    private static readonly (double R, double G, double B) Ink = (0.043, 0.102, 0.227);
    private static readonly (double R, double G, double B) MutedInk = (0.290, 0.345, 0.471);
    private static readonly (double R, double G, double B) Accent = (0.114, 0.306, 0.847);
    private static readonly (double R, double G, double B) Soft = (0.933, 0.953, 1.0);
    private static readonly (double R, double G, double B) Line = (0.835, 0.867, 0.937);

    private void NewPage()
    {
        page = new StringBuilder();
        pages.Add(page);
        y = PageHeight - Margin;
    }

    private void Space(double points) => y -= points;

    private void EnsureRoom(double height)
    {
        if (y - height < Bottom)
        {
            NewPage();
        }
    }

    private void Paragraph(string text, FontUse font, double size, double leading, (double R, double G, double B) color)
    {
        foreach (var line in Wrap(text, font, size, Width))
        {
            EnsureRoom(leading);
            Show(line, font, size, Margin, y - size, color);
            y -= leading;
        }
    }

    private void Rule((double R, double G, double B) color, double width)
    {
        page.Append(CultureInfo.InvariantCulture, $"{N(color.R)} {N(color.G)} {N(color.B)} RG {N(width)} w {N(Margin)} {N(y)} m {N(Margin + Width)} {N(y)} l S\n");
        y -= width;
    }

    private void Fill((double R, double G, double B) color, double x, double bottom, double w, double h) =>
        page.Append(CultureInfo.InvariantCulture, $"{N(color.R)} {N(color.G)} {N(color.B)} rg {N(x)} {N(bottom)} {N(w)} {N(h)} re f\n");

    private void Show(string text, FontUse font, double size, double x, double baseline, (double R, double G, double B) color)
    {
        if (text.Length == 0)
        {
            return;
        }

        var hex = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = font.Font.Glyph(rune.Value);
            if (glyph != 0)
            {
                font.Used.TryAdd(glyph, rune.Value);
            }

            hex.Append(CultureInfo.InvariantCulture, $"{glyph:X4}");
        }

        page.Append(CultureInfo.InvariantCulture,
            $"BT {N(color.R)} {N(color.G)} {N(color.B)} rg /{font.Resource} {N(size)} Tf {N(x)} {N(baseline)} Td <{hex}> Tj ET\n");
    }

    private static List<string>[] Layout(string[] cells, double[] columns, FontUse font, double size) =>
        [.. cells.Select((c, i) => Wrap(c, font, size, columns[i] - (2 * CellPad)))];

    private static double Height(List<string>[] cells, double size) => (Math.Max(1, cells.Max(c => c.Count)) * (size + 2.5)) + (2 * CellPad);

    private void DrawRow(List<string>[] cells, double[] columns, FontUse font, double size, double height, (double R, double G, double B)? shade)
    {
        var x = Margin;
        var bottom = y - height;
        if (shade is { } s)
        {
            Fill(s, Margin, bottom, Width, height);
        }

        page.Append(CultureInfo.InvariantCulture, $"{N(Line.R)} {N(Line.G)} {N(Line.B)} RG 0.5 w\n");
        for (var i = 0; i < columns.Length; i++)
        {
            page.Append(CultureInfo.InvariantCulture, $"{N(x)} {N(bottom)} {N(columns[i])} {N(height)} re S\n");
            var lineY = y - CellPad - size;
            foreach (var line in cells[i])
            {
                Show(line, font, size, x + CellPad, lineY, Ink);
                lineY -= size + 2.5;
            }

            x += columns[i];
        }

        y = bottom;
    }

    /// <summary>Breaks text into lines that fit: at spaces where possible, inside a word when the word alone is too wide.</summary>
    private static List<string> Wrap(string text, FontUse font, double size, double width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
        {
            var line = new StringBuilder();
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (font.Font.Width(candidate, size) <= width)
                {
                    line.Clear().Append(candidate);
                    continue;
                }

                if (line.Length > 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                foreach (var rune in word.EnumerateRunes())
                {
                    if (line.Length > 0 && font.Font.Width($"{line}{rune}", size) > width)
                    {
                        lines.Add(line.ToString());
                        line.Clear();
                    }

                    line.Append(rune.ToString());
                }
            }

            lines.Add(line.ToString());
        }

        return lines;
    }

    private static byte[] Deflate(byte[] content)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(content);
        }

        return output.ToArray();
    }

    /// <summary>A PDF text string: UTF-16BE with a byte order mark, hex-encoded so no character needs escaping.</summary>
    private static string TextString(string value) => $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value))}>";

    private static string N(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
}
