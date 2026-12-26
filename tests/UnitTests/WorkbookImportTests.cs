// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.IO.Compression;
using System.Text;
using Aftory.Infrastructure.InstalledBase;

namespace Aftory.UnitTests;

/// <summary>Excel templates and reading them back (PSCP-161): the same rules and error codes as for CSV.</summary>
public class WorkbookImportTests
{
    private static readonly CsvSpec Spec = CsvSpec.V1;

    private static string Inline(string cell, string text) => $"<c r=\"{cell}\" t=\"inlineStr\"><is><t>{text}</t></is></c>";

    private static readonly string Header = $"<row r=\"1\">{Inline("A1", "customer_external_id")}{Inline("B1", "customer_name")}{Inline("C1", "crm_ref")}</row>";

    /// <summary>The smallest workbook that Excel would write, with the given rows and shared texts.</summary>
    private static byte[] Workbook(string rows, string? shared = null, string target = "worksheets/sheet1.xml", string prolog = "")
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }

            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            Part("xl/workbook.xml", $"<workbook xmlns=\"{ns}\" xmlns:r=\"{rel}\"><sheets><sheet name=\"A\" sheetId=\"7\" r:id=\"rId9\"/><sheet name=\"B\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Part("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/other.xml\"/><Relationship Id=\"rId9\" Type=\"x\" Target=\"{target}\"/></Relationships>");
            Part("xl/worksheets/sheet1.xml", $"{prolog}<worksheet xmlns=\"{ns}\"><sheetData>{rows}</sheetData></worksheet>");
            if (shared is not null)
            {
                Part("xl/sharedStrings.xml", $"<sst xmlns=\"{ns}\">{shared}</sst>");
            }
        }

        return output.ToArray();
    }

    private static CsvFileResult Customers(byte[] content) => CsvTemplates.Validate(Spec, "customers", content);

    [Theory]
    [InlineData("customers", "en")]
    [InlineData("installations", "pl")]
    [InlineData("nodes", "pl")]
    public void The_template_has_one_column_per_field_and_reads_back_as_empty(string file, string language)
    {
        var columns = Spec.Files[file].Columns;
        var template = Workbooks.Template(file, Spec.Files[file], Spec.Format.MaxRows, language);

        var header = Assert.Single(Workbooks.Read(template, columns.Count, Spec.Format.MaxRows));

        Assert.Equal((1, columns.Count), (header.Number, header.Cells.Count));
        Assert.Equal(columns.Select(c => c.Name), header.Cells);
        var result = CsvTemplates.Validate(Spec, file, template);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void Hints_and_lists_stay_within_the_limits_of_Excel()
    {
        // Excel reports a damaged file when a hint is longer than 255 characters, its title than 32 or a list than 255.
        foreach (var column in Spec.Files.Values.SelectMany(f => f.Columns))
        {
            Assert.InRange(column.Name.Length, 1, 32);
            Assert.InRange(column.About.En.Length, 1, 230);
            Assert.InRange(column.About.Pl.Length, 1, 230);
            Assert.InRange(string.Join(',', column.Values ?? []).Length, 0, 255);
            Assert.NotEmpty(column.Example);
        }
    }

    [Fact]
    public void Examples_in_the_template_are_values_the_import_accepts()
    {
        foreach (var (file, spec) in Spec.Files)
        {
            var csv = string.Join(',', spec.Columns.Select(c => c.Name)) + "\n" + string.Join(',', spec.Columns.Select(c => c.Example)) + "\n";
            Assert.Empty(CsvTemplates.Validate(Spec, file, Encoding.UTF8.GetBytes(csv)).Errors);
        }
    }

    [Fact]
    public void Shared_rich_and_inline_texts_numbers_and_gaps_are_read_with_their_row_numbers()
    {
        var result = Customers(Workbook(
            Header
            + "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>0</v></c><c r=\"B3\" t=\"s\"><v>1</v></c></row>"
            + "<row r=\"4\"><c r=\"A4\" s=\"1\"/><c r=\"C4\"/></row>"
            + $"<row r=\"6\"><c r=\"A6\"><v>1024</v></c>{Inline("B6", "Żółć, a &amp; b")}<c r=\"C6\" t=\"str\"><v>CRM-1</v></c></row>",
            "<si><t>c1</t></si><si><r><t xml:space=\"preserve\">City </t></r><r><t>Hospital</t></r><rPh sb=\"0\" eb=\"1\"><t>x</t></rPh></si>"));

        Assert.Empty(result.Errors);
        Assert.Equal([(3, "c1", "City Hospital", ""), (6, "1024", "Żółć, a & b", "CRM-1")],
            result.Records.Select(r => (r.Row, r["customer_external_id"], r["customer_name"], r["crm_ref"])));
    }

    [Fact]
    public void A_formula_is_refused_even_when_its_result_looks_fine()
    {
        var result = Customers(Workbook($"{Header}<row r=\"2\">{Inline("A2", "c1")}<c r=\"B2\" t=\"str\"><f>HYPERLINK(\"http://x\")</f><v>City</v></c></row>"));

        var error = Assert.Single(result.Errors);
        Assert.Equal((2, "customer_name", "formula_prefix"), (error.Row, error.Column, error.Code));
    }

    [Fact]
    public void A_value_to_the_right_of_the_columns_is_a_row_error()
    {
        var result = Customers(Workbook($"{Header}<row r=\"2\">{Inline("A2", "c1")}{Inline("B2", "City")}{Inline("XFD2", "note")}</row>"));

        var error = Assert.Single(result.Errors);
        Assert.Equal((2, "column_count"), (error.Row, error.Code));
    }

    [Fact]
    public void Too_many_rows_refuse_the_file()
    {
        var rows = string.Concat(Enumerable.Range(2, Spec.Format.MaxRows + 5).Select(n => $"<row r=\"{n}\"><c r=\"A{n}\"><v>{n}</v></c>{Inline($"B{n}", "x")}</row>"));

        Assert.Equal("too_many_rows", Assert.Single(Customers(Workbook(Header + rows)).Errors).Code);
    }

    [Fact]
    public void Files_that_cannot_be_read_as_a_workbook_are_refused_as_a_whole()
    {
        var good = Workbook(Header);
        byte[][] broken =
        [
            [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0], // .xls, or a workbook with a password
            good[..(good.Length / 2)],
            Workbook(Header, target: "worksheets/missing.xml"),
            Workbook($"{Header}<row r=\"2\"><c r=\"A2\" t=\"s\"><v>5</v></c></row>"),
            Workbook($"{Header}<row r=\"x\"/>"),
            Workbook($"{Header}<row r=\"2\"><c r=\"AAAAAAAAAAAA2\"/></row>"),
            Workbook($"{Header}<row r=\"2\">{Inline("A2", "c1")}{Inline("B2", "&e;")}</row>", prolog: "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]>"),
            Workbook($"{Header}<row r=\"2\">{Inline("A2", new string('a', 40_000))}</row>"),
            Workbook(Header + new string(' ', 33 * 1024 * 1024)), // a few kilobytes that unpack into a lot
        ];

        Assert.All(broken, content => Assert.Equal("invalid_workbook", Assert.Single(Customers(content).Errors).Code));
    }
}
