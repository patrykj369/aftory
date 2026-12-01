// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Findings;

namespace Aftory.UnitTests;

/// <summary>FR-030: findings import checked against the contract schema itself, offline.</summary>
public class FindingReportTests
{
    private static readonly FindingReportValidator Validator = new();

    private static JsonObject Fixture(string name) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "findings", name)))!.AsObject();

    private static JsonObject Valid() => Fixture("findings-import-b101.json");

    private static Task<(FindingReport? Report, IReadOnlyList<Infrastructure.Products.SbomIssue> Issues)> Analyze(JsonNode doc) =>
        Validator.AnalyzeAsync(Encoding.UTF8.GetBytes(doc.ToJsonString()), CancellationToken.None);

    private static JsonObject FirstFinding(JsonObject doc) => doc["findings"]![0]!.AsObject();

    [Fact]
    public async Task Contract_fixture_is_valid_and_parsed()
    {
        var (report, issues) = await Analyze(Valid());

        Assert.Empty(issues);
        Assert.NotNull(report);
        Assert.Equal("sca-lab-app-b101-2026-12-01", report.ImportId);
        Assert.Equal("lab-app-b101", report.ReleaseExternalId);
        Assert.Equal("dotnet list package --vulnerable", report.ScannerName);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 4, 0, TimeSpan.Zero), report.ScannedAt);
        var f = Assert.Single(report.Findings);
        Assert.Equal("GHSA-5crp-9r3c-p9vr", f.VulnerabilityId);
        Assert.Equal(Severity.High, f.Severity);
        Assert.Equal("pkg:nuget/Newtonsoft.Json@12.0.3", f.ComponentKey);
        Assert.Equal(0, f.Position);
    }

    [Fact]
    public async Task A_finding_cannot_carry_an_assessment()
    {
        var (report, issues) = await Analyze(Fixture("findings-with-assessment.json"));

        Assert.Null(report);
        Assert.Contains(issues, i => i.Path.Contains("status", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("severity", "\"severe\"")]
    [InlineData("vulnerabilityId", "\"cve-2024-1\"")]
    [InlineData("advisoryUrl", "\"http://example.test/a\"")]
    [InlineData("aliases", "[\"CVE-2024-1\", \"CVE-2024-1\"]")]
    public async Task Invalid_entries_are_rejected(string field, string json)
    {
        var doc = Valid();
        FirstFinding(doc)[field] = JsonNode.Parse(json);

        var (report, issues) = await Analyze(doc);

        Assert.Null(report);
        Assert.NotEmpty(issues);
    }

    [Theory]
    [InlineData("tenantId")]
    [InlineData("verified")]
    public async Task Server_owned_fields_are_rejected(string field)
    {
        var doc = Valid();
        doc[field] = "x";

        var (report, _) = await Analyze(doc);

        Assert.Null(report);
    }

    [Fact]
    public async Task Time_without_offset_and_bad_sbom_digest_are_rejected()
    {
        var noOffset = Valid();
        noOffset["scannedAt"] = "2026-12-01T10:04:00";
        var badDigest = Valid();
        badDigest["sbomDocumentDigest"] = "ABC";

        Assert.Null((await Analyze(noOffset)).Report);
        Assert.Null((await Analyze(badDigest)).Report);
    }

    [Fact]
    public async Task Missing_purl_keys_on_name_and_version()
    {
        var doc = Valid();
        FirstFinding(doc)["component"]!.AsObject().Remove("purl");
        FirstFinding(doc)["aliases"] = new JsonArray("CVE-2024-21907");

        var (report, issues) = await Analyze(doc);

        Assert.Empty(issues);
        var f = Assert.Single(report!.Findings);
        Assert.Equal("Newtonsoft.Json@12.0.3", f.ComponentKey);
        Assert.Equal(["CVE-2024-21907"], f.Aliases);
    }

    [Fact]
    public void Precheck_routes_on_import_and_release_ids()
    {
        var (header, issues) = FindingReportValidator.Precheck(Encoding.UTF8.GetBytes(Valid().ToJsonString()));
        Assert.Empty(issues);
        Assert.Equal("lab-app-b101", header!.ReleaseExternalId);

        var (none, problems) = FindingReportValidator.Precheck("{\"schemaVersion\":2,\"importId\":\"-x\"}"u8.ToArray());
        Assert.Null(none);
        Assert.Equal(["schemaVersion", "importId", "releaseExternalId"], problems.Select(p => p.Path));

        Assert.Null(FindingReportValidator.Precheck("[1]"u8.ToArray()).Header);
        Assert.Null(FindingReportValidator.Precheck("{"u8.ToArray()).Header);
    }

    [Theory]
    [InlineData("CVE-2024-21907", "CVE")]
    [InlineData("GHSA-5crp-9r3c-p9vr", "GHSA")]
    [InlineData("OSV-2024-1", "OSV")]
    public void Namespace_is_the_prefix(string id, string ns) => Assert.Equal(ns, FindingReportValidator.NamespaceOf(id));
}
