// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>SCA findings import (FR-030, T-SCA-01): schema, idempotency, aliases, "no longer reported", isolation, immutability.</summary>
public class FindingImportTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Product(Guid Id);
    private sealed record Release(Guid Id);
    private sealed record Issue(string Path, string Message);
    private sealed record Counts(int Reported, int New, int SeenAgain, int NoLongerReported);
    private sealed record Import(Guid Id, string SourceImportId, string Status, Counts? Counts, Issue[] Errors, Guid JobId, Guid? SbomRevisionId);
    private sealed record ListOf<T>(T[] Items);
    private sealed record Component(string Name, string Version, string? Purl);
    private sealed record FindingDto(Guid Id, string VulnerabilityId, string[] Aliases, string Severity, string Scanner, Component Component,
        DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt, DateTimeOffset? NotReportedSince, int Observations, bool? InCurrentSbom);
    private sealed record Summary(int Total, int Critical, int High, int Medium, int Low, int Unknown, int None, int NotReported);
    private sealed record PageInfo(int Total, string? NextCursor);
    private sealed record FindingPage(FindingDto[] Items, Summary Summary, PageInfo Page);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static JsonObject Report(string importId = "sca-1", string scannedAt = "2026-12-01T10:04:00Z")
    {
        var doc = JsonNode.Parse(Fixture("findings", "findings-import-b101.json"))!.AsObject();
        doc["importId"] = importId;
        doc["scannedAt"] = scannedAt;
        return doc;
    }

    private static JsonObject Entry(string id, string name, string version, string severity, params string[] aliases)
    {
        var entry = new JsonObject
        {
            ["vulnerabilityId"] = id,
            ["component"] = new JsonObject { ["purl"] = $"pkg:nuget/{name}@{version}", ["name"] = name, ["version"] = version },
            ["severity"] = severity,
        };
        if (aliases.Length > 0)
        {
            entry["aliases"] = new JsonArray([.. aliases.Select(a => (JsonNode)a)]);
        }

        return entry;
    }

    private static StringContent Json(JsonNode doc) => new(doc.ToJsonString(), Encoding.UTF8, "application/json");

    private async Task<(Guid Tenant, HttpClient Client, Guid Release)> ReleaseAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" })).Content.ReadFromJsonAsync<Product>())!;
        var release = await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json"));
        return (tenant, client, (await release.Content.ReadFromJsonAsync<Release>())!.Id);
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        while (await runner.RunDueAsync(20, CancellationToken.None) > 0)
        {
        }
    }

    private async Task<Import> ImportAsync(HttpClient client, Guid release, JsonNode doc)
    {
        var response = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(doc));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var import = (await response.Content.ReadFromJsonAsync<Import>())!;
        await DrainAsync();
        return (await client.GetFromJsonAsync<Import>(U($"/api/v1/finding-imports/{import.Id}")))!;
    }

    private static async Task<FindingPage> FindingsAsync(HttpClient client, Guid release, string query = "") =>
        (await client.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{release}/findings{query}")))!;

    [Fact]
    public async Task A_scanner_report_becomes_findings_without_any_assessment()
    {
        var (_, client, release) = await ReleaseAsync();

        var response = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(Report()));
        var queued = await response.Content.ReadFromJsonAsync<Import>();
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($"/api/v1/finding-imports/{queued!.Id}", response.Headers.Location!.OriginalString);
        Assert.Equal("queued", queued.Status);
        await DrainAsync();

        var import = await client.GetFromJsonAsync<Import>(U($"/api/v1/finding-imports/{queued.Id}"));
        Assert.Equal("accepted", import!.Status);
        Assert.Equal(new Counts(1, 1, 0, 0), import.Counts);

        var page = await FindingsAsync(client, release);
        var finding = Assert.Single(page.Items);
        Assert.Equal(("GHSA-5crp-9r3c-p9vr", "high", "dotnet list package --vulnerable"), (finding.VulnerabilityId, finding.Severity, finding.Scanner));
        Assert.Equal("pkg:nuget/Newtonsoft.Json@12.0.3", finding.Component.Purl);
        Assert.Null(finding.InCurrentSbom); // no SBOM yet: unknown, not "absent"
        Assert.Equal(1, page.Summary.High);

        // T-SCA-01: the finding is visible, and nothing in it claims the release is or is not affected.
        var raw = await client.GetStringAsync(U($"/api/v1/releases/{release}/findings"));
        Assert.DoesNotContain("affected", raw, StringComparison.OrdinalIgnoreCase);

        await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"),
            new StringContent(Fixture("sbom", "lab-app-b101.cdx.json"), Encoding.UTF8, "application/vnd.cyclonedx+json"));
        await DrainAsync();
        Assert.True(Assert.Single((await FindingsAsync(client, release)).Items).InCurrentSbom);
    }

    [Fact]
    public async Task Retries_are_idempotent_and_reused_import_ids_with_other_content_conflict()
    {
        var (_, client, release) = await ReleaseAsync();
        var first = await ImportAsync(client, release, Report());

        var retry = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(Report()));
        var changed = Report();
        changed["scanner"]!["version"] = "10.0.200";
        var conflict = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(changed));
        var rescan = await ImportAsync(client, release, Report("sca-2", "2026-12-01T11:00:00Z"));

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(first.Id, (await retry.Content.ReadFromJsonAsync<Import>())!.Id);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(new Counts(1, 0, 1, 0), rescan.Counts);
        var finding = Assert.Single((await FindingsAsync(client, release)).Items);
        Assert.Equal(2, finding.Observations);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero), finding.LastSeenAt);
        Assert.Equal(2, (await client.GetFromJsonAsync<ListOf<Import>>(U($"/api/v1/releases/{release}/finding-imports")))!.Items.Length);
    }

    [Fact]
    public async Task Aliases_are_kept_but_never_merge_vulnerabilities()
    {
        var (_, client, release) = await ReleaseAsync();
        var doc = Report();
        doc["findings"]!.AsArray().Add(Entry("CVE-2024-21907", "Newtonsoft.Json", "12.0.3", "high", "GHSA-5crp-9r3c-p9vr"));
        doc["findings"]!.AsArray().Add(Entry("CVE-2024-21907", "Newtonsoft.Json", "12.0.3", "high")); // same entry twice: one finding

        var import = await ImportAsync(client, release, doc);

        Assert.Equal(new Counts(2, 2, 0, 0), import.Counts);
        var items = (await FindingsAsync(client, release)).Items;
        Assert.Equal(["CVE-2024-21907", "GHSA-5crp-9r3c-p9vr"], items.Select(f => f.VulnerabilityId).Order());
        Assert.Equal(["GHSA-5crp-9r3c-p9vr"], items.Single(f => f.VulnerabilityId.StartsWith("CVE", StringComparison.Ordinal)).Aliases);
        Assert.Single((await FindingsAsync(client, release, "?q=cve-2024")).Items);
    }

    [Fact]
    public async Task A_finding_missing_from_a_newer_scan_is_flagged_for_review_never_fixed()
    {
        var (_, client, release) = await ReleaseAsync();
        var both = Report("scan-1", "2026-12-01T08:00:00Z");
        both["findings"]!.AsArray().Add(Entry("CVE-2025-0001", "Serilog", "3.1.0", "critical"));
        await ImportAsync(client, release, both);

        var newer = await ImportAsync(client, release, Report("scan-2", "2026-12-01T09:00:00Z"));
        var lateOld = Report("scan-0", "2026-12-01T07:00:00Z");
        lateOld["findings"]!.AsArray().Add(Entry("CVE-2025-0001", "Serilog", "3.1.0", "critical"));
        await ImportAsync(client, release, lateOld);

        Assert.Equal(new Counts(1, 0, 1, 1), newer.Counts);
        var page = await FindingsAsync(client, release);
        Assert.Equal(2, page.Summary.Total);
        Assert.Equal((0, 1), (page.Summary.Critical, page.Summary.NotReported));
        var missing = page.Items.Single(f => f.VulnerabilityId == "CVE-2025-0001");
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), missing.NotReportedSince);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.Zero), missing.FirstSeenAt); // the late older scan moved the first sighting only
        Assert.Equal(2, missing.Observations); // scan-1 and the late scan-0
        Assert.Equal("GHSA-5crp-9r3c-p9vr", page.Items[0].VulnerabilityId); // reported findings come first
        Assert.Equal(["CVE-2025-0001"], (await FindingsAsync(client, release, "?state=not_reported")).Items.Select(f => f.VulnerabilityId));
        Assert.Single((await FindingsAsync(client, release, "?severity=high&state=reported")).Items);
    }

    [Fact]
    public async Task Invalid_reports_are_refused_with_reasons_and_record_nothing()
    {
        var (_, client, release) = await ReleaseAsync();
        var otherRelease = Report();
        otherRelease["releaseExternalId"] = "lab-app-b102";
        var future = Report("sca-future", DateTimeOffset.UtcNow.AddHours(2).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
        var unknownSbom = Report("sca-sbom");
        unknownSbom["sbomDocumentDigest"] = new string('a', 64);
        var withAssessment = JsonNode.Parse(Fixture("findings", "findings-with-assessment.json"))!;

        var mismatch = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(otherRelease));
        var notJson = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), new StringContent("x", Encoding.UTF8, "text/plain"));
        var noRelease = await client.PostAsync(U($"/api/v1/releases/{Guid.NewGuid()}/finding-imports"), Json(Report()));
        var rejected = new[] { await ImportAsync(client, release, future), await ImportAsync(client, release, unknownSbom), await ImportAsync(client, release, withAssessment) };

        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        Assert.Contains("releaseExternalId", await mismatch.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, notJson.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, noRelease.StatusCode);
        Assert.All(rejected, i => Assert.Equal("rejected", i.Status));
        Assert.Equal("scannedAt", Assert.Single(rejected[0].Errors).Path);
        Assert.Equal("sbomDocumentDigest", Assert.Single(rejected[1].Errors).Path);
        Assert.Contains(rejected[2].Errors, e => e.Path.Contains("status", StringComparison.Ordinal));
        Assert.Equal(0, (await FindingsAsync(client, release)).Summary.Total);
    }

    [Fact]
    public async Task The_original_report_is_kept_byte_for_byte()
    {
        var (_, client, release) = await ReleaseAsync();
        var json = Report().ToJsonString();
        var response = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), new StringContent(json, Encoding.UTF8, "application/json"));
        var import = (await response.Content.ReadFromJsonAsync<Import>())!;

        Assert.Equal(json, await client.GetStringAsync(U($"/api/v1/finding-imports/{import.Id}/document")));
    }

    [Theory]
    [InlineData(Role.Viewer, false)]
    [InlineData(Role.SecurityManager, true)]
    public async Task Viewers_read_findings_but_cannot_import(Role role, bool canWrite)
    {
        var (tenant, admin, release) = await ReleaseAsync();
        await ImportAsync(admin, release, Report());
        var user = await factory.UserAsync("member");
        await factory.AddMemberAsync(tenant, user, role);
        var member = await factory.SessionAsync(user);

        var upload = await member.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(Report("sca-member")));

        Assert.Single((await FindingsAsync(member, release)).Items);
        Assert.Equal(canWrite ? HttpStatusCode.Accepted : HttpStatusCode.Forbidden, upload.StatusCode);
    }

    [Fact]
    public async Task Another_tenants_findings_and_reports_look_missing()
    {
        var (_, alice, release) = await ReleaseAsync();
        var import = await ImportAsync(alice, release, Report());
        var (_, bob, _) = await ReleaseAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/releases/{release}/findings"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/releases/{release}/finding-imports"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/finding-imports/{import.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/finding-imports/{import.Id}/document"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), Json(Report("x")))).StatusCode);
    }

    [Theory]
    [InlineData("UPDATE aftory.vulnerabilities SET identifier = 'CVE-2000-0001'")]
    [InlineData("DELETE FROM aftory.vulnerabilities")]
    [InlineData("UPDATE aftory.finding_observations SET severity_rank = 6")]
    [InlineData("DELETE FROM aftory.finding_observations")]
    [InlineData("DELETE FROM aftory.findings")]
    [InlineData("UPDATE aftory.findings SET component_key = 'pkg:nuget/Other@1.0.0'")]
    [InlineData("DELETE FROM aftory.finding_imports")]
    public async Task Findings_evidence_cannot_be_rewritten_even_with_direct_sql(string sql)
    {
        var (_, client, release) = await ReleaseAsync();
        await ImportAsync(client, release, Report());
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
    }

    [Fact]
    public async Task Paging_walks_every_finding_once()
    {
        var (_, client, release) = await ReleaseAsync();
        var doc = Report();
        for (var i = 0; i < 5; i++)
        {
            doc["findings"]!.AsArray().Add(Entry($"CVE-2025-{1000 + i}", "Lib", $"1.{i}.0", i % 2 == 0 ? "low" : "medium"));
        }

        await ImportAsync(client, release, doc);
        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var page = await FindingsAsync(client, release, $"?limit=2{(cursor is null ? "" : $"&cursor={cursor}")}");
            seen.AddRange(page.Items.Select(f => f.VulnerabilityId));
            cursor = page.Page.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(6, seen.Distinct().Count());
        Assert.Equal("GHSA-5crp-9r3c-p9vr", seen[0]); // high before medium and low
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(U($"/api/v1/releases/{release}/findings?severity=severe"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(U($"/api/v1/releases/{release}/findings?state=fixed"))).StatusCode);
    }
}
