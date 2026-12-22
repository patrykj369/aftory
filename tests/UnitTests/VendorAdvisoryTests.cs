// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Advisories;
using Aftory.Infrastructure.Advisories;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-090 (docs/68 §3a): NVD and MSRC records and the match of products that only a CPE identifies. Synthetic records in
/// the shape the sources publish. What the SBOM cannot confirm (a platform, an edition, a release line) goes to a person.
/// </summary>
public class VendorAdvisoryTests
{
    private static VersionRange Range(string type, params (string Kind, string Version)[] events) => new(type, [.. events.Select(e => new RangeEvent(e.Kind, e.Version))]);

    private static (string?, string) Verdict(string? version, params VersionRange[] ranges)
    {
        var v = AdvisoryRules.Evaluate(Cpe.Ecosystem, ranges, [], version);
        return (v.State?.ToString(), v.Reason);
    }

    [Theory]
    [InlineData("cpe:2.3:a:microsoft:.net:8.0.10:*:*:*:*:*:*:*", "a", "microsoft:.net", "8.0.10", false)]
    [InlineData("cpe:2.3:o:Microsoft:windows_server_2008_R2:6.1.7601.27366:*:*:*:*:*:x64:*", "o", "microsoft:windows_server_2008_r2", "6.1.7601.27366", true)]
    [InlineData("cpe:2.3:a:microsoft:.net:11.0.0:preview1:*:*:*:*:*:*", "a", "microsoft:.net", "11.0.0:preview1", false)]
    [InlineData(@"cpe:2.3:a:vendor:pro\:duct\+:*:*:*:*:*:*:*:*", "a", "vendor:pro:duct+", null, false)]
    [InlineData("cpe:2.3:a:openssl:openssl:-:*:*:*:*:*:*:*", "a", "openssl:openssl", null, false)]
    [InlineData("cpe:/a:openssl:openssl:1.1.1k", "a", "openssl:openssl", "1.1.1k", false)]
    public void Cpe_names_give_the_product_and_the_version(string text, string part, string product, string? version, bool qualified) =>
        Assert.Equal(new Cpe(part, product, version, qualified), Cpe.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("openssl")]
    [InlineData("cpe:2.3:a:openssl")]
    [InlineData("cpe:2.3:a:*:openssl:1.0:*:*:*:*:*:*:*")]
    [InlineData("cpe:2.3:x:openssl:openssl:1.0:*:*:*:*:*:*:*")]
    public void Anything_else_is_not_a_cpe(string? text) => Assert.Null(Cpe.Parse(text));

    [Fact]
    public void The_operators_product_list_is_normalised_and_an_entry_that_is_no_product_is_left_out()
    {
        var options = new AdvisoryOptions { Nvd = true, Products = "Microsoft:Windows_Server_2022, openssl:openssl;openssl:openssl  windows a:b:c :x" };
        Assert.Equal(["microsoft:windows_server_2022", "openssl:openssl"], options.ProductKeys);
        Assert.True(options.ComparesProducts);
        Assert.False(new AdvisoryOptions { Nvd = true }.ComparesProducts);
        Assert.False(new AdvisoryOptions { Products = "openssl:openssl" }.ComparesProducts);
        // Off unless the operator turns them on; the vendors are never asked more often than every half hour.
        Assert.Empty(new AdvisoryOptions().Sources);
        Assert.Equal(["msrc", "nvd", "kev"], new AdvisoryOptions { Nvd = true, Msrc = true, Kev = true }.Sources.Select(s => s.Id));
        Assert.Equal(TimeSpan.FromMinutes(30), new AdvisoryOptions { VendorIntervalMinutes = 1 }.IntervalOf(AdvisorySourceKind.NvdFeed));
    }

