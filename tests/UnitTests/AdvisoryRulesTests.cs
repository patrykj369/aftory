// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Domain.Advisories;
using Aftory.Infrastructure.Advisories;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-090 (docs/68 §3): the local, deterministic match of SBOM components against OSV advisories. Versions are compared
/// only in orders that are implemented; whatever cannot be decided is a candidate for a person, never "not affected".
/// </summary>
public class AdvisoryRulesTests
{
    private static string Fixture(string id) => Path.Combine(AppContext.BaseDirectory, "fixtures", "osv", $"{id}.json");

    private static VersionRange Range(string type, params (string Kind, string Version)[] events) =>
        new(type, [.. events.Select(e => new RangeEvent(e.Kind, e.Version))]);

    [Theory]
    [InlineData("pkg:nuget/Newtonsoft.Json@12.0.3", "NuGet", "newtonsoft.json", "Newtonsoft.Json", "12.0.3")]
    [InlineData("pkg:npm/%40angular/core@16.0.0?foo=bar#sub", "npm", "@angular/core", "@angular/core", "16.0.0")]
    [InlineData("pkg:pypi/Django_Rest.framework@3.0", "PyPI", "django-rest-framework", "Django_Rest.framework", "3.0")]
    [InlineData("pkg:maven/org.apache.logging.log4j/log4j-core@2.14.1", "Maven", "org.apache.logging.log4j:log4j-core", "org.apache.logging.log4j:log4j-core", "2.14.1")]
    [InlineData("pkg:golang/github.com/gin-gonic/gin@v1.9.0", "Go", "github.com/gin-gonic/gin", "github.com/gin-gonic/gin", "v1.9.0")]
    [InlineData("pkg:nuget/Serilog", "NuGet", "serilog", "Serilog", null)]
    public void Package_urls_map_to_the_osv_ecosystem_and_name(string purl, string ecosystem, string name, string display, string? version)
    {
        var p = PackageUrl.Parse(purl);
        Assert.NotNull(p);
        Assert.Equal((ecosystem, name, display, version), (p!.Ecosystem, p.Name, p.DisplayName, p.Version));
    }

    [Theory]
    [InlineData("pkg:deb/debian/openssl@3.0.11")] // distribution packages are not matched (docs/68 §3)
    [InlineData("pkg:generic/aes@1.0")]
    [InlineData("pkg:maven/log4j-core@2.14.1")] // Maven needs a group
    [InlineData("aes")]
    [InlineData(null)]
    public void Other_types_and_plain_names_are_not_matched(string? purl) => Assert.Null(PackageUrl.Parse(purl));

    [Theory]
    [InlineData("SEMVER", "npm", "1.2.3", "1.2.10", -1)]
    [InlineData("SEMVER", "npm", "1.0.0-alpha", "1.0.0", -1)]
    [InlineData("SEMVER", "npm", "1.0.0-alpha.2", "1.0.0-alpha.10", -1)]
    [InlineData("SEMVER", "npm", "1.0.0-alpha.beta", "1.0.0-alpha.1", 1)]
    [InlineData("ECOSYSTEM", "Go", "v1.9.0", "1.10.0", -1)]
    [InlineData("ECOSYSTEM", "NuGet", "8.0.10", "8.0.4", 1)]
    [InlineData("ECOSYSTEM", "NuGet", "1.0", "1.0.0.0", 0)]
    [InlineData("ECOSYSTEM", "NuGet", "1.7.1.1", "1.7.1", 1)]
    [InlineData("ECOSYSTEM", "NuGet", "8.0.0-RC.1", "8.0.0-rc.1", 0)]
    [InlineData("ECOSYSTEM", "NuGet", "8.0.0-preview.7", "8.0.0", -1)]
    [InlineData("ECOSYSTEM", "Maven", "2.17.1", "2.3.1", 1)]
    [InlineData("ECOSYSTEM", "Maven", "2.0-rc1", "2.0", -1)]
    [InlineData("ECOSYSTEM", "Maven", "4.1.94.Final", "4.1.94", 0)]
    [InlineData("ECOSYSTEM", "Maven", "31.1-jre", "32.0.0-android", -1)]
    [InlineData("ECOSYSTEM", "Maven", "2.9.10.redhat-1", "2.9.10", 1)]
    [InlineData("ECOSYSTEM", "PyPI", "2.0.0b1", "2.0", -1)]
    [InlineData("ECOSYSTEM", "PyPI", "1.0.post1", "1.0", 1)]
    [InlineData("ECOSYSTEM", "PyPI", "1.0.dev1", "1.0a1", -1)]
    public void Versions_compare_in_the_order_of_their_ecosystem(string type, string ecosystem, string a, string b, int expected) =>
        Assert.Equal(expected, PackageVersions.Compare(type, ecosystem, a, b));

