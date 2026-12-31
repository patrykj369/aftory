// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Aftory.Infrastructure.InstalledBase;

/// <summary>Column rules of the CSV templates, read from contracts/csv/columns.v1.json (embedded), so the contract stays the single source.</summary>
public sealed record CsvSpec(CsvFormat Format, IReadOnlyDictionary<string, CsvFileSpec> Files)
{
    public static readonly string[] FileNames = ["customers", "installations", "nodes", "environment"];

    private static readonly Lazy<CsvSpec> Embedded = new(() =>
    {
        using var stream = typeof(CsvSpec).Assembly.GetManifestResourceStream("Aftory.Csv.columns.v1.json")
            ?? throw new InvalidOperationException("The CSV column spec is not embedded.");
        return JsonSerializer.Deserialize<CsvSpec>(stream, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The CSV column spec is empty.");
    });

    public static CsvSpec V1 => Embedded.Value;
}

public sealed record CsvFormat(long MaxBytes, int MaxRows, IReadOnlyList<string> FormulaPrefixes);

public sealed record CsvFileSpec(IReadOnlyList<CsvColumn> Columns);

public sealed record CsvColumn(
    string Name,
    bool Required,
    string Type,
    [property: JsonPropertyName("maxLength")] int? MaxLength,
    IReadOnlyList<string>? Values,
    bool Unique,
    string? UniqueWithin,
    string? References,
    string? RequiredWith,
    bool AllowLeadingDash,
    CsvAbout About,
    string Example);

/// <summary>What a column holds, in words, for the Excel template.</summary>
public sealed record CsvAbout(string En, string Pl);

/// <summary>One problem in one cell. Row 1 is the header; column "*" is the whole row or file.</summary>
public sealed record CsvError(string File, int Row, string Column, string Code, string Message);

/// <summary>One data record with its row number in the file (as an editor counts records, header = 1).</summary>
/// <remarks>Rows with cell errors are kept (Valid = false) so their references are still checked and every error shows at once.</remarks>
public sealed record CsvRecord(int Row, IReadOnlyDictionary<string, string> Values, bool Valid = true)
{
    public string this[string column] => Values[column];
}

public sealed record CsvFileResult(IReadOnlyList<CsvRecord> Records, IReadOnlyList<CsvError> Errors);

/// <summary>
/// Format-level checks of one template file, CSV or the first sheet of an .xlsx workbook, identical to the reference validator in
/// contracts/test/csv.mjs (the contract tests pin the same fixtures for both). References to
/// records outside the file are checked later, against the files together and the database.
/// </summary>
public static partial class CsvTemplates
{
    public static string Message(string code) => code switch
    {
        "encoding" => "The file is not valid UTF-8. In Excel, save it as an Excel workbook (.xlsx) or as CSV UTF-8.",
        "invalid_workbook" => "The Excel file cannot be read. Save it as an Excel workbook (.xlsx) without a password.",
        "too_large" => "The file exceeds the size limit.",
        "header_mismatch" => "The header must list exactly the template columns, in the template order.",
        "too_many_rows" => "The file has more rows than allowed.",
        "column_count" => "The row has a different number of cells than the header.",
        "formula_prefix" => "A cell may not start with =, +, -, @, tab or carriage return (spreadsheet formula).",
        "required" => "Required.",
        "required_with" => "Required when topology_confirmed_at is set.",
        "too_long" => "Too long.",
        "invalid_id" => "1–128 characters: letters, digits and . _ : / -, starting with a letter or digit.",
        "invalid_value" => "Not one of the allowed values.",
        "invalid_timestamp" => "An ISO 8601 timestamp with an offset, for example 2026-12-01T09:00:00Z.",
        "duplicate" => "The same identifier appears twice.",
        "unknown_reference" => "Not found in the uploaded files or in Aftory.",
        "product_archived" => "The product is archived.",
        "license_limit" => "The licence limit has been exceeded for more than 90 days, so no further production installations can be added.",
        "customer_archived" => "The customer is archived.",
        "immutable_changed" => "An existing installation cannot move to another customer or product.",
        "installation_decommissioned" => "The installation is decommissioned in Aftory. Reinstate it there first.",
        "decommissioned_in_aftory" => "The node was decommissioned with evidence. Reinstate it in Aftory, not by import.",
        "unknown_component" => "Not on the dictionary of environment components.",
        "version_or_absent" => "Give the version, or say absent in the presence column, not both.",
        "invalid_version" => "A version has letters, digits, spaces and . _ + ~ ( ) - only. No addresses, names of machines or connection settings.",
        "future_timestamp" => "Cannot be in the future.",
        "no_nodes_to_confirm" => "There are no active nodes to confirm for this installation.",
        _ => code,
    };

