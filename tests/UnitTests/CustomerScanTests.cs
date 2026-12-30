// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using Aftory.Domain.CustomerScans;
using Aftory.Infrastructure.CustomerScans;
using Aftory.Infrastructure.InstalledBase;

namespace Aftory.UnitTests;

/// <summary>T-SCAN-01 and T-SCAN-02 (PSCP-169, docs/112): reading what customers send and putting verdicts into one answer.</summary>
public class CustomerScanTests
{
    private static ParsedScan Read(string text) => CustomerScanFiles.Read(Encoding.UTF8.GetBytes(text));

    private static string Show(ScanRow r) => $"{r.Number}|{string.Join('+', r.Ids)}|{r.Component}|{r.Version}|{r.Severity}|{r.Count}";

    [Fact]
    public void A_scanner_export_with_one_line_per_host_becomes_one_row_per_finding_and_the_hosts_are_not_kept()
    {
        var scan = Read("""
            Plugin ID,CVE,CVSS v3.0 Base Score,Risk,Host,Name,Description
            10001,CVE-2026-20001,9.8,Critical,srv-secret-1,"Acme.Json, < 1.2.1","Like CVE-2020-0001 before it"
            10001,CVE-2026-20001,9.8,Critical,srv-secret-2,"Acme.Json, < 1.2.1","Like CVE-2020-0001 before it"
            10002,CVE-2026-20002,5.0,Medium,srv-secret-1,Other,"Text"
            10003,,,None,srv-secret-1,Host information,"Text"
            """);

        Assert.Null(scan.Error);
        Assert.Equal(CustomerScanFormat.Table, scan.Format);
        Assert.Equal(["1|CVE-2026-20001|||critical|2", "2|CVE-2026-20002|||medium|1"], scan.Rows.Select(Show));
        Assert.Equal(1, scan.Skipped);
        Assert.DoesNotContain("srv-secret", string.Concat(scan.Rows.Select(Show)), StringComparison.Ordinal);
    }

    [Fact]
    public void Polish_headers_a_semicolon_and_an_old_encoding_are_read()
    {
        var text = "Podatność;Biblioteka;Zainstalowana wersja;Ważność\r\nghsa-5CRP-9r3c-p9vr (CVE-2026-20001);Acme.Json;1.2.0;Wysoka\r\nCVE-2026-20002;Żółw;2.0;7,5\r\n";
        var utf16 = CustomerScanFiles.Read([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)]);

