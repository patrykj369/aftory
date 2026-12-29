// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Products;

namespace Aftory.Infrastructure.Findings;

/// <summary>A native report turned into findings import v1, or the reasons it could not be.</summary>
/// <param name="Document">Findings import v1 (UTF-8 JSON), validated afterwards by <see cref="FindingReportValidator"/> like any other.</param>
/// <param name="Issues">Why the report could not be translated; nothing is recorded then.</param>
/// <param name="Ignored">Results that are not dependency vulnerabilities (SARIF rules of code or configuration checks).</param>
public sealed record ScannerConversion(byte[]? Document, IReadOnlyList<SbomIssue> Issues, int Ignored);

/// <summary>
/// Adapters from scanner reports to findings import v1 (PSCP-088, docs/57): Trivy JSON, Grype JSON, OSV-Scanner JSON
/// and SARIF 2.1.0. They only translate. A finding stays a finding: no adapter reads a fix state, a VEX status or an
/// "ignored" flag into an assessment, and an empty report is not evidence of no impact (docs/23). What a format cannot
/// say is left out rather than guessed: no time in the report means the upload time, no severity means unknown.
/// </summary>
public static partial class ScannerReports
{
    private const int MaxDepth = 64;

    /// <summary>The wire names accepted in <c>?format=</c>.</summary>
    public static readonly IReadOnlyDictionary<string, FindingReportFormat> Formats = new Dictionary<string, FindingReportFormat>(StringComparer.Ordinal)
    {
        ["aftory"] = FindingReportFormat.Aftory,
        ["trivy"] = FindingReportFormat.Trivy,
        ["grype"] = FindingReportFormat.Grype,
        ["osv_scanner"] = FindingReportFormat.OsvScanner,
        ["sarif"] = FindingReportFormat.Sarif,
    };

    /// <summary>Request-time check: JSON, and the shape of the named format. Null when it fits.</summary>
    public static SbomIssue? Precheck(FindingReportFormat format, ReadOnlyMemory<byte> document)
    {
        try
        {
            using var json = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = json.RootElement;
            var fits = root.ValueKind == JsonValueKind.Object && format switch
            {
                FindingReportFormat.Trivy => Is(root, "SchemaVersion", JsonValueKind.Number) && Is(root, "ArtifactName", JsonValueKind.String),
                FindingReportFormat.Grype => Is(root, "matches", JsonValueKind.Array) && Is(root, "descriptor", JsonValueKind.Object),
                FindingReportFormat.OsvScanner => Is(root, "results", JsonValueKind.Array) && !root.TryGetProperty("runs", out _),
                FindingReportFormat.Sarif => Is(root, "runs", JsonValueKind.Array) && root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                    && v.GetString() == "2.1.0",
                _ => true,
            };
            return fits ? null : new("$", format switch
            {
                FindingReportFormat.Trivy => "Not a Trivy JSON report (trivy … --format json): SchemaVersion and ArtifactName are missing.",
                FindingReportFormat.Grype => "Not a Grype JSON report (grype … -o json): matches and descriptor are missing.",
                FindingReportFormat.OsvScanner => "Not an OSV-Scanner JSON report (osv-scanner … --format json): results is missing.",
                _ => "Not a SARIF 2.1.0 log: version \"2.1.0\" and runs are missing.",
            });
        }
        catch (JsonException)
        {
            return new("$", $"Not a valid JSON document (or nested deeper than {MaxDepth} levels).");
        }
    }

