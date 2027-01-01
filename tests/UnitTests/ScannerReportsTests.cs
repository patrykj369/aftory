// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Findings;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-088: native scanner reports translated into findings import v1. The Trivy and OSV-Scanner files in
/// lab/fixtures/scanners are real runs of those tools on the lab SBOMs (lab/fixtures/scanners/README.md); the
/// translation must agree with the lab's known result: CVE-2024-21907 / GHSA-5crp-9r3c-p9vr in Newtonsoft.Json 12.0.3
/// in b101 and b103, nothing in b102.
/// </summary>
public class ScannerReportsTests
{
    private static readonly FindingReportValidator Validator = new();
    private static readonly DateTimeOffset Received = new(2026, 12, 14, 20, 0, 0, TimeSpan.Zero);

    private static string Lab(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "scanners", name);

    private static async Task<(FindingReport Report, int Ignored)> Translate(FindingReportFormat format, byte[] bytes, string release = "lab-app-b101")
    {
        var converted = ScannerReports.Convert(format, bytes, "native-1", release, Received);
        Assert.Empty(converted.Issues);
        var (report, issues) = await Validator.AnalyzeAsync(converted.Document!, CancellationToken.None);
        Assert.Empty(issues);
        return (report!, converted.Ignored);
    }

    private static Task<(FindingReport Report, int Ignored)> TranslateFile(FindingReportFormat format, string file, string release = "lab-app-b101") =>
        Translate(format, File.ReadAllBytes(Lab(file)), release);

    [Theory]
    [InlineData(FindingReportFormat.Trivy, "trivy-b101.json", "CVE-2024-21907", "GHSA-5crp-9r3c-p9vr", "Trivy")]
    [InlineData(FindingReportFormat.Sarif, "trivy-b101.sarif", "CVE-2024-21907", null, "Trivy")]
    [InlineData(FindingReportFormat.OsvScanner, "osv-scanner-b101.json", "GHSA-5crp-9r3c-p9vr", "CVE-2024-21907", "OSV-Scanner")]
    [InlineData(FindingReportFormat.Sarif, "osv-scanner-b101.sarif", "CVE-2024-21907", "GHSA-5crp-9r3c-p9vr", "osv-scanner")]
    [InlineData(FindingReportFormat.Grype, "grype-b101.json", "GHSA-5crp-9r3c-p9vr", "CVE-2024-21907", "Grype")]
    [InlineData(FindingReportFormat.Sarif, "grype-b101.sarif", "GHSA-5crp-9r3c-p9vr", null, "grype")]
    public async Task Real_reports_of_the_lab_give_the_known_finding(FindingReportFormat format, string file, string id, string? alias, string scanner)
    {
        var (report, ignored) = await TranslateFile(format, file);

        Assert.Equal(0, ignored);
        Assert.Equal("native-1", report.ImportId);
        Assert.Equal("lab-app-b101", report.ReleaseExternalId);
        Assert.Equal(scanner, report.ScannerName);
        var f = Assert.Single(report.Findings);
        Assert.Equal(id, f.VulnerabilityId);
        if (alias is not null)
        {
            Assert.Contains(alias, f.Aliases);
        }

        Assert.Equal("Newtonsoft.Json", f.ComponentName);
        Assert.Equal("12.0.3", f.ComponentVersion);
        Assert.Equal(Severity.High, f.Severity);
        if (file != "osv-scanner-b101.sarif")
        {
            // OSV-Scanner's SARIF rules carry no help link; nothing is made up for it.
            Assert.StartsWith("https://", f.AdvisoryUrl, StringComparison.Ordinal);
        }

        if (format != FindingReportFormat.Sarif || file.StartsWith("grype", StringComparison.Ordinal))
        {
            Assert.Equal("pkg:nuget/Newtonsoft.Json@12.0.3", f.Purl);
        }
    }

