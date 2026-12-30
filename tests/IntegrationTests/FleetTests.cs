// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Continuous fleet evaluation through the API (FR-026/028, T-FLEET-02/03, PSCP-047): mixed builds diverge unless the policy
/// allows the rollout, a missing node is never consistency, rollback is recognised, expiry turns fresh into stale without any
/// worker, recorded history stays, and totals keep their denominator per tenant.
/// </summary>
public class FleetTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(string Validation);
    private sealed record ReleaseRef(Guid Id, string ReleaseExternalId, string VersionLabel);
    private sealed record ReleaseCount(ReleaseRef Release, int Nodes);
    private sealed record FleetNode(Guid NodeId, string NodeExternalId, string Freshness, ReleaseRef? Release, string SupportState, string UpdateState);
    private sealed record Change(string NodeExternalId, ReleaseRef From, ReleaseRef To, string Kind, DateTimeOffset At);
    private sealed record Recorded(Guid Id, string Freshness, string Consistency, string Trigger, int NodesInScope, int NodesFresh);
    private sealed record InstallationFleet(string Freshness, string Consistency, string SupportState, string UpdateState, string[] Reasons, int NodesInScope,
        int NodesFresh, ReleaseCount[] Releases, DateTimeOffset? ValidUntil, FleetNode[] Nodes, Change[] Changes, Recorded[] History, string Algorithm,
        int? LifecyclePolicyRevision);
    private sealed record Row(Guid InstallationId, string InstallationExternalId, string Freshness, string Consistency, int NodesInScope, int NodesFresh);
    private sealed record Fleet(int Installations, bool Truncated, Dictionary<string, int> Freshness, Dictionary<string, int> Consistency, Row[] Items,
        DateTimeOffset EvaluatedAt);

    private sealed record Named(Guid Id, string Name);
    private sealed record DashRow(Guid InstallationId, string InstallationExternalId, Named Customer, Named Product, string? Channel, string UpdateState,
        string SupportState, DateTimeOffset? UpdateDeadline, ReleaseRef? RecommendedRelease, string Environment, ReleaseCount[] Releases);
    private sealed record AdoptionRelease(ReleaseRef Release, int Nodes, int Installations, string SupportState, bool Recommended);
    private sealed record Adoption(Named Product, string? Channel, int Installations, int NodesInScope, int NodesKnown, ReleaseRef? RecommendedRelease,
        DateTimeOffset? UpdateDeadline, AdoptionRelease[] Releases);
    private sealed record Dashboard(int Installations, int NodesInScope, int NodesFresh, Dictionary<string, int> UpdateState,
        Dictionary<string, int> SupportState, Adoption[] Adoption, int Backlog, int Matching, DashRow[] Items, string? NextCursor);

    private sealed record SnapshotDto(Guid Id, string Trigger, Guid? ScheduleId, DateTimeOffset? ScheduledFor, int Installations, int NodesInScope,
        int NodesFresh, int NotFresh, int UpdateDue, int UpdateUnknown, string Sha256, DateTimeOffset CreatedAt, DateTimeOffset EvaluatedAt);
    private sealed record SnapshotList(SnapshotDto[] Items);
    private sealed record ScheduleDto(Guid Id, string Name, string Cadence, string TimeOfDay, int? DayOfWeek, bool Active, DateTimeOffset? NextRunAt,
        int Revision, DateTimeOffset? LastReportAt);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Product, Guid B101, Guid B102, Guid Installation, HttpClient Collector);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync(string installationExternalId = "lab-cust-a-prod")
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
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
            new { externalId = installationExternalId, customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        foreach (var node in new[] { "a1", "a2" })
        {
            await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = node, nodeType = "server" }),
                HttpStatusCode.Created);
        }

        var source = (await Expect<Detail>(await client.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Lab(tenant, client, product.Id, releases["lab-app-b101"], releases["lab-app-b102"], installation, collector);
    }

    /// <summary>A lab measurement: fixture a1 is build b102, b2 is build b101.</summary>
    private static async Task SendAsync(Lab lab, string build, string node, string eventId, TimeSpan ago, TimeSpan? startedAgo = null,
        string installation = "lab-cust-a-prod")
    {
        var doc = JsonNode.Parse(Fixture("lab-events", $"{build}.json"))!.AsObject();
        var now = DateTimeOffset.UtcNow;
        doc["eventId"] = eventId;
        doc["installationExternalId"] = installation;
        doc["nodeExternalId"] = node;
        doc["observedAt"] = At(now - ago);
        doc["processStartedAt"] = At(now - (startedAgo ?? ago + TimeSpan.FromMinutes(5)));
        Assert.Equal("accepted", (await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted)).Validation);
    }

    private static async Task<InstallationFleet> FleetAsync(HttpClient client, Guid installation) =>
        await Expect<InstallationFleet>(await client.GetAsync(U($"/api/v1/installations/{installation}/fleet")));

    private static Task<HttpResponseMessage> PolicyAsync(Lab lab, DateTimeOffset? deadline, string ifMatch) =>
        lab.Admin.SendAsync(new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/products/{lab.Product}/lifecycle-policy"))
        {
            Content = JsonContent.Create(new
            {
                channels = new[]
                {
                    new
                    {
                        name = "stable", isDefault = true, releases = new[] { new { releaseId = lab.B101 }, new { releaseId = lab.B102 } },
                        recommendedReleaseId = lab.B102, updateDeadline = deadline,
                    },
                },
            }),
            Headers = { IfMatch = { new EntityTagHeaderValue($"\"{ifMatch}\"") } },
        });

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private sealed record StandingRow(string State, string[] Affected, string[] Undecided, int ToAssess);
    private sealed record StandingTotals(Dictionary<string, int> Installations, Dictionary<string, int> Customers, int Considered, int More);
    private sealed record StandingItem(string InstallationExternalId, StandingRow? Vulnerabilities);
    private sealed record StandingFleet(int Installations, int Matching, StandingTotals? Vulnerabilities, StandingItem[] Items);
    private sealed record StandingOne(StandingRow Vulnerabilities);

    /// <summary>
    /// PSCP-172 (docs/113): the list says which known vulnerabilities affect an installation, without a question per
    /// identifier. It repeats what the exposure decides, so missing or mixed evidence is undecided and never a good word.
    /// </summary>
    [Fact]
    public async Task The_list_says_which_known_vulnerabilities_affect_an_installation_and_never_calls_missing_data_good()
    {
        const string first = "GHSA-5crp-9r3c-p9vr";
        const string second = "CVE-2021-44228";
        var lab = await LabAsync();
        var managerId = await factory.UserAsync("security");
        await factory.AddMemberAsync(lab.Tenant, managerId, Role.SecurityManager);
        var manager = await factory.SessionAsync(managerId, lab.Tenant);
        async Task Assess(Guid release, string vulnerability, string outcome)
        {
            var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release}/assessments/{vulnerability}"))
            {
                Content = JsonContent.Create(new { outcome, reason = $"Lab: {outcome}.", evidenceRefs = new[] { "SEC-1" } }),
            };
            put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
            var draft = await Expect<JsonObject>(await manager.SendAsync(put));
            if (draft["status"]!.GetValue<string>() != "approved")
            {
                var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft["id"]!.GetValue<Guid>()}/approve"));
                approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft["revision"]!.GetValue<int>()}\""));
                await Expect<JsonObject>(await manager.SendAsync(approve));
            }
        }

        async Task<StandingFleet> List(string query = "vulnerabilities=true", HttpClient? by = null) =>
            await Expect<StandingFleet>(await (by ?? lab.Admin).GetAsync(U($"/api/v1/fleet?{query}")));
        async Task<StandingRow> One() => (await Expect<StandingOne>(await lab.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/fleet")))).Vulnerabilities;

        // Asked for only when it is shown.
        var silent = await List("limit=5");
        Assert.Null(silent.Vulnerabilities);
        Assert.Null(Assert.Single(silent.Items).Vulnerabilities);
        // Nothing reported and nothing assessed: none known, and nothing was considered.
        var nothing = await List();
        Assert.Equal((0, 1, "none"), (nothing.Vulnerabilities!.Considered, nothing.Vulnerabilities.Customers["none"], nothing.Items[0].Vulnerabilities!.State));

        // An affected release exists and nobody measured the servers: undecided, never none.
        await Assess(lab.B101, first, "affected");
        await Assess(lab.B102, first, "fixed");
        var unknown = await One();
        Assert.Equal(("undecided", first), (unknown.State, Assert.Single(unknown.Undecided)));
        Assert.Empty(unknown.Affected);

        // One server on the affected build is enough to be affected; the second identifier stays undecided beside it.
        await SendAsync(lab, "b2", "a1", "s-1", TimeSpan.FromMinutes(20));
        await DrainAsync();
        await Assess(lab.B102, second, "affected");
        var affected = await One();
        Assert.Equal(("affected", first, second), (affected.State, Assert.Single(affected.Affected), Assert.Single(affected.Undecided)));
        var page = await List();
        Assert.Equal((2, 0, 1, 0), (page.Vulnerabilities!.Considered, page.Vulnerabilities.More, page.Vulnerabilities.Customers["affected"], page.Vulnerabilities.Customers["undecided"]));
        Assert.Equal(1, page.Vulnerabilities.Installations["affected"]);

        await SameAsOneByOneAsync(lab, [first, second]);

        // The filter narrows the rows and leaves the counts of the whole scope.
        Assert.Equal((1, 1), ((await List("vulnerability=affected")).Matching, (await List("vulnerability=affected")).Items.Length));
        var none = await List("vulnerability=none");
        Assert.Equal((0, 1, 1), (none.Matching, none.Installations, none.Vulnerabilities!.Installations["affected"]));
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U("/api/v1/fleet?vulnerability=safe"))).StatusCode);

        // Both servers on the fixed build, but nobody confirmed that the list of servers is whole: still undecided.
        await SendAsync(lab, "a1", "a1", "s-2", TimeSpan.FromMinutes(5));
        await SendAsync(lab, "a1", "a2", "s-3", TimeSpan.FromMinutes(4));
        await DrainAsync();
        var moved = await One();
        Assert.Equal(("affected", second, first), (moved.State, Assert.Single(moved.Affected), Assert.Single(moved.Undecided)));
        await SameAsOneByOneAsync(lab, [first, second]);

        // Another organisation sees nothing of it, and a member limited to another product neither.
        var other = await LabAsync();
        Assert.Equal(0, (await List(by: other.Admin)).Vulnerabilities!.Considered);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/installations/{lab.Installation}/fleet"))).StatusCode);
        var user = await factory.UserAsync("limited");
        await factory.AddMemberAsync(lab.Tenant, user, Role.Viewer);
        var quiet = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "quiet", name = "Quiet" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.OK, (await lab.Admin.PutAsJsonAsync(U($"/api/v1/tenant/members/{user}/products"), new { productIds = new[] { quiet.Id } })).StatusCode);
        var limited = await List(by: await factory.SessionAsync(user, lab.Tenant));
        Assert.Equal((0, 0), (limited.Installations, limited.Vulnerabilities!.Considered));
    }

    /// <summary>The fast answer for lists gives for each vulnerability the state that a question about it alone gives.</summary>
    private async Task SameAsOneByOneAsync(Lab lab, string[] identifiers)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(lab.Tenant);
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var exposure = scope.ServiceProvider.GetRequiredService<Exposure>();
        // The empty id stands for a vulnerability nobody knows.
        var ids = await db.Vulnerabilities.Where(v => identifiers.Contains(v.Identifier)).Select(v => v.Id).ToListAsync();
        Assert.Equal(identifiers.Length, ids.Count);
        var all = await exposure.StatesAsync([.. ids, Guid.Empty], [lab.Installation], CancellationToken.None);
        Assert.Equal(lab.Installation, Assert.Single(all.Installations).Id);
        foreach (var id in ids.Append(Guid.Empty))
        {
            var one = Assert.Single(await exposure.EvaluateAsync(id, [lab.Installation], CancellationToken.None));
            Assert.Equal(one.Result.State, Assert.Single(all.States[id]));
        }
    }

    [Fact]
    public async Task Mixed_builds_diverge_without_a_policy_are_a_rollout_within_one_and_diverge_again_after_the_deadline()
    {
        var lab = await LabAsync();

        // Nothing observed yet: missing and incomplete, never consistent.
        var empty = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("missing", "incomplete", 2, 0), (empty.Freshness, empty.Consistency, empty.NodesInScope, empty.NodesFresh));

        // Only a1 reports: the installation stays incomplete; a2 is a named gap.
        await SendAsync(lab, "a1", "a1", "f-a1", TimeSpan.FromMinutes(5));
        await DrainAsync();
        var half = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("missing", "incomplete"), (half.Freshness, half.Consistency));
        Assert.Contains("node_missing", half.Reasons);
        Assert.Equal("b102", half.Releases.Single().Release.ReleaseExternalId[^4..]);

        // a2 runs b101: a mix without a policy is an unexpected difference.
        await SendAsync(lab, "b2", "a2", "f-a2", TimeSpan.FromMinutes(4));
        await DrainAsync();
        var mixed = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("fresh", "divergent"), (mixed.Freshness, mixed.Consistency));
        Assert.Contains("mixed_without_policy", mixed.Reasons);
        Assert.Equal(2, mixed.Releases.Length);

        // A policy with b102 as the target and a deadline ahead makes it a rollout in progress.
        await Expect<JsonObject>(await PolicyAsync(lab, DateTimeOffset.UtcNow.AddDays(7), "0"));
        await DrainAsync();
        var rollout = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("rollout", "update_due", (int?)1), (rollout.Consistency, rollout.UpdateState, rollout.LifecyclePolicyRevision));
        Assert.Contains("rollout_within_policy", rollout.Reasons);

        // Without a deadline the same mix is no longer explicit, so it diverges.
        await Expect<JsonObject>(await PolicyAsync(lab, null, "1"));
        await DrainAsync();
        var open = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal("divergent", open.Consistency);
        Assert.Contains("rollout_without_deadline", open.Reasons);

        // The recorded history keeps every step, written by the events (no sweep ran).
        Assert.Equal(["divergent", "rollout", "divergent", "incomplete", "incomplete"],
            open.History.Select(h => h.Consistency).Take(5).ToArray());
        Assert.All(open.History, h => Assert.NotEqual("sweep", h.Trigger));
        Assert.Equal("fleet-v1", open.Algorithm);
    }

    [Fact]
    public async Task A_rollback_is_recognised_from_the_registry_order_and_kept_in_the_history()
    {
        var lab = await LabAsync();
        await SendAsync(lab, "a1", "a1", "r-1", TimeSpan.FromMinutes(30));
        await DrainAsync();
        // a1 restarted on b101 (registered before b102): a rollback, not an update.
        await SendAsync(lab, "b2", "a1", "r-2", TimeSpan.FromMinutes(10), startedAgo: TimeSpan.FromMinutes(15));
        await DrainAsync();
        await SendAsync(lab, "a1", "a1", "r-3", TimeSpan.FromMinutes(2), startedAgo: TimeSpan.FromMinutes(5));
        await DrainAsync();

        var fleet = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(2, fleet.Changes.Length);
        Assert.Equal(("a1", "update", "lab-app-b101", "lab-app-b102"),
            (fleet.Changes[0].NodeExternalId, fleet.Changes[0].Kind, fleet.Changes[0].From.ReleaseExternalId, fleet.Changes[0].To.ReleaseExternalId));
        Assert.Equal(("rollback", "lab-app-b102", "lab-app-b101"),
            (fleet.Changes[1].Kind, fleet.Changes[1].From.ReleaseExternalId, fleet.Changes[1].To.ReleaseExternalId));
    }

    [Fact]
    public async Task An_expired_observation_is_stale_on_read_even_when_no_worker_ran_and_the_sweep_records_it()
    {
        var lab = await LabAsync();
        // Both nodes verified almost 24 h ago; the default policy keeps runtime evidence 24 h, so it expires in seconds.
        var age = TimeSpan.FromHours(24) - TimeSpan.FromSeconds(8);
        await SendAsync(lab, "a1", "a1", "t-1", age);
        await SendAsync(lab, "a1", "a2", "t-2", age);
        await DrainAsync();
        var fresh = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("fresh", "consistent"), (fresh.Freshness, fresh.Consistency));
        Assert.True(fresh.ValidUntil < DateTimeOffset.UtcNow.AddMinutes(2));

        // Once that passes (no event, no worker), the read itself says stale and incomplete, never fresh.
        var wait = fresh.ValidUntil!.Value - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait);
        }

        var stale = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("stale", "incomplete", 0), (stale.Freshness, stale.Consistency, stale.NodesFresh));
        Assert.Empty(stale.Releases);
        Assert.Equal("fresh", stale.History[0].Freshness);

        // The periodic sweep records the expiry once; a second sweep writes nothing new.
        var sweep = factory.Services.GetRequiredService<FleetSweep>();
        Assert.True(await sweep.SweepAsync(CancellationToken.None) >= 1);
        var recorded = await FleetAsync(lab.Admin, lab.Installation);
        Assert.Equal(("stale", "sweep"), (recorded.History[0].Freshness, recorded.History[0].Trigger));
        var before = recorded.History.Length;
        await sweep.SweepAsync(CancellationToken.None);
        Assert.Equal(before, (await FleetAsync(lab.Admin, lab.Installation)).History.Length);
    }

    [Fact]
    public async Task The_fleet_totals_have_one_denominator_and_stay_inside_the_tenant()
    {
        var lab = await LabAsync();
        await SendAsync(lab, "a1", "a1", "s-1", TimeSpan.FromMinutes(5));
        await SendAsync(lab, "a1", "a2", "s-2", TimeSpan.FromMinutes(5));
        var customer = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-b", name = "Customer B" }),
            HttpStatusCode.Created);
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-b-prod", customerId = customer.Id, productId = lab.Product, environment = "production" }), HttpStatusCode.Created);
        await DrainAsync();

        var fleet = await Expect<Fleet>(await lab.Admin.GetAsync(U("/api/v1/fleet")));
        Assert.Equal((2, false), (fleet.Installations, fleet.Truncated));
        Assert.Equal(fleet.Installations, fleet.Freshness.Values.Sum());
        Assert.Equal(fleet.Installations, fleet.Consistency.Values.Sum());
        Assert.Equal((1, 1), (fleet.Freshness["fresh"], fleet.Freshness["missing"]));
        Assert.Equal((1, 1), (fleet.Consistency["consistent"], fleet.Consistency["incomplete"]));
        Assert.Equal(1, (await Expect<Fleet>(await lab.Admin.GetAsync(U($"/api/v1/fleet?customerId={customer.Id}")))).Installations);

        var otherAdmin = await factory.UserAsync("other");
        await factory.TenantAsync(otherAdmin);
        var other = await factory.SessionAsync(otherAdmin);
        Assert.Equal(0, (await Expect<Fleet>(await other.GetAsync(U("/api/v1/fleet")))).Installations);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/installations/{lab.Installation}/fleet"))).StatusCode);
    }

    [Fact]
    public async Task The_dashboard_shows_adoption_and_backlog_over_the_whole_scope_and_filters_only_the_list()
    {
        var lab = await LabAsync();
        var deadline = new DateTimeOffset(DateTimeOffset.UtcNow.Date.AddDays(10), TimeSpan.Zero);
        await Expect<JsonObject>(await PolicyAsync(lab, deadline, "0"));
        await SendAsync(lab, "a1", "a1", "d-1", TimeSpan.FromMinutes(5));
        await SendAsync(lab, "b2", "a2", "d-2", TimeSpan.FromMinutes(5));
        var customer = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-b", name = "Customer B" }),
            HttpStatusCode.Created);
        var empty = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-b-prod", customerId = customer.Id, productId = lab.Product, environment = "production" }), HttpStatusCode.Created);
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/installations/{empty.Id}/nodes"), new { externalId = "b1", nodeType = "server" }),
            HttpStatusCode.Created);
        await DrainAsync();

        var all = await Expect<Dashboard>(await lab.Admin.GetAsync(U("/api/v1/fleet")));
        Assert.Equal((2, 3, 2, 2), (all.Installations, all.NodesInScope, all.NodesFresh, all.Matching));
        Assert.Equal((1, 1), (all.UpdateState["update_due"], all.UpdateState["unknown"]));

        // Adoption: one group for the default channel, with the unobserved node kept in the denominator.
        var adoption = Assert.Single(all.Adoption);
        Assert.Equal(("Lab App", "stable", 2, 3, 2), (adoption.Product.Name, adoption.Channel, adoption.Installations, adoption.NodesInScope, adoption.NodesKnown));
        Assert.Equal(("lab-app-b102", deadline), (adoption.RecommendedRelease?.ReleaseExternalId, adoption.UpdateDeadline));
        Assert.Equal([("lab-app-b101", 1, false), ("lab-app-b102", 1, true)],
            adoption.Releases.Select(r => (r.Release.ReleaseExternalId, r.Nodes, r.Recommended)).OrderBy(r => r.Item1));

        // Backlog: the installation that still has to move, with its deadline and target; the unknown one is a gap, not backlog.
        var backlog = await Expect<Dashboard>(await lab.Admin.GetAsync(U("/api/v1/fleet?backlog=true")));
        var row = Assert.Single(backlog.Items);
        Assert.Equal((lab.Installation, "update_due", deadline, "lab-app-b102"), (row.InstallationId, row.UpdateState, row.UpdateDeadline,
            row.RecommendedRelease?.ReleaseExternalId));
        Assert.Equal(("Customer A", "Lab App", "stable"), (row.Customer.Name, row.Product.Name, row.Channel));
        Assert.Equal(2, backlog.Installations);

        // A state filter narrows the list only; the totals keep the whole scope.
        var unknown = await Expect<Dashboard>(await lab.Admin.GetAsync(U("/api/v1/fleet?update=unknown")));
        Assert.Equal(("lab-cust-b-prod", 1, 2), (Assert.Single(unknown.Items).InstallationExternalId, unknown.Matching, unknown.Installations));

        // The row says what really runs there; what has to move is counted over the whole scope (PSCP-139).
        Assert.Equal((1, 1), (unknown.Backlog, backlog.Backlog));
        Assert.Equal([("lab-app-b101", 1), ("lab-app-b102", 1)], row.Releases.Select(r => (r.Release.ReleaseExternalId, r.Nodes)).OrderBy(r => r.Item1));
        Assert.Empty(Assert.Single(unknown.Items).Releases);

        // The search and the environment narrow the list, never the totals; an order holds over pages.
        async Task<Dashboard> Ask(string query) => await Expect<Dashboard>(await lab.Admin.GetAsync(U($"/api/v1/fleet?{query}")));
        foreach (var (query, found) in new[] { ("q=customer%20B", 1), ("q=CUST-B", 1), ("q=lab%20app", 2), ("q=%25", 0), ("environment=production", 2), ("environment=test", 0) })
        {
            var narrowed = await Ask(query);
            Assert.Equal((query, found, 2), (query, narrowed.Matching, narrowed.Installations));
        }

        Assert.Equal(["Customer A", "Customer B"], (await Ask("sort=customer")).Items.Select(i => i.Customer.Name));
        Assert.Equal(["Customer B", "Customer A"], (await Ask("sort=customer&desc=true")).Items.Select(i => i.Customer.Name));
        Assert.Equal(["update_due", "unknown"], (await Ask("sort=urgency")).Items.Select(i => i.UpdateState));

        // Paging walks every installation once.
        var first = await Expect<Dashboard>(await lab.Admin.GetAsync(U("/api/v1/fleet?limit=1")));
        Assert.NotNull(first.NextCursor);
        var second = await Expect<Dashboard>(await lab.Admin.GetAsync(U($"/api/v1/fleet?limit=1&cursor={first.NextCursor}")));
        Assert.Null(second.NextCursor);
        Assert.NotEqual(first.Items.Single().InstallationId, second.Items.Single().InstallationId);

        // Bad input is refused. Unless the question asks for it, nothing in the answer is about vulnerabilities (docs/113).
        foreach (var bad in new[] { "update=bogus", "freshness=ok", "limit=0", "limit=201", "cursor=xyz", "sort=risk", "environment=moon", "vulnerability=safe", $"q={new string('a', 101)}" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U($"/api/v1/fleet?{bad}"))).StatusCode);
        }

        var raw = await lab.Admin.GetStringAsync(U("/api/v1/fleet"));
        Assert.DoesNotContain("vulnerab", raw.Replace("\"vulnerabilities\":null", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("finding", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_fleet_report_is_a_snapshot_with_denominator_unknowns_and_policy_and_its_export_never_changes()
    {
        var lab = await LabAsync();
        await Expect<JsonObject>(await PolicyAsync(lab, DateTimeOffset.UtcNow.AddDays(10), "0"));
        await SendAsync(lab, "a1", "a1", "p-1", TimeSpan.FromMinutes(5));
        await SendAsync(lab, "b2", "a2", "p-2", TimeSpan.FromMinutes(5));
        var customer = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-f", name = "=HYPERLINK(1)" }),
            HttpStatusCode.Created);
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-f-prod", customerId = customer.Id, productId = lab.Product, environment = "production" }), HttpStatusCode.Created);
        await DrainAsync();

        var report = await Expect<SnapshotDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { }), HttpStatusCode.Created);
        Assert.Equal(("manual", 2, 2, 2, 1, 1, 1), (report.Trigger, report.Installations, report.NodesInScope, report.NodesFresh, report.NotFresh,
            report.UpdateDue, report.UpdateUnknown));

        var json = await lab.Admin.GetAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=json"));
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        Assert.Equal(report.Sha256, json.Headers.GetValues("X-Aftory-Report-Sha256").Single());
        var bytes = await json.Content.ReadAsStringAsync();
        Assert.Equal(report.Sha256, Aftory.Infrastructure.Campaigns.CampaignReports.Sha256(bytes));
        var doc = JsonNode.Parse(bytes)!;
        Assert.Equal(2, doc["totals"]!["installations"]!.GetValue<int>());
        Assert.Contains("never counted as current", doc["statement"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(1, doc["basis"]!["lifecyclePolicies"]![0]!["revision"]!.GetValue<int>());
        Assert.Equal(1, doc["uncertainty"]!["installationsWithoutCurrentEvidence"]!.GetValue<int>());
        Assert.Equal(1, doc["uncertainty"]!["gapReasons"]!["no_nodes_in_scope"]!.GetValue<int>());
        Assert.Equal("lab-cust-f-prod", doc["gaps"]![0]!["externalId"]!.GetValue<string>());
        Assert.Equal("lab-cust-a-prod", doc["backlog"]![0]!["externalId"]!.GetValue<string>());
        Assert.Equal(2, doc["adoption"]![0]!["nodesKnown"]!.GetValue<int>());
        // No field is about vulnerabilities; only the statement says that these states are not.
        Assert.DoesNotContain("\"vulnerab", bytes, StringComparison.OrdinalIgnoreCase);

        // CSV cells are guarded against formulas; HTML is sandboxed.
        var csv = await lab.Admin.GetStringAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=csv"));
        Assert.Contains("'=HYPERLINK(1)", csv, StringComparison.Ordinal);
        var html = await lab.Admin.GetAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=html"));
        Assert.StartsWith("sandbox", html.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        var polish = await lab.Admin.GetStringAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=html&lang=pl"));
        Assert.Contains("Raport o instalacjach", polish, StringComparison.Ordinal);
        Assert.DoesNotContain("no_nodes_in_scope", polish, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=html&lang=de"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=pdf"))).StatusCode);

        // A later change makes a new snapshot; the old one stays byte for byte.
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-f-test", customerId = customer.Id, productId = lab.Product, environment = "test" }), HttpStatusCode.Created);
        var later = await Expect<SnapshotDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = lab.Product }), HttpStatusCode.Created);
        Assert.Equal(3, later.Installations);
        Assert.Equal(bytes, await lab.Admin.GetStringAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=json")));
        var history = await Expect<SnapshotList>(await lab.Admin.GetAsync(U("/api/v1/fleet-reports")));
        Assert.Equal([later.Id, report.Id], history.Items.Select(r => r.Id));

        // Viewers see the history and take reports out (docs/47 §6) but cannot make them; another tenant sees nothing.
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(lab.Tenant, viewer, Role.Viewer);
        var v = await factory.SessionAsync(viewer);
        Assert.Equal(2, (await Expect<SnapshotList>(await v.GetAsync(U("/api/v1/fleet-reports")))).Items.Length);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=json"))).StatusCode);
        var otherAdmin = await factory.UserAsync("other");
        await factory.TenantAsync(otherAdmin);
        var other = await factory.SessionAsync(otherAdmin);
        Assert.Empty((await Expect<SnapshotList>(await other.GetAsync(U("/api/v1/fleet-reports")))).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/fleet-reports/{report.Id}/export?format=json"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = lab.Product })).StatusCode);

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var actions = await db.AuditEvents.IgnoreQueryFilters().Where(a => a.TenantId == lab.Tenant && a.ObjectId == report.Id.ToString())
            .Select(a => a.Action).ToListAsync();
        Assert.Contains("fleet_report.created", actions);
        // Five by the administrator and one by the viewer.
        Assert.Equal(6, actions.Count(a => a == "fleet_report.exported"));
    }

    [Fact]
    public async Task A_schedule_makes_one_late_report_for_a_missed_run_and_moves_on()
    {
        var lab = await LabAsync();
        var bad = await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-report-schedules"),
            new { name = "Weekly", cadence = "weekly", timeOfDay = "07:00", timeZone = "Europe/Warsaw" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("dayOfWeek", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-report-schedules"),
            new { name = "Daily", cadence = "daily", timeOfDay = "7am", timeZone = "Europe/Warsaw" })).StatusCode);

        var created = await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-report-schedules"),
            new { name = "Daily fleet", productId = lab.Product, cadence = "daily", timeOfDay = "07:00", timeZone = "Europe/Warsaw" });
        var schedule = await Expect<ScheduleDto>(created, HttpStatusCode.Created);
        Assert.Equal(("\"1\"", true), (created.Headers.ETag?.Tag, schedule.Active));
        Assert.True(schedule.NextRunAt > DateTimeOffset.UtcNow);

        // The worker was down: the run was due three days ago.
        var due = new DateTimeOffset(DateTimeOffset.UtcNow.Date.AddDays(-3).AddHours(6), TimeSpan.Zero);
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Database
                .ExecuteSqlInterpolatedAsync($"UPDATE aftory.fleet_report_schedules SET next_run_at = {due} WHERE id = {schedule.Id}");
        }

        var scheduler = factory.Services.GetRequiredService<FleetReportScheduler>();
        Assert.Equal(1, await scheduler.EnqueueDueAsync(CancellationToken.None));
        Assert.Equal(0, await scheduler.EnqueueDueAsync(CancellationToken.None));
        await DrainAsync();
        await DrainAsync();

        var reports = await Expect<SnapshotList>(await lab.Admin.GetAsync(U($"/api/v1/fleet-reports?scheduleId={schedule.Id}")));
        var r = Assert.Single(reports.Items);
        Assert.Equal(("schedule", due, 1), (r.Trigger, r.ScheduledFor, r.Installations));
        Assert.True(r.CreatedAt > r.ScheduledFor);
        var after = (await Expect<JsonObject>(await lab.Admin.GetAsync(U("/api/v1/fleet-report-schedules"))))["items"]![0]!;
        Assert.True(after["nextRunAt"]!.GetValue<DateTimeOffset>() > DateTimeOffset.UtcNow);
        Assert.Equal(r.CreatedAt, after["lastReportAt"]!.GetValue<DateTimeOffset>());

        // Edits need the current revision; switching off clears the next run.
        var body = new { name = "Daily fleet", productId = lab.Product, cadence = "daily", timeOfDay = "07:00", timeZone = "Europe/Warsaw", active = false };
        Assert.Equal((HttpStatusCode)428, (await lab.Admin.PutAsJsonAsync(U($"/api/v1/fleet-report-schedules/{schedule.Id}"), body)).StatusCode);
        Task<HttpResponseMessage> Put(string revision) => lab.Admin.SendAsync(new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/fleet-report-schedules/{schedule.Id}"))
        {
            Content = JsonContent.Create(body),
            Headers = { IfMatch = { new EntityTagHeaderValue($"\"{revision}\"") } },
        });
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put("7")).StatusCode);
        var off = await Expect<ScheduleDto>(await Put("1"));
        Assert.Equal((false, (DateTimeOffset?)null, 2), (off.Active, off.NextRunAt, off.Revision));
    }

    [Theory]
    [InlineData("UPDATE aftory.fleet_reports SET installations = 0")]
    [InlineData("DELETE FROM aftory.fleet_reports")]
    [InlineData("TRUNCATE aftory.fleet_reports CASCADE")]
    public async Task Fleet_reports_cannot_be_rewritten_even_with_direct_sql(string sql)
    {
        var lab = await LabAsync();
        await Expect<SnapshotDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { }), HttpStatusCode.Created);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
    }

    [Theory]
    [InlineData("UPDATE aftory.fleet_evaluations SET consistency = 'consistent'")]
    [InlineData("DELETE FROM aftory.fleet_evaluations")]
    [InlineData("TRUNCATE aftory.fleet_evaluations")]
    public async Task Recorded_evaluations_cannot_be_rewritten_even_with_direct_sql(string sql)
    {
        var lab = await LabAsync();
        await SendAsync(lab, "a1", "a1", "i-1", TimeSpan.FromMinutes(5));
        await DrainAsync();
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.True(await db.FleetEvaluations.IgnoreQueryFilters().AnyAsync(e => e.TenantId == lab.Tenant));
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
    }
}