    [Theory]
    [InlineData("ECOSYSTEM", "Packagist", "1.0", "2.0")] // no guess from text
    [InlineData("ECOSYSTEM", "RubyGems", "1.0", "2.0")]
    [InlineData("ECOSYSTEM", "Maven", "RELEASE", "2.0")]
    [InlineData("ECOSYSTEM", "Maven", "${revision}", "2.0")]
    [InlineData("ECOSYSTEM", "Maven", "1.0_1", "2.0")]
    [InlineData("ECOSYSTEM", "PyPI", "1.0-custom", "2.0")]
    [InlineData("ECOSYSTEM", "NuGet", "1.0.0.0.0", "1.0")]
    [InlineData("SEMVER", "npm", "1.2", "1.2.0")]
    public void Versions_without_an_implemented_order_do_not_compare(string type, string ecosystem, string a, string b) =>
        Assert.Null(PackageVersions.Compare(type, ecosystem, a, b));

    /// <summary>Answers of Maven and of the "packaging" library, recorded by lab/fixtures/versions/README.md.</summary>
    [Theory]
    [InlineData("Maven", "maven.tsv")]
    [InlineData("PyPI", "pypi.tsv")]
    public void Versions_compare_as_the_tools_of_their_ecosystem_do(string ecosystem, string file)
    {
        var wrong = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "fixtures", "versions", file)).Select(l => l.Split('\t'))
            .Select(p => (Pair: $"{p[0]} ? {p[1]} = {p[2]}", Expected: int.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture), Actual: PackageVersions.Compare("ECOSYSTEM", ecosystem, p[0], p[1])))
            .Where(x => x.Actual != x.Expected).ToList();
        Assert.True(wrong.Count == 0, $"{wrong.Count}: {string.Join("; ", wrong.Take(20).Select(x => $"{x.Pair}, here {x.Actual?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}"))}");
    }

    [Theory]
    [InlineData("12.0.3", AdvisoryMatchState.Matched, "in_range")]
    [InlineData("13.0.1", null, "not_affected")]
    [InlineData("13.0.3", null, "not_affected")]
    [InlineData("0.1", AdvisoryMatchState.Matched, "in_range")]
    [InlineData("12.0.3-beta1", AdvisoryMatchState.Matched, "in_range")]
    [InlineData("not-a-version", AdvisoryMatchState.Candidate, "version_unparsed")]
    [InlineData(null, AdvisoryMatchState.Candidate, "version_missing")]
    public void A_range_decides_versions_it_can_order_and_hands_the_rest_to_a_person(string? version, AdvisoryMatchState? state, string reason)
    {
        var verdict = AdvisoryRules.Evaluate("NuGet", [Range("ECOSYSTEM", ("introduced", "0"), ("fixed", "13.0.1"))], [], version);
        Assert.Equal((state, reason), (verdict.State, verdict.Reason));
    }

    [Fact]
    public void Last_affected_includes_its_version_and_several_ranges_each_count()
    {
        var ranges = new[] { Range("SEMVER", ("introduced", "1.0.0"), ("last_affected", "1.4.2")), Range("SEMVER", ("introduced", "2.0.0"), ("fixed", "2.1.0")) };
        Assert.Equal(AdvisoryMatchState.Matched, AdvisoryRules.Evaluate("npm", ranges, [], "1.4.2").State);
        Assert.Null(AdvisoryRules.Evaluate("npm", ranges, [], "1.4.3").State);
        Assert.Equal(AdvisoryMatchState.Matched, AdvisoryRules.Evaluate("npm", ranges, [], "2.0.5").State);
        Assert.Null(AdvisoryRules.Evaluate("npm", ranges, [], "2.1.0").State);
        Assert.Null(AdvisoryRules.Evaluate("npm", ranges, [], "0.9.0").State);
    }

    [Fact]
    public void Ecosystems_without_an_order_use_the_explicit_list_and_an_open_range_stays_a_candidate()
    {
        var closed = new[] { Range("ECOSYSTEM", ("introduced", "0"), ("fixed", "2.2")) };
        Assert.Equal((AdvisoryMatchState.Matched, "version_listed"), Verdict(AdvisoryRules.Evaluate("Packagist", closed, ["1.0", "2.1"], "2.1")));
        Assert.Null(AdvisoryRules.Evaluate("Packagist", closed, ["1.0", "2.1"], "2.2").State); // closed range, enumerated: not listed

        var open = new[] { Range("ECOSYSTEM", ("introduced", "1.0")) };
        Assert.Equal((AdvisoryMatchState.Candidate, "range_unsupported"), Verdict(AdvisoryRules.Evaluate("Packagist", open, ["1.0"], "3.0")));
        Assert.Equal((AdvisoryMatchState.Candidate, "range_unsupported"), Verdict(AdvisoryRules.Evaluate("RubyGems", closed, [], "2.0")));
        Assert.Equal((AdvisoryMatchState.Candidate, "no_range"), Verdict(AdvisoryRules.Evaluate("NuGet", [], [], "1.0")));
        Assert.Null(AdvisoryRules.Evaluate("NuGet", [], ["1.0.0"], "1.0.1").State);
        // NuGet compares listed versions normalised.
        Assert.Equal(AdvisoryMatchState.Matched, AdvisoryRules.Evaluate("NuGet", [], ["1.0.0"], "1.0").State);
    }

    private static (AdvisoryMatchState?, string) Verdict(MatchVerdict v) => (v.State, v.Reason);

    [Theory]
    [InlineData("CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:H/I:H/A:H", 9.8)]
    [InlineData("CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:N/I:N/A:H", 7.5)]
    [InlineData("CVSS:3.1/AV:L/AC:L/PR:L/UI:N/S:U/C:H/I:H/A:H", 7.8)]
    [InlineData("CVSS:3.1/AV:N/AC:L/PR:N/UI:R/S:C/C:L/I:L/A:N", 6.1)]
    [InlineData("CVSS:3.0/AV:N/AC:L/PR:N/UI:N/S:C/C:H/I:H/A:H", 10.0)]
    [InlineData("CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:N/I:N/A:N", 0.0)]
    public void Cvss_v3_base_scores_follow_the_specification(string vector, double score) => Assert.Equal(score, Cvss.BaseScore(vector));

    [Theory]
    [InlineData("CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:N/VI:N/VA:H/SC:N/SI:N/SA:N")]
    [InlineData("CVSS:3.1/AV:N/AC:L")]
    [InlineData("CVSS:3.1/AV:X/AC:L/PR:N/UI:N/S:U/C:N/I:N/A:H")]
    public void Vectors_that_are_not_complete_v3_give_no_score(string vector) => Assert.Null(Cvss.BaseScore(vector));

    [Fact]
    public void Real_osv_records_parse_with_aliases_ranges_severity_and_withdrawal()
    {
        var (newtonsoft, error) = OsvRecords.Parse(File.ReadAllBytes(Fixture("GHSA-5crp-9r3c-p9vr")));
        Assert.Null(error);
        Assert.Equal("GHSA-5crp-9r3c-p9vr", newtonsoft!.Id);
        Assert.Equal(["CVE-2024-21907"], newtonsoft.Aliases);
        Assert.Equal(AdvisorySeverity.High, newtonsoft.Severity);
        Assert.Equal(7.5, newtonsoft.CvssScore);
        Assert.Null(newtonsoft.Withdrawn);
        var package = Assert.Single(newtonsoft.Packages);
        Assert.Equal(("NuGet", "newtonsoft.json"), (package.Ecosystem, package.Name));
        Assert.Equal(AdvisoryMatchState.Matched, AdvisoryRules.Evaluate("NuGet", package.Ranges, package.Versions, "12.0.3").State);
        Assert.Null(AdvisoryRules.Evaluate("NuGet", package.Ranges, package.Versions, "13.0.3").State);
        // The nanoseconds of "modified" are cut to microseconds, as PostgreSQL keeps them.
        Assert.Equal(new DateTimeOffset(2026, 7, 8, 6, 53, 11, TimeSpan.Zero).AddTicks(5834830), newtonsoft.Modified);

        var (withdrawn, _) = OsvRecords.Parse(File.ReadAllBytes(Fixture("GHSA-257q-pv89-v3xv")));
        Assert.NotNull(withdrawn!.Withdrawn);
        Assert.Contains(withdrawn.Packages, p => p.Ecosystem == "npm" && p.Name == "jquery");
        Assert.Contains(withdrawn.Packages, p => p.Ecosystem == "RubyGems");
    }

    [Fact]
    public void Dotnet_runtime_and_library_advisories_match_their_nuget_packages()
    {
        var (runtime, _) = OsvRecords.Parse(File.ReadAllBytes(Fixture("GHSA-2j93-m82w-73j2")));
        var linux = runtime!.Packages.First(p => p.Name == "microsoft.netcore.app.runtime.linux-x64");
        Assert.Equal(AdvisoryMatchState.Matched, AdvisoryRules.Evaluate("NuGet", linux.Ranges, linux.Versions, "8.0.11").State);
        Assert.Null(AdvisoryRules.Evaluate("NuGet", linux.Ranges, linux.Versions, "8.0.32").State);

        var (json, _) = OsvRecords.Parse(File.ReadAllBytes(Fixture("GHSA-hh2w-p6rv-4g7w")));
        var stj = Assert.Single(json!.Packages);
        Assert.Equal((AdvisoryMatchState.Matched, "version_listed"), Verdict(AdvisoryRules.Evaluate("NuGet", stj.Ranges, stj.Versions, "8.0.3")));
        Assert.Null(AdvisoryRules.Evaluate("NuGet", stj.Ranges, stj.Versions, "8.0.4").State);
        Assert.Null(AdvisoryRules.Evaluate("NuGet", stj.Ranges, stj.Versions, "6.0.0").State);
        Assert.Equal(("CVE-2024-30105", true), (OsvRecords.FindingIdentity(json.Id, json.Aliases).Id, OsvRecords.FindingIdentity(json.Id, json.Aliases).Aliases.Contains(json.Id)));
    }

    [Theory]
    [InlineData("""{"id":"ghsa-lower-case","modified":"2026-01-01T00:00:00Z"}""")]
    [InlineData("""{"id":"GHSA-2222-3333-4444","modified":"yesterday"}""")]
    [InlineData("""{"id":"<script>","modified":"2026-01-01T00:00:00Z"}""")]
    [InlineData("""[1,2]""")]
    [InlineData("""not json""")]
    public void Malformed_records_are_rejected_with_a_reason(string json)
    {
        var (record, error) = OsvRecords.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Null(record);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Untrusted_text_is_cut_and_only_https_links_are_kept()
    {
        var json = $$"""
            {"id":"OSV-2026-1","modified":"2026-01-01T00:00:00Z","summary":"{{new string('x', 1000)}}",
             "references":[{"type":"ADVISORY","url":"javascript:alert(1)"},{"type":"WEB","url":"http://example.test/a"}],
             "aliases":["CVE-2026-0001","CVE-2026-0002"]}
            """;
        var (record, _) = OsvRecords.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Equal(300, record!.Summary!.Length);
        Assert.Equal("https://osv.dev/vulnerability/OSV-2026-1", record.Url);
        // Two CVE aliases: which one is meant is not clear, so the record keeps its own identifier (nothing is merged).
        Assert.Equal("OSV-2026-1", OsvRecords.FindingIdentity(record.Id, record.Aliases).Id);
    }
}
