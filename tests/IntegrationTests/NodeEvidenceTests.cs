// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Node engine through the API: validity, invalidation, conflicts and re-evaluation (FR-044–046, T-EV-04/07–09, PSCP-023), and
/// the installation aggregate with its gaps (FR-033, FR-050, T-EV-05/06, PSCP-024).
/// </summary>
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
    private sealed record Declared(Guid NodeId, ReleaseRef? Release, string? Version, string? InstalledOn, Guid? DeclaredBy, string Comparison, string[] AffectedBy);
    private sealed record DeclaredList(Declared[] Items);
    private sealed record DeclaredAnswer(Declared? Declaration);
    private sealed record EvidenceList(Evidence[] Items);
    private sealed record AssessmentDto(Guid Id, int Revision);
    private sealed record Topology(string State, string[] MissingNodeExternalIds);
    private sealed record NodeExposure(Guid NodeId, string ExternalId, string EvidenceState, ReleaseRef? Release, string State, string Reason,
        AssessmentRef? Assessment, DateTimeOffset? ValidUntil, Guid[] InputObservationIds);
    private sealed record Gap(Guid Id, Guid InstallationId, string InstallationExternalId, Guid? NodeId, string? NodeExternalId, string Reason,
        string Resolution, ReleaseRef? Release);
    private sealed record InstallationExposure(Guid InstallationId, string VulnerabilityId, string State, string Reason, DateTimeOffset? ValidUntil,
        Topology Topology, NodeExposure[] Nodes, Gap[] Gaps, Guid[] InputObservationIds, string Algorithm);
    private sealed record GapList(string VulnerabilityId, int Installations, bool Truncated, Gap[] Items);
    private sealed record NamedRef(Guid Id, string Name);
    private sealed record ExposureRow(Guid InstallationId, string InstallationExternalId, NamedRef Customer, NamedRef Product, string State, string Reason,
        DateTimeOffset? ValidUntil, int NodesInScope, int Gaps, string TopologyState, Guid[] InputObservationIds);
    private sealed record PageInfo(int Total, string? NextCursor);
    private sealed record ExposurePage(string VulnerabilityId, int Scope, bool Truncated, Dictionary<string, int> Totals, ExposureRow[] Items, PageInfo Page,
        string Algorithm, int PolicyRevision, ExposurePart Concerned, ExposurePart Others);
    private sealed record ExposurePart(int Scope, Dictionary<string, int> Totals, NamedRef[] Products);
    private sealed record RecognitionDto(string Status, string? ReleaseExternalId, string Quality, string[] Reasons);
    private sealed record ObservationDto(Guid Id, string EventId, string Kind, Guid? NodeId, string Validation, RecognitionDto? Recognition);
    private sealed record SourceDto(Guid Id, string Name, string Type, string Status);
    private sealed record EvidenceDetail(ObservationDto Observation, SourceDto Source);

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
    private static JsonObject Measurement(string build, string eventId, TimeSpan ago, TimeSpan? startedAgo = null, string node = "a1")
    {
        var doc = JsonNode.Parse(Fixture("lab-events", $"{build}.json"))!.AsObject();
        var now = DateTimeOffset.UtcNow;
        doc["eventId"] = eventId;
        doc["installationExternalId"] = "lab-cust-a-prod";
        doc["nodeExternalId"] = node;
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
    public async Task Reads_answer_from_the_recorded_evaluation_exactly_as_a_fresh_computation_also_when_it_expires()
    {
        // PSCP-065: with every event processed, a read takes the recorded evaluation and judges its validity now.
        var lab = await LabAsync();
        var validity = TimeSpan.FromHours(24);
        await SendAsync(lab, Measurement("a1", "m-1", validity - TimeSpan.FromSeconds(4)));
        var pending = await factory.InTenantAsync(lab.Tenant, async sp =>
        {
            var evaluator = sp.GetRequiredService<NodeEvaluator>();
            var read = await evaluator.CurrentAsync([lab.A1, lab.A2], CancellationToken.None);
            return (read[lab.A1].Result.State, evaluator.ComputedOnLastRead);
        });
        await DrainAsync();

        async Task<(Dictionary<Guid, NodeEvidence> Read, Dictionary<Guid, NodeEvidence> Computed, int ComputedOnRead)> CompareAsync() =>
            await factory.InTenantAsync(lab.Tenant, async sp =>
            {
                var evaluator = sp.GetRequiredService<NodeEvaluator>();
                var read = await evaluator.CurrentAsync([lab.A1, lab.A2], CancellationToken.None);
                var computedOnRead = evaluator.ComputedOnLastRead;
                return (read, await evaluator.ComputeAsync([lab.A1, lab.A2], CancellationToken.None), computedOnRead);
            });

        var fresh = await CompareAsync();
        await Task.Delay(TimeSpan.FromSeconds(5));
        var expired = await CompareAsync();

        // Before the worker ran, the new observation was waiting in the outbox, so the read computed it, and a2 too: adding the nodes changed the installation scope, also still waiting.
        Assert.Equal((NodeEvidenceState.VerifiedObservation, 2), pending);
        foreach (var (snapshot, state) in new[] { (fresh, NodeEvidenceState.VerifiedObservation), (expired, NodeEvidenceState.Stale) })
        {
            Assert.Equal(0, snapshot.ComputedOnRead);
            Assert.Equal(state, snapshot.Read[lab.A1].Result.State);
            Assert.Equal(NodeEvidenceState.Missing, snapshot.Read[lab.A2].Result.State);
            foreach (var node in new[] { lab.A1, lab.A2 })
            {
                var (r, c) = (snapshot.Read[node].Result, snapshot.Computed[node].Result);
                Assert.Equal((c.State, c.ReleaseId, c.ValidUntil), (r.State, r.ReleaseId, r.ValidUntil));
                Assert.Equal(c.Reasons, r.Reasons);
                Assert.Equal(c.Inputs, r.Inputs);
            }
        }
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

    /// <summary>PSCP-163, FR-043: a version typed by a person is shown next to the evidence and never counts as it.</summary>
    [Fact]
    public async Task A_declared_version_hints_at_vulnerabilities_but_changes_no_state_exposure_or_gap()
    {
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        async Task<(string Evidence, string Exposure)> StateAsync()
        {
            await DrainAsync();
            var evidence = (await NodeAsync(lab.Admin, lab.A2)).Current;
            var exposure = await Expect<InstallationExposure>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/exposure?vulnerabilityId={Ghsa}")));
            return (evidence.State, $"{exposure.State}/{exposure.Reason}/{string.Join(',', exposure.Nodes.Select(n => $"{n.ExternalId}={n.State}"))}/{string.Join(',', exposure.Gaps.Select(g => g.Id))}");
        }

        async Task<Declared> DeclareAsync(Guid node, object body) =>
            (await Expect<DeclaredAnswer>(await lab.Admin.PutAsJsonAsync(U($"/api/v1/nodes/{node}/declared-version"), body))).Declaration!;

        var before = await StateAsync();
        var vulnerable = await DeclareAsync(lab.A2, new { releaseId = lab.Releases["lab-app-b101"], installedOn = "2026-03-01" });
        var afterVulnerable = await StateAsync();
        var other = await DeclareAsync(lab.A2, new { releaseId = lab.Releases["lab-app-b102"] });
        var afterOther = await StateAsync();

        Assert.Equal("missing", before.Evidence);
        Assert.Equal("lab-app-b101", vulnerable.Release!.ExternalId);
        Assert.Equal("2026-03-01", vulnerable.InstalledOn);
        Assert.Equal([Ghsa], vulnerable.AffectedBy);
        Assert.Equal("not_measured", vulnerable.Comparison);
        Assert.Empty(other.AffectedBy);
        Assert.Null(other.InstalledOn);
        Assert.Equal(before, afterVulnerable);
        Assert.Equal(before, afterOther);

        // a1 measurably runs b102: the same, another and a version in words are told apart, and the measurement stands.
        await SendAsync(lab, Measurement("a1", "declared-1", TimeSpan.FromMinutes(10)));
        await DrainAsync();
        Assert.Equal("same", (await DeclareAsync(lab.A1, new { releaseId = lab.Releases["lab-app-b102"] })).Comparison);
        Assert.Equal("different", (await DeclareAsync(lab.A1, new { releaseId = lab.Releases["lab-app-b101"] })).Comparison);
        Assert.Equal("not_comparable", (await DeclareAsync(lab.A1, new { version = "1.4 from the old installer" })).Comparison);
        Assert.Equal("lab-app-b102", (await NodeAsync(lab.Admin, lab.A1)).Current.Release!.ExternalId);
        var list = await Expect<DeclaredList>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/declared-versions")));
        Assert.Equal([lab.A1, lab.A2], list.Items.Select(i => i.NodeId));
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

    private static async Task<InstallationExposure> ExposureAsync(HttpClient client, Guid installation) =>
        await Expect<InstallationExposure>(await client.GetAsync(U($"/api/v1/installations/{installation}/exposure?vulnerabilityId={Ghsa}")));

    private static async Task ConfirmScopeAsync(Lab lab, params string[] nodes) =>
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/installations/{lab.Installation}/topology-observations"),
            new { nodeExternalIds = nodes, confirmedAt = At(DateTimeOffset.UtcNow.AddMinutes(-1)), source = "customer-confirmation" }), HttpStatusCode.Created);

    /// <summary>b102 carries the fix for the GHSA, approved without a scanner finding on that release (an advisory is enough).</summary>
    private static async Task FixedB102Async(Lab lab)
    {
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{lab.Releases["lab-app-b102"]}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome = "fixed", reason = "Newtonsoft.Json upgraded to 13.0.1 in this build.", evidenceRefs = new[] { "SEC-2" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Expect<AssessmentDto>(await lab.Security.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Revision}\""));
        await Expect<AssessmentDto>(await lab.Security.SendAsync(approve));
    }

    [Fact]
    public async Task The_fixed_release_on_every_node_of_a_confirmed_scope_makes_the_installation_fixed()
    {
        // T-EV-06
        var lab = await LabAsync();
        await FixedB102Async(lab);
        await SendAsync(lab, Measurement("a1", "m-a1", TimeSpan.FromMinutes(30)));
        await SendAsync(lab, Measurement("a1", "m-a2", TimeSpan.FromMinutes(10), node: "a2"));
        var unconfirmed = await ExposureAsync(lab.Admin, lab.Installation);
        await ConfirmScopeAsync(lab, "a1", "a2");
        var confirmed = await ExposureAsync(lab.Security, lab.Installation);

        Assert.Equal(("partial", "topology_unconfirmed"), (unconfirmed.State, unconfirmed.Reason));
        var scopeGap = Assert.Single(unconfirmed.Gaps);
        Assert.Equal(("topology_unconfirmed", "confirm_topology", (Guid?)null), (scopeGap.Reason, scopeGap.Resolution, scopeGap.NodeId));
        Assert.Null(unconfirmed.ValidUntil);

        Assert.Equal(("fixed", "all_nodes_resolved", "confirmed"), (confirmed.State, confirmed.Reason, confirmed.Topology.State));
        Assert.Empty(confirmed.Gaps);
        Assert.All(confirmed.Nodes, n => Assert.Equal(("fixed", "lab-app-b102", "fixed"), (n.State, n.Release!.ExternalId, n.Assessment!.Outcome)));
        // Valid until the older measurement expires (24 h policy), with both measurements as its inputs.
        Assert.Equal(confirmed.Nodes.Single(n => n.ExternalId == "a1").ValidUntil, confirmed.ValidUntil);
        Assert.Equal(2, confirmed.InputObservationIds.Length);
        Assert.Equal("installation-aggregation-v1", confirmed.Algorithm);
    }

    private sealed record CampaignState(Guid Id, string Status);
    private sealed record ClosureState(string? Result, bool ReviewRequired);
    private sealed record CampaignDetail(CampaignState Campaign, ClosureState Closure);
    private sealed record StatusEvent(string Status, string[] Causes);
    private sealed record StatusHistory(StatusEvent[] Items);
    private sealed record InstallationDto(Guid ProductId);

    [Fact]
    public async Task A_verified_closure_reopens_on_rollback_and_on_lost_source_trust()
    {
        // T-EV-08 and T-EV-09 for campaigns (FR-064): the closure is checked again whenever the evidence behind it changes.
        var lab = await LabAsync();
        await FixedB102Async(lab);
        await SendAsync(lab, Measurement("a1", "m-a1", TimeSpan.FromMinutes(60)));
        await SendAsync(lab, Measurement("a1", "m-a2", TimeSpan.FromMinutes(50), node: "a2"));
        await ConfirmScopeAsync(lab, "a1", "a2");
        await DrainAsync();
        var product = (await Expect<InstallationDto>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}")))).ProductId;
        var campaign = (await Expect<CampaignDetail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created)).Campaign.Id;

        var closed = await Expect<CampaignDetail>(await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"),
            new { reason = "b102 measured on every node of the confirmed scope." }));
        Assert.Equal("verified_closed", closed.Campaign.Status);

        // A rollback after the measurement invalidates it; the campaign cannot stay confirmed.
        await SendAsync(lab, Change("rollback", "rollback-1", TimeSpan.FromMinutes(30)));
        await DrainAsync();
        var reopened = await Expect<CampaignDetail>(await lab.Admin.GetAsync(U($"/api/v1/campaigns/{campaign}")));
        Assert.Equal(("reopened", (string?)null), (reopened.Campaign.Status, reopened.Closure.Result));

        // A new measurement restores the result and the campaign closes again; suspending the source takes the trust away.
        await SendAsync(lab, Measurement("a1", "m-a1-again", TimeSpan.FromMinutes(1), startedAgo: TimeSpan.FromMinutes(20)));
        await DrainAsync();
        Assert.Equal("verified_closed", (await Expect<CampaignDetail>(await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"),
            new { reason = "Measured again after the redeployment." }))).Campaign.Status);
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/suspend"), new { reason = "Collector host compromised." }));
        await DrainAsync();

        var history = await Expect<StatusHistory>(await lab.Admin.GetAsync(U($"/api/v1/campaigns/{campaign}/status-history")));
        Assert.Equal(["reopened", "verified_closed", "reopened", "verified_closed"], history.Items.Select(e => e.Status));
        Assert.All(history.Items.Where(e => e.Status == "reopened"), e => Assert.Contains("installation_not_resolved", e.Causes));
    }

    [Fact]
    public async Task A_vulnerable_node_makes_the_installation_affected_while_every_other_gap_stays_listed()
    {
        // T-EV-05
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        await SendAsync(lab, Measurement("b2", "m-1", TimeSpan.FromMinutes(10)));
        await ConfirmScopeAsync(lab, "a1");
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/installations/{lab.Installation}/nodes"), new { externalId = "a3", nodeType = "server" }),
            HttpStatusCode.Created);

        var exposure = await ExposureAsync(lab.Admin, lab.Installation);
        var gaps = await Expect<GapList>(await lab.Admin.GetAsync(U($"/api/v1/gaps?vulnerabilityId={Ghsa}")));
        var again = await ExposureAsync(lab.Admin, lab.Installation);

        Assert.Equal(("affected", "node_affected"), (exposure.State, exposure.Reason));
        Assert.Equal(("affected", "lab-app-b101"), (exposure.Nodes.Single(n => n.ExternalId == "a1").State,
            exposure.Nodes.Single(n => n.ExternalId == "a1").Release!.ExternalId));
        Assert.Equal(
            [("a2", "runtime_observation_missing"), ("a2", "topology_incomplete"), ("a3", "runtime_observation_missing"), ("a3", "topology_incomplete")],
            exposure.Gaps.Select(g => (g.NodeExternalId, g.Reason)).OrderBy(g => g.NodeExternalId, StringComparer.Ordinal).ThenBy(g => g.Reason, StringComparer.Ordinal));
        // The same gap keeps its id, and the tenant-wide list carries exactly the installation's gaps.
        Assert.Equal(exposure.Gaps.Select(g => g.Id).Order(), again.Gaps.Select(g => g.Id).Order());
        Assert.Equal((1, false), (gaps.Installations, gaps.Truncated));
        Assert.Equal(exposure.Gaps.Select(g => g.Id).Order(), gaps.Items.Select(g => g.Id).Order());
        Assert.All(gaps.Items, g => Assert.Equal("lab-cust-a-prod", g.InstallationExternalId));
    }

    /// <summary>
    /// A drill (PSCP-145, docs/100) says for a supposed vulnerability what the engine says once the same one is real, keeps the
    /// releases nobody can judge, and leaves nothing behind.
    /// </summary>
    [Fact]
    public async Task A_drill_answers_as_the_engine_would_for_a_real_vulnerability_and_stores_nothing()
    {
        var lab = await LabAsync();
        const string sbom = """
            {"bomFormat":"CycloneDX","specVersion":"1.6","version":1,"serialNumber":"urn:uuid:3e671687-395b-41f5-a30f-a58921a69b79",
             "metadata":{"component":{"type":"application","bom-ref":"app","name":"lab-app","version":"1.4.0"}},
             "components":[{"type":"library","bom-ref":"n","name":"Newtonsoft.Json","version":"12.0.3","purl":"pkg:nuget/Newtonsoft.Json@12.0.3"}]}
            """;
        Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"/api/v1/releases/{lab.Releases["lab-app-b101"]}/sbom-imports"),
            new StringContent(sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
        await DrainAsync();
        await SendAsync(lab, Measurement("b2", Guid.NewGuid().ToString(), TimeSpan.FromMinutes(1)));
        await DrainAsync();

        var component = Assert.Single((await Expect<JsonObject>(await lab.Security.GetAsync(U("/api/v1/drill/components?search=newton"))))["items"]!.AsArray())!;
        Assert.Equal(("Newtonsoft.Json", 1), ((string)component["name"]!, (int)component["releases"]!));

        Task<JsonObject> DrillAsync(HttpClient client, string rest = "") => Run(client, $"ecosystem=NuGet&name=newtonsoft.json&allowCustomerContact=true{rest}");
        async Task<JsonObject> Run(HttpClient client, string query) => await Expect<JsonObject>(await client.GetAsync(U($"/api/v1/drill?{query}")));
        var before = await InDbAsync(async db => (await db.Vulnerabilities.IgnoreQueryFilters().CountAsync(), await db.Assessments.IgnoreQueryFilters().CountAsync()));
        var drill = await DrillAsync(lab.Admin, "&fixedIn=13.0.1");
        var releases = drill["releases"]!.AsArray().ToDictionary(r => (string)r!["externalId"]!, r => r!);
        Assert.Equal(["hit", "no_sbom"], releases.Values.Select(r => (string)r["verdict"]!));
        var hit = releases.Values.First();
        Assert.Equal((1, "12.0.3"), ((int)hit["installations"]!, (string)hit["componentVersions"]![0]!));
        var installation = Assert.Single(drill["installations"]!.AsArray())!;
        Assert.Equal(("affected", 1), ((string)installation["state"]!, (int)drill["affectedCustomers"]!));
        Assert.NotEmpty(drill["gaps"]!.AsArray());
        Assert.Equal(before, await InDbAsync(async db => (await db.Vulnerabilities.IgnoreQueryFilters().CountAsync(), await db.Assessments.IgnoreQueryFilters().CountAsync())));

        // The real one, assessed as affected in the same release, gives the same state, reason and number of gaps.
        await AffectedB101Async(lab);
        var real = await ExposureAsync(lab.Admin, lab.Installation);
        Assert.Equal((real.State, real.Reason), ((string)installation["state"]!, (string)installation["reason"]!));
        Assert.Equal(real.Gaps.Select(g => g.Reason).Order(), drill["gaps"]!.AsArray().Select(g => (string)g!["reason"]!).Order());

        // A version already fixed is not affected; the node without evidence keeps the installation open, not safe.
        var older = await DrillAsync(lab.Admin, "&introduced=12.0.4");
        Assert.DoesNotContain(older["releases"]!.AsArray(), r => (string)r!["verdict"]! == "hit");
        Assert.DoesNotContain(older["installations"]!.AsArray(), i => (string)i!["state"]! is "affected" or "not_affected" or "fixed");

        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U("/api/v1/drill?ecosystem=NuGet&name=x&fixedIn=not%20a%20version"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U("/api/v1/drill?ecosystem=Nothing&name=x"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U("/api/v1/drill?ecosystem=NuGet"))).StatusCode);

        var other = await LabAsync();
        Assert.Empty((await Expect<JsonObject>(await other.Admin.GetAsync(U("/api/v1/drill/components"))))["items"]!.AsArray());
        Assert.DoesNotContain((await DrillAsync(other.Admin))["installations"]!.AsArray(), i => (string)i!["state"]! == "affected");
    }

    [Fact]
    public async Task A_node_without_an_approved_assessment_leaves_an_assessment_gap_naming_its_release()
    {
        var lab = await LabAsync();
        await SendAsync(lab, Measurement("a1", "m-a1", TimeSpan.FromMinutes(10)));
        await SendAsync(lab, Measurement("a1", "m-a2", TimeSpan.FromMinutes(10), node: "a2"));
        await ConfirmScopeAsync(lab, "a1", "a2");
        await AffectedB101Async(lab); // makes the GHSA known; b102 itself is not assessed

        var exposure = await ExposureAsync(lab.Admin, lab.Installation);

        Assert.Equal(("unknown", "node_unknown"), (exposure.State, exposure.Reason));
        Assert.Equal(2, exposure.Gaps.Length);
        Assert.All(exposure.Gaps, g => Assert.Equal(("assessment_missing", "approve_assessment", "lab-app-b102"), (g.Reason, g.Resolution, g.Release!.ExternalId)));
    }

    [Fact]
    public async Task Exposure_needs_a_known_vulnerability_and_stays_within_the_tenant()
    {
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        var stranger = await factory.UserAsync("stranger");
        await factory.TenantAsync(stranger);
        var other = await factory.SessionAsync(stranger);

        var unknown = await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/exposure?vulnerabilityId=CVE-2099-0001"));
        var missing = await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/exposure"));
        var gapsWithout = await lab.Admin.GetAsync(U("/api/v1/gaps"));
        var cross = await other.GetAsync(U($"/api/v1/installations/{lab.Installation}/exposure?vulnerabilityId={Ghsa}"));
        var crossGaps = await other.GetAsync(U($"/api/v1/gaps?vulnerabilityId={Ghsa}"));

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (unknown.StatusCode, missing.StatusCode, gapsWithout.StatusCode));
        Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, crossGaps.StatusCode); // the GHSA is not known to the other tenant
    }

    /// <summary>Three installations: lab (a1 vulnerable), a second with one silent node, a third without any node.</summary>
    private async Task<Lab> ThreeInstallationsAsync()
    {
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        await SendAsync(lab, Measurement("b2", "m-1", TimeSpan.FromMinutes(10)));
        var installation = await Expect<JsonObject>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}")));
        foreach (var name in new[] { "lab-cust-a-test", "lab-cust-a-dr" })
        {
            var created = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"), new
            {
                externalId = name,
                customerId = installation["customerId"]!.GetValue<Guid>(),
                productId = installation["productId"]!.GetValue<Guid>(),
                environment = "test",
            }), HttpStatusCode.Created);
            if (name == "lab-cust-a-test")
            {
                await Expect<Created>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/installations/{created.Id}/nodes"), new { externalId = "t1", nodeType = "server" }),
                    HttpStatusCode.Created);
            }
        }

        return lab;
    }

    [Fact]
    public async Task The_impact_list_totals_add_up_to_the_scope_and_filters_page_and_export_agree()
    {
        var lab = await ThreeInstallationsAsync();

        var all = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&limit=2")));
        var next = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&limit=2&cursor={all.Page.NextCursor}")));
        var partial = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&state=partial")));
        var csv = await lab.Admin.GetAsync(U($"/api/v1/exposures/export?vulnerabilityId={Ghsa}&state=partial"));
        var csvText = await csv.Content.ReadAsStringAsync();

        // The scope is three installations; the totals cover every state and add up to it, whatever the page or filter.
        Assert.Equal((3, false), (all.Scope, all.Truncated));
        Assert.Equal(3, all.Totals.Values.Sum());
        Assert.Equal((1, 2), (all.Totals["affected"], all.Totals["partial"]));
        Assert.Equal(all.Totals, partial.Totals);
        // Affected first, then the undecided ones; two per page.
        Assert.Equal(["lab-cust-a-prod", "lab-cust-a-dr"], all.Items.Select(i => i.InstallationExternalId));
        Assert.Equal(("affected", "node_affected"), (all.Items[0].State, all.Items[0].Reason));
        Assert.Equal((3, (string?)null), (next.Page.Total, next.Page.NextCursor));
        Assert.Equal(["lab-cust-a-test"], next.Items.Select(i => i.InstallationExternalId));
        Assert.Equal((2, 2), (partial.Page.Total, partial.Items.Length));
        Assert.All(partial.Items, i => Assert.Equal("partial", i.State));
        Assert.Equal((1, 2), (partial.Items.Single(i => i.InstallationExternalId == "lab-cust-a-test").NodesInScope,
            partial.Items.Single(i => i.InstallationExternalId == "lab-cust-a-test").Gaps));
        // The export carries exactly the filtered rows.
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var lines = csvText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("vulnerability_id,installation_external_id,customer,product", lines[0], StringComparison.Ordinal);
        Assert.Equal(["lab-cust-a-dr", "lab-cust-a-test"], lines.Skip(1).Select(l => l.Split(',')[1]));
        Assert.All(lines.Skip(1), l => Assert.Equal("partial", l.Split(',')[5]));
    }

    private sealed record Use(string State, string Reason, int WatchedDays, DateTimeOffset? SeenAt, Guid? ObservationId);
    private sealed record NodeWithUse(string ExternalId, string State, Use? LibraryUse);
    private sealed record ExposureWithUse(string State, NodeWithUse[] Nodes, Use? LibraryUse, string[] Libraries);
    private sealed record RowWithUse(string InstallationExternalId, string State, Use? LibraryUse);
    private sealed record UseSummary(string[] Libraries, Dictionary<string, int> Totals, int LoadedCustomers, int EnoughDays, string Algorithm);
    private sealed record CampaignRowWithUse(RowWithUse Exposure);
    private sealed record CampaignWithUse(CampaignRowWithUse[] Installations);
    private sealed record PageWithUse(RowWithUse[] Items, PageInfo Page, UseSummary LibraryUse);

    private static async Task<ExposureWithUse> UseAsync(Lab lab) =>
        await Expect<ExposureWithUse>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/exposure?vulnerabilityId={Ghsa}")));

    /// <summary>The vulnerable build with its libraries named, as aftory-emit does since PSCP-166; and what a process of it reports.</summary>
    private static async Task<(string Id, Func<string, TimeSpan, TimeSpan, string, bool, JsonObject> Look)> NamedReleaseAsync(Lab lab)
    {
        const string Id = "lab-app-named";
        var product = (await Expect<JsonObject>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}"))))["productId"]!.GetValue<Guid>();
        var (app, library) = (Guid.NewGuid(), Guid.NewGuid());
        var release = (await Expect<Created>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/products/{product}/releases"), new
        {
            schemaVersion = 1,
            releaseExternalId = Id,
            versionLabel = "1.3.9",
            artifacts = new object[]
            {
                new { name = "LabApp.dll", mvid = app, algorithm = "sha256", digest = new string('1', 64) },
                new { name = "Newtonsoft.Json.dll", mvid = library, algorithm = "sha256", digest = new string('2', 64), components = new[] { "pkg:nuget/Newtonsoft.Json@12.0.3" } },
            },
        }), HttpStatusCode.Created)).Id;
        var findings = JsonNode.Parse(Fixture("findings", "findings-import-b101.json"))!.AsObject();
        findings["releaseExternalId"] = Id;
        findings["importId"] = "named";
        Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"/api/v1/releases/{release}/finding-imports"),
            new StringContent(findings.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        var now = DateTimeOffset.UtcNow;
        return (Id, (eventId, ago, startedAgo, node, loaded) => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            eventId,
            kind = "runtime",
            installationExternalId = "lab-cust-a-prod",
            nodeExternalId = node,
            observedAt = At(now - ago),
            processStartedAt = At(now - startedAgo),
            method = "collector-sdk-in-process-v1",
            artifacts = new object[]
            {
                new { name = "LabApp.dll", mvid = app, algorithm = "sha256", digest = new string('1', 64), diskChangedSinceStartup = false },
                new { name = "Newtonsoft.Json.dll", mvid = library, algorithm = "sha256", digest = new string('2', 64), diskChangedSinceStartup = false, loaded },
            },
        }))!.AsObject());
    }

    [Fact]
    public async Task The_impact_says_where_the_vulnerable_library_was_seen_loaded_and_changes_no_state()
    {
        // T-USE-03, docs/108
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        var before = await UseAsync(lab);
        Assert.Equal(("unknown", "release_unknown"), (before.LibraryUse!.State, before.LibraryUse.Reason));

        var (_, look) = await NamedReleaseAsync(lab);
        await SendAsync(lab, look("early-1", TimeSpan.FromMinutes(20), TimeSpan.FromDays(3), "a1", false));
        await SendAsync(lab, look("early-2", TimeSpan.FromMinutes(20), TimeSpan.FromDays(9), "a2", false));
        await DrainAsync();
        var open = await UseAsync(lab);
        Assert.Equal(["Newtonsoft.Json 12.0.3"], open.Libraries);
        Assert.Equal([("a1", "too_early", 2), ("a2", "not_seen", 8)], open.Nodes.Select(n => (n.ExternalId, n.LibraryUse!.State, n.LibraryUse.WatchedDays)));
        // Nobody confirmed that these are all servers.
        Assert.Equal(("unknown", "servers_not_confirmed"), (open.LibraryUse!.State, open.LibraryUse.Reason));
        await ConfirmScopeAsync(lab, "a1", "a2");
        Assert.Equal("too_early", (await UseAsync(lab)).LibraryUse!.State);

        await SendAsync(lab, look("late-1", TimeSpan.FromMinutes(10), TimeSpan.FromDays(9), "a1", false));
        await DrainAsync();
        var notSeen = await UseAsync(lab);
        Assert.Equal(("not_seen", 8), (notSeen.LibraryUse!.State, notSeen.LibraryUse.WatchedDays));

        // The first request that needs it: from now on it is loaded, whatever a later look says.
        await SendAsync(lab, look("used", TimeSpan.FromMinutes(5), TimeSpan.FromDays(9), "a1", true));
        await SendAsync(lab, look("other-process", TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3), "a1", false));
        await DrainAsync();
        var used = await UseAsync(lab);
        Assert.Equal(("loaded", "seen_loaded"), (used.LibraryUse!.State, used.LibraryUse.Reason));
        var evidence = await Expect<EvidenceDetail>(await lab.Admin.GetAsync(U($"/api/v1/evidence/{used.LibraryUse.ObservationId}")));
        Assert.Equal("used", evidence.Observation.EventId);
        Assert.Equal(notSeen.State, used.State);
        Assert.Equal(notSeen.Nodes.Select(n => n.State), used.Nodes.Select(n => n.State));
    }

    [Fact]
    public async Task The_impact_list_counts_filters_and_exports_the_use_of_the_library()
    {
        var lab = await ThreeInstallationsAsync();
        await DrainAsync();

        var page = await Expect<PageWithUse>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}")));
        Assert.Equal(("loaded", 1, 2, 7), (page.Items[0].LibraryUse!.State, page.LibraryUse.Totals["loaded"], page.LibraryUse.Totals["unknown"], page.LibraryUse.EnoughDays));
        Assert.Equal((1, "library-use-v1", "Newtonsoft.Json 12.0.3"), (page.LibraryUse.LoadedCustomers, page.LibraryUse.Algorithm, Assert.Single(page.LibraryUse.Libraries)));
        var loaded = await Expect<PageWithUse>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&libraryUse=loaded")));
        Assert.Equal("lab-cust-a-prod", Assert.Single(loaded.Items).InstallationExternalId);
        Assert.Equal(page.LibraryUse.Totals, loaded.LibraryUse.Totals);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&libraryUse=used"))).StatusCode);

        var csv = (await (await lab.Admin.GetAsync(U($"/api/v1/exposures/export?vulnerabilityId={Ghsa}&libraryUse=loaded"))).Content.ReadAsStringAsync())
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(",library_use,library_use_reason,library_watched_days,library_seen_at", csv[0], StringComparison.Ordinal);
        Assert.Contains(",loaded,seen_loaded,0,", Assert.Single(csv[1..]), StringComparison.Ordinal);

        // The campaign lists the same answer, the loaded installation first.
        var product = (await Expect<InstallationDto>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}")))).ProductId;
        var campaign = (await Expect<CampaignDetail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created)).Campaign.Id;
        var rows = (await Expect<CampaignWithUse>(await lab.Admin.GetAsync(U($"/api/v1/campaigns/{campaign}")))).Installations;
        Assert.Equal(page.Items.Select(i => (i.InstallationExternalId, i.LibraryUse!.State)), rows.Select(r => (r.Exposure.InstallationExternalId, r.Exposure.LibraryUse!.State)));
    }

    [Fact]
    public async Task An_observation_counts_once_and_only_while_its_source_is_trusted()
    {
        // T-USE-04
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        await SendAsync(lab, Measurement("b2", "m-1", TimeSpan.FromMinutes(10)));
        await DrainAsync();
        Assert.Equal("loaded", (await UseAsync(lab)).Nodes[0].LibraryUse!.State);
        async Task<(int Looks, int Files)> Stored() => await InDbAsync(async db =>
            (await db.ProcessWatches.IgnoreQueryFilters().Where(w => w.TenantId == lab.Tenant).SumAsync(w => w.Looks),
             await db.LoadedFiles.IgnoreQueryFilters().CountAsync(f => f.TenantId == lab.Tenant)));
        var stored = await Stored();
        // The same event again is the same observation.
        await lab.Collector.PostAsync(U("/api/v1/ingest/events"), new StringContent(Measurement("b2", "m-1", TimeSpan.FromMinutes(10)).ToJsonString(), Encoding.UTF8, "application/json"));
        await DrainAsync();
        Assert.Equal(stored, await Stored());

        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/revoke"), new { reason = "The key leaked." }));
        await DrainAsync();
        Assert.NotEqual("loaded", (await UseAsync(lab)).Nodes[0].LibraryUse?.State);
    }

    [Fact]
    public async Task The_impact_list_tells_apart_installations_of_products_with_a_record_of_the_vulnerability_and_hides_none()
    {
        var lab = await ThreeInstallationsAsync();
        var known = await Expect<JsonObject>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}")));
        var product = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "other-app", name = "Other App" }), HttpStatusCode.Created);
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"), new
        {
            externalId = "lab-cust-a-other",
            customerId = known["customerId"]!.GetValue<Guid>(),
            productId = product.Id,
            environment = "test",
        }), HttpStatusCode.Created);

        var all = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}")));
        var concerned = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&concerned=true")));
        var others = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&concerned=false")));

        // Without the filter every installation is listed, and both parts are counted on every page.
        Assert.Equal((4, 4), (all.Scope, all.Items.Length));
        Assert.All([all, concerned, others], p => Assert.Equal((4, 3, 1), (p.Scope, p.Concerned.Scope, p.Others.Scope)));
        Assert.Equal(3, concerned.Items.Length);
        Assert.Equal(3, all.Concerned.Totals.Values.Sum());
        Assert.Equal(known["productId"]!.GetValue<Guid>(), Assert.Single(all.Concerned.Products).Id);
        // Nothing recorded is not "not affected": the other installation keeps the engine's undecided state.
        var other = Assert.Single(others.Items);
        Assert.Equal(("lab-cust-a-other", product.Id), (other.InstallationExternalId, other.Product.Id));
        Assert.DoesNotContain(other.State, new[] { "affected", "fixed", "not_affected" });
    }

    [Fact]
    public async Task The_impact_list_rejects_bad_filters()
    {
        var lab = await ThreeInstallationsAsync();

        var badState = await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&state=done"));
        var badCursor = await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&cursor=nonsense"));
        var noVulnerability = await lab.Admin.GetAsync(U("/api/v1/exposures/export"));
        var none = await Expect<ExposurePage>(await lab.Admin.GetAsync(U($"/api/v1/exposures?vulnerabilityId={Ghsa}&customerId={Guid.NewGuid()}")));

        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest),
            (badState.StatusCode, badCursor.StatusCode, noVulnerability.StatusCode));
        Assert.Equal((0, 0), (none.Scope, none.Totals.Values.Sum()));
    }

    [Fact]
    public async Task Every_input_of_a_result_leads_to_its_observation_and_source_for_every_role_of_the_tenant_only()
    {
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        await SendAsync(lab, Measurement("b2", "m-1", TimeSpan.FromMinutes(10)));
        var viewerUser = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(lab.Tenant, viewerUser, Role.Viewer);
        var viewer = await factory.SessionAsync(viewerUser);
        var exposure = await ExposureAsync(viewer, lab.Installation);
        var input = Assert.Single(exposure.InputObservationIds);

        var detail = await Expect<EvidenceDetail>(await viewer.GetAsync(U($"/api/v1/evidence/{input}")));
        var stranger = await factory.UserAsync("stranger");
        await factory.TenantAsync(stranger);
        var cross = await (await factory.SessionAsync(stranger)).GetAsync(U($"/api/v1/evidence/{input}"));

        Assert.Equal(("m-1", "runtime", lab.A1, "accepted"), (detail.Observation.EventId, detail.Observation.Kind, detail.Observation.NodeId, detail.Observation.Validation));
        Assert.Equal(("recognised", "lab-app-b101", "verified_observation"),
            (detail.Observation.Recognition!.Status, detail.Observation.Recognition.ReleaseExternalId, detail.Observation.Recognition.Quality));
        Assert.Equal((lab.Source, "Lab collector", "active"), (detail.Source.Id, detail.Source.Name, detail.Source.Status));
        Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
    }

    [Fact]
    public async Task Two_workers_evaluating_the_same_node_at_once_record_the_change_once()
    {
        // PSCP-082: the second worker waits for the first one's evaluation and finds nothing new to record.
        var lab = await LabAsync();
        await DrainAsync();
        await SendAsync(lab, Measurement("a1", "m-1", TimeSpan.FromMinutes(5)));
        var before = await InDbAsync(db => db.NodeEvaluations.IgnoreQueryFilters().CountAsync(e => e.NodeId == lab.A1));

        async Task<int> RecordAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(lab.Tenant);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "test", null);
            return await scope.ServiceProvider.GetRequiredService<NodeEvaluator>().RecordAsync([lab.A1], "test", CancellationToken.None);
        }

        var written = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(RecordAsync)));
        var after = await InDbAsync(db => db.NodeEvaluations.IgnoreQueryFilters().CountAsync(e => e.NodeId == lab.A1));

        Assert.Equal(1, written.Sum());
        Assert.Equal(before + 1, after);
    }

    [Fact]
    public async Task Two_workers_draining_one_queue_deliver_every_event_once_and_end_on_the_computed_state()
    {
        // PSCP-082, docs/48 §5: two dispatchers side by side over interleaved events of two nodes.
        var lab = await LabAsync();
        await AffectedB101Async(lab);
        await DrainAsync();
        for (var i = 0; i < 12; i++)
        {
            var build = i % 3 == 2 ? "b2" : "a1";
            var started = TimeSpan.FromMinutes(40 - (i / 3 * 3));
            await SendAsync(lab, Measurement(build, $"m-a1-{i}", TimeSpan.FromMinutes(30 - i), startedAgo: build == "b2" ? started : null));
            await SendAsync(lab, Measurement(build, $"m-a2-{i}", TimeSpan.FromMinutes(30 - i), startedAgo: build == "b2" ? started : null, node: "a2"));
        }

        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        var runner = factory.Services.GetRequiredService<JobRunner>();
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            while (await outbox.DispatchAsync(5, CancellationToken.None) + await runner.RunDueAsync(5, CancellationToken.None) > 0)
            {
            }
        })));
        await DrainAsync();

        var messages = await InDbAsync(db => db.OutboxMessages.IgnoreQueryFilters().Where(m => m.TenantId == lab.Tenant).Select(m => new { m.Status, m.Attempts }).ToListAsync());
        Assert.All(messages, m => Assert.Equal((OutboxStatus.Processed, 1), (m.Status, m.Attempts)));
        foreach (var node in new[] { lab.A1, lab.A2 })
        {
            var history = await InDbAsync(db => db.NodeEvaluations.IgnoreQueryFilters().Where(e => e.NodeId == node).OrderBy(e => e.EvaluatedAt).ThenBy(e => e.Id).ToListAsync());
            // Never the same result twice in a row: every record is a change.
            Assert.All(history.Zip(history.Skip(1)), p => Assert.False(p.First.State == p.Second.State && p.First.ReleaseId == p.Second.ReleaseId
                && p.First.Reasons.SequenceEqual(p.Second.Reasons) && p.First.InputObservationIds.SequenceEqual(p.Second.InputObservationIds)));
            await using var scope = factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(lab.Tenant);
            var computed = (await scope.ServiceProvider.GetRequiredService<NodeEvaluator>().ComputeAsync([node], CancellationToken.None))[node].Result;
            Assert.Equal((computed.State, computed.ReleaseId), (history[^1].State, history[^1].ReleaseId));
            Assert.Equal(computed.Inputs, history[^1].InputObservationIds);
        }
    }

    [Fact]
    public async Task A_periodic_task_runs_in_one_worker_at_a_time()
    {
        var scopes = factory.Services.GetRequiredService<IServiceScopeFactory>();
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var first = WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.FleetSweep, async () =>
        {
            started.SetResult();
            await release.Task;
        }, CancellationToken.None);
        await started.Task;

        var ranWhileHeld = false;
        var second = await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.FleetSweep, () => { ranWhileHeld = true; return Task.CompletedTask; },
            CancellationToken.None);
        var other = await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.Retention, () => Task.CompletedTask, CancellationToken.None);
        release.SetResult();
        Assert.True(await first);
        var afterwards = await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.FleetSweep, () => Task.CompletedTask, CancellationToken.None);

        Assert.False(second);
        Assert.False(ranWhileHeld);
        Assert.True(other);
        Assert.True(afterwards);
    }

    [Fact]
    public async Task An_evaluation_lock_outside_a_transaction_is_refused()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => WorkerLocks.LockNodesAsync(db, [Guid.NewGuid()], CancellationToken.None));
    }

    private async Task<T> InDbAsync<T>(Func<AftoryDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await query(scope.ServiceProvider.GetRequiredService<AftoryDbContext>());
    }
}
