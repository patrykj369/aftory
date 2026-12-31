// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using Aftory.Infrastructure.Reports;

namespace Aftory.Infrastructure.InstalledBase;

/// <summary>The bytes look like an Excel file but no sheet can be read from them.</summary>
public sealed class InvalidWorkbookException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The import template as an Excel workbook (.xlsx), and reading it back. Excel splits a CSV file by the regional settings
/// of the computer, so in Poland a comma-separated template opens as one column; a workbook has real columns everywhere.
/// Reads cell values only: a formula is refused, never evaluated, and macros, links and other parts are not opened.
/// </summary>
public static class Workbooks
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Most characters read from one part after unpacking, so that a small file cannot unpack into gigabytes.</summary>
    private const long MaxPartCharacters = 32 * 1024 * 1024;

    /// <summary>Excel's own limit for one cell.</summary>
    private const int MaxCellCharacters = 32_767;

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Declaration = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

    /// <summary>A ZIP package (.xlsx), or the older container of .xls and of workbooks with a password, which is then refused by name.</summary>
    public static bool IsWorkbook(ReadOnlySpan<byte> content) =>
        content.StartsWith("PK\u0003\u0004"u8) || content.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]);

    /// <summary>
    /// Rows of the first sheet that hold anything, with their row numbers. Each has <paramref name="columns"/> cells, or one
    /// more when something stands to the right of them. Stops after one row more than allowed.
    /// </summary>
    public static List<(int Number, List<string> Cells)> Read(byte[] content, int columns, int maxRows)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
            return ReadSheet(SheetParts(zip).First(), SharedStrings(zip), columns, maxRows, formulas: false);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or OverflowException or NotSupportedException)
        {
            throw new InvalidWorkbookException("The workbook is damaged or not an .xlsx file.", e);
        }
    }

    /// <summary>
    /// Every sheet of a workbook somebody else made, in order. A cell with a formula gives the value Excel stored beside it;
    /// the formula itself is never evaluated.
    /// </summary>
    public static List<List<List<string>>> ReadSheets(byte[] content, int columns, int maxRows, int maxSheets)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
            var shared = SharedStrings(zip);
            return [.. SheetParts(zip).Take(maxSheets).Select(s => ReadSheet(s, shared, columns, maxRows, formulas: true).Select(r => r.Cells).ToList())];
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or OverflowException or NotSupportedException)
        {
            throw new InvalidWorkbookException("The workbook is damaged or not an .xlsx file.", e);
        }
    }

    /// <summary>A workbook with one sheet of text: a header that stays in view, a filter, and rows that wrap.</summary>
    public static byte[] Table(string title, IReadOnlyList<(string Header, int Width)> columns, IReadOnlyList<string[]> rows)
    {
        var xml = new StringBuilder(SheetStart);
        xml.Append("<cols>");
        foreach (var (index, (_, width)) in columns.Index())
        {
            xml.Append(CultureInfo.InvariantCulture, $"<col min=\"{index + 1}\" max=\"{index + 1}\" width=\"{width}\" customWidth=\"1\"/>");
        }

        xml.Append("</cols><sheetData>");
        Row(xml, 1, columns.Select(c => (c.Header, 2)));
        for (var i = 0; i < rows.Count; i++)
        {
            Row(xml, i + 2, rows[i].Select(c => (c.Length > MaxCellCharacters ? c[..MaxCellCharacters] : c, 4)));
        }

        xml.Append(CultureInfo.InvariantCulture, $"</sheetData><autoFilter ref=\"A1:{ColumnName(columns.Count - 1)}{rows.Count + 1}\"/></worksheet>");
        return Package([(title, xml.ToString())]);
    }

    /// <summary>An empty template: the columns on the first sheet, what each one means on the second.</summary>
    public static byte[] Template(string file, CsvFileSpec spec, int maxRows, string language)
    {
        var w = new ReportWords(language);
        var title = file switch
        {
            "customers" => w.T("Customers", "Klienci"),
            "installations" => w.T("Installations", "Instalacje"),
            "environment" => w.T("Environment", "Środowisko"),
            _ => w.T("Servers", "Serwery"),
        };

        return Package([(title, DataSheet(spec, maxRows, w)), (w.T("About the columns", "Opis kolumn"), AboutSheet(spec, w))]);
    }

    private static byte[] Package(IReadOnlyList<(string Title, string Xml)> sheets)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(Declaration);
                writer.Write(xml);
            }

            const string types = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            string Each(Func<int, string, string> part) => string.Concat(sheets.Select((s, i) => part(i + 1, s.Title)));
            Part("[Content_Types].xml",
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{types}sheet.main+xml\"/>"
                + Each((n, _) => $"<Override PartName=\"/xl/worksheets/sheet{n}.xml\" ContentType=\"{types}worksheet+xml\"/>")
                + $"<Override PartName=\"/xl/styles.xml\" ContentType=\"{types}styles+xml\"/></Types>");
            Part("_rels/.rels",
                $"<Relationships xmlns=\"{PackageRelationships}\"><Relationship Id=\"rId1\" Type=\"{OfficeRelationships}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Part("xl/workbook.xml",
                $"<workbook xmlns=\"{Main}\" xmlns:r=\"{OfficeRelationships}\"><sheets>"
                + Each((n, title) => $"<sheet name=\"{Text(title)}\" sheetId=\"{n}\" r:id=\"rId{n}\"/>") + "</sheets></workbook>");
            Part("xl/_rels/workbook.xml.rels",
                $"<Relationships xmlns=\"{PackageRelationships}\">"
                + Each((n, _) => $"<Relationship Id=\"rId{n}\" Type=\"{OfficeRelationships}/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>")
                + $"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"{OfficeRelationships}/styles\" Target=\"styles.xml\"/></Relationships>");
            Part("xl/styles.xml", Styles);
            foreach (var (index, (_, xml)) in sheets.Index())
            {
                Part($"xl/worksheets/sheet{index + 1}.xml", xml);
            }
        }

        return output.ToArray();
    }

    // Cell formats: 0 default, 1 text (Excel leaves identifiers and times as typed), 2 required header, 3 optional header, 4 wrapped text.
    private const string Styles =
        $"<styleSheet xmlns=\"{Main}\">"
        + "<fonts count=\"3\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font>"
        + "<font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font>"
        + "<font><b/><sz val=\"11\"/><color rgb=\"FF12337A\"/><name val=\"Calibri\"/></font></fonts>"
        + "<fills count=\"4\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF0047AB\"/></patternFill></fill>"
        + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDCE6F7\"/></patternFill></fill></fills>"
        + "<borders count=\"1\"><border/></borders>"
        + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
        + "<cellXfs count=\"5\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
        + "<xf numFmtId=\"49\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>"
        + "<xf numFmtId=\"49\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\"/>"
        + "<xf numFmtId=\"49\" fontId=\"2\" fillId=\"3\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\"/>"
        + "<xf numFmtId=\"49\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>"
        + "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    private static string DataSheet(CsvFileSpec spec, int maxRows, ReportWords w)
    {
        var columns = spec.Columns;
        var xml = new StringBuilder(SheetStart);
        xml.Append("<cols>");
        for (var i = 0; i < columns.Count; i++)
        {
            var width = Math.Max(columns[i].Name.Length, columns[i].Example.Length) + 6;
            xml.Append(CultureInfo.InvariantCulture, $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{width}\" style=\"1\" customWidth=\"1\"/>");
        }

        xml.Append("</cols><sheetData>");
        Row(xml, 1, columns.Select(c => (c.Name, c.Required ? 2 : 3)));
        xml.Append(CultureInfo.InvariantCulture, $"</sheetData><dataValidations count=\"{columns.Count}\">");
        for (var i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            var range = $"{ColumnName(i)}2:{ColumnName(i)}{maxRows + 1}";
            var hint = $"{Need(c, w)}. {About(c, w)}";
            var prompt = $"showInputMessage=\"1\" promptTitle=\"{Text(c.Name)}\" prompt=\"{Text(hint)}\" sqref=\"{range}\"";
            xml.Append(c.Values is { } values
                ? $"<dataValidation type=\"list\" allowBlank=\"1\" showErrorMessage=\"1\" errorTitle=\"{Text(c.Name)}\" error=\"{Text(w.T("Pick one of the values from the list.", "Wybierz jedną z wartości z listy."))}\" {prompt}><formula1>\"{Text(string.Join(',', values))}\"</formula1></dataValidation>"
                : $"<dataValidation allowBlank=\"1\" {prompt}/>");
        }

        return xml.Append("</dataValidations></worksheet>").ToString();
    }

    private static string AboutSheet(CsvFileSpec spec, ReportWords w)
    {
        var xml = new StringBuilder(SheetStart);
        xml.Append("<cols><col min=\"1\" max=\"1\" width=\"28\" customWidth=\"1\"/><col min=\"2\" max=\"2\" width=\"16\" customWidth=\"1\"/>"
            + "<col min=\"3\" max=\"3\" width=\"62\" customWidth=\"1\"/><col min=\"4\" max=\"4\" width=\"30\" customWidth=\"1\"/>"
            + "<col min=\"5\" max=\"5\" width=\"28\" customWidth=\"1\"/></cols><sheetData>");
        Row(xml, 1, new[] { w.T("Column", "Kolumna"), w.T("Required", "Wymagana"), w.T("What it holds", "Co zawiera"), w.T("Allowed values", "Dozwolone wartości"), w.T("Example", "Przykład") }
            .Select(t => (t, 2)));
        for (var i = 0; i < spec.Columns.Count; i++)
        {
            var c = spec.Columns[i];
            Row(xml, i + 2, new[] { c.Name, c.Required ? w.T("yes", "tak") : w.T("no", "nie"), About(c, w), string.Join(", ", c.Values ?? []), c.Example }.Select(t => (t, 4)));
        }

        return xml.Append("</sheetData></worksheet>").ToString();
    }

    private const string SheetStart =
        $"<worksheet xmlns=\"{Main}\"><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>";

    private static string About(CsvColumn c, ReportWords w) => w.T(c.About.En, c.About.Pl);

    private static string Need(CsvColumn c, ReportWords w) => c.Required ? w.T("Required", "Wymagana") : w.T("Optional", "Opcjonalna");

    private static void Row(StringBuilder xml, int number, IEnumerable<(string Text, int Style)> cells)
    {
        xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{number}\">");
        foreach (var (index, (text, style)) in cells.Index())
        {
            xml.Append(CultureInfo.InvariantCulture, $"<c r=\"{ColumnName(index)}{number}\" s=\"{style}\" t=\"inlineStr\"><is><t>{Text(text)}</t></is></c>");
        }

        xml.Append("</row>");
    }

    /// <summary>A template has fewer than 26 columns.</summary>
    private static char ColumnName(int index) => (char)('A' + index);

    private static string Text(string value) => SecurityElement.Escape(value);

    private static XmlReader Open(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), new XmlReaderSettings
    {
        CloseInput = true,
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxPartCharacters,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    });

    /// <summary>The worksheets in the order Excel shows them, looked up one by one: an import needs only the first.</summary>
    private static IEnumerable<ZipArchiveEntry> SheetParts(ZipArchive zip)
    {
        var ids = new List<string>();
        using (var reader = Open(zip.GetEntry("xl/workbook.xml") ?? throw new InvalidDataException("No workbook part.")))
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "sheet")
                {
                    // r:id; its namespace differs between the two editions of the format.
                    while (reader.MoveToNextAttribute())
                    {
                        if (reader.LocalName == "id" && reader.NamespaceURI.Length > 0)
                        {
                            ids.Add(reader.Value);
                        }
                    }
                }
            }
        }

        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var reader = Open(zip.GetEntry("xl/_rels/workbook.xml.rels") ?? throw new InvalidDataException("No workbook relationships.")))
        {
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Relationship" && reader.GetAttribute("Id") is { } id
                    && reader.GetAttribute("Target") is { } target)
                {
                    targets[id] = target;
                }
            }
        }

        if (ids.Count == 0)
        {
            throw new InvalidDataException("The workbook has no sheet.");
        }

        return ids.Select(id => targets.TryGetValue(id, out var target) && zip.GetEntry(target.StartsWith('/') ? target[1..] : $"xl/{target}") is { } part
            ? part
            : throw new InvalidDataException("A sheet is missing."));
    }

    private static List<string> SharedStrings(ZipArchive zip)
    {
        var strings = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is not { } entry)
        {
            return strings;
        }

        using var reader = Open(entry);
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "si")
            {
                strings.Add(RichText(reader));
            }
        }

        return strings;
    }

    /// <summary>The text of an si or is element: all its runs, without phonetic hints. Leaves the reader on the end element.</summary>
    private static string RichText(XmlReader reader)
    {
        var text = new StringBuilder();
        if (reader.IsEmptyElement)
        {
            return "";
        }

        var depth = reader.Depth;
        var phonetic = false;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.LocalName == "rPh")
            {
                phonetic = reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement;
            }
            else if (!phonetic && IsText(reader))
            {
                Append(text, reader.Value);
            }
        }

        return text.ToString();
    }

    private static bool IsText(XmlReader reader) => reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace;

    private static void Append(StringBuilder text, string value)
    {
        if (text.Length + value.Length > MaxCellCharacters)
        {
            throw new InvalidDataException("A cell is longer than Excel allows.");
        }

        text.Append(value);
    }

    private static List<(int Number, List<string> Cells)> ReadSheet(ZipArchiveEntry sheet, List<string> shared, int columns, int maxRows, bool formulas)
    {
        var rows = new List<(int Number, List<string> Cells)>();
        using var reader = Open(sheet);
        var number = 0;
        var next = 0;
        string[]? cells = null;
        var beyond = false;

        void Finish()
        {
            if (cells is not null && (beyond || cells.Any(c => c.Length > 0)))
            {
                rows.Add((number, beyond ? [.. cells, ""] : [.. cells]));
            }

            cells = null;
        }

        while (rows.Count <= maxRows + 1 && reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.LocalName == "row")
            {
                Finish();
                number = reader.GetAttribute("r") is { } r ? int.Parse(r, NumberStyles.None, CultureInfo.InvariantCulture) : number + 1;
                cells = new string[columns];
                Array.Fill(cells, "");
                next = 0;
                beyond = false;
            }
            else if (reader.LocalName == "c" && cells is not null)
            {
                var index = reader.GetAttribute("r") is { } reference ? ColumnIndex(reference) : next;
                next = index + 1;
                var value = CellValue(reader, shared, formulas);
                if (index < columns)
                {
                    cells[index] = value;
                }
                else
                {
                    beyond |= value.Length > 0;
                }
            }
        }

        Finish();
        return rows;
    }

    /// <summary>The value as stored: text, or a number the way Excel keeps it. A formula becomes "=", which the import refuses, unless its stored value is asked for.</summary>
    private static string CellValue(XmlReader reader, List<string> shared, bool formulas)
    {
        var type = reader.GetAttribute("t");
        if (reader.IsEmptyElement)
        {
            return "";
        }

        var depth = reader.Depth;
        var value = new StringBuilder();
        var formula = false;
        var inValue = false;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "is")
            {
                Append(value, RichText(reader));
            }
            else if (reader.NodeType is XmlNodeType.Element or XmlNodeType.EndElement)
            {
                formula |= reader.LocalName == "f";
                inValue = reader.LocalName == "v" && reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement;
            }
            else if (inValue && IsText(reader))
            {
                Append(value, reader.Value);
            }
        }

        if (formula && !formulas)
        {
            return "=";
        }

        if (type != "s" || value.Length == 0)
        {
            return value.ToString();
        }

        var index = int.Parse(value.ToString(), NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture);
        return index < shared.Count ? shared[index] : throw new InvalidDataException("A cell points to a missing text.");
    }

    private static int ColumnIndex(string reference)
    {
        var index = 0;
        foreach (var c in reference.TakeWhile(char.IsAsciiLetter))
        {
            index = checked((index * 26) + (char.ToUpperInvariant(c) - 'A' + 1));
        }

        return index > 0 ? index - 1 : throw new InvalidDataException("A cell without a column.");
    }
}