    [Theory]
    [InlineData(FindingReportFormat.Trivy, "trivy-b102.json")]
    [InlineData(FindingReportFormat.Sarif, "trivy-b102.sarif")]
    [InlineData(FindingReportFormat.OsvScanner, "osv-scanner-b102.json")]
    [InlineData(FindingReportFormat.Sarif, "osv-scanner-b102.sarif")]
    [InlineData(FindingReportFormat.Grype, "grype-b102.json")]
    [InlineData(FindingReportFormat.Sarif, "grype-b102.sarif")]
    public async Task A_clean_scan_is_an_empty_list_not_a_verdict(FindingReportFormat format, string file)
    {
        var (report, _) = await TranslateFile(format, file, "lab-app-b102");

        // Empty means "this scanner reported nothing", never "not affected" (docs/23): there is no field to say more.
        Assert.Empty(report.Findings);
    }

    [Fact]
    public async Task Times_come_from_the_report_or_the_upload()
    {
        var (trivy, _) = await TranslateFile(FindingReportFormat.Trivy, "trivy-b101.json");
        var (osv, _) = await TranslateFile(FindingReportFormat.OsvScanner, "osv-scanner-b101.json");

        Assert.NotEqual(Received, trivy.ScannedAt);
        Assert.Equal(TimeSpan.Zero, trivy.ScannedAt.Offset);
        Assert.Equal("0.77.0", trivy.ScannerVersion);
        // OSV-Scanner's JSON has no scan time: the upload time stands in.
        Assert.Equal(Received, osv.ScannedAt);
    }

    [Fact]
    public async Task Sarif_code_and_configuration_rules_are_counted_as_ignored()
    {
        // Real: trivy fs --scanners vuln,misconfig on a folder with a Dockerfile and a NuGet lock file.
        var (report, ignored) = await TranslateFile(FindingReportFormat.Sarif, "trivy-fs-mixed.sarif");

        Assert.Equal("CVE-2024-21907", Assert.Single(report.Findings).VulnerabilityId);
        Assert.Equal(2, ignored);
    }

    [Fact]
    public async Task Grype_names_its_database_and_negligible_is_low()
    {
        var (real, _) = await TranslateFile(FindingReportFormat.Grype, "grype-b101.json");

        Assert.Equal("0.122.1", real.ScannerVersion);
        Assert.Equal("v6.1.10 built 2026-12-14T06:33:18Z", real.ScannerDatabase);
        Assert.NotEqual(Received, real.ScannedAt);

        // Hand-written: the lab has no package that Grype rates negligible, nor one without a purl.
        var grype = JsonNode.Parse(File.ReadAllText(Lab("grype-b101.json")))!.AsObject();
        grype["matches"]!.AsArray().Add(new JsonObject
        {
            ["vulnerability"] = new JsonObject { ["id"] = "CVE-2020-0001", ["severity"] = "Negligible" },
            ["artifact"] = new JsonObject { ["name"] = "libc", ["version"] = "2.31" },
        });
        var (report, _) = await Translate(FindingReportFormat.Grype, Encoding.UTF8.GetBytes(grype.ToJsonString()));

        Assert.Equal(Severity.Low, report.Findings[1].Severity);
        Assert.Null(report.Findings[1].Purl);
    }

    [Fact]
    public void A_vulnerability_without_a_package_is_refused_not_guessed()
    {
        var sarif = """
            {"version":"2.1.0","runs":[{"tool":{"driver":{"name":"some-scanner","rules":[{"id":"CVE-2024-21907","properties":{"tags":["vulnerability"]}}]}},
              "results":[{"ruleId":"CVE-2024-21907","message":{"text":"Something is vulnerable."}}]}]}
            """;

        var converted = ScannerReports.Convert(FindingReportFormat.Sarif, Encoding.UTF8.GetBytes(sarif), "x", "r", Received);

        Assert.Null(converted.Document);
        Assert.Equal("runs[0].results[0]", Assert.Single(converted.Issues).Path);
    }