    public static CsvFileResult Validate(CsvSpec spec, string file, byte[] content)
    {
        var errors = new List<CsvError>();
        void Add(int row, string column, string code) => errors.Add(new(file, row, column, code, Message(code)));

        if (content.LongLength > spec.Format.MaxBytes)
        {
            Add(0, "*", "too_large");
            return new([], errors);
        }

        var columns = spec.Files[file].Columns;
        List<(int Number, List<string> Cells)> rows;
        try
        {
            rows = Workbooks.IsWorkbook(content)
                ? Workbooks.Read(content, columns.Count, spec.Format.MaxRows)
                : [.. Parse(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(content))
                    .Select((cells, index) => (index + 1, cells))];
        }
        catch (DecoderFallbackException)
        {
            Add(0, "*", "encoding");
            return new([], errors);
        }
        catch (InvalidWorkbookException)
        {
            Add(0, "*", "invalid_workbook");
            return new([], errors);
        }

        var header = rows.Count > 0 ? rows[0].Cells : [];
        if (!header.SequenceEqual(columns.Select(c => c.Name)))
        {
            Add(1, "*", "header_mismatch");
            return new([], errors);
        }

        if (rows.Count - 1 > spec.Format.MaxRows)
        {
            Add(0, "*", "too_many_rows");
            return new([], errors);
        }

        var records = new List<CsvRecord>();
        var seen = new HashSet<(string Column, string Within, string Value)>();
        foreach (var (rowNo, cells) in rows.Skip(1))
        {
            if (cells.Count == 1 && cells[0].Length == 0)
            {
                continue; // empty line
            }

            if (cells.Count != columns.Count)
            {
                Add(rowNo, "*", "column_count");
                continue;
            }

            var record = columns.Select((c, i) => (c.Name, Value: cells[i])).ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
            var before = errors.Count;
            foreach (var col in columns)
            {
                var value = record[col.Name];
                if (value.Length > 0 && spec.Format.FormulaPrefixes.Contains(value[..1]) && !(col.AllowLeadingDash && value[0] == '-'))
                {
                    Add(rowNo, col.Name, "formula_prefix");
                    continue;
                }

                if (value.Length == 0)
                {
                    if (col.Required)
                    {
                        Add(rowNo, col.Name, "required");
                    }

                    continue;
                }

                if (col.MaxLength is { } max && value.Length > max)
                {
                    Add(rowNo, col.Name, "too_long");
                }

                if (col.Type == "externalId" && (value.Length > 128 || !ExternalId().IsMatch(value)))
                {
                    Add(rowNo, col.Name, "invalid_id");
                }

                if (col.Type == "enum" && col.Values?.Contains(value) != true)
                {
                    Add(rowNo, col.Name, "invalid_value");
                }

                if (col.Type == "timestamp" && ParseTimestamp(value) is null)
                {
                    Add(rowNo, col.Name, "invalid_timestamp");
                }
            }

            foreach (var col in columns)
            {
                if (col.RequiredWith is { } other && record[other].Length > 0 && record[col.Name].Length == 0)
                {
                    Add(rowNo, col.Name, "required_with");
                }

                if (col.Unique || col.UniqueWithin is not null)
                {
                    if (!seen.Add((col.Name, col.UniqueWithin is { } within ? record[within] : "", record[col.Name])))
                    {
                        Add(rowNo, col.Name, "duplicate");
                    }
                }
            }

            records.Add(new CsvRecord(rowNo, record, errors.Count == before));
        }

        return new(records, errors);
    }

    /// <summary>ISO 8601 with an explicit offset (Z or ±hh:mm), normalised to UTC.</summary>
    public static DateTimeOffset? ParseTimestamp(string value) =>
        Timestamp().IsMatch(value) && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? at.ToUniversalTime()
            : null;

    /// <summary>RFC 4180: quoted fields, doubled quotes, CRLF or LF; a leading BOM is ignored. Never evaluates content.</summary>
    /// <remarks>Excel separates CSV with ; where the comma is the decimal sign (Poland, Germany), so a header with ; and no comma is read that way.</remarks>
    public static List<List<string>> Parse(string text, char? separatedBy = null)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var src = text.StartsWith('﻿') ? text[1..] : text;
        var firstLine = src.AsSpan(0, src.AsSpan().IndexOfAny('\r', '\n') is var end and >= 0 ? end : src.Length);
        var separator = separatedBy ?? (firstLine.Contains(';') && !firstLine.Contains(',') ? ';' : ',');
        for (var i = 0; i < src.Length; i++)
        {
            var c = src[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < src.Length && src[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == separator)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < src.Length && src[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(field.ToString());
                rows.Add(row);
                row = [];
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]*$")]
    private static partial Regex ExternalId();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Timestamp();
}
