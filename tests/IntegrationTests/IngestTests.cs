// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Ingest of observations: validation, quarantine, idempotency and refusals (FR-041, FR-070, T-EV-04, T-SEC-02, PSCP-021).</summary>
public class IngestTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(Guid EvidenceId, string EventId, DateTimeOffset ReceivedAt, string Validation, string[] ValidationReasons);
    private sealed record ObservationDto(Guid Id, string EventId, string Kind, Guid? NodeId, Guid? InstallationId, string? ResolvedVia, string Validation,
        string[] ValidationReasons, int SourceTrustRevision, int PolicyRevision);
    private sealed record ObservationList(ObservationDto[] Items);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Source, HttpClient Collector, Guid NodeA1, Guid NodeA2, Guid NodeB1);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Two installations; an active collector scoped to the first one only, allowed runtime and change events.</summary>
    private async Task<Lab> LabAsync(Func<HttpClient>? clientFactory = null)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-1", name = "Hospital North" }), HttpStatusCode.Created);
        async Task<Guid> Installation(string id) => (await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = id, customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        async Task<Guid> Node(Guid installation, string id) => (await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"),
            new { externalId = id, nodeType = "server" }), HttpStatusCode.Created)).Id;
        var a = await Installation("lab-install-01");
        var b = await Installation("lab-install-02");
        var a1 = await Node(a, "lab-node-A");
        var a2 = await Node(a, "lab-node-B");
        var b1 = await Node(b, "lab-node-A");

        var source = (await Expect<Detail>(await client.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime", "change" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { a }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = clientFactory?.Invoke() ?? factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Lab(tenant, client, source, collector, a1, a2, b1);
    }

    /// <summary>The runtime example of docs/06 §4, observed a minute ago.</summary>
    private static JsonObject Runtime(string eventId = "demo-runtime-001", string node = "lab-node-A", string installation = "lab-install-01")
    {
        var observed = DateTimeOffset.UtcNow.AddMinutes(-1);
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = eventId,
            ["kind"] = "runtime",
            ["installationExternalId"] = installation,
            ["nodeExternalId"] = node,
            ["observedAt"] = observed.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["processStartedAt"] = observed.AddMinutes(-2).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["claimedReleaseExternalId"] = "build-43-001",
            ["method"] = "application-runtime-manifest-v1",
            ["artifacts"] = new JsonArray(new JsonObject { ["name"] = "Demo.Api.dll", ["algorithm"] = "sha256", ["digest"] = new string('c', 64) }),
        };
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, JsonObject evt) =>
        client.PostAsync(U("/api/v1/ingest/events"), new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json"));

    private async Task<T> InDbAsync<T>(Func<AftoryDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await query(scope.ServiceProvider.GetRequiredService<AftoryDbContext>());
    }

    private Task<List<string>> AuditAsync(Guid tenant, string action) =>
        InDbAsync(async db => (await db.AuditEvents.Where(a => a.TenantId == tenant && a.Action == action).OrderBy(a => a.OccurredAt)
            .Select(a => a.Details).ToListAsync()).Select(d => d ?? "").ToList());

    private Task<int> StoredAsync(Guid tenant) => InDbAsync(db => db.Observations.IgnoreQueryFilters().CountAsync(o => o.TenantId == tenant));

    [Fact]
    public async Task A_valid_runtime_observation_is_accepted_with_server_side_facts_and_announced()
    {
        var lab = await LabAsync();
        var before = DateTimeOffset.UtcNow;

        var receipt = await Expect<Receipt>(await Send(lab.Collector, Runtime()), HttpStatusCode.Accepted);
        var listed = await Expect<ObservationList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/observations")));

        Assert.Equal(("demo-runtime-001", "accepted"), (receipt.EventId, receipt.Validation));
        Assert.Empty(receipt.ValidationReasons);
        Assert.InRange(receipt.ReceivedAt, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        var stored = Assert.Single(listed.Items);
        Assert.Equal((receipt.EvidenceId, lab.NodeA1, "registry", 0), (stored.Id, stored.NodeId!.Value, stored.ResolvedVia, stored.PolicyRevision));
        Assert.True(stored.SourceTrustRevision > 1);
        Assert.Equal(1, await InDbAsync(db => db.OutboxMessages.IgnoreQueryFilters()
            .CountAsync(m => m.TenantId == lab.Tenant && m.Type == "evidence.received")));
        Assert.Equal(lab.Tenant, await InDbAsync(db => db.Observations.IgnoreQueryFilters().Where(o => o.Id == receipt.EvidenceId).Select(o => o.TenantId).SingleAsync()));
    }

    /// <summary>PSCP-165: a source learns what became of its own newest event, and nothing about any other source.</summary>
    [Fact]
    public async Task A_source_reads_its_own_newest_observation_only()
    {
        var latest = U("/api/v1/integration/observations/latest");
        var lab = await LabAsync();
        var other = await LabAsync();
        Assert.Null((await Expect<JsonObject>(await lab.Collector.GetAsync(latest)))["observation"]);

        await Expect<Receipt>(await Send(lab.Collector, Runtime()), HttpStatusCode.Accepted);
        var refused = Runtime("demo-runtime-002");
        refused["method"] = "method-nobody-allowed";
        await Expect<Receipt>(await Send(lab.Collector, refused), HttpStatusCode.Accepted);

        var seen = (await Expect<JsonObject>(await lab.Collector.GetAsync(latest)))["observation"]!;
        Assert.Equal(("demo-runtime-002", "quarantined", "method_not_in_policy"),
            (seen["eventId"]!.GetValue<string>(), seen["validation"]!.GetValue<string>(), seen["validationReasons"]!.AsArray().Single()!.GetValue<string>()));
        Assert.Null((await Expect<JsonObject>(await other.Collector.GetAsync(latest)))["observation"]);

        // A source of the same organisation sees no more than one of another.
        var second = (await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Second", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        var token = (await Expect<Issued>(await lab.Admin.PostAsync(U($"/api/v1/sources/{second}/credentials"), null), HttpStatusCode.Created)).Token;
        lab.Collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Null((await Expect<JsonObject>(await lab.Collector.GetAsync(latest)))["observation"]);

        // Neither a person's session nor a made-up token opens it.
        Assert.Equal(HttpStatusCode.Unauthorized, (await lab.Admin.GetAsync(latest)).StatusCode);
        lab.Collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "aft_src_" + new string('A', 43));
        Assert.Equal(HttpStatusCode.Unauthorized, (await lab.Collector.GetAsync(latest)).StatusCode);
    }

    [Fact]
    public async Task A_retry_returns_the_earlier_receipt_and_a_reused_id_with_other_content_is_a_conflict_and_an_alert()
    {
        var lab = await LabAsync();
        var evt = Runtime();
        var first = await Expect<Receipt>(await Send(lab.Collector, evt), HttpStatusCode.Accepted);

        // Same content, other property order and whitespace: still the same event.
        var reordered = new JsonObject(evt.Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        var retry = await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(reordered.ToJsonString(new() { WriteIndented = true }), Encoding.UTF8, "application/json")));
        var tampered = evt.DeepClone().AsObject();
        tampered["claimedReleaseExternalId"] = "build-44-001";
        var conflict = await Send(lab.Collector, tampered);

        Assert.Equal((first.EvidenceId, first.ReceivedAt, first.Validation), (retry.EvidenceId, retry.ReceivedAt, retry.Validation));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(1, await StoredAsync(lab.Tenant));
        Assert.Contains("demo-runtime-001", (await AuditAsync(lab.Tenant, "ingest.conflict")).Single(), StringComparison.Ordinal);
        Assert.Equal(first.EvidenceId.ToString(), await InDbAsync(db => db.AuditEvents.Where(a => a.TenantId == lab.Tenant && a.Action == "ingest.conflict").Select(a => a.ObjectId).SingleAsync()));
    }

    [Fact]
    public async Task Concurrent_retries_store_the_event_once()
    {
        var lab = await LabAsync();
        var evt = Runtime("parallel-1");

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Send(lab.Collector, evt)));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK, r.StatusCode.ToString()));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        var receipts = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<Receipt>()));
        Assert.Single(receipts.Select(r => r!.EvidenceId).Distinct());
        Assert.Equal(1, await StoredAsync(lab.Tenant));
    }

    [Fact]
    public async Task Time_and_identity_problems_put_the_event_in_quarantine_never_in_evidence()
    {
        var lab = await LabAsync();
        var future = Runtime("future-1");
        future["observedAt"] = DateTimeOffset.UtcNow.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var startedLater = Runtime("restart-1");
        startedLater["processStartedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var unknownNode = Runtime("unknown-1", node: "lab-node-Z");
        var otherMethod = Runtime("method-1");
        otherMethod["method"] = "file-hash-on-disk";
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/nodes/{lab.NodeA2}/decommission"), new { reason = "Replaced", evidence = "CHG-1042" }));
        var decommissioned = Runtime("decom-1", node: "lab-node-B");
        var lastWord = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = "decom-change-1",
            ["kind"] = "change",
            ["installationExternalId"] = "lab-install-01",
            ["nodeExternalId"] = "lab-node-B",
            ["observedAt"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["change"] = new JsonObject { ["type"] = "decommission" },
        };

        async Task<Receipt> Quarantined(JsonObject evt) => await Expect<Receipt>(await Send(lab.Collector, evt), HttpStatusCode.Accepted);

        Assert.Equal(["observed_in_future"], (await Quarantined(future)).ValidationReasons);
        Assert.Equal(["process_start_after_observation"], (await Quarantined(startedLater)).ValidationReasons);
        Assert.Equal(["node_unknown"], (await Quarantined(unknownNode)).ValidationReasons);
        Assert.Equal(["method_not_in_policy"], (await Quarantined(otherMethod)).ValidationReasons);
        Assert.Equal(["node_decommissioned"], (await Quarantined(decommissioned)).ValidationReasons);
        Assert.Equal("accepted", (await Quarantined(lastWord)).Validation);

        var listed = await Expect<ObservationList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/observations?validation=quarantined")));
        Assert.Equal(5, listed.Items.Length);
        Assert.All(listed.Items, o => Assert.Equal("quarantined", o.Validation));
        Assert.Null(listed.Items.Single(o => o.EventId == "unknown-1").NodeId);
        Assert.Equal(5, (await AuditAsync(lab.Tenant, "ingest.quarantined")).Count);
        Assert.Equal(5, await InDbAsync(db => db.OutboxMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == lab.Tenant && m.Type == "evidence.quarantined")));
    }

    [Fact]
    public async Task A_mapping_that_points_at_another_installation_is_quarantined_not_trusted()
    {
        var lab = await LabAsync();
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/node-identities"),
            new { externalRef = "host-7f3a", nodeId = lab.NodeA1 }), HttpStatusCode.Created);

        var viaMapping = await Expect<Receipt>(await Send(lab.Collector, Runtime("mapped-1", node: "host-7f3a")), HttpStatusCode.Accepted);
        var wrongInstallation = await Expect<Receipt>(await Send(lab.Collector, Runtime("mapped-2", node: "host-7f3a", installation: "lab-install-02")),
            HttpStatusCode.Accepted);

        Assert.Equal("accepted", viaMapping.Validation);
        Assert.Equal(["identity_mismatch"], wrongInstallation.ValidationReasons);
        var items = (await Expect<ObservationList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/observations")))).Items;
        Assert.Equal((lab.NodeA1, "identity"), (items.Single(o => o.EventId == "mapped-1").NodeId!.Value, items.Single(o => o.EventId == "mapped-1").ResolvedVia!));
        Assert.Null(items.Single(o => o.EventId == "mapped-2").NodeId);
    }

    [Fact]
    public async Task Out_of_scope_nodes_disallowed_kinds_and_inactive_sources_are_refused_audited_and_not_stored()
    {
        var lab = await LabAsync();
        var outOfScope = await Send(lab.Collector, Runtime("scope-1", installation: "lab-install-02"));
        var pipeline = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = "pipe-1",
            ["kind"] = "pipeline",
            ["installationExternalId"] = "lab-install-01",
            ["nodeExternalId"] = "lab-node-A",
            ["observedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["pipeline"] = new JsonObject { ["runId"] = "4711", ["stage"] = "deployment", ["result"] = "succeeded" },
        };
        var kind = await Send(lab.Collector, pipeline);
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/suspend"), new { reason = "Collector is being replaced" }));
        var suspended = await Send(lab.Collector, Runtime("suspended-1"));

        Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], new[] { outOfScope.StatusCode, kind.StatusCode, suspended.StatusCode });
        Assert.Equal(0, await StoredAsync(lab.Tenant));
        var denials = await AuditAsync(lab.Tenant, "ingest.denied");
        Assert.Equal(3, denials.Count);
        Assert.Contains("out_of_scope", denials[0], StringComparison.Ordinal);
        Assert.Contains("kind_not_allowed", denials[1], StringComparison.Ordinal);
        Assert.Contains("source_not_active", denials[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_events_are_rejected_whole_and_nothing_is_stored()
    {
        var lab = await LabAsync();
        var selfVerified = Runtime("verified-1");
        selfVerified["verified"] = true;
        var tenantClaim = Runtime("tenant-1");
        tenantClaim["tenantId"] = Guid.NewGuid().ToString();
        var noOffset = Runtime("offset-1");
        noOffset["observedAt"] = "2026-12-01T10:00:00";

        var responses = new[]
        {
            await Send(lab.Collector, selfVerified),
            await Send(lab.Collector, tenantClaim),
            await Send(lab.Collector, noOffset),
            await lab.Collector.PostAsync(U("/api/v1/ingest/events"), new StringContent("{not json", Encoding.UTF8, "application/json")),
            await lab.Collector.PostAsync(U("/api/v1/ingest/events"), new StringContent(Runtime().ToJsonString(), Encoding.UTF8, "text/plain")),
        };

        Assert.Equal([HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType],
            responses.Select(r => r.StatusCode));
        Assert.Contains("verified", await responses[0].Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, await StoredAsync(lab.Tenant));
    }

    [Fact]
    public async Task An_event_over_the_size_limit_is_refused_with_413()
    {
        var lab = await LabAsync();
        // Valid JSON padded past 1 MiB: the limit is about bytes on the wire, checked before parsing.
        var body = Runtime("big-1").ToJsonString() + new string(' ', 1024 * 1024);

        var response = await lab.Collector.PostAsync(U("/api/v1/ingest/events"), new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, await StoredAsync(lab.Tenant));
    }

    [Fact]
    public async Task Bearer_tokens_are_required_and_browser_sessions_cannot_ingest()
    {
        var lab = await LabAsync();

        var anonymous = await factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") }).PostAsync(U("/api/v1/ingest/events"),
            new StringContent(Runtime().ToJsonString(), Encoding.UTF8, "application/json"));
        var session = await Send(lab.Admin, Runtime());

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.True(session.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, session.StatusCode.ToString());
        Assert.Equal(0, await StoredAsync(lab.Tenant));
    }

    [Fact]
    public async Task Observations_cannot_be_changed_or_deleted_in_the_database()
    {
        var lab = await LabAsync();
        var receipt = await Expect<Receipt>(await Send(lab.Collector, Runtime()), HttpStatusCode.Accepted);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE aftory.observations SET validation = 'accepted', kind = 'manual' WHERE id = '{receipt.EvidenceId}'",
            $"DELETE FROM aftory.observations WHERE id = '{receipt.EvidenceId}'",
            "TRUNCATE aftory.observations CASCADE",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }

        Assert.Equal(1, await StoredAsync(lab.Tenant));
    }

    [Fact]
    public async Task Observations_of_a_source_are_visible_only_to_its_tenant_admins_and_security_managers()
    {
        var lab = await LabAsync();
        await Expect<Receipt>(await Send(lab.Collector, Runtime()), HttpStatusCode.Accepted);
        var stranger = await factory.UserAsync("other-admin");
        await factory.TenantAsync(stranger);
        var other = await factory.SessionAsync(stranger);

        var crossTenant = await other.GetAsync(U($"/api/v1/sources/{lab.Source}/observations"));
        var badFilter = await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/observations?validation=verified"));

        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badFilter.StatusCode);
    }

    [Fact]
    public async Task A_source_over_its_rate_limit_gets_429_with_retry_after()
    {
        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting("Ingest:EventsPerMinute", "3"));
        var lab = await LabAsync(() => limited.CreateClient(new() { BaseAddress = new Uri("https://localhost") }));

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 5; i++)
        {
            last = await Send(lab.Collector, Runtime($"burst-{i}"));
            statuses.Add(last.StatusCode);
        }

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Accepted, (HttpStatusCode)429, (HttpStatusCode)429], statuses);
        // Three a minute give one back every 20 seconds, however slow the machine that sends the burst.
        Assert.InRange(last!.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 2, 21);
        Assert.Equal(3, await StoredAsync(lab.Tenant));
    }
}
