// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Node engine through the API: validity, invalidation, conflicts and re-evaluation (FR-044–046, T-EV-04/07–09, PSCP-023).</summary>
public class NodeEvidenceTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(Guid EvidenceId, string Validation);
    private sealed record ReleaseRef(Guid Id, string ExternalId, string VersionLabel);
    private sealed record Evidence(Guid NodeId, string State, ReleaseRef? Release, DateTimeOffset? ValidUntil, string[] Reasons, Guid[] InputObservationIds,
        string Algorithm, int PolicyRevision);
    private sealed record Recorded(Guid Id, string State, string Trigger, int PolicyRevision);
    private sealed record AssessmentRef(Guid Id, int Revision, string Outcome);
    private sealed record VulnerabilityState(string VulnerabilityId, string State, string Reason, AssessmentRef? Assessment);
    private sealed record NodeDetail(Evidence Current, VulnerabilityState? Vulnerability, Recorded[] History);
    private sealed record EvidenceList(Evidence[] Items);
    private sealed record AssessmentDto(Guid Id, int Revision);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, Guid Source, HttpClient Collector, Guid Installation, Guid A1, Guid A2,
        Dictionary<string, Guid> Releases);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var releases = new Dictionary<string, Guid>();
        foreach (var r in new[] { "lab-app-b101", "lab-app-b102" })
        {
            releases[r] = (await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
                new StringContent(Fixture("releases", $"{r}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        }

        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = (await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        var a1 = (await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = "a1", nodeType = "server" }),
            HttpStatusCode.Created)).Id;
        var a2 = (await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = "a2", nodeType = "server" }),
            HttpStatusCode.Created)).Id;

        var source = (await Expect<Detail>(await client.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime", "change", "pipeline" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Lab(tenant, client, await factory.SessionAsync(sm), source, collector, installation, a1, a2, releases);
    }

    /// <summary>A lab measurement of <paramref name="build"/> (a1 = b102, b2 = b101) sent as node a1, observed <paramref name="ago"/> before now.</summary>
    private static JsonObject Measurement(string build, string eventId, TimeSpan ago, TimeSpan? startedAgo = null)
    {
        var doc = JsonNode.Parse(Fixture("lab-events", $"{build}.json"))!.AsObject();
        var now = DateTimeOffset.UtcNow;
        doc["eventId"] = eventId;
        doc["installationExternalId"] = "lab-cust-a-prod";
        doc["nodeExternalId"] = "a1";
        doc["observedAt"] = At(now - ago);
        doc["processStartedAt"] = At(now - (startedAgo ?? ago + TimeSpan.FromMinutes(5)));
        return doc;
    }

    private static JsonObject Change(string type, string eventId, TimeSpan ago) => new()
    {
        ["schemaVersion"] = 1,
        ["eventId"] = eventId,
        ["kind"] = "change",
        ["installationExternalId"] = "lab-cust-a-prod",
        ["nodeExternalId"] = "a1",
        ["observedAt"] = At(DateTimeOffset.UtcNow - ago),
        ["change"] = new JsonObject { ["type"] = type },
    };

    private static async Task SendAsync(Lab lab, JsonObject evt) =>
        Assert.Equal("accepted", (await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted)).Validation);

    private static async Task<NodeDetail> NodeAsync(HttpClient client, Guid node, string? vulnerability = Ghsa) =>
        await Expect<NodeDetail>(await client.GetAsync(U($"/api/v1/nodes/{node}/evidence-state{(vulnerability is null ? "" : $"?vulnerabilityId={vulnerability}")}")));

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    /// <summary>b101 is affected by the GHSA, approved by the Security Manager (FR-031).</summary>
    private async Task<AssessmentDto> AffectedB101Async(Lab lab, string outcome = "affected", int ifMatch = 0)
    {
        if (ifMatch == 0)
        {
            var doc = JsonNode.Parse(Fixture("findings", "findings-import-b101.json"))!.AsObject();
            Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"/api/v1/releases/{lab.Releases["lab-app-b101"]}/finding-imports"),
                new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
            await DrainAsync();
        }

        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{lab.Releases["lab-app-b101"]}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome, reason = "The vulnerable Newtonsoft.Json version is loaded and the API is reachable.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{ifMatch}\""));
        var assessment = await Expect<AssessmentDto>(await lab.Security.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{assessment.Id}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{assessment.Revision}\""));
        return await Expect<AssessmentDto>(await lab.Security.SendAsync(approve));
    }

    [Fact]
    public async Task A_rollback_after_a_verified_measurement_reopens_it_and_a_new_measurement_of_a_vulnerable_release_is_affected()
    {
        // T-EV-08
        var lab = await LabAsync();
        var assessment = await AffectedB101Async(lab);

        await SendAsync(lab, Measurement("a1", "m-1", TimeSpan.FromMinutes(30)));
        await DrainAsync();
        var fixedBuild = await NodeAsync(lab.Security, lab.A1);
        await SendAsync(lab, Change("rollback", "rollback-1", TimeSpan.FromMinutes(20)));
        await DrainAsync();
        var rolledBack = await NodeAsync(lab.Security, lab.A1);
        await SendAsync(lab, Measurement("b2", "m-2", TimeSpan.FromMinutes(10), startedAgo: TimeSpan.FromMinutes(15)));
        await DrainAsync();
        var vulnerable = await NodeAsync(lab.Security, lab.A1);

        Assert.Equal(("verified_observation", "lab-app-b102"), (fixedBuild.Current.State, fixedBuild.Current.Release!.ExternalId));
        Assert.Equal(("unknown", "no_approved_assessment"), (fixedBuild.Vulnerability!.State, fixedBuild.Vulnerability.Reason));
        Assert.Equal(("invalidated", "pending"), (rolledBack.Current.State, rolledBack.Vulnerability!.State));
        Assert.Equal(["change_after_observation"], rolledBack.Current.Reasons);
        Assert.Equal(2, rolledBack.Current.InputObservationIds.Length);
        Assert.Equal(("verified_observation", "lab-app-b101", "affected"), (vulnerable.Current.State, vulnerable.Current.Release!.ExternalId, vulnerable.Vulnerability!.State));
        Assert.Equal((assessment.Id, "affected"), (vulnerable.Vulnerability.Assessment!.Id, vulnerable.Vulnerability.Assessment.Outcome));
        // Every change of result is recorded with what triggered it (FR-045); creating the node and source recorded the gap first.
        Assert.Equal(["verified_observation", "invalidated", "verified_observation"],
            vulnerable.History.Where(h => h.Trigger == "evidence.received").Reverse().Select(h => h.State));
        Assert.Equal("missing", vulnerable.History[^1].State);
    }

    [Fact]
    public async Task An_expired_observation_is_stale_on_read_even_before_any_worker_runs()
    {
        // T-EV-07
        var lab = await LabAsync();
        await SendAsync(lab, Measurement("a1", "m-1", TimeSpan.FromHours(2)));
        await DrainAsync();
        var before = await NodeAsync(lab.Admin, lab.A1, null);

        var revise = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy"))
        {
            Content = JsonContent.Create(new
            {
                runtimeValidityHours = 1,
                futureToleranceSeconds = 300,
                conflictWindowMinutes = 60,
                runtimeMethods = new[] { "application-runtime-manifest-v1" },
            }),
        };
        revise.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        await Expect<JsonObject>(await lab.Admin.SendAsync(revise));
        var beforeWorker = await NodeAsync(lab.Admin, lab.A1, null);
        await DrainAsync();
        var afterWorker = await NodeAsync(lab.Admin, lab.A1, null);

        Assert.Equal("verified_observation", before.Current.State);
        Assert.Equal(("stale", 1), (beforeWorker.Current.State, beforeWorker.Current.PolicyRevision));
        Assert.Equal("verified_observation", beforeWorker.History[0].State); // nothing recorded yet, the read still says stale
        Assert.Equal(("stale", "policy.changed"), (afterWorker.History[0].State, afterWorker.History[0].Trigger));
    }

    [Fact]
    public async Task Contradicting_measurements_of_one_running_process_are_a_conflict()
    {
        // T-EV-04
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        var started = TimeSpan.FromHours(3);

        await SendAsync(lab, Measurement("a1", "m-1", TimeSpan.FromMinutes(20), started));
        await SendAsync(lab, Measurement("b2", "m-2", TimeSpan.FromMinutes(10), started));
        var conflict = await NodeAsync(lab.Admin, lab.A1);

        Assert.Equal(("conflict", "conflict"), (conflict.Current.State, conflict.Vulnerability!.State));
        Assert.Null(conflict.Current.Release);
        Assert.Equal(2, conflict.Current.InputObservationIds.Length);
    }

    [Fact]
    public async Task Losing_trust_in_the_source_or_revising_the_assessment_re_evaluates_dependent_results()
    {
        // T-EV-09
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        await SendAsync(lab, Measurement("b2", "m-1", TimeSpan.FromMinutes(10)));
        await DrainAsync();
        var affected = await NodeAsync(lab.Security, lab.A1);

        await AffectedB101Async(lab, "unknown", ifMatch: 1);
        var revised = await NodeAsync(lab.Security, lab.A1);
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/suspend"), new { reason = "Collector host compromised" }));
        var untrusted = await NodeAsync(lab.Security, lab.A1);
        await DrainAsync();
        var recorded = await NodeAsync(lab.Security, lab.A1);

        Assert.Equal("affected", affected.Vulnerability!.State);
        Assert.Equal(("unknown", "assessment_unknown", 2), (revised.Vulnerability!.State, revised.Vulnerability.Reason, revised.Vulnerability.Assessment!.Revision));
        Assert.Equal("missing", untrusted.Current.State);
        Assert.Contains("untrusted_observations_ignored", untrusted.Current.Reasons);
        Assert.Equal(("missing", "source.trust_changed"), (recorded.History[0].State, recorded.History[0].Trigger));
    }

    [Fact]
    public async Task The_installation_lists_every_node_including_gaps_and_other_tenants_see_nothing()
    {
        var lab = await LabAsync();
        await SendAsync(lab, Measurement("a1", "m-1", TimeSpan.FromMinutes(10)));

        var list = await Expect<EvidenceList>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/node-evidence")));
        var stranger = await factory.UserAsync("stranger");
        await factory.TenantAsync(stranger);
        var other = await factory.SessionAsync(stranger);
        var crossNode = await other.GetAsync(U($"/api/v1/nodes/{lab.A1}/evidence-state"));
        var crossInstallation = await other.GetAsync(U($"/api/v1/installations/{lab.Installation}/node-evidence"));
        var unknownVulnerability = await lab.Admin.GetAsync(U($"/api/v1/nodes/{lab.A1}/evidence-state?vulnerabilityId=CVE-2099-0001"));

        Assert.Equal("verified_observation", list.Items.Single(i => i.NodeId == lab.A1).State);
        Assert.Equal(("missing", "no_runtime_observation"), (list.Items.Single(i => i.NodeId == lab.A2).State, list.Items.Single(i => i.NodeId == lab.A2).Reasons[0]));
        Assert.All(list.Items, i => Assert.Equal("node-engine-v1", i.Algorithm));
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (crossNode.StatusCode, crossInstallation.StatusCode));
        Assert.Equal(HttpStatusCode.BadRequest, unknownVulnerability.StatusCode);
    }

    [Fact]
    public async Task Recorded_evaluations_cannot_be_changed()
    {
        var lab = await LabAsync();
        await SendAsync(lab, Measurement("a1", "m-1", TimeSpan.FromMinutes(10)));
        await DrainAsync();
        Assert.True(await InDbAsync(db => db.NodeEvaluations.IgnoreQueryFilters().AnyAsync(e => e.TenantId == lab.Tenant)));

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE aftory.node_evaluations SET state = 'verified_observation'",
            "DELETE FROM aftory.node_evaluations",
            "TRUNCATE aftory.node_evaluations",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    private async Task<T> InDbAsync<T>(Func<AftoryDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AftoryDbContext>());
    }
}