    [Theory]
    [InlineData("1.9", null, "not_affected")]
    [InlineData("2.0", "Matched", "in_range")]
    [InlineData("2.0.9", "Matched", "in_range")]
    [InlineData("2.1", null, "not_affected")]
    [InlineData("2.1.0", null, "not_affected")]
    [InlineData("2.0a", "Candidate", "version_unparsed")]
    [InlineData(null, "Candidate", "version_missing")]
    public void Nvd_ranges_compare_dotted_numbers_only(string? version, string? state, string reason) =>
        Assert.Equal((state, reason), Verdict(version, Range(PackageVersions.CpeRange, ("introduced", "2.0"), ("fixed", "2.1"))));

    [Fact]
    public void An_exclusive_start_leaves_that_version_out()
    {
        var range = Range(PackageVersions.CpeRange, ("introduced_after", "2.0"), ("last_affected", "2.5"));
        Assert.Null(Verdict("2.0", range).Item1);
        Assert.Equal("Matched", Verdict("2.0.1", range).Item1);
        Assert.Equal("Matched", Verdict("2.5", range).Item1);
        Assert.Null(Verdict("2.5.1", range).Item1);
    }

    [Fact]
    public void What_the_sbom_cannot_confirm_is_a_candidate()
    {
        var conditional = Range(PackageVersions.CpeConditionalRange, ("introduced", "0"), ("fixed", "3.0"));
        Assert.Equal(("Candidate", "platform_condition"), Verdict("2.0", conditional));
        Assert.Null(Verdict("3.0", conditional).Item1);
        Assert.Equal(("Candidate", "no_range"), Verdict("2.0", new VersionRange(PackageVersions.CpeRange, [])));
        // An unconditional range decides, whatever the conditional one says.
        Assert.Equal(("Matched", "in_range"), Verdict("2.0", conditional, Range(PackageVersions.CpeRange, ("introduced", "0"), ("fixed", "2.1"))));
    }

    [Theory]
    [InlineData("8.0.8", "Matched", "in_range")]
    [InlineData("8.0.10", null, "not_affected")]
    [InlineData("8.0.11", null, "not_affected")]
    [InlineData("6.0.34", "Matched", "in_range")]
    [InlineData("7.0.20", "Candidate", "line_not_listed")] // out of support: the vendor says nothing about it
    [InlineData("5.0.1", "Candidate", "line_not_listed")]
    [InlineData("9.0.0", null, "not_affected")] // newer than every fix
    [InlineData("8.0.10-rc.1", "Candidate", "version_unparsed")]
    public void A_fixed_build_decides_its_own_release_line_only(string version, string? state, string reason) =>
        Assert.Equal((state, reason), Verdict(version, Range(PackageVersions.FixedBuildsRange, ("fixed", "6.0.35"), ("fixed", "8.0.10"))));

    [Fact]
    public void Fixed_builds_of_a_platform_and_lines_without_a_fix_wait_for_a_person()
    {
        Assert.Equal(("Candidate", "platform_condition"), Verdict("8.0.8", Range(PackageVersions.FixedBuildsConditionalRange, ("fixed", "8.0.10"))));
        Assert.Null(Verdict("8.0.10", Range(PackageVersions.FixedBuildsConditionalRange, ("fixed", "8.0.10"))).Item1);
        Assert.Equal(("Candidate", "no_fixed_build"), Verdict("3.1.32", Range(PackageVersions.FixedBuildsRange, ("affected", "3.1"))));
        // The line may be listed by the other of the two lists: 6.0.35 is fixed and 7.0 is in none of them.
        VersionRange[] both = [Range(PackageVersions.FixedBuildsRange, ("fixed", "8.0.10")), Range(PackageVersions.FixedBuildsConditionalRange, ("fixed", "6.0.35"))];
        Assert.Null(Verdict("6.0.35", both).Item1);
        Assert.Equal(("Candidate", "line_not_listed"), Verdict("7.0.5", both));
        // Two editions of one line with different fixes: between them only a person knows which edition it is.
        var editions = Range(PackageVersions.FixedBuildsRange, ("fixed", "10.0.20348.2700"), ("fixed", "10.0.20348.2762"));
        Assert.Equal("Matched", Verdict("10.0.20348.2600", editions).Item1);
        Assert.Equal(("Candidate", "platform_condition"), Verdict("10.0.20348.2750", editions));
        Assert.Null(Verdict("10.0.20348.2762", editions).Item1);
    }

