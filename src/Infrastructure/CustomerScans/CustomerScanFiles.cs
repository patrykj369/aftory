// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aftory.Domain.CustomerScans;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.InstalledBase;

namespace Aftory.Infrastructure.CustomerScans;

/// <summary>What was read from a customer's file, or the code of the reason nothing was.</summary>
public sealed record ParsedScan(CustomerScanFormat Format, string? Scanner, DateTimeOffset? ScannedAt, IReadOnlyList<ScanRow> Rows, int Skipped, string? Error = null);

/// <summary>
/// Reads a list of vulnerabilities the way customers send it (docs/112 §2): an Excel or CSV export of any scanner, the JSON
/// of Trivy, Grype, OSV-Scanner or SARIF, or text pasted from an e-mail. There is no template to follow: the column with the
/// identifiers is found by what stands in it. A line without an identifier is counted, never guessed.
/// </summary>
public static partial class CustomerScanFiles
{
    public const string Unreadable = "unreadable";
    public const string InvalidWorkbook = "invalid_workbook";
    public const string NoIdentifiers = "no_identifiers";
    public const string TooManyRows = "too_many_rows";

    private static readonly char[] Separators = ['\t', ';', ','];

    private const int MaxColumns = 80;
    private const int MaxLines = 100_000;
    private const int MaxSheets = 20;

    private static readonly string[] ComponentHeaders =
        ["component", "component name", "package", "package name", "pkgname", "library", "artifact", "artifact name", "dependency", "module", "komponent", "składnik", "pakiet", "biblioteka", "nazwa pakietu"];

    private static readonly string[] VersionHeaders =
        ["version", "installed version", "current version", "package version", "component version", "found version", "installedversion", "wersja", "zainstalowana wersja", "wersja pakietu"];

    private static readonly string[] SeverityHeaders =
        ["severity", "risk", "risk level", "criticality", "cvss severity", "ważność", "poziom", "poziom ryzyka", "ryzyko", "krytyczność", "cvss", "cvss score", "cvss v3.0 base score", "cvss3 base score"];

    private static readonly (FindingReportFormat Report, CustomerScanFormat Scan)[] Reports =
    [
        (FindingReportFormat.Trivy, CustomerScanFormat.Trivy), (FindingReportFormat.Grype, CustomerScanFormat.Grype), (FindingReportFormat.Sarif, CustomerScanFormat.Sarif),
        (FindingReportFormat.OsvScanner, CustomerScanFormat.OsvScanner),
    ];

    public static ParsedScan Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (Workbooks.IsWorkbook(content))
        {
            try
            {
                return Tables(Workbooks.ReadSheets(content, MaxColumns, MaxLines, MaxSheets));
            }
            catch (InvalidWorkbookException)
            {
                return Fail(InvalidWorkbook);
            }
        }

