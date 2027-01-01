// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using NJsonSchema;

namespace Aftory.Infrastructure.Findings;

public sealed record FindingEntry(
    int Position,
    string VulnerabilityId,
    IReadOnlyList<string> Aliases,
    string ComponentName,
    string ComponentVersion,
    string? Purl,
    Severity Severity,
    string? AdvisoryUrl,
    string? SourceFindingId)
{
    /// <summary>Package URL when given (it carries the ecosystem), otherwise name@version.</summary>
    public string ComponentKey => Purl ?? $"{ComponentName}@{ComponentVersion}";
}

public sealed record FindingReport(
    string ImportId,
    string ReleaseExternalId,
    string ScannerName,
    string? ScannerVersion,
    string? ScannerDatabase,
    DateTimeOffset ScannedAt,
    string? SbomDocumentDigest,
    IReadOnlyList<FindingEntry> Findings);

public sealed record FindingReportHeader(string ImportId, string ReleaseExternalId);

/// <summary>
/// Findings import v1 (contracts/schemas/findings-import.v1.schema.json, FR-030). The request checks
/// only what it needs to route the document; the worker validates it against the contract schema itself,
/// offline, so the API and the contract tests cannot disagree.
/// </summary>
public sealed partial class FindingReportValidator
{
    public const int MaxIssues = 50;
    private const int MaxDepth = 32;

    private readonly Lazy<Task<JsonSchema>> _schema;

    public FindingReportValidator(string? schemaRoot = null)
    {
        var root = schemaRoot ?? Path.Combine(AppContext.BaseDirectory, "schemas", "aftory");
        _schema = new(() => JsonSchema.FromFileAsync(Path.Combine(root, "findings-import.v1.schema.json")));
    }

    /// <summary>JSON, schema version and the two identifiers that route the document; null header with issues otherwise.</summary>
    public static (FindingReportHeader? Header, IReadOnlyList<SbomIssue> Issues) Precheck(ReadOnlyMemory<byte> document)
    {
        try
        {
            using var json = StrictJson.Parse(document, MaxDepth);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, [new("$", "A findings import is a JSON object.")]);
            }

            var issues = new List<SbomIssue>();
            if (!root.TryGetProperty("schemaVersion", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n != 1)
            {
                issues.Add(new("schemaVersion", "Must be 1."));
            }

            var importId = ExternalIdOf(root, "importId", issues);
            var release = ExternalIdOf(root, "releaseExternalId", issues);
            return issues.Count > 0 ? (null, issues) : (new FindingReportHeader(importId!, release!), []);
        }
        catch (JsonException)
        {
            return (null, [new("$", "Not a valid JSON document (or nested deeper than 32 levels).")]);
        }
    }

    public async Task<(FindingReport? Report, IReadOnlyList<SbomIssue> Issues)> AnalyzeAsync(ReadOnlyMemory<byte> document, CancellationToken ct)
    {
        var (header, pre) = Precheck(document);
        if (header is null)
        {
            return (null, pre);
        }

        var schema = await _schema.Value.WaitAsync(ct);
        var errors = schema.Validate(Encoding.UTF8.GetString(document.Span));
        if (errors.Count > 0)
        {
            return (null, [.. SchemaIssues.Leaves(errors).Take(MaxIssues)]);
        }

        using var json = StrictJson.Parse(document, MaxDepth);
        var root = json.RootElement;
        var scanner = root.GetProperty("scanner");
        var scannedAtText = root.GetProperty("scannedAt").GetString()!;
        if (!Timestamp().IsMatch(scannedAtText)
            || !DateTimeOffset.TryParse(scannedAtText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var scannedAt))
        {
            return (null, [new("scannedAt", "An RFC 3339 time with an offset, for example 2026-12-01T10:04:00Z.")]);
        }

        var entries = new List<FindingEntry>();
        var position = 0;
        foreach (var f in root.GetProperty("findings").EnumerateArray())
        {
            var component = f.GetProperty("component");
            entries.Add(new FindingEntry(
                position++,
                f.GetProperty("vulnerabilityId").GetString()!,
                f.TryGetProperty("aliases", out var aliases) ? [.. aliases.EnumerateArray().Select(a => a.GetString()!)] : [],
                component.GetProperty("name").GetString()!,
                component.GetProperty("version").GetString()!,
                Text(component, "purl"),
                Enum.Parse<Severity>(f.GetProperty("severity").GetString()!, ignoreCase: true),
                Text(f, "advisoryUrl"),
                Text(f, "sourceFindingId")));
        }

        var report = new FindingReport(header.ImportId, header.ReleaseExternalId, scanner.GetProperty("name").GetString()!, Text(scanner, "version"),
            Text(scanner, "database"), scannedAt.ToUniversalTime(), Text(root, "sbomDocumentDigest"), entries);
        // Without this check the import would fail while it is written, without a reason a person can read.
        List<SbomIssue> unstorable = [.. entries.Where(e => StrictJson.HasZero([e.VulnerabilityId, e.ComponentName, e.ComponentVersion, e.Purl, e.AdvisoryUrl, e.SourceFindingId, .. e.Aliases]))
            .Take(MaxIssues).Select(e => new SbomIssue($"findings[{e.Position}]", "The text holds a zero character, which cannot be stored."))];
        if (StrictJson.HasZero(report.ScannerName, report.ScannerVersion, report.ScannerDatabase))
        {
            unstorable.Insert(0, new("scanner", "The text holds a zero character, which cannot be stored."));
        }

        return unstorable.Count > 0 ? (null, unstorable) : (report, []);
    }

    /// <summary>The external id rule of the contract (common.v1 externalId): 1–128 characters.</summary>
    public static bool IsExternalId(string value) => value is { Length: > 0 and <= 128 } && ExternalId().IsMatch(value);

    /// <summary>"CVE-2024-1234" → "CVE", "GHSA-xxxx-…" → "GHSA", "OSV-…" → "OSV".</summary>
    public static string NamespaceOf(string identifier) => identifier[..identifier.IndexOf('-', StringComparison.Ordinal)];

    private static string? ExternalIdOf(JsonElement root, string name, List<SbomIssue> issues)
    {
        if (root.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 and <= 128 } s && ExternalId().IsMatch(s))
        {
            return s;
        }

        issues.Add(new(name, "Required: 1–128 characters, letters, digits and . _ : / -, starting with a letter or digit."));
        return null;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]*$")]
    private static partial Regex ExternalId();

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Timestamp();
}