    [Theory]
    [InlineData("cpe:2.3:o:microsoft:windows_server_2022:10.0.20348.2700:*:*:*:*:*:*:*", "2022", "10.0.20348.2700")]
    [InlineData("cpe:2.3:o:microsoft:windows_server_2022:-:*:*:*:*:*:*:*", "2022", null)] // a product name, not a build
    [InlineData("cpe:2.3:a:openssl:openssl:*:*:*:*:*:*:*:*", "3.0.13", "3.0.13")]
    [InlineData("cpe:2.3:a:openssl:openssl:*:*:*:*:*:*:*:*", "1.1.1k", "1.1.1k")]
    public void The_compared_version_is_the_cpes_own_then_the_sboms(string cpe, string version, string? expected) =>
        Assert.Equal(expected, SbomPlatforms.ComparedVersion(new SbomPlatformComponent { Name = "x", Version = version, Cpe = cpe, Product = "x:y" }));

    private static byte[] Nvd(string id, string configurations) => Encoding.UTF8.GetBytes($$$"""
        {"cve":{"id":"{{{id}}}","published":"2026-01-02T03:04:05.000","lastModified":"2026-12-01T10:00:00.000","vulnStatus":"Analyzed",
        "descriptions":[{"lang":"es","value":"Sintético"},{"lang":"en","value":"Synthetic overflow."}],
        "metrics":{"cvssMetricV31":[{"type":"Secondary","cvssData":{"baseScore":4.0,"vectorString":"S"}},{"type":"Primary","cvssData":{"baseScore":9.8,"vectorString":"CVSS:3.1/AV:N"}}]},
        "configurations":{{{configurations}}}}}
        """);