    [Fact]
    public void The_wrong_format_is_named_at_once()
    {
        var trivy = File.ReadAllBytes(Lab("trivy-b101.json"));

        Assert.NotNull(ScannerReports.Precheck(FindingReportFormat.Grype, trivy));
        Assert.NotNull(ScannerReports.Precheck(FindingReportFormat.Sarif, trivy));
        Assert.NotNull(ScannerReports.Precheck(FindingReportFormat.OsvScanner, File.ReadAllBytes(Lab("trivy-b101.sarif"))));
        Assert.NotNull(ScannerReports.Precheck(FindingReportFormat.Trivy, "not json"u8.ToArray()));
        Assert.Null(ScannerReports.Precheck(FindingReportFormat.Trivy, trivy));
    }

    [Fact]
    public void A_sarif_log_with_two_scanners_is_two_imports()
    {
        var sarif = """
            {"version":"2.1.0","runs":[{"tool":{"driver":{"name":"Trivy"}},"results":[]},{"tool":{"driver":{"name":"Grype"}},"results":[]}]}
            """;

        var converted = ScannerReports.Convert(FindingReportFormat.Sarif, Encoding.UTF8.GetBytes(sarif), "x", "r", Received);

        Assert.Equal("runs[1].tool.driver.name", Assert.Single(converted.Issues).Path);
    }

    [Theory]
    [InlineData("9.8", "critical")]
    [InlineData("7.5", "high")]
    [InlineData("4.0", "medium")]
    [InlineData("0.1", "low")]
    [InlineData("0", "none")]
    [InlineData("", null)]
    [InlineData("CVSS:3.1/AV:N", null)]
    public void Scores_map_to_the_cvss_bands(string score, string? severity) => Assert.Equal(severity, ScannerReports.ScoreSeverity(score));

    [Theory]
    [InlineData("NuGet", "Newtonsoft.Json", "12.0.3", "pkg:nuget/Newtonsoft.Json@12.0.3")]
    [InlineData("npm", "@babel/core", "7.0.0", "pkg:npm/%40babel/core@7.0.0")]
    [InlineData("Maven", "org.apache.logging.log4j:log4j-core", "2.14.1", "pkg:maven/org.apache.logging.log4j/log4j-core@2.14.1")]
    [InlineData("Debian:12", "openssl", "3.0.11", null)]
    public void Osv_ecosystems_get_a_purl_where_one_exists(string ecosystem, string name, string version, string? purl) =>
        Assert.Equal(purl, ScannerReports.Purl(ecosystem, name, version));

    /// <summary>PSCP-194: an entry that is not what the format promises is refused or left out; it never ends the import without a reason.</summary>
    [Theory]
    [InlineData(FindingReportFormat.Trivy, """{"SchemaVersion":2,"Results":[null,{"Vulnerabilities":[null,7]},{"Target":5,"Vulnerabilities":{}}]}""")]
    [InlineData(FindingReportFormat.Grype, """{"descriptor":{"name":"grype"},"matches":[null,7,{"vulnerability":7,"artifact":null}]}""")]
    [InlineData(FindingReportFormat.OsvScanner, """{"results":[null,{"packages":[null,{"package":3,"vulnerabilities":[null,{"id":"CVE-2024-1"},{"id":"CVE-2024-1"}],"groups":[4]}]}]}""")]
    [InlineData(FindingReportFormat.Sarif, """{"version":"2.1.0","runs":[null,{"tool":{"driver":{"name":"x","rules":[null,1]}},"results":[null,{"ruleId":7,"message":4,"locations":[2]}]}]}""")]
    [InlineData(FindingReportFormat.Trivy, """{"SchemaVersion":2,"ArtifactName":"\ud800","Results":[]}""")]
    public void Entries_of_a_wrong_kind_do_not_break_the_translation(FindingReportFormat format, string json)
    {
        var converted = ScannerReports.Convert(format, Encoding.UTF8.GetBytes(json), "junk-1", "lab-app-b101", Received);

        Assert.True(converted.Document is not null || converted.Issues.Count > 0);
    }
}
