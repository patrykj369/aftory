// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Integrations;

namespace Aftory.UnitTests;

/// <summary>PSCP-040: Dependency-Track answers (recorded in the lab) become a findings report v1 that the import accepts.</summary>
public class DependencyTrackMapperTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "dtrack", name));

    private static DtProject Project(string build) =>
        JsonSerializer.Deserialize<List<DtProject>>(Fixture("projects.json"), Json)!.Single(p => p.Version == build);

    private static List<DtFinding> Findings(JsonNode node) => JsonSerializer.Deserialize<List<DtFinding>>(node.ToJsonString(), Json)!;

    private static JsonArray Recorded(string build) => JsonNode.Parse(Fixture($"{build}.findings.json"))!.AsArray();

    private static async Task<FindingReport> ValidAsync(MappedReport mapped)
    {
        var (report, issues) = await new FindingReportValidator().AnalyzeAsync(mapped.Document, CancellationToken.None);
        Assert.Empty(issues);
        return report!;
    }

    [Fact]
    public async Task The_lab_answer_becomes_a_valid_report_for_the_release()
    {
        var project = Project("lab-app-b101");
        var mapped = DependencyTrackMapper.Map("lab-app-b101", project, "4.14.1", Findings(Recorded("lab-app-b101")))!;

        var report = await ValidAsync(mapped);
        Assert.Equal("lab-app-b101", report.ReleaseExternalId);
        Assert.Equal(DependencyTrackMapper.ScannerName, report.ScannerName);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(project.LastVulnerabilityAnalysis!.Value), report.ScannedAt);
        Assert.StartsWith($"dtrack:{project.Uuid:N}:", report.ImportId, StringComparison.Ordinal);
        var finding = Assert.Single(report.Findings);
        Assert.Equal("GHSA-5crp-9r3c-p9vr", finding.VulnerabilityId);
        Assert.Equal(Severity.High, finding.Severity);
        Assert.Equal("pkg:nuget/Newtonsoft.Json@12.0.3", finding.ComponentKey);
        Assert.Equal((1, 0, 0), (mapped.Findings, mapped.Suppressed, mapped.Skipped));
    }

    [Fact]
    public void The_same_analysis_gives_the_same_bytes_whatever_the_order()
    {
        var project = Project("lab-app-b101");
        var findings = Recorded("lab-app-b101");
        var second = findings[0]!.DeepClone();
        second["vulnerability"]!["vulnId"] = "CVE-2024-0001";
        second["vulnerability"]!["uuid"] = Guid.NewGuid().ToString();
        findings.Add(second);
        var reversed = new JsonArray([.. findings.Reverse().Select(f => f!.DeepClone())]);

        var a = DependencyTrackMapper.Map("lab-app-b101", project, "4.14.1", Findings(findings))!;
        var b = DependencyTrackMapper.Map("lab-app-b101", project, "4.14.1", Findings(reversed))!;
        Assert.Equal(a.Document, b.Document);
        Assert.Equal(a.ImportId, b.ImportId);

        // A new analysis is a new report.
        var later = project with { LastVulnerabilityAnalysis = project.LastVulnerabilityAnalysis + 1000 };
        Assert.NotEqual(a.ImportId, DependencyTrackMapper.Map("lab-app-b101", later, "4.14.1", Findings(findings))!.ImportId);
    }

    [Fact]
    public void A_project_without_analysis_gives_no_report_rather_than_an_empty_one()
    {
        var project = Project("lab-app-b102") with { LastVulnerabilityAnalysis = null };
        Assert.Null(DependencyTrackMapper.Map("lab-app-b102", project, "4.14.1", []));
    }

    [Fact]
    public async Task An_analysed_project_without_findings_gives_an_empty_report()
    {
        var mapped = DependencyTrackMapper.Map("lab-app-b102", Project("lab-app-b102"), "4.14.1", Findings(Recorded("lab-app-b102")))!;
        Assert.Empty((await ValidAsync(mapped)).Findings);
    }

    [Fact]
    public async Task Aliases_severities_and_unusable_entries_are_carried_over_faithfully()
    {
        var findings = Recorded("lab-app-b101");
        var f = findings[0]!;
        f["vulnerability"]!["aliases"] = new JsonArray(new JsonObject { ["cveId"] = "CVE-2024-21907", ["ghsaId"] = "GHSA-5crp-9r3c-p9vr" });
        f["vulnerability"]!["severity"] = "UNASSIGNED";
        f["analysis"] = new JsonObject { ["isSuppressed"] = true, ["state"] = "NOT_AFFECTED" };
        var info = f.DeepClone();
        info["vulnerability"]!["vulnId"] = "OSV-2020-1";
        info["vulnerability"]!["severity"] = "INFO";
        info["vulnerability"]!["uuid"] = Guid.NewGuid().ToString();
        var bad = f.DeepClone();
        bad["vulnerability"]!["vulnId"] = "INT-<script>";
        findings.Add(info);
        findings.Add(bad);

        var mapped = DependencyTrackMapper.Map("lab-app-b101", Project("lab-app-b101"), "4.14.1", Findings(findings))!;
        var report = await ValidAsync(mapped);
        Assert.Equal((2, 2, 1), (mapped.Findings, mapped.Suppressed, mapped.Skipped));
        var ghsa = report.Findings.Single(x => x.VulnerabilityId == "GHSA-5crp-9r3c-p9vr");
        Assert.Equal(["CVE-2024-21907"], ghsa.Aliases);
        Assert.Equal(Severity.Unknown, ghsa.Severity);
        Assert.Equal(Severity.None, report.Findings.Single(x => x.VulnerabilityId == "OSV-2020-1").Severity);
        // Dependency-Track's NOT_AFFECTED is its own analysis: nothing in the report carries it over.
        Assert.DoesNotContain("NOT_AFFECTED", System.Text.Encoding.UTF8.GetString(mapped.Document), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://DTrack.example:8080/", "http://dtrack.example:8080")]
    [InlineData("https://dtrack.example", "https://dtrack.example:443")]
    [InlineData("http://dtrack.example/dt/", "http://dtrack.example:80/dt")]
    [InlineData("ftp://dtrack.example", null)]
    [InlineData("http://user:pw@dtrack.example", null)]
    [InlineData("http://dtrack.example/?x=1", null)]
    [InlineData("http://dtrack.example/#a", null)]
    [InlineData("dtrack.example", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Base_urls_are_normalised_before_the_allow_list_is_checked(string? input, string? expected) =>
        Assert.Equal(expected, DependencyTrackOptions.Normalise(input));

    [Fact]
    public void Only_an_exact_allow_list_entry_is_allowed()
    {
        var options = new DependencyTrackOptions { AllowedBaseUrls = ["http://dtrack.example:8080/", "not a url"] };
        Assert.True(options.IsAllowed(DependencyTrackOptions.Normalise("http://DTRACK.example:8080")!));
        Assert.False(options.IsAllowed(DependencyTrackOptions.Normalise("http://dtrack.example:8081")!));
        Assert.False(options.IsAllowed(DependencyTrackOptions.Normalise("https://dtrack.example:8080")!));
        Assert.False(options.IsAllowed(DependencyTrackOptions.Normalise("http://dtrack.example:8080/admin")!));
        Assert.False(new DependencyTrackOptions().IsAllowed("http://dtrack.example:8080"));
    }
}