    /// <summary>
    /// Translates a native report. <paramref name="receivedAt"/> stands in for a scan time the report does not carry. With
    /// <paramref name="skipUnreadable"/> an entry that cannot be translated is left out and counted as ignored: for a customer's
    /// own scan of a whole server (docs/112).
    /// </summary>
    public static ScannerConversion Convert(FindingReportFormat format, ReadOnlyMemory<byte> document, string importId, string releaseExternalId,
        DateTimeOffset receivedAt, bool skipUnreadable = false)
    {
        if (Precheck(format, document) is { } shape)
        {
            return new(null, [shape], 0);
        }

        using var json = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = MaxDepth });
        var root = json.RootElement;
        var issues = new List<SbomIssue>();
        var findings = new JsonArray();
        var ignored = 0;
        Header header;
        switch (format)
        {
            case FindingReportFormat.Trivy:
                header = Trivy(root, findings, issues);
                break;
            case FindingReportFormat.Grype:
                header = Grype(root, findings, issues);
                break;
            case FindingReportFormat.OsvScanner:
                header = Osv(root, findings, issues);
                break;
            case FindingReportFormat.Sarif:
                (header, ignored) = Sarif(root, findings, issues);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "Aftory's own format needs no conversion.");
        }

        if (skipUnreadable)
        {
            ignored += issues.Count;
            issues.Clear();
        }

        if (issues.Count > 0)
        {
            return new(null, [.. issues.Take(FindingReportValidator.MaxIssues)], ignored);
        }

        var scanner = new JsonObject { ["name"] = Clip(header.Scanner, 100) };
        if (header.Version is { Length: > 0 } version)
        {
            scanner["version"] = Clip(version, 50);
        }

        if (header.Database is { Length: > 0 } database)
        {
            scanner["database"] = Clip(database, 100);
        }

        var converted = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["importId"] = importId,
            ["releaseExternalId"] = releaseExternalId,
            ["scanner"] = scanner,
            ["scannedAt"] = Rfc3339(header.ScannedAt ?? receivedAt),
            ["findings"] = findings,
        };
        return new(JsonSerializer.SerializeToUtf8Bytes(converted), [], ignored);
    }

    private sealed record Header(string Scanner, string? Version, string? Database, DateTimeOffset? ScannedAt);

    // Trivy: Results[].Vulnerabilities[] with VulnerabilityID, PkgName, InstalledVersion, PkgIdentifier.PURL, Severity, VendorIDs.
    private static Header Trivy(JsonElement root, JsonArray findings, List<SbomIssue> issues)
    {
        if (root.TryGetProperty("Results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            var r = 0;
            foreach (var result in results.EnumerateArray())
            {
                if (result.TryGetProperty("Vulnerabilities", out var vulns) && vulns.ValueKind == JsonValueKind.Array)
                {
                    var v = 0;
                    foreach (var vuln in vulns.EnumerateArray())
                    {
                        var path = $"Results[{r}].Vulnerabilities[{v++}]";
                        var purl = Text(vuln, "PkgIdentifier", "PURL");
                        Add(findings, issues, path, Text(vuln, "VulnerabilityID"), Strings(vuln, "VendorIDs"), Text(vuln, "PkgName"),
                            Text(vuln, "InstalledVersion"), purl, SeverityWord(Text(vuln, "Severity")), Text(vuln, "PrimaryURL"), null);
                    }
                }

                r++;
            }
        }

        return new("Trivy", Text(root, "Trivy", "Version"), null, Time(Text(root, "CreatedAt")));
    }

    // Grype: matches[] with vulnerability {id, severity, dataSource}, relatedVulnerabilities[].id, artifact {name, version, purl}.
    private static Header Grype(JsonElement root, JsonArray findings, List<SbomIssue> issues)
    {
        var m = 0;
        foreach (var match in root.GetProperty("matches").EnumerateArray())
        {
            var path = $"matches[{m++}]";
            var vuln = match.TryGetProperty("vulnerability", out var v) ? v : default;
            var artifact = match.TryGetProperty("artifact", out var a) ? a : default;
            var aliases = match.TryGetProperty("relatedVulnerabilities", out var related) && related.ValueKind == JsonValueKind.Array
                ? related.EnumerateArray().Select(x => Text(x, "id")).OfType<string>().ToList()
                : [];
            Add(findings, issues, path, Text(vuln, "id"), aliases, Text(artifact, "name"), Text(artifact, "version"), Text(artifact, "purl"),
                SeverityWord(Text(vuln, "severity")), Text(vuln, "dataSource"), null);
        }

        var descriptor = root.GetProperty("descriptor");
        var built = Text(descriptor, "db", "status", "built") ?? Text(descriptor, "db", "built");
        var schema = Text(descriptor, "db", "status", "schemaVersion") ?? Text(descriptor, "db", "schemaVersion");
        var database = built is null ? null : schema is null ? $"built {built}" : $"v{schema.TrimStart('v')} built {built}";
        return new("Grype", Text(descriptor, "version"), database, Time(Text(descriptor, "timestamp")));
    }

    // OSV-Scanner: results[].packages[] with package {name, version, ecosystem, purl}, vulnerabilities[] and groups[] {ids, aliases, max_severity}.
    // A group is one finding: OSV-Scanner itself groups the records that are aliases of each other.
    private static Header Osv(JsonElement root, JsonArray findings, List<SbomIssue> issues)
    {
        var r = 0;
        foreach (var result in root.GetProperty("results").EnumerateArray())
        {
            var p = 0;
            if (result.TryGetProperty("packages", out var packages) && packages.ValueKind == JsonValueKind.Array)
            {
                foreach (var package in packages.EnumerateArray())
                {
                    var pkg = package.TryGetProperty("package", out var x) ? x : default;
                    var name = Text(pkg, "name");
                    var version = Text(pkg, "version");
                    var purl = Text(pkg, "purl") ?? Purl(Text(pkg, "ecosystem"), name, version);
                    var records = package.TryGetProperty("vulnerabilities", out var vs) && vs.ValueKind == JsonValueKind.Array
                        ? vs.EnumerateArray().Where(e => Text(e, "id") is not null).ToDictionary(e => Text(e, "id")!, e => e.Clone(), StringComparer.Ordinal)
                        : [];
                    // A group lists records that are aliases of each other; reports without groups give one finding per record.
                    var groups = package.TryGetProperty("groups", out var gs) && gs.ValueKind == JsonValueKind.Array && gs.GetArrayLength() > 0
                        ? gs.EnumerateArray().Select(e => (Ids: Strings(e, "ids"), Aliases: Strings(e, "aliases"), Score: Text(e, "max_severity"))).ToList()
                        : [.. records.Keys.Select(id => (Ids: new List<string> { id }, Aliases: new List<string>(), Score: (string?)null))];

                    var g = 0;
                    foreach (var group in groups)
                    {
                        var path = $"results[{r}].packages[{p}].groups[{g++}]";
                        var id = group.Ids.FirstOrDefault();
                        var aliases = group.Aliases.Concat(group.Ids).Concat(group.Ids.SelectMany(i => records.TryGetValue(i, out var rec) ? Strings(rec, "aliases") : []))
                            .Where(a => a != id).Distinct(StringComparer.Ordinal).ToList();
                        var severity = ScoreSeverity(group.Score)
                            ?? group.Ids.Select(i => records.TryGetValue(i, out var rec) ? SeverityWord(Text(rec, "database_specific", "severity")) : null)
                                .FirstOrDefault(s => s is not null and not "unknown")
                            ?? "unknown";
                        Add(findings, issues, path, id, aliases, name, version, purl, severity,
                            id is null ? null : $"https://osv.dev/vulnerability/{Uri.EscapeDataString(id)}", null);
                    }

                    p++;
                }
            }

            r++;
        }

        return new("OSV-Scanner", null, null, null);
    }

    // SARIF 2.1.0: runs[].results[] whose ruleId is a vulnerability identifier. SARIF has no field for the package, so
    // it is read from where the dependency scanners put it: result properties, or the message texts of Trivy,
    // OSV-Scanner and Grype. A vulnerability result without a package is an error, never a guess.
    private static (Header Header, int Ignored) Sarif(JsonElement root, JsonArray findings, List<SbomIssue> issues)
    {
        var ignored = 0;
        string? toolName = null, toolVersion = null;
        DateTimeOffset? scannedAt = null;
        var r = 0;
        foreach (var run in root.GetProperty("runs").EnumerateArray())
        {
            var driver = run.TryGetProperty("tool", out var tool) && tool.TryGetProperty("driver", out var d) ? d : default;
            var name = Text(driver, "name");
            if (toolName is null)
            {
                toolName = name;
                toolVersion = Text(driver, "version") ?? Text(driver, "semanticVersion");
            }
            else if (name is not null && name != toolName)
            {
                issues.Add(new($"runs[{r}].tool.driver.name", $"One import is one scanner; this log mixes \"{toolName}\" and \"{name}\"."));
            }

            if (run.TryGetProperty("invocations", out var invocations) && invocations.ValueKind == JsonValueKind.Array)
            {
                foreach (var invocation in invocations.EnumerateArray())
                {
                    scannedAt ??= Time(Text(invocation, "endTimeUtc")) ?? Time(Text(invocation, "startTimeUtc"));
                }
            }

            var rules = driver.ValueKind == JsonValueKind.Object && driver.TryGetProperty("rules", out var rs) && rs.ValueKind == JsonValueKind.Array
                ? rs.EnumerateArray().ToList()
                : [];
            var n = 0;
            if (run.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (var result in results.EnumerateArray())
                {
                    var path = $"runs[{r}].results[{n++}]";
                    var ruleId = Text(result, "ruleId");
                    var rule = RuleOf(result, ruleId, rules);
                    var message = Text(result, "message", "text") ?? Text(result, "message", "markdown") ?? "";
                    var (pkg, version, purl) = SarifPackage(result, rule, message);
                    // Grype names its SARIF rules "{vulnerability}-{package}" (GHSA-5crp-9r3c-p9vr-Newtonsoft.Json); the
                    // identifier is the part before the package name, never the whole rule id.
                    if (pkg is not null && ruleId is not null && ruleId.EndsWith($"-{pkg}", StringComparison.Ordinal)
                        && ruleId[..^(pkg.Length + 1)] is { Length: > 0 } stripped && VulnerabilityId().IsMatch(stripped))
                    {
                        ruleId = stripped;
                    }

                    var tags = Strings(rule, "properties", "tags");
                    // A dependency vulnerability: an identifier Aftory accepts, and either a CVE/GHSA, a rule tagged as a
                    // vulnerability, or a named package. Code, configuration and secret rules (Trivy's DS-0002, CodeQL's
                    // js/xss) are counted as ignored, not refused.
                    var vulnerability = ruleId is { Length: <= 100 } && VulnerabilityId().IsMatch(ruleId)
                        && !tags.Any(t => t is "misconfiguration" or "secret" or "license")
                        && (ruleId.StartsWith("CVE-", StringComparison.Ordinal) || ruleId.StartsWith("GHSA-", StringComparison.Ordinal)
                            || tags.Contains("vulnerability") || pkg is not null);
                    if (!vulnerability)
                    {
                        ignored++;
                        continue;
                    }

                    var aliases = Strings(rule, "deprecatedIds").Concat(Strings(result, "properties", "aliases")).ToList();
                    var severity = ScoreSeverity(Text(rule, "properties", "security-severity") ?? Text(result, "properties", "security-severity"))
                        ?? Strings(rule, "properties", "tags").Select(SeverityWord).FirstOrDefault(s => s is not null and not "unknown")
                        ?? SeverityWord(SeverityLine().Match(message) is { Success: true } s ? s.Groups[1].Value : null)
                        ?? "unknown";
                    Add(findings, issues, path, ruleId, aliases, pkg, version, purl, severity, Text(rule, "helpUri"), null,
                        "SARIF names no package for this vulnerability (expected in properties or in the message of Trivy, Grype or OSV-Scanner).");
                }
            }

            r++;
        }

        return (new(toolName ?? "SARIF", toolVersion, null, scannedAt), ignored);
    }

    private static JsonElement RuleOf(JsonElement result, string? ruleId, List<JsonElement> rules)
    {
        if (result.TryGetProperty("ruleIndex", out var index) && index.ValueKind == JsonValueKind.Number && index.TryGetInt32(out var i) && i >= 0 && i < rules.Count)
        {
            return rules[i];
        }

        return rules.FirstOrDefault(rule => Text(rule, "id") == ruleId);
    }

    private static (string? Name, string? Version, string? Purl) SarifPackage(JsonElement result, JsonElement rule, string message)
    {
        // Grype puts the package's purls on the rule; one purl names the package, several would be a guess.
        var rulePurls = Strings(rule, "properties", "purls");
        var purl = Text(result, "properties", "purl") ?? (rulePurls.Count == 1 ? rulePurls[0] : null);
        var name = Text(result, "properties", "packageName") ?? Text(result, "properties", "package");
        var version = Text(result, "properties", "packageVersion") ?? Text(result, "properties", "installedVersion");
        if (name is not null && version is not null)
        {
            return (name, version, purl);
        }

        if (TrivyMessage().Match(message) is { Success: true } trivy)
        {
            return (trivy.Groups[1].Value.Trim(), trivy.Groups[2].Value.Trim(), purl);
        }

        if (OsvMessage().Match(message) is { Success: true } osv)
        {
            return (osv.Groups[1].Value, osv.Groups[2].Value, purl);
        }

        if (GrypeMessage().Match(message) is { Success: true } grype)
        {
            return (grype.Groups[2].Value, grype.Groups[3].Value, purl ?? Purl(grype.Groups[1].Value, grype.Groups[2].Value, grype.Groups[3].Value));
        }

        if (purl is not null && PurlParts().Match(purl) is { Success: true } parts)
        {
            return (Uri.UnescapeDataString(parts.Groups[1].Value), Uri.UnescapeDataString(parts.Groups[2].Value), purl);
        }

        return (null, null, null);
    }

    private static void Add(JsonArray findings, List<SbomIssue> issues, string path, string? id, IEnumerable<string> aliases, string? name, string? version,
        string? purl, string? severity, string? advisoryUrl, string? sourceFindingId, string? noPackage = null)
    {
        if (id is null || id.Length > 100 || !VulnerabilityId().IsMatch(id))
        {
            issues.Add(new(path, $"\"{Clip(id ?? "(none)", 100)}\" is not a vulnerability identifier Aftory accepts (CVE-…, GHSA-…, or PREFIX-…)."));
            return;
        }

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
        {
            issues.Add(new(path, noPackage ?? "The package name or installed version is missing."));
            return;
        }

        if (name.Length > 300 || version.Length > 100)
        {
            issues.Add(new(path, "The package name (300) or version (100) is too long."));
            return;
        }

        var component = new JsonObject { ["name"] = name, ["version"] = version };
        if (purl is { Length: <= 500 } && PurlPrefix().IsMatch(purl))
        {
            component["purl"] = purl;
        }

        var entry = new JsonObject { ["vulnerabilityId"] = id, ["component"] = component, ["severity"] = severity ?? "unknown" };
        var kept = aliases.Where(a => a.Length is > 0 and <= 100 && a != id).Distinct(StringComparer.Ordinal).Take(50).ToList();
        if (kept.Count > 0)
        {
            entry["aliases"] = new JsonArray([.. kept.Select(a => (JsonNode)a)]);
        }

        if (advisoryUrl is { Length: <= 500 } url && url.StartsWith("https://", StringComparison.Ordinal) && Uri.IsWellFormedUriString(url, UriKind.Absolute))
        {
            entry["advisoryUrl"] = url;
        }

        if (sourceFindingId is { Length: <= 200 })
        {
            entry["sourceFindingId"] = sourceFindingId;
        }

        findings.Add(entry);
    }

    /// <summary>Scanner words to Aftory's scale. Grype's "negligible" is a low severity, not none.</summary>
    internal static string? SeverityWord(string? word) => word?.Trim().ToUpperInvariant() switch
    {
        null or "" => null,
        "CRITICAL" => "critical",
        "HIGH" => "high",
        "MEDIUM" or "MODERATE" => "medium",
        "LOW" or "NEGLIGIBLE" => "low",
        "NONE" => "none",
        _ => "unknown",
    };

    /// <summary>A CVSS base score (as SARIF's security-severity and OSV-Scanner's max_severity give it) to the CVSS v3 bands.</summary>
    internal static string? ScoreSeverity(string? score) =>
        double.TryParse(score, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s is >= 0 and <= 10
            ? s >= 9 ? "critical" : s >= 7 ? "high" : s >= 4 ? "medium" : s > 0 ? "low" : "none"
            : null;

    /// <summary>Package URL types for the OSV ecosystems that have one; anything else stays without a purl.</summary>
    internal static string? Purl(string? ecosystem, string? name, string? version)
    {
        if (name is null || version is null)
        {
            return null;
        }

        var type = ecosystem?.Split(':')[0].Trim().ToLowerInvariant() switch
        {
            "npm" => "npm",
            "pypi" => "pypi",
            "go" or "golang" => "golang",
            "maven" => "maven",
            "nuget" or "dotnet" => "nuget",
            "crates.io" or "cargo" => "cargo",
            "rubygems" or "gem" => "gem",
            "packagist" or "composer" => "composer",
            "pub" => "pub",
            "hex" => "hex",
            _ => null,
        };
        if (type is null)
        {
            return null;
        }

        var path = type == "maven" && name.Contains(':', StringComparison.Ordinal)
            ? string.Join('/', name.Split(':', 2).Select(Uri.EscapeDataString))
            : string.Join('/', name.Split('/').Select(Uri.EscapeDataString));
        return $"pkg:{type}/{path}@{Uri.EscapeDataString(version)}";
    }

    private static DateTimeOffset? Time(string? text) =>
        text is not null && Offset().IsMatch(text)
        && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToUniversalTime() : null;

    private static string Rfc3339(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private static bool Is(JsonElement e, string name, JsonValueKind kind) => e.TryGetProperty(name, out var v) && v.ValueKind == kind;

    private static string? Text(JsonElement e, params string[] path)
    {
        foreach (var name in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e))
            {
                return null;
            }
        }

        return e.ValueKind switch
        {
            JsonValueKind.String => e.GetString() is { Length: > 0 } s ? s : null,
            JsonValueKind.Number => e.GetRawText(),
            _ => null,
        };
    }

    private static List<string> Strings(JsonElement e, params string[] path)
    {
        foreach (var name in path)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e))
            {
                return [];
            }
        }

        return e.ValueKind == JsonValueKind.Array ? [.. e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)] : [];
    }

    /// <summary>The identifier pattern of findings import v1.</summary>
    [GeneratedRegex(@"^(CVE-[0-9]{4}-[0-9]{4,}|GHSA(-[23456789cfghjmpqrvwx]{4}){3}|[A-Z][A-Z0-9]*-[A-Za-z0-9._:-]+)$")]
    private static partial Regex VulnerabilityId();

    [GeneratedRegex("^pkg:[a-z]+/")]
    private static partial Regex PurlPrefix();

    [GeneratedRegex(@"^pkg:[a-z]+/(?:[^@?#]*/)?([^/@?#]+)@([^?#]+)")]
    private static partial Regex PurlParts();

    [GeneratedRegex(@"(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Offset();

    /// <summary>Trivy: "Package: Newtonsoft.Json\nInstalled Version: 12.0.3\n…".</summary>
    [GeneratedRegex(@"^Package: (.+)\r?\nInstalled Version: (.+)$", RegexOptions.Multiline)]
    private static partial Regex TrivyMessage();

    /// <summary>OSV-Scanner: "Package 'Newtonsoft.Json@12.0.3' is vulnerable to …".</summary>
    [GeneratedRegex(@"^Package '(.+)@([^@']+)' is vulnerable to")]
    private static partial Regex OsvMessage();

    /// <summary>Grype: "A high vulnerability in nuget package: Newtonsoft.Json, version 12.0.3 was found at: …".</summary>
    [GeneratedRegex(@"vulnerability in (\S+) package: (.+), version (\S+) was found")]
    private static partial Regex GrypeMessage();

    [GeneratedRegex(@"^Severity: (\w+)", RegexOptions.Multiline)]
    private static partial Regex SeverityLine();
}