        var text = Decode(content);
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return Fail(Unreadable);
        }

        return text.AsSpan().TrimStart() is ['{', ..] ? Report(Encoding.UTF8.GetBytes(text)) : Delimited(text) ?? Prose(text);
    }

    private static ParsedScan Fail(string error) => new(CustomerScanFormat.Table, null, null, [], 0, error);

    /// <summary>UTF-8 or UTF-16 by its mark; older exports are read byte by byte, which keeps identifiers and package names intact.</summary>
    private static string Decode(byte[] content)
    {
        if (content is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            return (content[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(content, 2, content.Length - 2);
        }

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(content);
        }
    }

    private static ParsedScan Report(byte[] document)
    {
        foreach (var (report, scan) in Reports)
        {
            if (ScannerReports.Precheck(report, document) is not null)
            {
                continue;
            }

            var converted = ScannerReports.Convert(report, document, "customer-scan", "customer-scan", DateTimeOffset.UnixEpoch, skipUnreadable: true);
            if (converted.Document is null)
            {
                return Fail(Unreadable);
            }

            using var json = JsonDocument.Parse(converted.Document);
            var root = json.RootElement;
            var lines = root.GetProperty("findings").EnumerateArray().Select(f =>
            {
                var component = f.GetProperty("component");
                var ids = new List<string> { f.GetProperty("vulnerabilityId").GetString()! };
                if (f.TryGetProperty("aliases", out var aliases))
                {
                    ids.AddRange(aliases.EnumerateArray().Select(a => a.GetString()!));
                }

                return new Line([.. ids.SelectMany(Identifiers).Distinct()], component.GetProperty("name").GetString(), component.GetProperty("version").GetString(),
                    f.GetProperty("severity").GetString()!);
            }).ToList();
            var scannedAt = root.GetProperty("scannedAt").GetDateTimeOffset();
            return Finish(scan, root.GetProperty("scanner").GetProperty("name").GetString(), scannedAt == DateTimeOffset.UnixEpoch ? null : scannedAt, lines,
                converted.Ignored);
        }

        return Fail(Unreadable);
    }

    /// <summary>A delimited file, when its lines share a separator and a column holds identifiers; otherwise null.</summary>
    private static ParsedScan? Delimited(string text)
    {
        var head = text.Split('\n').Take(40).ToList();
        foreach (var separator in Separators.OrderByDescending(s => head.Count(l => l.Contains(s, StringComparison.Ordinal))))
        {
            var rows = CsvTemplates.Parse(text, separator);
            if (rows.Count > 1 && IdentifierColumns(rows) is { Count: > 0 } && rows.Count(r => r.Count > 1) * 2 > rows.Count)
            {
                return Tables([rows]);
            }
        }

        return null;
    }

    private static ParsedScan Prose(string text)
    {
        var lines = new List<Line>();
        var skipped = 0;
        foreach (var line in text.Split('\n'))
        {
            // A sentence may name two different vulnerabilities, so each identifier in it is a question of its own.
            var found = Identifiers(line);
            if (found.Count == 0 && !string.IsNullOrWhiteSpace(line))
            {
                skipped++;
            }

            lines.AddRange(found.Select(id => new Line([id], null, null, "unknown")));
        }

        // The other lines of an e-mail are not rows of a list that somebody forgot.
        return Finish(CustomerScanFormat.Text, null, null, lines, lines.Count == 0 ? skipped : 0);
    }

    private static ParsedScan Tables(IReadOnlyList<List<List<string>>> sheets)
    {
        var lines = new List<Line>();
        var skipped = 0;
        foreach (var rows in sheets)
        {
            var columns = IdentifierColumns(rows);
            if (columns.Count == 0)
            {
                continue;
            }

            var first = rows.FindIndex(r => columns.Any(c => Identifiers(At(r, c)).Count > 0));
            // Reports often open with a title and a few lines about the scan; the header is the fullest line above the data.
            var header = first <= 0 ? [] : rows.Take(first).Reverse().Take(20).MaxBy(r => r.Count(c => c.Length > 0))!.Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Column(string[] names) => names.Select(n => header.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
            var (component, version, severity) = (Column(ComponentHeaders), Column(VersionHeaders), Column(SeverityHeaders));
            foreach (var row in rows.Skip(first))
            {
                var found = Split(string.Join(' ', columns.Select(c => At(row, c))));
                if (found.Count == 0 && row.Any(c => c.Length > 0))
                {
                    skipped++;
                }

                lines.AddRange(found.Select(ids => new Line(ids, At(row, component), At(row, version), SeverityOf(At(row, severity)))));
            }
        }

        return Finish(CustomerScanFormat.Table, null, null, lines, skipped);
    }

    private static string At(List<string> row, int column) => column >= 0 && column < row.Count ? row[column] : "";

    /// <summary>
    /// The columns that hold identifiers and nothing else. A description may name other vulnerabilities, so running text
    /// counts only when no such column exists.
    /// </summary>
    private static List<int> IdentifierColumns(List<List<string>> rows)
    {
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        var pure = new int[width];
        var mixed = new int[width];
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Count; c++)
            {
                if (Identifiers(row[c]).Count > 0)
                {
                    mixed[c]++;
                    pure[c] += Identifier().Replace(row[c], "").All(x => char.IsWhiteSpace(x) || char.IsPunctuation(x) || x == '|') ? 1 : 0;
                }
            }
        }

        var only = Enumerable.Range(0, width).Where(c => pure[c] > 0 && pure[c] * 2 >= mixed[c]).ToList();
        return only.Count > 0 ? only : [.. Enumerable.Range(0, width).Where(c => mixed[c] > 0).OrderByDescending(c => mixed[c]).Take(1)];
    }

    private sealed record Line(IReadOnlyList<string> Ids, string? Component, string? Version, string Severity);

    private static ParsedScan Finish(CustomerScanFormat format, string? scanner, DateTimeOffset? scannedAt, List<Line> lines, int skipped)
    {
        skipped += lines.RemoveAll(l => l.Ids.Count == 0);
        // The same finding on several hosts is one question.
        var rows = lines.Select(l => l with { Component = Clean(l.Component, 200), Version = Clean(l.Version, 100) })
            .GroupBy(l => (Ids: string.Join(' ', l.Ids), Component: l.Component?.ToUpperInvariant(), l.Version))
            .Select((g, i) => new ScanRow(i + 1, g.First().Ids, g.First().Component, g.First().Version, Worst(g.Select(l => l.Severity)), g.Count())).ToList();
        return rows.Count == 0 ? Fail(NoIdentifiers) : rows.Count > CustomerScan.MaxRows ? Fail(TooManyRows) : new(format, Clean(scanner, 100), scannedAt, rows, skipped);
    }

    private static string? Clean(string? value, int max)
    {
        var text = string.Concat((value ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c))).Trim();
        return text.Length == 0 ? null : text.Length <= max ? text : text[..max];
    }

    /// <summary>
    /// One set per question: another identifier beside a single CVE is its other name. Beside several CVEs nobody can tell whose
    /// name it is, so each stands for itself and none is dropped.
    /// </summary>
    private static List<IReadOnlyList<string>> Split(string text)
    {
        var ids = Identifiers(text);
        return ids.Count(i => i.StartsWith("CVE-", StringComparison.Ordinal)) == 1 ? [ids] : [.. ids.Select(i => (IReadOnlyList<string>)[i])];
    }

    /// <summary>The identifiers in a text, spelled the way Aftory keeps them, a CVE first.</summary>
    internal static List<string> Identifiers(string text) =>
        [.. Identifier().Matches(text).Select(m => m.Value.StartsWith("GHSA", StringComparison.OrdinalIgnoreCase)
            ? "GHSA-" + m.Value[5..].ToLowerInvariant() : m.Value.ToUpperInvariant()).Distinct().OrderByDescending(i => i.StartsWith("CVE-", StringComparison.Ordinal))];

    private static readonly string[] Severities = ["critical", "high", "medium", "low", "none", "unknown"];

    private static string Worst(IEnumerable<string> severities) => severities.MinBy(s => Array.IndexOf(Severities, s))!;

    private static string SeverityOf(string value)
    {
        var word = value.Trim().ToLowerInvariant();
        return word switch
        {
            "krytyczna" or "krytyczny" or "krytyczne" => "critical",
            "wysoka" or "wysoki" or "wysokie" or "important" => "high",
            "średnia" or "średni" or "średnie" => "medium",
            "niska" or "niski" or "niskie" => "low",
            _ => ScannerReports.ScoreSeverity(word.Replace(',', '.')) ?? ScannerReports.SeverityWord(word) ?? "unknown",
        };
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9-])(CVE-[0-9]{4}-[0-9]{4,19}|GHSA(-[23456789cfghjmpqrvwx]{4}){3}|(PYSEC|GO|RUSTSEC|OSV)-[0-9]{4}-[0-9]{1,12})(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}