        Assert.Equal(["1|CVE-2026-20001+GHSA-5crp-9r3c-p9vr|Acme.Json|1.2.0|high|1", "2|CVE-2026-20002|Żółw|2.0|high|1"], utf16.Rows.Select(Show));
        Assert.Equal(utf16.Rows.Select(Show), Read(text).Rows.Select(Show));
        Assert.Equal(["CVE-2026-20001", "CVE-2026-20002"], CustomerScanFiles.Read(Encoding.Latin1.GetBytes(text)).Rows.Select(r => r.Ids[0]));
    }

    [Fact]
    public void A_workbook_with_a_title_above_the_header_is_read()
    {
        var book = Workbooks.Table("Scan", [("Report of the security team", 40), ("", 10), ("", 10)],
            [["Made on Monday", "", ""], ["Vulnerability", "Package", "Installed version"], ["CVE-2026-20001", "Acme.Json", "1.2.0"], ["CVE-2026-20002, CVE-2026-20003", "Other", "3"]]);

        Assert.Equal(["1|CVE-2026-20001|Acme.Json|1.2.0|unknown|1", "2|CVE-2026-20002|Other|3|unknown|1", "3|CVE-2026-20003|Other|3|unknown|1"],
            CustomerScanFiles.Read(book).Rows.Select(Show));
    }

    [Fact]
    public void Text_pasted_from_an_email_gives_the_identifiers_in_it()
    {
        var scan = Read("Hello,\nour scanner found cve-2026-20001, and also CVE-2026-20002 (see the appendix).\nPlease answer by Friday.\nCVE-2026-20001 and GHSA-5crp-9r3c-p9vr are urgent.");

        Assert.Equal((CustomerScanFormat.Text, 0), (scan.Format, scan.Skipped));
        Assert.Equal(["1|CVE-2026-20001|||unknown|2", "2|CVE-2026-20002|||unknown|1", "3|GHSA-5crp-9r3c-p9vr|||unknown|1"], scan.Rows.Select(Show));
    }

    [Fact]
    public void A_native_report_is_recognised_by_itself()
    {
        var scan = Read("""
            {"SchemaVersion":2,"CreatedAt":"2026-12-01T10:00:00Z","ArtifactName":"srv-secret","Results":[{"Target":"app.deps.json","Class":"lang-pkgs","Type":"dotnet-core","Vulnerabilities":[
              {"VulnerabilityID":"CVE-2026-20001","PkgName":"Acme.Json","InstalledVersion":"1.2.0","Severity":"HIGH"},
              {"VulnerabilityID":"CVE-2026-20002","PkgName":"openssl","InstalledVersion":"3.0.2","Severity":"LOW"}]}]}
            """);

        Assert.Null(scan.Error);
        Assert.Equal(CustomerScanFormat.Trivy, scan.Format);
        Assert.Equal(["CVE-2026-20001", "CVE-2026-20002"], scan.Rows.Select(r => r.Ids[0]));
        Assert.Equal("Acme.Json", scan.Rows[0].Component);
    }

    [Theory]
    [InlineData("", CustomerScanFiles.NoIdentifiers)]
    [InlineData("Good morning, all is well.", CustomerScanFiles.NoIdentifiers)]
    [InlineData("a,b\nc,d\n", CustomerScanFiles.NoIdentifiers)]
    [InlineData("{\"some\":\"json\"}", CustomerScanFiles.Unreadable)]
    [InlineData("%PDF-1.7\n\0\0", CustomerScanFiles.Unreadable)]
    [InlineData("PK\u0003\u0004 not a workbook", CustomerScanFiles.InvalidWorkbook)]
    public void What_cannot_be_read_says_why(string text, string code) => Assert.Equal(code, Read(text).Error);

    [Fact]
    public void A_list_past_the_limit_is_refused_whole_and_long_or_hostile_cells_are_cut()
    {
        var rows = string.Concat(Enumerable.Range(0, CustomerScan.MaxRows + 1).Select(i => string.Create(CultureInfo.InvariantCulture, $"CVE-2026-{10000 + i}\n")));
        Assert.Equal(CustomerScanFiles.TooManyRows, Read(rows).Error);

        var row = Assert.Single(Read($"cve,package,version\nCVE-2026-20001,=cmd()\u0007{new string('x', 5000)},1\n").Rows);
        Assert.Equal(200, row.Component!.Length);
        Assert.StartsWith("=cmd()x", row.Component, StringComparison.Ordinal);
    }

    private static readonly Guid Product = Guid.NewGuid();

    private static SiteVerdict Site(ScanAnswerKind kind, bool confirmed = true, string? reason = null) => new(Guid.NewGuid(), kind.ToString(), Product, kind, [Guid.NewGuid()], confirmed, reason);

    [Fact]
    public void The_worst_installation_decides_and_an_open_one_never_reads_as_good_news()
    {
        var bad = ScanAnswerRules.Combine([Site(ScanAnswerKind.NotAffected), Site(ScanAnswerKind.Affected), Site(ScanAnswerKind.Checking, false, ScanCheckReasons.NotAssessed)]);
        Assert.Equal((ScanAnswerKind.Affected, 1, true, true), (bad.Kind, bad.Sites.Count, bad.Partial, bad.OthersOpen));

        var open = ScanAnswerRules.Combine([Site(ScanAnswerKind.Fixed), Site(ScanAnswerKind.Checking, false, ScanCheckReasons.NotAssessed), Site(ScanAnswerKind.Checking, false, ScanCheckReasons.VersionUnknown)]);
        Assert.Equal((ScanAnswerKind.Checking, ScanCheckReasons.VersionUnknown), (open.Kind, open.Reason));

        var good = ScanAnswerRules.Combine([Site(ScanAnswerKind.Fixed), Site(ScanAnswerKind.NotAffected, confirmed: false)]);
        Assert.Equal((ScanAnswerKind.Fixed, false, true, 1), (good.Kind, good.Confirmed, good.Partial, good.Sites.Count));

        Assert.Equal((ScanAnswerKind.Checking, ScanCheckReasons.NoInstallation), (ScanAnswerRules.Combine([]).Kind, ScanAnswerRules.Combine([]).Reason));
    }

    [Fact]
    public void One_update_is_named_for_as_many_rows_as_possible()
    {
        var (old, mid, last) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var day = DateTimeOffset.UnixEpoch;
        var targets = ScanAnswerRules.ChooseTargets(
            [new(old, day, new HashSet<int> { 1, 4 }), new(mid, day.AddDays(1), new HashSet<int> { 1, 2, 3 }), new(last, day.AddDays(2), new HashSet<int> { 1 })], [1, 2, 3, 4, 5]);

        Assert.Equal(new Dictionary<int, Guid> { [1] = mid, [2] = mid, [3] = mid, [4] = old }, targets);
    }

    [Theory]
    [InlineData("Apache Log4j", "log4j-core", true)]
    [InlineData("libssl3", "openssl", true)]
    [InlineData("acme.json.dll", "Acme.Json", true)]
    [InlineData(".NET Runtime", "Microsoft.NETCore.App", true)]
    [InlineData("Microsoft", "Acme.Json", true)]
    [InlineData("curl", "Acme.Json", false)]
    [InlineData("OpenSSL", "Microsoft.Data.SqlClient", false)]
    public void Any_word_in_common_counts_as_listed_in_the_SBOM(string scanned, string listed, bool may) => Assert.Equal(may, ScanAnswerRules.MayInclude(scanned, listed));

    [Theory]
    [InlineData("Bouncy Castle", "bcprov-jdk18on", "org.bouncycastle", null, true)]
    [InlineData("Bouncy Castle", "bcprov-jdk18on", null, "pkg:maven/org.bouncycastle/bcprov-jdk18on@1.77", true)]
    [InlineData("Spring Framework", "beans", null, "pkg:maven/org.springframework/beans@6.1.0?type=jar", true)]
    [InlineData("github cli", "yaml", null, "pkg:golang/github.com/goccy/yaml@1.0.0", false)]
    [InlineData("OpenSSL", "Acme.Json", null, "pkg:nuget/Acme.Json@1.2.0", false)]
    public void The_publisher_of_a_library_says_what_it_is_too(string scanned, string name, string? group, string? purl, bool may) =>
        Assert.Equal(may, ScanAnswerRules.MayInclude(ScanAnswerRules.Words(scanned), ScanAnswerRules.Words(name, group, purl)));

    [Fact]
    public void A_customer_with_more_installations_than_were_read_never_gets_good_news()
    {
        var good = ScanAnswerRules.Combine([Site(ScanAnswerKind.Fixed), Site(ScanAnswerKind.NotIncluded)], more: true);
        Assert.Equal((ScanAnswerKind.Checking, ScanCheckReasons.TooManyInstallations), (good.Kind, good.Reason));

        var bad = ScanAnswerRules.Combine([Site(ScanAnswerKind.Affected)], more: true);
        Assert.Equal((ScanAnswerKind.Affected, true, true), (bad.Kind, bad.Partial, bad.OthersOpen));
    }
}
