// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Advisories;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>An installation whose operator follows NVD and MSRC for a few products; each test uses its own, the database is shared.</summary>
public sealed class VendorSourcesFactory : PostgresApiFactory
{
    public const string Products = "lab:runtime, lab:server_2030, lab:engine, lab:gateway";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Advisories:Nvd", "true");
        builder.UseSetting("Advisories:Msrc", "true");
        builder.UseSetting("Advisories:Products", Products);
    }
}

/// <summary>NVD, MSRC and KEV from memory behind <c>AdvisoryTransport</c>; keeps every request.</summary>
internal sealed class FakeVendorFeeds : HttpMessageHandler
{
    public const string Host = "vendor.feed.test";

    private readonly ConcurrentDictionary<string, (byte[] Body, string? ETag)> files = new();

    public ConcurrentQueue<HttpRequestMessage> Requests { get; } = new();

    public ConcurrentDictionary<string, ConcurrentQueue<Func<HttpResponseMessage>>> Script { get; } = new();

    public void Next(string path, Func<HttpResponseMessage> answer) => Script.GetOrAdd(path, _ => new()).Enqueue(answer);

    public int Count(string path) => Requests.Count(r => r.RequestUri!.AbsolutePath == path);

    public void Nvd(string name, bool wrongChecksum, params string[] cves)
    {
        var json = Encoding.UTF8.GetBytes($$"""{"format":"NVD_CVE","version":"2.0","vulnerabilities":[{{string.Join(',', cves)}}]}""");
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(json);
        }

        var sum = Convert.ToHexString(wrongChecksum ? SHA256.HashData("else"u8) : SHA256.HashData(json));
        files[$"/nvd/nvdcve-2.0-{name}.json.gz"] = (packed.ToArray(), null);
        files[$"/nvd/nvdcve-2.0-{name}.meta"] = (Encoding.UTF8.GetBytes($"lastModifiedDate:2026-12-01T00:00:00-05:00\r\nsize:{json.Length}\r\nsha256:{sum}\r\n"), null);
    }

    public void Msrc(params (string Id, DateTimeOffset Released, string Document)[] months)
    {
        files["/msrc/updates"] = (Encoding.UTF8.GetBytes(new JsonObject
        {
            ["value"] = new JsonArray([.. months.Select(m => (JsonNode)new JsonObject
            {
                ["ID"] = m.Id,
                ["InitialReleaseDate"] = DateTimeOffset.UtcNow.AddDays(-20).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["CurrentReleaseDate"] = m.Released.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            })]),
        }.ToJsonString()), null);
        foreach (var m in months)
        {
            files[$"/msrc/cvrf/{m.Id}"] = (Encoding.UTF8.GetBytes(m.Document), null);
        }
    }

    public void Kev(string json, string etag) => files["/kev.json"] = (Encoding.UTF8.GetBytes(json), $"\"{etag}\"");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        var path = request.RequestUri!.AbsolutePath;
        if (Script.TryGetValue(path, out var queue) && queue.TryDequeue(out var scripted))
        {
            return Task.FromResult(scripted());
        }

        if (!files.TryGetValue(path, out var file))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        if (file.ETag is not null && request.Headers.IfNoneMatch.Any(t => t.Tag == file.ETag))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
        }

        var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.Body) };
        answer.Headers.ETag = file.ETag is null ? null : new EntityTagHeaderValue(file.ETag);
        return Task.FromResult(answer);
    }
}

