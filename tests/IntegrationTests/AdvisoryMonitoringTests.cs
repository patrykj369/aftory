// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-090 acceptance (docs/64 §6, docs/68 §7): T-VI-01 a new advisory against yesterday's SBOM, T-VI-02 revisions,
/// aliases, withdrawal, replay and review, T-VI-03 outages, rate limits, bad payloads, restarts and two workers, T-VI-07
/// nothing about an organisation leaves and matches stay inside their organisation. Real OSV records from
/// lab/fixtures/osv and synthetic ones; no network.
/// </summary>
public class AdvisoryMonitoringTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Release(Guid Id);
    private sealed record Product(Guid Id);
    private sealed record AdvisoryDto(string Identifier, string[] Aliases, string Severity, double? CvssScore, string? Url, DateTimeOffset? WithdrawnAt, int Revision);
    private sealed record ReleaseRef(Guid Id, string ExternalId);
    private sealed record MatchDto(Guid Id, string State, string Reason, string ComponentKey, string ComponentName, string? ComponentVersion, int AdvisoryRevision,
        AdvisoryDto Advisory, ReleaseRef Release, string? ReviewNote);
    private sealed record PageInfo(int Total, string? NextCursor);
    private sealed record MatchPage(MatchDto[] Items, PageInfo Page);
    private sealed record EventDto(string State, string Reason, int AdvisoryRevision, Guid? Actor, string? Note);
    private sealed record RevisionDto(int Revision, string DocumentSha256, string SourceId, DateTimeOffset? WithdrawnAt);
    private sealed record MatchDetail(MatchDto Match, EventDto[] Events, RevisionDto[] Revisions);
    private sealed record SourceDto(string Id, string Health, int Records, DateTimeOffset? LastSuccessAt);
    private sealed record Coverage(int Releases, int ReleasesWithSbom, int Components, int Compared, int ListOnly, int NotMonitored);
    private sealed record Monitoring(SourceDto[] Sources, Dictionary<string, int> Counts, Coverage Coverage);
    private sealed record Component(string Name, string Version, string? Purl);
    private sealed record Finding(string VulnerabilityId, string[] Aliases, string Severity, string Scanner, Component Component, DateTimeOffset? NotReportedSince);
    private sealed record FindingPage(Finding[] Items);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string id) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "osv", $"{id}.json"));

    private AdvisorySync Sync(AdvisoryOptions options, FakeOsvFeed? feed = null) =>
        new(factory.Services.GetRequiredService<IServiceScopeFactory>(), options, new AdvisoryTransport(feed ?? new FakeOsvFeed()), factory.Services.GetRequiredService<IClock>(),
            NullLogger<AdvisorySync>.Instance);

    /// <summary>Puts the files in a fresh mirror directory and runs the mirror source once.</summary>
    private async Task<AdvisorySyncRun> MirrorAsync(params (string Name, string Json)[] files)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"aftory-mirror-{Guid.NewGuid():N}")).FullName;
        foreach (var (name, json) in files)
        {
            await File.WriteAllTextAsync(Path.Combine(dir, name), json);
        }

        return await Sync(new AdvisoryOptions { MirrorPath = dir }).RunSourceAsync("mirror", CancellationToken.None);
    }

    /// <summary>A synthetic OSV record for one NuGet package.</summary>
    private static string Osv(string id, DateTimeOffset modified, string package, string events, string severity = "MODERATE", string aliases = "[]",
        DateTimeOffset? withdrawn = null, string versions = "[]")
    {
        var o = new JsonObject
        {
            ["id"] = id,
            ["modified"] = modified.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture),
            ["aliases"] = JsonNode.Parse(aliases),
            ["summary"] = $"Synthetic advisory for {package}",
            ["affected"] = new JsonArray(new JsonObject
            {
                ["package"] = new JsonObject { ["ecosystem"] = "NuGet", ["name"] = package },
                ["ranges"] = new JsonArray(new JsonObject { ["type"] = "ECOSYSTEM", ["events"] = JsonNode.Parse(events) }),
                ["versions"] = JsonNode.Parse(versions),
            }),
            ["database_specific"] = new JsonObject { ["severity"] = severity },
        };
        if (withdrawn is { } w)
        {
            o["withdrawn"] = w.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        }

        return o.ToJsonString();
    }

    private static string Sbom(params JsonObject[] components) => new JsonObject
    {
        ["bomFormat"] = "CycloneDX",
        ["specVersion"] = "1.6",
        ["version"] = 1,
        ["serialNumber"] = $"urn:uuid:{Guid.NewGuid()}",
        ["metadata"] = new JsonObject { ["component"] = new JsonObject { ["type"] = "application", ["bom-ref"] = "app", ["name"] = "lab-app", ["version"] = "1.4.0" } },
        ["components"] = new JsonArray([.. components]),
    }.ToJsonString();

    private static JsonObject Library(string name, string? version, bool purl = true, params JsonObject[] nested)
    {
        var c = new JsonObject { ["type"] = "library", ["bom-ref"] = $"{name}@{version}", ["name"] = name };
        if (version is not null)
        {
            c["version"] = version;
        }

        if (purl)
        {
            c["purl"] = version is null ? $"pkg:nuget/{name}" : $"pkg:nuget/{name}@{version}";
        }

        if (nested.Length > 0)
        {
            c["components"] = new JsonArray([.. nested]);
        }

        return c;
    }

    private async Task<(Guid Tenant, HttpClient Client, Guid Release)> ReleaseAsync(string sbom)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" })).Content.ReadFromJsonAsync<Product>())!;
        var release = (await (await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")), Encoding.UTF8, "application/json")))
            .Content.ReadFromJsonAsync<Release>())!;
        var imported = await client.PostAsync(U($"/api/v1/releases/{release.Id}/sbom-imports"), new StringContent(sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"));
        Assert.Equal(HttpStatusCode.Accepted, imported.StatusCode);
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(20, CancellationToken.None);
        return (tenant, client, release.Id);
    }

    /// <summary>What the worker does every minute: queue correlations that are due, then run the jobs (correlation, then the findings import).</summary>
    private async Task CorrelateAsync()
    {
        await factory.Services.GetRequiredService<AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(100, CancellationToken.None);
    }

    private static async Task<MatchDto[]> MatchesAsync(HttpClient client, Guid release, string state = "matched,candidate,confirmed,dismissed,resolved") =>
        (await client.GetFromJsonAsync<MatchPage>(U($"/api/v1/advisory-matches?releaseId={release}&state={state}")))!.Items;

    private static async Task<Finding[]> AdvisoryFindingsAsync(HttpClient client, Guid release) =>
        [.. (await client.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{release}/findings")))!.Items.Where(f => f.Scanner == AdvisoryCorrelator.Scanner)];

    /// <summary>The checkpoint's time; jsonb rewrites the spacing of what was stored, so the text is not compared.</summary>
    private static string? Checkpoint(string? json) => json is null ? null : JsonNode.Parse(json)!["modified"]!.GetValue<string>();

    private async Task<long> CountAsync(string sql, Guid tenant)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("t", tenant);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task T_VI_01_a_new_advisory_matches_yesterdays_sbom_including_transitive_packages_and_changes_no_assessment()
    {
        // Yesterday: the release and its SBOM. Newtonsoft.Json is direct, System.Text.Json comes in through another library.
        var (tenant, client, release) = await ReleaseAsync(Sbom(
            Library("Newtonsoft.Json", "12.0.3"),
            Library("Contoso.Http", "2.0.0", true, Library("System.Text.Json", "8.0.3")),
            Library("Serilog", "3.1.1"),
            Library("vendored-aes", "1.0", purl: false)));
        await CorrelateAsync();
        Assert.Empty(await MatchesAsync(client, release));
        var assessments = await CountAsync("SELECT count(*) FROM aftory.assessments WHERE tenant_id = @t", tenant);
        var evaluations = await CountAsync("SELECT count(*) FROM aftory.node_evaluations WHERE tenant_id = @t", tenant);

        // Today: the advisories arrive (real OSV records: Newtonsoft.Json and the .NET System.Text.Json advisory).
        var run = await MirrorAsync(("GHSA-5crp-9r3c-p9vr.json", Fixture("GHSA-5crp-9r3c-p9vr")), ("GHSA-hh2w-p6rv-4g7w.json", Fixture("GHSA-hh2w-p6rv-4g7w")));
        Assert.Equal(AdvisorySyncOutcome.Succeeded, run.Outcome);
        await CorrelateAsync();

        var matches = await MatchesAsync(client, release);
        Assert.Equal(2, matches.Length);
        // 12.0.3 is in the advisory's own version list as well as in its range; the list is checked first.
        Assert.Contains(matches, m => m.ComponentKey == "pkg:nuget/Newtonsoft.Json@12.0.3" && m.State == "matched" && m.Reason == "version_listed"
            && m.Advisory.Identifier == "GHSA-5crp-9r3c-p9vr" && m.Advisory.Aliases.Contains("CVE-2024-21907") && m.Advisory.Severity == "high");
        Assert.Contains(matches, m => m.ComponentKey == "pkg:nuget/System.Text.Json@8.0.3" && m.State == "matched" && m.Reason == "version_listed");
        Assert.DoesNotContain(matches, m => m.ComponentName is "Serilog" or "Contoso.Http");

        // Passed to the Finding Registry under the CVE the scanners use, with the advisory id as alias; nothing else changed.
        var findings = await AdvisoryFindingsAsync(client, release);
        Assert.Equal(["CVE-2024-21907", "CVE-2024-30105"], findings.Select(f => f.VulnerabilityId).Order().ToArray());
        Assert.Contains(findings, f => f.VulnerabilityId == "CVE-2024-21907" && f.Aliases.Contains("GHSA-5crp-9r3c-p9vr") && f.Severity == "high");
        Assert.Equal(assessments, await CountAsync("SELECT count(*) FROM aftory.assessments WHERE tenant_id = @t", tenant));
        Assert.Equal(evaluations, await CountAsync("SELECT count(*) FROM aftory.node_evaluations WHERE tenant_id = @t", tenant));

        var status = (await client.GetFromJsonAsync<Monitoring>(U("/api/v1/advisory-monitoring")))!;
        Assert.Contains(status.Sources, s => s.Id == "mirror" && s.Health == "ok" && s.Records >= 2);
        Assert.Equal(2, status.Counts["matched"]);
        Assert.Equal(new Coverage(1, 1, 5, 4, 0, 1), status.Coverage);

        // Correlating again finds nothing new: no second import of the same findings.
        var imports = await CountAsync("SELECT count(*) FROM aftory.finding_imports WHERE tenant_id = @t", tenant);
        await factory.InTenantAsync(tenant, async sp =>
        {
            await sp.GetRequiredService<AdvisoryMonitoring>().RequestFullAsync(CancellationToken.None);
            return 0;
        });
        await CorrelateAsync();
        Assert.Equal(imports, await CountAsync("SELECT count(*) FROM aftory.finding_imports WHERE tenant_id = @t", tenant));
    }

    [Fact]
    public async Task T_VI_02_revisions_aliases_withdrawal_and_replay_keep_history_and_undecidable_versions_wait_for_a_person()
    {
        var lib = $"Synthetic.Lib{Guid.NewGuid():N}"[..30];
        var odd = $"Synthetic.Odd{Guid.NewGuid():N}"[..30];
        var (_, client, release) = await ReleaseAsync(Sbom(Library(lib, "2.0.0"), Library(odd, "nightly-build")));
        var id = $"OSV-2026-{Random.Shared.Next(100000, 999999)}";
        var t0 = DateTimeOffset.UtcNow.AddDays(-2);

        // Revision 1 does not reach 2.0.0.
        await MirrorAsync(("a.json", Osv(id, t0, lib, """[{"introduced":"1.0.0"},{"fixed":"1.5.0"}]""")));
        await CorrelateAsync();
        Assert.Empty(await MatchesAsync(client, release));

        // Revision 2 widens the range, gets a CVE alias and becomes critical: a match, and a finding.
        var rev2 = Osv(id, t0.AddHours(1), lib, """[{"introduced":"1.0.0"},{"fixed":"2.1.0"}]""", "CRITICAL", """["CVE-2026-424242"]""");
        await MirrorAsync(("a.json", rev2));
        await CorrelateAsync();
        var match = Assert.Single(await MatchesAsync(client, release));
        Assert.Equal(("matched", "in_range", 2, "critical"), (match.State, match.Reason, match.AdvisoryRevision, match.Advisory.Severity));
        var finding = Assert.Single(await AdvisoryFindingsAsync(client, release));
        Assert.Equal(("CVE-2026-424242", "critical"), (finding.VulnerabilityId, finding.Severity));
        Assert.Contains(id, finding.Aliases);

        // Replay after a restart: the same bytes again are no new revision, no new event, no second finding.
        var replay = await MirrorAsync(("a.json", rev2));
        Assert.Equal((0, 0, 1), (replay.New, replay.Revised, replay.Unchanged));
        await CorrelateAsync();
        var detail = (await client.GetFromJsonAsync<MatchDetail>(U($"/api/v1/advisory-matches/{match.Id}")))!;
        Assert.Single(detail.Events);
        Assert.Equal([2, 1], detail.Revisions.Select(r => r.Revision).ToArray());
        Assert.Single(await AdvisoryFindingsAsync(client, release));
        // The original of each revision is kept as received.
        var original = await client.GetStringAsync(U($"/api/v1/advisory-matches/{match.Id}/revisions/2"));
        Assert.Equal(rev2, original);

        // A version the rules cannot order is a candidate for a person, not "not affected".
        await MirrorAsync(("a.json", rev2), ("b.json", Osv($"{id}-B", t0, odd, """[{"introduced":"0"},{"fixed":"9.0.0"}]""")));
        await CorrelateAsync();
        var candidate = Assert.Single(await MatchesAsync(client, release, "candidate"));
        Assert.Equal(("version_unparsed", "nightly-build"), (candidate.Reason, candidate.ComponentVersion));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(U($"/api/v1/advisory-matches/{candidate.Id}/review"),
            new { decision = "confirm", note = "", advisoryRevision = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(U($"/api/v1/advisory-matches/{candidate.Id}/review"),
            new { decision = "confirm", note = "Nightly is built from main, which has the bug.", advisoryRevision = 7 })).StatusCode);
        var confirmed = await client.PostAsJsonAsync(U($"/api/v1/advisory-matches/{candidate.Id}/review"),
            new { decision = "confirm", note = "Nightly is built from main, which has the bug.", advisoryRevision = 1 });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(20, CancellationToken.None);
        Assert.Equal(2, (await AdvisoryFindingsAsync(client, release)).Length);
        // The decision holds while the advisory stays as it was.
        await MirrorAsync(("a.json", rev2), ("b.json", Osv($"{id}-B", t0, odd, """[{"introduced":"0"},{"fixed":"9.0.0"}]""")));
        await CorrelateAsync();
        Assert.Single(await MatchesAsync(client, release, "confirmed"));

        // A new revision of that advisory reopens the decision.
        await MirrorAsync(("a.json", rev2), ("b.json", Osv($"{id}-B", t0.AddHours(2), odd, """[{"introduced":"0"},{"fixed":"9.1.0"}]""")));
        await CorrelateAsync();
        var reopened = Assert.Single(await MatchesAsync(client, release, "candidate"));
        var reopenedDetail = (await client.GetFromJsonAsync<MatchDetail>(U($"/api/v1/advisory-matches/{reopened.Id}")))!;
        Assert.Equal(["version_unparsed", "confirmed", "reopened"], reopenedDetail.Events.Select(e => e.Reason).ToArray());
        Assert.NotNull(reopenedDetail.Events[1].Actor);

        // Withdrawal: the match is resolved with its reason, history stays, and the registry gets "not reported since", not "fixed".
        await MirrorAsync(("a.json", Osv(id, t0.AddHours(3), lib, """[{"introduced":"1.0.0"},{"fixed":"2.1.0"}]""", "CRITICAL", """["CVE-2026-424242"]""",
            withdrawn: t0.AddHours(3))));
        await CorrelateAsync();
        var resolved = Assert.Single(await MatchesAsync(client, release, "resolved"));
        Assert.Equal(("withdrawn", match.Id), (resolved.Reason, resolved.Id));
        Assert.Equal(3, (await client.GetFromJsonAsync<MatchDetail>(U($"/api/v1/advisory-matches/{match.Id}")))!.Revisions.Length);
        var gone = Assert.Single(await AdvisoryFindingsAsync(client, release), f => f.VulnerabilityId == "CVE-2026-424242");
        Assert.NotNull(gone.NotReportedSince);
    }

    [Fact]
    public async Task T_VI_03_outages_rate_limits_bad_records_restarts_and_two_workers_lose_nothing_and_never_claim_no_vulnerabilities()
    {
        var feed = new FakeOsvFeed();
        var options = new AdvisoryOptions { AllowedHosts = FakeOsvFeed.Host, OsvBaseUrl = FakeOsvFeed.BaseUrl, OsvEcosystems = "NuGet", MaxRecordsPerRun = 2 };
        var t0 = DateTimeOffset.UtcNow.AddDays(-1);
        feed.Add("OSV-FEED-1", t0, Osv("OSV-FEED-1", t0, "Feed.One", """[{"introduced":"0"}]"""));
        feed.Add("OSV-FEED-2", t0.AddMinutes(1), Osv("OSV-FEED-2", t0.AddMinutes(1), "Feed.Two", """[{"introduced":"0"}]"""));

        // First run: the archive.
        var first = await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 2), (first.Outcome, first.New));
        Assert.Equal(1, feed.Count("/NuGet/all.zip"));

        // Three new records; the source fails half way (503): what was stored stays, the checkpoint does not move.
        var t1 = DateTimeOffset.UtcNow.AddMinutes(-30);
        foreach (var n in new[] { 3, 4, 5 })
        {
            feed.Add($"OSV-FEED-{n}", t1.AddMinutes(n), Osv($"OSV-FEED-{n}", t1.AddMinutes(n), $"Feed.N{n}", """[{"introduced":"0"}]"""));
        }

        feed.Next("/NuGet/OSV-FEED-4.json", () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var failed = await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal((AdvisorySyncOutcome.Failed, 1), (failed.Outcome, failed.New));
        Assert.Equal(Checkpoint(failed.CheckpointBefore), Checkpoint(failed.CheckpointAfter));
        var source = await SourceAsync("osv:NuGet");
        Assert.Equal(1, source.ConsecutiveFailures);
        Assert.True(source.NextAttemptAt > DateTimeOffset.UtcNow);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var monitoring = scope.ServiceProvider.GetRequiredService<AdvisoryMonitoring>();
            Assert.Equal(AdvisorySourceHealth.Degraded, monitoring.HealthOf(source, DateTimeOffset.UtcNow));
            Assert.Equal(AdvisorySourceHealth.Stale, monitoring.HealthOf(source, DateTimeOffset.UtcNow.AddHours(4)));
        }

        // 429 with Retry-After: the next attempt waits at least that long.
        feed.Next("/NuGet/modified_id.csv", () => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromMinutes(20)) } });
        var limited = await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal(AdvisorySyncOutcome.RateLimited, limited.Outcome);
        Assert.True((await SourceAsync("osv:NuGet")).NextAttemptAt >= DateTimeOffset.UtcNow.AddMinutes(19));

        // A new process ("restart") with a broken record in the list: the rest is stored, the bad one is reported, the stored one
        // is not fetched again; the run stops at its record limit and the next one carries on from the same checkpoint.
        feed.Add("OSV-FEED-6", t1.AddMinutes(6), "{ this is not json");
        var partial = await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal(AdvisorySyncOutcome.Partial, partial.Outcome);
        Assert.Equal(Checkpoint(partial.CheckpointBefore), Checkpoint(partial.CheckpointAfter));
        var rest = await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 1), (rest.Outcome, rest.Rejected));
        Assert.NotEqual(Checkpoint(rest.CheckpointBefore), Checkpoint(rest.CheckpointAfter));
        Assert.Equal(1, feed.Count("/NuGet/OSV-FEED-3.json"));
        // The source repairs the record (same modified time): it is fetched again and stored.
        feed.Add("OSV-FEED-6", t1.AddMinutes(6), Osv("OSV-FEED-6", t1.AddMinutes(6), "Feed.N6", """[{"introduced":"0"}]"""));
        Assert.Equal(1, (await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None)).New);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            Assert.Equal(6, await db.Advisories.CountAsync(a => a.Identifier.StartsWith("OSV-FEED-")));
            Assert.Equal(0, (await db.AdvisorySources.SingleAsync(s => s.Id == "osv:NuGet")).ConsecutiveFailures);
        }

        // Nothing new: the list is read, no record is fetched.
        var before = feed.Requests.Count;
        var quiet = await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal((AdvisorySyncOutcome.Succeeded, 0, 0), (quiet.Outcome, quiet.New, quiet.Revised));
        Assert.Equal(before + 1, feed.Requests.Count);

        // A redirect, a host the operator did not allow, an answer over the limit: refused, nothing stored.
        feed.Next("/NuGet/modified_id.csv", () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://169.254.169.254/") } });
        Assert.Contains("redirect", (await Sync(options, feed).RunSourceAsync("osv:NuGet", CancellationToken.None)).Error, StringComparison.Ordinal);
        var requests = feed.Requests.Count;
        var blocked = await Sync(new AdvisoryOptions { AllowedHosts = "other.test", OsvBaseUrl = FakeOsvFeed.BaseUrl, OsvEcosystems = "NuGet" }, feed)
            .RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Contains("Advisories:AllowedHosts", blocked.Error, StringComparison.Ordinal);
        Assert.Equal(requests, feed.Requests.Count);
        var tooBig = await Sync(new AdvisoryOptions { AllowedHosts = FakeOsvFeed.Host, OsvBaseUrl = FakeOsvFeed.BaseUrl, OsvEcosystems = "NuGet", MaxListBytes = 10 }, feed)
            .RunSourceAsync("osv:NuGet", CancellationToken.None);
        Assert.Equal(AdvisorySyncOutcome.Failed, tooBig.Outcome);

        // Two workers: the second finds the sync running and leaves it.
        var hold = new TaskCompletionSource();
        var scopes = factory.Services.GetRequiredService<IServiceScopeFactory>();
        var firstWorker = WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.AdvisorySync, () => hold.Task, CancellationToken.None);
        await Task.Delay(200);
        Assert.False(await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.AdvisorySync, () => Task.CompletedTask, CancellationToken.None));
        hold.SetResult();
        Assert.True(await firstWorker);
    }

    private async Task<AdvisorySource> SourceAsync(string id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().AdvisorySources.AsNoTracking().SingleAsync(s => s.Id == id);
    }

    [Fact]
    public async Task T_VI_03_load_thousands_of_advisories_against_a_tenant_of_releases_stay_within_minutes_and_match_exactly()
    {
        // Pilot-sized organisation: 20 releases, 300 packages each (6,000 components); 3,000 advisories, of which 40 name
        // packages these releases use (20 in range, 20 fixed before the used version). Measured, not only asserted: docs/68 §8.
        const int releases = 20, packages = 300, advisories = 3000;
        var prefix = $"Load{Guid.NewGuid():N}"[..12];
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json"));
        var ids = new List<Guid>();
        for (var r = 0; r < releases; r++)
        {
            var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = $"load-{r}", name = $"Load {r}" })).Content.ReadFromJsonAsync<Product>())!;
            var manifest = JsonNode.Parse(template)!;
            manifest["releaseExternalId"] = $"load-{r}-b1";
            foreach (var artifact in manifest["artifacts"]!.AsArray())
            {
                artifact!["mvid"] = Guid.NewGuid().ToString();
                artifact["digest"] = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray()));
            }

            var release = (await (await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"), new StringContent(manifest.ToJsonString(), Encoding.UTF8, "application/json")))
                .Content.ReadFromJsonAsync<Release>())!;
            var sbom = Sbom([.. Enumerable.Range(0, packages).Select(i => Library($"{prefix}.Pkg{i}", $"1.{r % 5}.0"))]);
            Assert.Equal(HttpStatusCode.Accepted,
                (await client.PostAsync(U($"/api/v1/releases/{release.Id}/sbom-imports"), new StringContent(sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
            ids.Add(release.Id);
        }

        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(releases * 2, CancellationToken.None);
        await CorrelateAsync();

        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"aftory-mirror-{Guid.NewGuid():N}")).FullName;
        var t0 = DateTimeOffset.UtcNow.AddHours(-1);
        await using (var zip = new System.IO.Compression.ZipArchive(File.Create(Path.Combine(dir, "all.zip")), System.IO.Compression.ZipArchiveMode.Create))
        {
            for (var a = 0; a < advisories; a++)
            {
                // a < 20: affected range up to 9.0.0; 20..39: fixed in 1.0.0 (every release uses 1.x.0); the rest: packages nobody uses.
                var package = a < 40 ? $"{prefix}.Pkg{a * 7}" : $"{prefix}.Unused{a}";
                var events = a < 20 ? """[{"introduced":"0"},{"fixed":"9.0.0"}]""" : """[{"introduced":"0"},{"fixed":"1.0.0"}]""";
                await using var entry = zip.CreateEntry($"OSV-LOAD-{a}.json").Open();
                await entry.WriteAsync(Encoding.UTF8.GetBytes(Osv($"OSV-{prefix.ToUpperInvariant()}-{a}", t0, package, events)));
            }
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sync = await Sync(new AdvisoryOptions { MirrorPath = dir, MaxRecordsPerRun = advisories }).RunSourceAsync("mirror", CancellationToken.None);
        var syncTime = watch.Elapsed;
        Assert.Equal(AdvisorySyncOutcome.Succeeded, sync.Outcome);
        Assert.Equal(advisories, sync.New);

        watch.Restart();
        await CorrelateAsync();
        var correlateTime = watch.Elapsed;
        var matches = (await client.GetFromJsonAsync<MatchPage>(U("/api/v1/advisory-matches?state=matched,candidate&limit=500")))!;
        Assert.Equal(20 * releases, matches.Page.Total);
        Assert.All(matches.Items, m => Assert.Equal("in_range", m.Reason));

        // Nothing changed: the next pass compares nothing again.
        watch.Restart();
        await CorrelateAsync();
        var idleTime = watch.Elapsed;
        Assert.Equal(20 * releases, (await client.GetFromJsonAsync<MatchPage>(U("/api/v1/advisory-matches?state=matched,candidate&limit=1")))!.Page.Total);

        Console.WriteLine($"T-VI-03 load: sync {advisories} advisories {syncTime.TotalSeconds:F1} s, correlate {releases}x{packages} {correlateTime.TotalSeconds:F1} s, idle pass {idleTime.TotalSeconds:F1} s");
        // Generous bounds for a shared test machine; the measured values go to docs/68.
        Assert.True(syncTime < TimeSpan.FromMinutes(2), $"sync took {syncTime}");
        Assert.True(correlateTime < TimeSpan.FromMinutes(2), $"correlation took {correlateTime}");
        Assert.True(idleTime < TimeSpan.FromSeconds(30), $"idle pass took {idleTime}");
    }

    [Fact]
    public async Task T_VI_07_requests_carry_nothing_about_an_organisation_and_matches_stay_in_their_organisation()
    {
        var product = $"Private.Product{Guid.NewGuid():N}"[..32];
        var (tenantA, clientA, releaseA) = await ReleaseAsync(Sbom(Library(product, "1.0.0"), Library("Newtonsoft.Json", "12.0.3")));
        var t0 = DateTimeOffset.UtcNow.AddDays(-3);
        var id = $"OSV-PRIV-{Random.Shared.Next(100000, 999999)}";
        // An export of its own ("Private"), so this test does not share a checkpoint with the others; the record names a NuGet package.
        var feed = new FakeOsvFeed();
        feed.Add(id, t0, Osv(id, t0, product, """[{"introduced":"0"},{"fixed":"2.0.0"}]"""));
        var options = new AdvisoryOptions { AllowedHosts = FakeOsvFeed.Host, OsvBaseUrl = FakeOsvFeed.BaseUrl, OsvEcosystems = "Private" };
        await Sync(options, feed).RunSourceAsync("osv:Private", CancellationToken.None);
        await Sync(options, feed).RunSourceAsync("osv:Private", CancellationToken.None);
        await CorrelateAsync();
        var match = Assert.Single(await MatchesAsync(clientA, releaseA), m => m.Advisory.Identifier == id);

        // Every request was a plain GET of a public file: no body, no query, no product, component, tenant or release in it.
        Assert.NotEmpty(feed.Requests);
        Assert.All(feed.Requests, r =>
        {
            Assert.Equal("GET", r.Method);
            Assert.Null(r.Body);
            Assert.Equal("", r.Url.Query);
            Assert.Matches(@"^/Private/(all\.zip|modified_id\.csv|[A-Za-z0-9.-]+\.json)$", r.Url.AbsolutePath);
            foreach (var secret in new[] { tenantA.ToString(), releaseA.ToString(), "lab-app" })
            {
                Assert.DoesNotContain(secret, r.Url.ToString() + r.Headers, StringComparison.OrdinalIgnoreCase);
            }
        });
        Assert.DoesNotContain(feed.Requests, r => r.Url.AbsolutePath.Contains(product, StringComparison.OrdinalIgnoreCase));

        // Another organisation sees nothing of it, cannot read or review it, and its own correlation finds only its own SBOM.
        var adminB = await factory.UserAsync("admin-b");
        var tenantB = await factory.TenantAsync(adminB);
        var clientB = await factory.SessionAsync(adminB);
        Assert.Empty((await clientB.GetFromJsonAsync<MatchPage>(U("/api/v1/advisory-matches?state=matched,candidate,confirmed,dismissed,resolved")))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync(U($"/api/v1/advisory-matches/{match.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync(U($"/api/v1/advisory-matches/{match.Id}/revisions/1"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.PostAsJsonAsync(U($"/api/v1/advisory-matches/{match.Id}/review"),
            new { decision = "dismiss", note = "not ours", advisoryRevision = 1 })).StatusCode);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.advisory_matches WHERE tenant_id = @t", tenantB));

        // A viewer reads but cannot review or ask for a check; history refuses rewriting even from SQL.
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenantA, viewer, Role.Viewer);
        var viewerClient = await factory.SessionAsync(viewer, tenantA);
        Assert.Single((await viewerClient.GetFromJsonAsync<MatchPage>(U($"/api/v1/advisory-matches?releaseId={releaseA}")))!.Items, m => m.Id == match.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.PostAsync(U("/api/v1/advisory-monitoring/check"), null)).StatusCode);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[] { "UPDATE aftory.advisory_match_events SET reason = 'x'", "DELETE FROM aftory.advisory_revisions", "DELETE FROM aftory.advisory_matches" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Contains("rejected", error.MessageText, StringComparison.Ordinal);
        }

        // The review is on record.
        var sm = await factory.UserAsync("sm");
        await factory.AddMemberAsync(tenantA, sm, Role.SecurityManager);
        var smClient = await factory.SessionAsync(sm, tenantA);
        var check = await smClient.PostAsync(U("/api/v1/advisory-monitoring/check"), null);
        Assert.Equal(HttpStatusCode.Accepted, check.StatusCode);
        Assert.Equal(0, check.Content.Headers.ContentLength);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'advisory_correlation.requested'", tenantA));
    }
}