    [Fact]
    public void An_nvd_record_keeps_vulnerable_products_with_ranges_and_exact_versions()
    {
        var (record, document, error) = NvdRecords.Parse(Nvd("CVE-2099-1001", """
            [{"nodes":[{"operator":"OR","negate":false,"cpeMatch":[
              {"vulnerable":true,"criteria":"cpe:2.3:a:lab:server:*:*:*:*:*:*:*:*","versionStartIncluding":"3.0.0","versionEndExcluding":"3.0.14"},
              {"vulnerable":true,"criteria":"cpe:2.3:a:lab:server:*:*:*:*:*:*:*:*","versionEndIncluding":"1.0.2"},
              {"vulnerable":true,"criteria":"cpe:2.3:a:lab:server:2.4.1:*:*:*:*:*:*:*"},
              {"vulnerable":false,"criteria":"cpe:2.3:o:lab:other:*:*:*:*:*:*:*:*"},
              {"vulnerable":true,"criteria":"not a cpe"}]}]}]
            """));
        Assert.Null(error);
        Assert.Equal(("NVD-CVE-2099-1001", AdvisorySeverity.Critical, 9.8, "CVSS:3.1/AV:N", "Synthetic overflow."),
            (record!.Id, record.Severity, record.CvssScore, record.CvssVector, record.Summary));
        Assert.Equal(["CVE-2099-1001"], record.Aliases);
        Assert.Equal("https://nvd.nist.gov/vuln/detail/CVE-2099-1001", record.Url);
        var package = Assert.Single(record.Packages);
        Assert.Equal((Cpe.Ecosystem, "lab:server"), (package.Ecosystem, package.Name));
        Assert.Equal(["2.4.1"], package.Versions);
        (string?, string) At(string v)
        {
            var x = AdvisoryRules.Evaluate(Cpe.Ecosystem, package.Ranges, package.Versions, v);
            return (x.State?.ToString(), x.Reason);
        }

        Assert.Equal(("Matched", "in_range"), At("3.0.13"));
        Assert.Equal(("Matched", "in_range"), At("0.9.8"));
        Assert.Equal(("Matched", "version_listed"), At("2.4.1"));
        Assert.Null(At("3.0.14").Item1);
        // The stored original is the CVE alone, readable, and its checksum is the record's.
        Assert.Equal("CVE-2099-1001", JsonNode.Parse(document)!["id"]!.GetValue<string>());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(document)), record.Sha256);
    }

    [Fact]
    public void An_nvd_configuration_with_a_second_condition_is_conditional_and_a_rejected_cve_is_withdrawn()
    {
        var joined = NvdRecords.Parse(Nvd("CVE-2099-1002", """
            [{"operator":"AND","nodes":[{"operator":"OR","cpeMatch":[{"vulnerable":true,"criteria":"cpe:2.3:a:lab:server:1.2.0:*:*:*:*:*:*:*"}]},
             {"operator":"OR","cpeMatch":[{"vulnerable":false,"criteria":"cpe:2.3:o:lab:os:-:*:*:*:*:*:*:*"}]}]}]
            """)).Record!;
        Assert.Empty(joined.Packages[0].Versions);
        Assert.Equal("platform_condition", AdvisoryRules.Evaluate(Cpe.Ecosystem, joined.Packages[0].Ranges, joined.Packages[0].Versions, "1.2.0").Reason);

        var edition = NvdRecords.Parse(Nvd("CVE-2099-1003", """
            [{"nodes":[{"operator":"OR","cpeMatch":[{"vulnerable":true,"criteria":"cpe:2.3:a:lab:server:*:*:*:*:enterprise:*:*:*","versionEndExcluding":"5.0"}]}]}]
            """)).Record!;
        Assert.Equal("platform_condition", AdvisoryRules.Evaluate(Cpe.Ecosystem, edition.Packages[0].Ranges, edition.Packages[0].Versions, "4.0").Reason);

        var unversioned = NvdRecords.Parse(Nvd("CVE-2099-1004", """
            [{"nodes":[{"operator":"OR","cpeMatch":[{"vulnerable":true,"criteria":"cpe:2.3:a:lab:server:-:*:*:*:*:*:*:*"}]}]}]
            """)).Record!;
        Assert.Equal("no_range", AdvisoryRules.Evaluate(Cpe.Ecosystem, unversioned.Packages[0].Ranges, unversioned.Packages[0].Versions, "4.0").Reason);

        var rejected = NvdRecords.Parse(Encoding.UTF8.GetBytes("""{"cve":{"id":"CVE-2099-1005","lastModified":"2026-12-01T10:00:00.000","vulnStatus":"Rejected"}}""")).Record!;
        Assert.NotNull(rejected.Withdrawn);
        Assert.Empty(rejected.Packages);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{"cve":{"id":"GHSA-1"}}""")]
    [InlineData("""{"cve":{"id":"CVE-2099-1"}}""")]
    [InlineData("""{"cve":{"id":"CVE-2099-1001","lastModified":"yesterday"}}""")]
    [InlineData("""{"other":1}""")]
    public void A_broken_nvd_record_is_refused_with_a_reason(string json)
    {
        var (record, _, error) = NvdRecords.Parse(Encoding.UTF8.GetBytes(json));
        Assert.Null(record);
        Assert.NotNull(error);
    }

    private static readonly Func<string, IEnumerable<string>, bool> Everything = (_, _) => true;

    private static string Cvrf(string vulnerabilities) => $$"""
        {"DocumentTracking":{"CurrentReleaseDate":"2026-12-09T08:00:00Z"},
         "ProductTree":{"FullProductName":[
           {"ProductID":"1","Value":"Lab Runtime 8.0 installed on Windows","CPE":"cpe:2.3:a:lab:runtime:8.0.10:*:*:*:*:*:*:*"},
           {"ProductID":"2","Value":"Lab Runtime 8.0 installed on Linux","CPE":"cpe:2.3:a:lab:runtime:8.0.10:*:*:*:*:*:*:*"},
           {"ProductID":"3","Value":"Lab Runtime 8.0 installed on Mac OS","CPE":"cpe:2.3:a:lab:runtime:8.0.10:*:*:*:*:*:*:*"},
           {"ProductID":"4","Value":"Lab Server 2030","CPE":"cpe:2.3:o:lab:server_2030:10.0.500.20:*:*:*:*:*:*:*"},
           {"ProductID":"5","Value":"Lab Runtime 6.0 installed on Windows","CPE":"cpe:2.3:a:lab:runtime:6.0.35:*:*:*:*:*:*:*"},
           {"ProductID":"6","Value":"Lab thing without a CPE"}]},
         "Vulnerability":{{vulnerabilities}}}
        """;

    private const string Fixes = """
        [{"CVE":"CVE-2099-2001","Title":{"Value":"Lab Denial of Service"},
          "ProductStatuses":[{"Type":3,"ProductID":["1","2","3","4","5","6"]}],
          "Threats":[{"Type":3,"Description":{"Value":"Important"}},{"Type":1,"Description":{"Value":"Publicly Disclosed:No;Exploited:No"}}],
          "CVSSScoreSets":[{"BaseScore":7.5,"Vector":"CVSS:3.1/AV:N"},{"BaseScore":5.0,"Vector":"x"}],
          "Remediations":[{"Type":2,"FixedBuild":"8.0.10","ProductID":["1","2","3"]},{"Type":2,"FixedBuild":"10.0.500.20","ProductID":["4"]},
                          {"Type":2,"FixedBuild":"6.0.35","ProductID":["5"]},{"Type":1,"FixedBuild":"9.9.9","ProductID":["4"]}],
          "RevisionHistory":[{"Number":"2.0","Date":"2026-12-10T08:00:00"},{"Number":"1.0","Date":"2026-12-09T08:00:00"}]}]
        """;

    [Fact]
    public void An_msrc_document_gives_the_fixed_build_of_each_product()
    {
        var (record, document) = Assert.Single(MsrcRecords.Read(Encoding.UTF8.GetBytes(Cvrf(Fixes)), Everything));
        Assert.Equal(("MSRC-CVE-2099-2001", AdvisorySeverity.High, 7.5, "Lab Denial of Service"), (record.Id, record.Severity, record.CvssScore, record.Summary));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero), record.Modified);
        Assert.Equal(["lab:runtime", "lab:server_2030"], record.Packages.Select(p => p.Name));
        (string?, string) At(string product, string v)
        {
            var p = record.Packages.Single(x => x.Name == product);
            var x = AdvisoryRules.Evaluate(Cpe.Ecosystem, p.Ranges, p.Versions, v);
            return (x.State?.ToString(), x.Reason);
        }

        Assert.Equal(("Matched", "in_range"), At("lab:runtime", "8.0.8")); // the same build on every platform
        Assert.Null(At("lab:runtime", "8.0.10").Item1);
        Assert.Equal(("Candidate", "platform_condition"), At("lab:runtime", "6.0.30")); // listed for Windows only
        Assert.Equal(("Matched", "in_range"), At("lab:server_2030", "10.0.500.19"));
        Assert.Null(At("lab:server_2030", "10.0.500.20").Item1);
        Assert.Contains("Exploited:No", JsonNode.Parse(document)!["exploitability"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_msrc_extract_changes_only_with_its_own_cve_and_only_wanted_cves_are_read()
    {
        var other = Fixes.TrimEnd()[..^1] + """,{"CVE":"CVE-2099-2002"}]""";
        var alone = MsrcRecords.Read(Encoding.UTF8.GetBytes(Cvrf(Fixes)), Everything).Single().Record;
        var asked = new List<string>();
        var together = MsrcRecords.Read(Encoding.UTF8.GetBytes(Cvrf(other)), (cve, products) =>
        {
            asked.Add($"{cve} {string.Join(',', products.Distinct().Order(StringComparer.Ordinal))}");
            return cve == "CVE-2099-2001";
        }).Single().Record;
        Assert.Equal(alone.Sha256, together.Sha256);
        Assert.Equal(["CVE-2099-2001 lab:runtime,lab:server_2030", "CVE-2099-2002 "], asked);
    }

    [Fact]
    public void An_msrc_product_without_a_fix_waits_for_a_person()
    {
        var unfixed = """
            [{"CVE":"CVE-2099-2003","ProductStatuses":[{"Type":3,"ProductID":["4"]}],"RevisionHistory":[{"Number":"1.0","Date":"2026-12-09T08:00:00"}]}]
            """;
        var record = MsrcRecords.Read(Encoding.UTF8.GetBytes(Cvrf(unfixed)), Everything).Single().Record;
        Assert.Equal(AdvisorySeverity.Unknown, record.Severity);
        Assert.Equal("no_fixed_build", AdvisoryRules.Evaluate(Cpe.Ecosystem, record.Packages[0].Ranges, [], "10.0.500.1").Reason);
        Assert.Throws<InvalidDataException>(() => MsrcRecords.Read("<xml/>"u8.ToArray(), Everything).ToList());
        Assert.Throws<InvalidDataException>(() => MsrcRecords.Read("{}"u8.ToArray(), Everything).ToList());
    }

    [Fact]
    public void The_msrc_list_names_documents_and_ignores_what_is_not_one()
    {
        var updates = MsrcRecords.ReadUpdates("""
            {"value":[{"ID":"2026-Dec","InitialReleaseDate":"2026-12-09T08:00:00Z","CurrentReleaseDate":"2026-12-20T08:00:00Z"},
                      {"ID":"../../secret","InitialReleaseDate":"2026-12-09T08:00:00Z","CurrentReleaseDate":"2026-12-20T08:00:00Z"}]}
            """u8.ToArray());
        Assert.Equal("2026-Dec", Assert.Single(updates).Id);
        Assert.Throws<InvalidDataException>(() => MsrcRecords.ReadUpdates("""{"value":[]}"""u8.ToArray()));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(4096)]
    public async Task A_feed_is_read_record_by_record_however_the_bytes_arrive(int chunk)
    {
        var text = $$"""{"format":"NVD_CVE","nested":{"items":[{"no":0}]},"items":[{{string.Join(",\n", Enumerable.Range(1, 40).Select(i => $$"""{"n":{{i}},"text":"}],{ \" ą{{new string('x', i * 3)}}"}"""))}}],"after":[1,2]}""";
        var bytes = Encoding.UTF8.GetBytes(text);
        using var items = new JsonItems(new Trickle(bytes, chunk), "items", 1 << 20, 1 << 20);
        var numbers = new List<int>();
        while (await items.NextAsync(CancellationToken.None) is { } item)
        {
            numbers.Add(JsonDocument.Parse(item).RootElement.GetProperty("n").GetInt32());
        }

        Assert.Equal(Enumerable.Range(1, 40), numbers);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), items.Sha256);
    }

    [Fact]
    public async Task A_feed_that_ends_early_or_grows_over_the_limit_is_refused()
    {
        static async Task ReadAll(string json, long limit)
        {
            using var items = new JsonItems(new MemoryStream(Encoding.UTF8.GetBytes(json)), "items", 1 << 20, limit);
            while (await items.NextAsync(CancellationToken.None) is not null)
            {
            }
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAll("""{"items":[{"n":1}""", 1000));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAll("""{"other":[]}""", 1000));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAll("""{"items":[{"n":1},{"n":2}]}""", 10));
    }

    /// <summary>A stream that gives a few bytes at a time, as a network does.</summary>
    private sealed class Trickle(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], cancellationToken);
    }
}