/// <summary>
/// PSCP-090, second part (docs/68 §1, §3a): NVD, MSRC and KEV refreshed by the worker from whole public files, and SBOM
/// products that only a CPE identifies matched against them. Synthetic records in the published shapes; no network.
/// </summary>
public class VendorAdvisorySourceTests(VendorSourcesFactory factory) : IClassFixture<VendorSourcesFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record AdvisoryDto(string Identifier, string Severity, string SourceId);
    private sealed record MatchDto(Guid Id, string State, string Reason, string ComponentKey, string ComponentName, string? ComponentVersion, AdvisoryDto Advisory);
    private sealed record MatchPage(MatchDto[] Items);
    private sealed record Component(string Name, string Version, string? Purl);
    private sealed record Finding(string VulnerabilityId, string Scanner, Component Component);
    private sealed record FindingPage(Finding[] Items);
    private sealed record Coverage(int Components, int Compared, int Products, int ListOnly, int NotMonitored);
    private sealed record SourceDto(string Id, string Kind, string Health, int Records);
    private sealed record Monitoring(SourceDto[] Sources, Coverage Coverage, string[] Products);
    private sealed record KevImport(Guid Id, string? Version, Guid? ImportedBy, string? FileName);
    private sealed record KevRefresh(DateTimeOffset? LastSuccessAt, DateTimeOffset? NextAttemptAt, bool Failing);
    private sealed record ExploitStatus(KevImport? Kev, KevImport[] History, KevRefresh? KevRefresh);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static AdvisoryOptions Options(string products = VendorSourcesFactory.Products, string hosts = FakeVendorFeeds.Host) => new()
    {
        AllowedHosts = hosts,
        Products = products,
        Nvd = true,
        Msrc = true,
        Kev = true,
        NvdBaseUrl = $"https://{FakeVendorFeeds.Host}/nvd",
        NvdFromYear = DateTimeOffset.UtcNow.Year - 1,
        MsrcBaseUrl = $"https://{FakeVendorFeeds.Host}/msrc",
        KevUrl = $"https://{FakeVendorFeeds.Host}/kev.json",
    };

    private Task<AdvisorySyncRun> RunAsync(string source, FakeVendorFeeds feeds, AdvisoryOptions? options = null) =>
        new AdvisorySync(factory.Services.GetRequiredService<IServiceScopeFactory>(), options ?? Options(), new AdvisoryTransport(feeds), factory.Services.GetRequiredService<IClock>(),
            NullLogger<AdvisorySync>.Instance).RunSourceAsync(source, CancellationToken.None);

    private static string Cve(string id, string product, string bounds, bool joined = false, string status = "Analyzed", string modified = "2026-12-01T10:00:00.000") => $$$"""
        {"cve":{"id":"{{{id}}}","published":"2026-11-02T03:04:05.000","lastModified":"{{{modified}}}","vulnStatus":"{{{status}}}",
        "descriptions":[{"lang":"en","value":"Synthetic problem."}],"metrics":{"cvssMetricV31":[{"type":"Primary","cvssData":{"baseScore":8.1,"vectorString":"CVSS:3.1/AV:N"}}]},
        "configurations":[{"operator":"{{{(joined ? "AND" : "OR")}}}","nodes":[{"operator":"OR","cpeMatch":[{"vulnerable":true,"criteria":"cpe:2.3:a:{{{product}}}:*:*:*:*:*:*:*:*",{{{bounds}}}}]},
        {"operator":"OR","cpeMatch":[{"vulnerable":false,"criteria":"cpe:2.3:o:lab:os:-:*:*:*:*:*:*:*"}]}]}]}}
        """;

    private static string Cvrf(string cve, string runtimeFix, string revised) => $$$"""
        {"DocumentTracking":{"CurrentReleaseDate":"{{{revised}}}"},
         "ProductTree":{"FullProductName":[{"ProductID":"1","Value":"Lab Runtime","CPE":"cpe:2.3:a:lab:runtime:{{{runtimeFix}}}:*:*:*:*:*:*:*"},
                                           {"ProductID":"2","Value":"Nobody's product","CPE":"cpe:2.3:a:lab:unfollowed:1.0:*:*:*:*:*:*:*"}]},
         "Vulnerability":[
          {"CVE":"{{{cve}}}","Title":{"Value":"Lab Elevation of Privilege"},"ProductStatuses":[{"Type":3,"ProductID":["1"]}],
           "Threats":[{"Type":3,"Description":{"Value":"Critical"}}],"CVSSScoreSets":[{"BaseScore":9.1,"Vector":"CVSS:3.1/AV:N"}],
           "Remediations":[{"Type":2,"FixedBuild":"{{{runtimeFix}}}","ProductID":["1"]}],"RevisionHistory":[{"Number":"1.0","Date":"{{{revised}}}"}]},
          {"CVE":"CVE-2099-7999","ProductStatuses":[{"Type":3,"ProductID":["2"]}],"RevisionHistory":[{"Number":"1.0","Date":"{{{revised}}}"}]}]}
        """;

    private static JsonObject Item(string name, string version, string? cpe, string? purl = null)
    {
        var c = new JsonObject { ["type"] = "application", ["bom-ref"] = $"{name}@{version}", ["name"] = name, ["version"] = version };
        if (cpe is not null)
        {
            c["cpe"] = cpe;
        }

        if (purl is not null)
        {
            c["purl"] = purl;
        }

        return c;
    }

    private async Task<(Guid Tenant, HttpClient Client, Guid Release)> ReleaseAsync(params JsonObject[] components)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" })).Content.ReadFromJsonAsync<Created>())!;
        var release = (await (await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")), Encoding.UTF8, "application/json")))
            .Content.ReadFromJsonAsync<Created>())!;
        var sbom = new JsonObject
        {
            ["bomFormat"] = "CycloneDX",
            ["specVersion"] = "1.6",
            ["version"] = 1,
            ["serialNumber"] = $"urn:uuid:{Guid.NewGuid()}",
            ["metadata"] = new JsonObject { ["component"] = new JsonObject { ["type"] = "application", ["bom-ref"] = "app", ["name"] = "lab-app", ["version"] = "1.4.0" } },
            ["components"] = new JsonArray([.. components]),
        };
        var imported = await client.PostAsync(U($"/api/v1/releases/{release.Id}/sbom-imports"),
            new StringContent(sbom.ToJsonString(), Encoding.UTF8, "application/vnd.cyclonedx+json"));
        Assert.Equal(HttpStatusCode.Accepted, imported.StatusCode);
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(20, CancellationToken.None);
        return (tenant, client, release.Id);
    }

    private async Task CorrelateAsync()
    {
        await factory.Services.GetRequiredService<AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(100, CancellationToken.None);
    }

    private static async Task<MatchDto[]> MatchesAsync(HttpClient client, Guid release, string state = "matched,candidate,confirmed,dismissed,resolved") =>
        (await client.GetFromJsonAsync<MatchPage>(U($"/api/v1/advisory-matches?releaseId={release}&state={state}")))!.Items;

    private async Task<T> DbAsync<T>(Func<AftoryDbContext, Task<T>> read)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<AftoryDbContext>());
    }

    private async Task SqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Nvd_is_read_year_by_year_then_by_changes_and_products_without_a_package_url_are_matched_by_cpe()
    {
        var year = DateTimeOffset.UtcNow.Year;
        var (tenant, client, release) = await ReleaseAsync(
            Item("Lab Server 2030", "2030", "cpe:2.3:o:lab:server_2030:10.0.500.19:*:*:*:*:*:*:*"),
            Item("lab-engine", "4.0.1", "cpe:2.3:a:lab:engine:4.0.1:*:*:*:*:*:*:*"),
            Item("Scanned.Package", "1.0.0", "cpe:2.3:a:lab:engine:4.0.1:*:*:*:*:*:*:*", "pkg:nuget/Scanned.Package@1.0.0"), // a guessed CPE: the package is what counts
            Item("plain", "1.0", null));
        var feeds = new FakeVendorFeeds();
        var server = Cve("CVE-2099-7001", "lab:server_2030", "\"versionEndExcluding\":\"10.0.500.20\"");
        feeds.Nvd($"{year - 1}", false, server, Cve("CVE-2099-7002", "lab:unfollowed", "\"versionEndExcluding\":\"9\""), """{"cve":{"id":"broken"}}""");
        feeds.Nvd($"{year}", false, Cve("CVE-2099-7003", "lab:engine", "\"versionEndIncluding\":\"4.0.5\"", joined: true));
        feeds.Nvd("modified", false, Cve("CVE-2099-7004", "lab:engine", "\"versionStartExcluding\":\"4.0.1\",\"versionEndExcluding\":\"5\""));

        // One year per run, then the changes; the runs before the last are partial, so the next one follows at once.
        var first = await RunAsync("nvd", feeds);
        Assert.Equal((AdvisorySyncOutcome.Partial, 3, 1, 1), (first.Outcome, first.Listed, first.New, first.Rejected));
        Assert.Equal(AdvisorySyncOutcome.Partial, (await RunAsync("nvd", feeds)).Outcome);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 1), ((await RunAsync("nvd", feeds)) is var third ? third.Outcome : default, third.New));
        await CorrelateAsync();

        var matches = await MatchesAsync(client, release);
        Assert.Equal(2, matches.Length);
        Assert.Contains(matches, m => m is { State: "matched", Reason: "in_range", ComponentName: "Lab Server 2030", Advisory: { Identifier: "NVD-CVE-2099-7001", Severity: "high", SourceId: "nvd" } });
        Assert.Contains(matches, m => m is { State: "candidate", Reason: "platform_condition", ComponentKey: "cpe:2.3:a:lab:engine:4.0.1:*:*:*:*:*:*:*", Advisory.Identifier: "NVD-CVE-2099-7003" });
        // The Finding Registry gets the CVE and the component by name and version: there is no package URL to give.
        var findings = (await client.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{release}/findings")))!.Items;
        Assert.Equal(new Finding("CVE-2099-7001", AdvisoryCorrelator.Scanner, new Component("Lab Server 2030", "2030", null)), Assert.Single(findings));
        var status = (await client.GetFromJsonAsync<Monitoring>(U("/api/v1/advisory-monitoring")))!;
        Assert.Equal(new Coverage(4, 1, 2, 0, 1), status.Coverage);
        Assert.Equal(["lab:engine", "lab:gateway", "lab:runtime", "lab:server_2030"], status.Products);
        Assert.Contains(status.Sources, s => s is { Id: "nvd", Kind: "nvd_feed", Records: >= 3 });

        // Nothing changed: only the checksum is read.
        var quiet = await RunAsync("nvd", feeds);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 0), (quiet.Outcome, quiet.Listed));
        Assert.Equal(1, feeds.Count("/nvd/nvdcve-2.0-modified.json.gz"));

        // An outage or a file that does not match its checksum stores nothing and is tried again from the same place.
        var fixedNow = Cve("CVE-2099-7001", "lab:server_2030", "\"versionEndExcluding\":\"10.0.500.19\"", modified: "2026-12-05T10:00:00.000");
        feeds.Nvd("modified", wrongChecksum: true, fixedNow);
        var wrong = await RunAsync("nvd", feeds);
        Assert.Equal((AdvisorySyncOutcome.Failed, 0), (wrong.Outcome, wrong.Revised));
        Assert.Contains("checksum", wrong.Error, StringComparison.Ordinal);
        feeds.Nvd("modified", false, fixedNow);
        feeds.Next("/nvd/nvdcve-2.0-modified.json.gz", () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(AdvisorySyncOutcome.Failed, (await RunAsync("nvd", feeds)).Outcome);
        Assert.Equal(1, (await RunAsync("nvd", feeds)).Revised);
        // NVD corrected the range: the match is resolved, not deleted.
        await CorrelateAsync();
        Assert.Single(await MatchesAsync(client, release, "resolved"), m => m.Advisory.Identifier == "NVD-CVE-2099-7001");

        // After a pause longer than the "modified" file covers, or with another list of products, the years are read again.
        await SqlAsync("UPDATE aftory.advisory_sources SET last_success_at = now() - interval '9 days' WHERE id = 'nvd'");
        Assert.Equal(AdvisorySyncOutcome.Partial, (await RunAsync("nvd", feeds)).Outcome);
        Assert.Equal(2, feeds.Count($"/nvd/nvdcve-2.0-{year - 1}.json.gz"));
        await RunAsync("nvd", feeds);
        await RunAsync("nvd", feeds);
        var more = await RunAsync("nvd", feeds, Options(VendorSourcesFactory.Products + ",lab:unfollowed"));
        Assert.Equal((AdvisorySyncOutcome.Partial, 1), (more.Outcome, more.New));

        // What was read from the SBOM is this organisation's and cannot be rewritten.
        Assert.Equal(2, await DbCountAsync($"SELECT count(*) FROM aftory.sbom_platform_components WHERE tenant_id = '{tenant}'"));
        foreach (var sql in new[] { "DELETE FROM aftory.sbom_platform_components", "UPDATE aftory.sbom_platform_reads SET components = 0", "TRUNCATE aftory.sbom_platform_reads" })
        {
            Assert.Contains("rejected", (await Assert.ThrowsAsync<PostgresException>(() => SqlAsync(sql))).MessageText, StringComparison.Ordinal);
        }
    }

    private async Task<long> DbCountAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Msrc_reads_changed_months_only_and_one_cve_from_two_sources_is_one_match()
    {
        var (_, client, release) = await ReleaseAsync(Item("lab-runtime", "8.0.8", "cpe:2.3:a:lab:runtime:*:*:*:*:*:*:*:*"));
        var feeds = new FakeVendorFeeds();
        var t0 = DateTimeOffset.UtcNow.AddDays(-10);
        const string cve = "CVE-2099-7101";
        // NVD first: only with a condition, so a person would have to look.
        feeds.Nvd($"{DateTimeOffset.UtcNow.Year}", false, Cve(cve, "lab:runtime", "\"versionEndExcluding\":\"8.0.10\"", joined: true));
        var nvd = new AdvisoryOptions { AllowedHosts = FakeVendorFeeds.Host, Products = "lab:runtime", Nvd = true, NvdBaseUrl = $"https://{FakeVendorFeeds.Host}/nvd", NvdFromYear = DateTimeOffset.UtcNow.Year };
        Assert.Equal(1, (await RunAsync("nvd", feeds, nvd)).New);
        await CorrelateAsync();
        Assert.Equal(("candidate", $"NVD-{cve}"), Assert.Single(await MatchesAsync(client, release), m => m.Advisory.Identifier.EndsWith(cve, StringComparison.Ordinal)) is var c ? (c.State, c.Advisory.Identifier) : default);

        // MSRC names the fixed build: decided, so it replaces the candidate, which stays in the history with the reason.
        feeds.Msrc(("2026-Nov", t0, Cvrf("CVE-2099-7102", "8.0.7", "2026-11-11T08:00:00")), ("2026-Dec", t0, Cvrf(cve, "8.0.10", "2026-12-09T08:00:00")));
        var run = await RunAsync("msrc", feeds);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 2), (run.Outcome, run.New));
        Assert.All(feeds.Requests.Where(r => r.RequestUri!.AbsolutePath.StartsWith("/msrc", StringComparison.Ordinal)), r => Assert.Equal("application/json", r.Headers.Accept.ToString()));
        await CorrelateAsync();
        var matches = (await MatchesAsync(client, release)).Where(m => m.Advisory.Identifier.EndsWith(cve, StringComparison.Ordinal)).ToArray();
        Assert.Contains(matches, m => m is { State: "matched", Reason: "in_range", Advisory: { SourceId: "msrc", Severity: "critical" } });
        Assert.Contains(matches, m => m is { State: "resolved", Reason: "other_source", Advisory.SourceId: "nvd" });
        Assert.Equal(cve, Assert.Single((await client.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{release}/findings")))!.Items).VulnerabilityId);

        // Only the month that changed is read again, and an unchanged CVE in it is no new revision.
        feeds.Msrc(("2026-Nov", t0, Cvrf("CVE-2099-7102", "8.0.7", "2026-11-11T08:00:00")), ("2026-Dec", t0.AddDays(1), Cvrf(cve, "8.0.10", "2026-12-09T08:00:00")));
        var again = await RunAsync("msrc", feeds);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 0, 1), (again.Outcome, again.Revised, again.Unchanged));
        Assert.Equal((1, 2), (feeds.Count("/msrc/cvrf/2026-Nov"), feeds.Count("/msrc/cvrf/2026-Dec")));

        // Too many requests: the run waits as long as it is told.
        feeds.Next("/msrc/updates", () => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromHours(2)) } });
        Assert.Equal(AdvisorySyncOutcome.RateLimited, (await RunAsync("msrc", feeds)).Outcome);
        Assert.True((await DbAsync(db => db.AdvisorySources.AsNoTracking().SingleAsync(s => s.Id == "msrc"))).NextAttemptAt > DateTimeOffset.UtcNow.AddMinutes(110));
    }

    private static string Kev(string version, string released, params string[] cves) => new JsonObject
    {
        ["title"] = "CISA Catalog of Known Exploited Vulnerabilities",
        ["catalogVersion"] = version,
        ["dateReleased"] = released,
        ["count"] = cves.Length,
        ["vulnerabilities"] = new JsonArray([.. cves.Select(c => (JsonNode)new JsonObject { ["cveID"] = c, ["dateAdded"] = "2026-11-01", ["dueDate"] = "2027-01-01", ["knownRansomwareCampaignUse"] = "Unknown" })]),
    }.ToJsonString();

    /// <summary>The tests share one database: each starts as an installation that never read the catalogue.</summary>
    private Task ForgetKevAsync() => SqlAsync("UPDATE aftory.advisory_sources SET checkpoint = NULL, last_success_at = NULL WHERE id = 'kev'");

    [Fact]
    public async Task Kev_is_refreshed_for_every_organisation_but_never_over_a_newer_file_of_an_administrator()
    {
        var (_, a, _) = await ReleaseAsync(Item("plain", "1.0", null));
        var (_, b, _) = await ReleaseAsync(Item("plain", "1.0", null));
        async Task<ExploitStatus> StatusAsync(HttpClient c) => (await c.GetFromJsonAsync<ExploitStatus>(U("/api/v1/exploit-data")))!;
        // B's administrator loaded a newer catalogue than the one the source gives first.
        var upload = new ByteArrayContent(Encoding.UTF8.GetBytes(Kev("2026.12.20", "2026-12-20T10:00:00Z", "CVE-2099-0001")));
        upload.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        Assert.Equal(HttpStatusCode.Created, (await b.PostAsync(U("/api/v1/exploit-data/kev?fileName=own.json"), upload)).StatusCode);

        await ForgetKevAsync();
        var feeds = new FakeVendorFeeds();
        feeds.Kev(Kev("2026.12.10", "2026-12-10T10:00:00Z", "CVE-2099-0001", "CVE-2099-0002"), "v1");
        var run = await RunAsync("kev", feeds);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 2, 2), (run.Outcome, run.Listed, run.New));
        var kevA = (await StatusAsync(a)).Kev!;
        Assert.Equal(("2026.12.10", null, "kev.json"), (kevA.Version, kevA.ImportedBy, kevA.FileName));
        Assert.Equal("2026.12.20", (await StatusAsync(b)).Kev!.Version);
        Assert.Equal(2, (await DbAsync(db => db.AdvisorySources.AsNoTracking().SingleAsync(s => s.Id == "kev"))).Records);
        Assert.False((await StatusAsync(a)).KevRefresh!.Failing);
        Assert.True(await DbCountAsync("SELECT count(*) FROM aftory.audit_events WHERE actor_id = 'scheduler:kev'") >= 1);

        // Unchanged: the source answers 304 and nothing is loaded again.
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 0), ((await RunAsync("kev", feeds)) is var same ? same.Outcome : default, same.Listed));
        Assert.Single((await StatusAsync(a)).History);

        // An organisation created later gets the catalogue although the source did not change.
        var (_, late, _) = await ReleaseAsync(Item("plain", "1.0", null));
        Assert.Null((await StatusAsync(late)).Kev);
        await RunAsync("kev", feeds);
        Assert.Equal("2026.12.10", (await StatusAsync(late)).Kev!.Version);
        Assert.Single((await StatusAsync(a)).History);

        // A newer one reaches everybody whose own is older.
        feeds.Kev(Kev("2026.12.22", "2026-12-22T10:00:00Z", "CVE-2099-0001", "CVE-2099-0002", "CVE-2099-0003"), "v2");
        Assert.Equal((3, 1), ((await RunAsync("kev", feeds)) is var newer ? newer.Listed : 0, newer.New));
        Assert.Equal("2026.12.22", (await StatusAsync(b)).Kev!.Version);

        // Broken, empty, undated or older: refused as a whole, the loaded one stays, and the status says so.
        foreach (var (body, tag) in new[] { ("{ broken", "x1"), (Kev("e", "2026-12-23T10:00:00Z"), "x2"), (Kev("old", "2026-12-01T10:00:00Z", "CVE-2099-0009"), "x3"),
                     ("""{"catalogVersion":"u","vulnerabilities":[{"cveID":"CVE-2099-0009","dateAdded":"2026-11-01"}]}""", "x4") })
        {
            feeds.Kev(body, tag);
            Assert.Equal(AdvisorySyncOutcome.Failed, (await RunAsync("kev", feeds)).Outcome);
        }

        var after = await StatusAsync(a);
        Assert.Equal(("2026.12.22", true), (after.Kev!.Version, after.KevRefresh!.Failing));
    }

    [Fact]
    public async Task Requests_name_public_files_only_and_only_allowed_hosts_are_asked()
    {
        var (tenant, _, release) = await ReleaseAsync(Item("Very private runtime", "8.0.8", "cpe:2.3:a:lab:gateway:8.0.8:*:*:*:*:*:*:*"));
        var feeds = new FakeVendorFeeds();
        feeds.Nvd($"{DateTimeOffset.UtcNow.Year}", false, Cve("CVE-2099-7201", "lab:gateway", "\"versionEndExcluding\":\"8.0.10\""));
        feeds.Msrc(("2026-Oct", DateTimeOffset.UtcNow.AddDays(-1), Cvrf("CVE-2099-7202", "8.0.10", "2026-10-09T08:00:00").Replace("lab:runtime", "lab:gateway", StringComparison.Ordinal)));
        feeds.Kev(Kev("p", "2020-01-01T10:00:00Z", "CVE-2099-0001"), "p");
        var options = new AdvisoryOptions
        {
            AllowedHosts = FakeVendorFeeds.Host,
            Products = "lab:gateway,lab:private",
            Nvd = true,
            Msrc = true,
            Kev = true,
            NvdFromYear = DateTimeOffset.UtcNow.Year,
            NvdBaseUrl = $"https://{FakeVendorFeeds.Host}/nvd",
            MsrcBaseUrl = $"https://{FakeVendorFeeds.Host}/msrc",
            KevUrl = $"https://{FakeVendorFeeds.Host}/kev.json",
        };
        await ForgetKevAsync();
        foreach (var source in new[] { "nvd", "msrc", "kev" })
        {
            Assert.NotEqual(AdvisorySyncOutcome.Failed, (await RunAsync(source, feeds, options)).Outcome);
        }

        Assert.NotEmpty(feeds.Requests);
        Assert.All(feeds.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.Null(r.Content);
            Assert.Matches(@"^https://vendor\.feed\.test/(nvd/nvdcve-2\.0-(\d{4}|modified)\.(meta|json\.gz)|msrc/updates|msrc/cvrf/\d{4}-[A-Z][a-z]{2}|kev\.json)$", r.RequestUri!.ToString());
            foreach (var secret in new[] { tenant.ToString(), release.ToString(), "runtime", "gateway", "private", "CVE-20", "aftory", "@" })
            {
                Assert.DoesNotContain(secret, $"{r.RequestUri} {r.Headers}", StringComparison.OrdinalIgnoreCase);
            }
        });

        var asked = feeds.Requests.Count;
        foreach (var source in new[] { "nvd", "msrc", "kev" })
        {
            var blocked = await RunAsync(source, feeds, Options(hosts: "osv-vulnerabilities.storage.googleapis.com"));
            Assert.Equal(AdvisorySyncOutcome.Failed, blocked.Outcome);
            Assert.Contains("Advisories:AllowedHosts", blocked.Error, StringComparison.Ordinal);
        }

        Assert.Equal(asked, feeds.Requests.Count);
    }
}
