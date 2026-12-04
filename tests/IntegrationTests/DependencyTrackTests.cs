// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Domain.Integrations;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// The Dependency-Track adapter (FR-071, PSCP-040, T-INT-01) against the recorded answers of a real Dependency-Track
/// 4.14.1 in the lab: allow-listed server, secret key, approved mappings only, failures visible and never destructive.
/// </summary>
public class DependencyTrackTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    /// <summary>Project UUIDs of the lab builds in lab/fixtures/dtrack/projects.json.</summary>
    private static readonly Guid B101 = Guid.Parse("4da5b5be-658f-4ffd-92b9-953afa36e549");
    private static readonly Guid B102 = Guid.Parse("7bef3a6f-bcda-4bad-a498-47d0ce37e744");

    private sealed record Created(Guid Id);
    private sealed record Connection(Guid Id, string BaseUrl, string ApiKeyHint, bool Enabled, int SyncIntervalMinutes, string? ServerVersion, string? LastCheckError);
    private sealed record Status(Connection? Connection, string[] AllowedBaseUrls);
    private sealed record Sync(Guid Id, string Outcome, string? Error, int Findings, int Suppressed, int Skipped, Guid? FindingImportId, string? ServerVersion,
        DateTimeOffset? AnalysedAt);
    private sealed record Mapping(Guid Id, Guid ProjectUuid, string ProjectName, string? ProjectVersion, Guid ReleaseId, string ReleaseExternalId, string Status,
        Guid? ApprovedBy, string? RetireReason, DateTimeOffset? LastSyncAt, DateTimeOffset? LastSuccessAt, string? LastError, Sync? LastSync);
    private sealed record ListOf<T>(T[] Items);
    private sealed record Project(Guid Uuid, string Name, string? Version, DateTimeOffset? LastVulnerabilityAnalysis, Guid? MappingId, string? MappingStatus);
    private sealed record ProjectPage(Project[] Items, int Total, int Page);
    private sealed record Queued(Guid JobId);
    private sealed record Component(string Name, string Version, string? Purl);
    private sealed record Finding(string VulnerabilityId, string Severity, string Scanner, Component Component, DateTimeOffset? NotReportedSince);
    private sealed record FindingPage(Finding[] Items);
    private sealed record Problem(string? Code);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Release, Guid OtherRelease, string Key, FakeDependencyTrack.Scenario Server);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.True(status == response.StatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync(bool connect = true)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin, tenant);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        async Task<Guid> ReleaseAsync(string id) => (await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", $"{id}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        var release = await ReleaseAsync("lab-app-b101");
        var other = await ReleaseAsync("lab-app-b102");
        var (key, server) = FakeDependencyTrack.Instance.NewKey();
        if (connect)
        {
            await Expect<Connection>(await client.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"),
                new { baseUrl = FakeDependencyTrack.BaseUrl + "/", apiKey = key }), HttpStatusCode.OK);
        }

        return new Lab(tenant, client, release, other, key, server);
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        while (await runner.RunDueAsync(20, CancellationToken.None) > 0)
        {
        }
    }

    /// <summary>One synchronisation run, as the job runs it (the API queues at most one per mapping and minute).</summary>
    private Task<DependencyTrackSync?> SyncNowAsync(Lab lab, Guid mapping) =>
        factory.InTenantAsync(lab.Tenant, sp => sp.GetRequiredService<DependencyTrackService>().SyncAsync(mapping, CancellationToken.None));

    private static async Task<Mapping> ProposeAsync(HttpClient client, Guid project, Guid release) =>
        await Expect<Mapping>(await client.PostAsJsonAsync(U("/api/v1/integrations/dependency-track/mappings"), new { projectUuid = project, releaseId = release }),
            HttpStatusCode.Created);

    private async Task<Mapping> ApprovedAsync(Lab lab)
    {
        var proposed = await ProposeAsync(lab.Admin, B101, lab.Release);
        await Expect<Mapping>(await lab.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null), HttpStatusCode.OK);
        await DrainAsync();
        return await MappingAsync(lab, proposed.Id);
    }

    private static async Task<Mapping> MappingAsync(Lab lab, Guid id) =>
        (await lab.Admin.GetFromJsonAsync<ListOf<Mapping>>(U("/api/v1/integrations/dependency-track/mappings")))!.Items.Single(m => m.Id == id);

    private static async Task<Finding[]> FindingsAsync(Lab lab) =>
        (await lab.Admin.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{lab.Release}/findings")))!.Items;

    private async Task<long> CountAsync(string sql, Guid tenant)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("t", tenant);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Only_an_allow_listed_server_is_contacted_and_the_key_is_never_shown_again()
    {
        var lab = await LabAsync(connect: false);
        var status = await lab.Admin.GetFromJsonAsync<Status>(U("/api/v1/integrations/dependency-track"));
        Assert.Null(status!.Connection);
        Assert.Equal(FakeDependencyTrack.BaseUrl, status.AllowedBaseUrls[0]);

        // SSRF (docs/06 §5): an address that is not on the operator's list is refused before any request is made.
        foreach (var url in new[] { "http://169.254.169.254/latest/meta-data", "http://127.0.0.1:5432", "http://dtrack.lab.test:8081",
            "https://dtrack.lab.test:8080", "http://user:pw@dtrack.lab.test:8080", "file:///etc/passwd", "dtrack.lab.test" })
        {
            var refused = await lab.Admin.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { baseUrl = url, apiKey = lab.Key });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.DoesNotContain(FakeDependencyTrack.Instance.Requests, r => r.Key == lab.Key);

        // A key the server does not accept is not stored.
        var wrong = await lab.Admin.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"),
            new { baseUrl = FakeDependencyTrack.BaseUrl, apiKey = "odt_not-a-team-key" });
        Assert.Equal(HttpStatusCode.BadGateway, wrong.StatusCode);
        Assert.Equal("unauthorized", (await wrong.Content.ReadFromJsonAsync<Problem>())!.Code);
        Assert.Null((await lab.Admin.GetFromJsonAsync<Status>(U("/api/v1/integrations/dependency-track")))!.Connection);

        var put = await lab.Admin.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { baseUrl = FakeDependencyTrack.BaseUrl, apiKey = lab.Key });
        var connected = await Expect<Connection>(put, HttpStatusCode.OK);
        Assert.Equal("4.14.1", connected.ServerVersion);
        Assert.Equal(lab.Key[^4..], connected.ApiKeyHint);
        var shown = await lab.Admin.GetStringAsync(U("/api/v1/integrations/dependency-track"));
        Assert.DoesNotContain(lab.Key, shown, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(
            $"SELECT count(*) FROM aftory.dependency_track_connections WHERE tenant_id = @t AND api_key_protected LIKE '%{lab.Key}%'", lab.Tenant));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM aftory.audit_events WHERE details::text LIKE '%{lab.Key}%'", lab.Tenant));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'dependency_track.connect_failed'", lab.Tenant));

        // Unknown fields are rejected, and the interval has limits.
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { syncIntervalMinutes = 1 }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { tenantId = Guid.NewGuid() }))
            .StatusCode);
        var paused = await Expect<Connection>(await lab.Admin.PatchAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { enabled = false }),
            HttpStatusCode.OK);
        Assert.False(paused.Enabled);
    }

    [Fact]
    public async Task A_project_is_imported_only_through_an_approved_mapping_and_lands_as_findings()
    {
        var lab = await LabAsync();
        var page = (await lab.Admin.GetFromJsonAsync<ProjectPage>(U("/api/v1/integrations/dependency-track/projects")))!;
        Assert.Equal(3, page.Total);
        Assert.Contains(page.Items, p => p.Uuid == B101 && p.Version == "lab-app-b101" && p.MappingId is null && p.LastVulnerabilityAnalysis is not null);

        var proposed = await ProposeAsync(lab.Admin, B101, lab.Release);
        Assert.Equal("proposed", proposed.Status);
        Assert.Equal("lab-app-b101", proposed.ProjectVersion);
        Assert.Equal("lab-app-b101", proposed.ReleaseExternalId);
        // Proposed is not approved: nothing can be synchronised yet, and no findings exist.
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/sync"), null)).StatusCode);
        await DrainAsync();
        Assert.Empty(await FindingsAsync(lab));
        Assert.Equal("proposed",
            (await lab.Admin.GetFromJsonAsync<ProjectPage>(U("/api/v1/integrations/dependency-track/projects")))!.Items.Single(p => p.Uuid == B101).MappingStatus);

        // One project per release and one release per project.
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U("/api/v1/integrations/dependency-track/mappings"),
            new { projectUuid = B101, releaseId = lab.OtherRelease })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U("/api/v1/integrations/dependency-track/mappings"),
            new { projectUuid = B102, releaseId = lab.Release })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/integrations/dependency-track/mappings"),
            new { projectUuid = Guid.NewGuid(), releaseId = lab.OtherRelease })).StatusCode);

        await Expect<Mapping>(await lab.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null)).StatusCode);
        await DrainAsync();

        var mapping = await MappingAsync(lab, proposed.Id);
        Assert.Equal("approved", mapping.Status);
        Assert.Null(mapping.LastError);
        Assert.NotNull(mapping.LastSuccessAt);
        Assert.Equal("imported", mapping.LastSync!.Outcome);
        Assert.Equal(1, mapping.LastSync.Findings);
        Assert.Equal("4.14.1", mapping.LastSync.ServerVersion);

        // The lab's expected result (lab/EXPECTED.md): b101 carries GHSA-5crp-9r3c-p9vr in Newtonsoft.Json 12.0.3.
        var finding = Assert.Single(await FindingsAsync(lab));
        Assert.Equal("GHSA-5crp-9r3c-p9vr", finding.VulnerabilityId);
        Assert.Equal("high", finding.Severity);
        Assert.Equal(DependencyTrackMapper.ScannerName, finding.Scanner);
        Assert.Equal("pkg:nuget/Newtonsoft.Json@12.0.3", finding.Component.Purl);

        // Nothing changed in Dependency-Track: the run is recorded as unchanged and imports nothing new.
        var again = await SyncNowAsync(lab, proposed.Id);
        Assert.Equal(SyncOutcome.Unchanged, again!.Outcome);
        Assert.Equal(mapping.LastSync.FindingImportId, again.FindingImportId);
        await DrainAsync();
        Assert.Single(await FindingsAsync(lab));

        var syncs = (await lab.Admin.GetFromJsonAsync<ListOf<Sync>>(U($"/api/v1/dependency-track-mappings/{proposed.Id}/syncs")))!.Items;
        Assert.Equal(["unchanged", "imported"], syncs.Select(s => s.Outcome));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'dependency_track.synced'", lab.Tenant));
    }

    [Fact]
    public async Task A_failed_synchronisation_is_recorded_and_shown_and_earlier_findings_stay()
    {
        var lab = await LabAsync();
        var mapping = await ApprovedAsync(lab);
        Assert.Single(await FindingsAsync(lab));

        foreach (var (status, code) in new[] { (HttpStatusCode.Unauthorized, "unauthorized"), (HttpStatusCode.InternalServerError, "server_error"),
            (HttpStatusCode.Forbidden, "forbidden"), (HttpStatusCode.TemporaryRedirect, "redirected") })
        {
            lab.Server.Status = status;
            var failed = await SyncNowAsync(lab, mapping.Id);
            Assert.Equal(SyncOutcome.Failed, failed!.Outcome);
            Assert.Equal(code, failed.Error);
            Assert.Null(failed.FindingImportId);
        }

        // A missing answer never turns into "no longer reported" (FR-071, docs/06 §5).
        await DrainAsync();
        var kept = Assert.Single(await FindingsAsync(lab));
        Assert.Null(kept.NotReportedSince);
        var shown = await MappingAsync(lab, mapping.Id);
        Assert.Equal("redirected", shown.LastError);
        Assert.Equal(mapping.LastSuccessAt, shown.LastSuccessAt);
        Assert.Equal("failed", shown.LastSync!.Outcome);
        Assert.Equal(4, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'dependency_track.sync_failed'", lab.Tenant));

        // Not analysed yet: an empty list would mean nothing, so nothing is imported.
        lab.Server.Status = null;
        lab.Server.Analysed = false;
        var notAnalysed = await SyncNowAsync(lab, mapping.Id);
        Assert.Equal(SyncOutcome.Failed, notAnalysed!.Outcome);
        Assert.Equal("not_analysed", notAnalysed.Error);
        await DrainAsync();
        Assert.Null(Assert.Single(await FindingsAsync(lab)).NotReportedSince);

        // A disabled connection does not contact the server at all.
        await Expect<Connection>(await lab.Admin.PatchAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { enabled = false }), HttpStatusCode.OK);
        var before = FakeDependencyTrack.Instance.Requests.Count(r => r.Key == lab.Key);
        Assert.Equal("disabled", (await SyncNowAsync(lab, mapping.Id))!.Error);
        Assert.Equal(before, FakeDependencyTrack.Instance.Requests.Count(r => r.Key == lab.Key));

        // Recovery: the next good answer is imported again, and the error is cleared.
        await Expect<Connection>(await lab.Admin.PatchAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { enabled = true }), HttpStatusCode.OK);
        lab.Server.Analysed = true;
        Assert.Equal(SyncOutcome.Unchanged, (await SyncNowAsync(lab, mapping.Id))!.Outcome);
        Assert.Null((await MappingAsync(lab, mapping.Id)).LastError);

        // The projects page shows the server's error to the user instead of an empty list.
        lab.Server.Status = HttpStatusCode.ServiceUnavailable;
        var unavailable = await lab.Admin.GetAsync(U("/api/v1/integrations/dependency-track/projects"));
        Assert.Equal(HttpStatusCode.BadGateway, unavailable.StatusCode);
        Assert.Equal("server_error", (await unavailable.Content.ReadFromJsonAsync<Problem>())!.Code);
    }

    [Fact]
    public async Task A_finding_that_disappears_from_Dependency_Track_is_no_longer_reported_never_fixed()
    {
        var lab = await LabAsync();
        var mapping = await ApprovedAsync(lab);

        // Dependency-Track re-analyses and no longer lists the finding.
        lab.Server.AnalysisShiftMs = 60_000;
        lab.Server.Findings["lab-app-b101"] = [];
        var sync = await SyncNowAsync(lab, mapping.Id);
        Assert.Equal(SyncOutcome.Imported, sync!.Outcome);
        Assert.Equal(0, sync.Findings);
        await DrainAsync();

        var finding = Assert.Single(await FindingsAsync(lab));
        Assert.Equal("GHSA-5crp-9r3c-p9vr", finding.VulnerabilityId);
        Assert.NotNull(finding.NotReportedSince);
    }

    [Fact]
    public async Task Suppressed_findings_and_analysis_states_of_Dependency_Track_do_not_become_assessments()
    {
        var lab = await LabAsync();
        var findings = JsonNode.Parse(Fixture("dtrack", "lab-app-b101.findings.json"))!.AsArray();
        findings[0]!["analysis"] = new JsonObject { ["isSuppressed"] = true, ["state"] = "NOT_AFFECTED" };
        var unversioned = findings[0]!.DeepClone();
        unversioned["component"]!.AsObject().Remove("version");
        unversioned["vulnerability"]!["uuid"] = Guid.NewGuid().ToString();
        findings.Add(unversioned);
        lab.Server.Findings["lab-app-b101"] = findings;

        var mapping = await ApprovedAsync(lab);
        Assert.Equal("imported", mapping.LastSync!.Outcome);
        Assert.Equal(1, mapping.LastSync.Findings);
        Assert.Equal(1, mapping.LastSync.Suppressed);
        Assert.Equal(1, mapping.LastSync.Skipped);
        Assert.Single(await FindingsAsync(lab));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.assessments WHERE tenant_id = @t", lab.Tenant));
    }

    [Fact]
    public async Task Roles_decide_who_connects_who_approves_and_who_only_reads()
    {
        var lab = await LabAsync();
        var users = new Dictionary<Role, HttpClient>();
        foreach (var role in new[] { Role.SecurityManager, Role.Operator, Role.Viewer })
        {
            var user = await factory.UserAsync(role.ToString());
            await factory.AddMemberAsync(lab.Tenant, user, role);
            users[role] = await factory.SessionAsync(user, lab.Tenant);
        }

        var connect = new { baseUrl = FakeDependencyTrack.BaseUrl, apiKey = lab.Key };
        Assert.Equal(HttpStatusCode.Forbidden, (await users[Role.SecurityManager].PutAsJsonAsync(U("/api/v1/integrations/dependency-track"), connect)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await users[Role.Operator].PatchAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { enabled = false }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await users[Role.Viewer].GetAsync(U("/api/v1/integrations/dependency-track"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await users[Role.Viewer].GetAsync(U("/api/v1/integrations/dependency-track/mappings"))).StatusCode);

        // An operator may propose but not approve; a Security Manager approves, also a proposal of their own.
        var proposed = await ProposeAsync(users[Role.Operator], B101, lab.Release);
        Assert.Equal(HttpStatusCode.Forbidden, (await users[Role.Operator].PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null)).StatusCode);
        var approved = await Expect<Mapping>(await users[Role.SecurityManager].PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null),
            HttpStatusCode.OK);
        Assert.Equal("approved", approved.Status);
        Assert.NotNull(approved.ApprovedBy);
        await Expect<Queued>(await users[Role.Operator].PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/sync"), null), HttpStatusCode.Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, (await users[Role.Operator].PostAsJsonAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/retire"),
            new { reason = "x" })).StatusCode);

        // Another organisation sees none of it.
        var outsider = await LabAsync(connect: false);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Admin.GetAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/syncs"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null)).StatusCode);
        Assert.Empty((await outsider.Admin.GetFromJsonAsync<ListOf<Mapping>>(U("/api/v1/integrations/dependency-track/mappings")))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Admin.GetAsync(U("/api/v1/integrations/dependency-track/projects"))).StatusCode);
    }

    [Fact]
    public async Task A_retired_mapping_stops_synchronising_keeps_its_findings_and_frees_the_release()
    {
        var lab = await LabAsync();
        var mapping = await ApprovedAsync(lab);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/dependency-track-mappings/{mapping.Id}/retire"),
            new { reason = " " })).StatusCode);
        var retired = await Expect<Mapping>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/dependency-track-mappings/{mapping.Id}/retire"),
            new { reason = "Build replaced" }), HttpStatusCode.OK);
        Assert.Equal("retired", retired.Status);
        Assert.Equal("Build replaced", retired.RetireReason);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{mapping.Id}/sync"), null)).StatusCode);
        Assert.Null(await SyncNowAsync(lab, mapping.Id));
        Assert.Single(await FindingsAsync(lab));

        // The release can be mapped again; history stays append-only.
        await ProposeAsync(lab.Admin, B101, lab.Release);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE aftory.dependency_track_syncs SET outcome = 'imported'",
            "DELETE FROM aftory.dependency_track_syncs",
            "TRUNCATE aftory.dependency_track_syncs",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    [Fact]
    public async Task The_scheduler_queues_approved_mappings_whose_interval_has_passed()
    {
        var lab = await LabAsync();
        var mapping = await ApprovedAsync(lab);
        var scheduler = factory.Services.GetRequiredService<DependencyTrackScheduler>();

        // Just synchronised: not due, so no new run for this mapping.
        await scheduler.EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        Assert.Single((await lab.Admin.GetFromJsonAsync<ListOf<Sync>>(U($"/api/v1/dependency-track-mappings/{mapping.Id}/syncs")))!.Items);

        // Interval passed (moved back in the database): one run, and a second tick before it runs adds nothing.
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("UPDATE aftory.dependency_track_mappings SET last_sync_at = last_sync_at - interval '2 hours' WHERE id = @id",
                connection);
            command.Parameters.AddWithValue("id", mapping.Id);
            await command.ExecuteNonQueryAsync();
        }

        await scheduler.EnqueueDueAsync(CancellationToken.None);
        await scheduler.EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        var syncs = (await lab.Admin.GetFromJsonAsync<ListOf<Sync>>(U($"/api/v1/dependency-track-mappings/{mapping.Id}/syncs")))!.Items;
        Assert.Equal(["unchanged", "imported"], syncs.Select(s => s.Outcome));
    }

    private sealed record SyncHealth(Guid MappingId, string State, DateTimeOffset? LastSyncAt, DateTimeOffset? LastSuccessAt, string? LastError,
        int ConsecutiveFailures, DateTimeOffset? NextAttemptAt);
    private sealed record DtHealth(bool Enabled, SyncHealth[] Mappings);
    private sealed record IntegrationStatus(DtHealth? DependencyTrack);

    private static async Task<SyncHealth> HealthAsync(Lab lab, Guid mapping) =>
        (await Expect<IntegrationStatus>(await lab.Admin.GetAsync(U("/api/v1/integrations/status")), HttpStatusCode.OK)).DependencyTrack!.Mappings
        .Single(m => m.MappingId == mapping);

    /// <summary>
    /// FR-074, test of a source failure: a server that keeps failing is tried again sooner and sooner apart, the status
    /// says so with the last success and the error, a failure only a person can fix waits for the interval, and nothing
    /// that was imported changes or turns fixed meanwhile.
    /// </summary>
    [Fact]
    public async Task A_failing_server_is_retried_with_growing_delays_and_the_status_shows_last_success_and_error()
    {
        var lab = await LabAsync();
        var mapping = await ApprovedAsync(lab);
        var healthy = await HealthAsync(lab, mapping.Id);
        Assert.Equal(("healthy", 0), (healthy.State, healthy.ConsecutiveFailures));
        var lastSuccess = healthy.LastSuccessAt;

        lab.Server.Status = HttpStatusCode.InternalServerError;
        var first = await SyncNowAsync(lab, mapping.Id);
        var retrying = await HealthAsync(lab, mapping.Id);
        Assert.Equal(("retrying", "server_error", 1, lastSuccess), (retrying.State, retrying.LastError, retrying.ConsecutiveFailures, retrying.LastSuccessAt));
        Assert.Equal(first!.FinishedAt.AddMinutes(5), retrying.NextAttemptAt!.Value, TimeSpan.FromSeconds(1));
        var second = await SyncNowAsync(lab, mapping.Id);
        Assert.Equal(second!.FinishedAt.AddMinutes(10), (await HealthAsync(lab, mapping.Id)).NextAttemptAt!.Value, TimeSpan.FromSeconds(1));

        // The scheduler brings a temporary failure back when its retry is due, well before the 60-minute interval.
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("UPDATE aftory.dependency_track_mappings SET retry_at = now() - interval '1 second' WHERE id = @id", connection);
            command.Parameters.AddWithValue("id", mapping.Id);
            await command.ExecuteNonQueryAsync();
        }

        lab.Server.Status = HttpStatusCode.Unauthorized;
        await factory.Services.GetRequiredService<DependencyTrackScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        // A wrong key does not go away by retrying: it waits for the interval and the screen asks for a person.
        var needsAction = await HealthAsync(lab, mapping.Id);
        Assert.Equal(("needs_action", "unauthorized", 3), (needsAction.State, needsAction.LastError, needsAction.ConsecutiveFailures));
        Assert.Equal(needsAction.LastSyncAt!.Value.AddMinutes(60), needsAction.NextAttemptAt!.Value, TimeSpan.FromSeconds(1));

        // Meanwhile what was imported stays as it was: still reported, not "no longer reported", never fixed.
        Assert.Null(Assert.Single(await FindingsAsync(lab)).NotReportedSince);

        // Recovery resets the count.
        lab.Server.Status = null;
        await SyncNowAsync(lab, mapping.Id);
        var recovered = await HealthAsync(lab, mapping.Id);
        Assert.Equal(("healthy", 0, (string?)null), (recovered.State, recovered.ConsecutiveFailures, recovered.LastError));
        Assert.True(recovered.LastSuccessAt > lastSuccess);
    }

    /// <summary>
    /// T-INT-01 against the real lab server: runs only when lab/dtrack.sh is up and AFTORY_LAB_DTRACK_URL and
    /// AFTORY_LAB_DTRACK_KEY name it (lab/README.md). Without them there is nothing to run and the test returns.
    /// </summary>
    [Fact]
    public async Task Live_lab_Dependency_Track_synchronises_the_three_builds_as_expected()
    {
        var key = Environment.GetEnvironmentVariable("AFTORY_LAB_DTRACK_KEY");
        if (FakeDependencyTrack.LiveBaseUrl is not { } live || string.IsNullOrEmpty(key))
        {
            return;
        }

        var lab = await LabAsync(connect: false);
        var connected = await Expect<Connection>(await lab.Admin.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { baseUrl = live, apiKey = key }),
            HttpStatusCode.OK);
        Assert.StartsWith("4.", connected.ServerVersion, StringComparison.Ordinal);
        var b103 = await Expect<Created>(await lab.Admin.PostAsync(U($"/api/v1/products/{(await ProductAsync(lab)).Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b103.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        var projects = (await lab.Admin.GetFromJsonAsync<ProjectPage>(U("/api/v1/integrations/dependency-track/projects")))!.Items;
        var releases = new Dictionary<string, Guid> { ["lab-app-b101"] = lab.Release, ["lab-app-b102"] = lab.OtherRelease, ["lab-app-b103"] = b103.Id };
        var expected = new Dictionary<string, int> { ["lab-app-b101"] = 1, ["lab-app-b102"] = 0, ["lab-app-b103"] = 1 };
        foreach (var (build, release) in releases)
        {
            var project = projects.Single(p => p.Name == "lab-app" && p.Version == build);
            var proposed = await ProposeAsync(lab.Admin, project.Uuid, release);
            await Expect<Mapping>(await lab.Admin.PostAsync(U($"/api/v1/dependency-track-mappings/{proposed.Id}/approve"), null), HttpStatusCode.OK);
        }

        await DrainAsync();
        foreach (var m in (await lab.Admin.GetFromJsonAsync<ListOf<Mapping>>(U("/api/v1/integrations/dependency-track/mappings")))!.Items)
        {
            Assert.Equal("imported", m.LastSync!.Outcome);
            Assert.Equal(expected[m.ReleaseExternalId], m.LastSync.Findings);
            var findings = (await lab.Admin.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{m.ReleaseId}/findings")))!.Items;
            Assert.Equal(expected[m.ReleaseExternalId], findings.Length);
            Assert.All(findings, f => Assert.Equal("GHSA-5crp-9r3c-p9vr", f.VulnerabilityId));
        }
    }

    private static async Task<Created> ProductAsync(Lab lab) =>
        (await lab.Admin.GetFromJsonAsync<ListOf<Created>>(U("/api/v1/products")))!.Items.Single();
}
