// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Integration status, quarantine recheck and safe onboarding (FR-074, PSCP-043): the status says what each source
/// last did and why it failed, a quarantined event can be judged again once the configuration is fixed, and a new
/// integration can try its events without any of them counting.
/// </summary>
public class IntegrationStatusTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(Guid EvidenceId, string Validation, string[] ValidationReasons);
    private sealed record OnboardingStep(string Step, bool Done);
    private sealed record Denial(DateTimeOffset At, string Reason);
    private sealed record Health(Guid SourceId, string State, OnboardingStep[] Onboarding, DateTimeOffset? LastContactAt, DateTimeOffset? LastAcceptedAt,
        DateTimeOffset? LastQuarantinedAt, string[] LastQuarantineReasons, int Accepted, int Quarantined, Denial? LastDenial);
    private sealed record Status(int WindowHours, Health[] Sources);
    private sealed record Recognition(string Status, string? ReleaseExternalId, string Quality);
    private sealed record DryRunResult(bool DryRun, string? Refusal, string Node, string? Validation, string[] ValidationReasons, Recognition? Recognition,
        string? AlreadyReceived);
    private sealed record Observation(Guid Id, string EventId, string Validation, string[] ValidationReasons, Guid? NodeId, Guid? RecheckOf, bool Recheckable);
    private sealed record ObservationList(Observation[] Items);
    private sealed record Recheck(string Outcome, string[] Reasons, Observation? Copy);
    private sealed record SourceAttention(Guid Id, string Issue);
    private sealed record OverviewDto(SourceAttention[] Sources);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Installation, Guid NodeA1, Guid Source, HttpClient Collector, string Token);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>One installation with node lab-node-A, and a collector that is registered, scoped and holds a credential, but is not active yet.</summary>
    private async Task<Lab> LabAsync()
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-1", name = "Hospital North" }),
            HttpStatusCode.Created);
        var installation = (await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-install-01", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        var a1 = (await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = "lab-node-A", nodeType = "server" }),
            HttpStatusCode.Created)).Id;
        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "New collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        var token = (await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Lab(tenant, admin, installation, a1, source, collector, token);
    }

    private static JsonObject Runtime(string eventId, string node = "lab-node-A", int minutesAgo = 1, string method = "application-runtime-manifest-v1")
    {
        var observed = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo);
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = eventId,
            ["kind"] = "runtime",
            ["installationExternalId"] = "lab-install-01",
            ["nodeExternalId"] = node,
            ["observedAt"] = observed.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["processStartedAt"] = observed.AddMinutes(-2).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["method"] = method,
            ["artifacts"] = new JsonArray(new JsonObject { ["name"] = "Demo.Api.dll", ["algorithm"] = "sha256", ["digest"] = new string('c', 64) }),
        };
    }

    private static StringContent Json(JsonObject evt) => new(evt.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<Health> HealthAsync(Lab lab) => await Expect<Health>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/health")));

    private static async Task<Observation[]> ObservationsAsync(Lab lab) =>
        (await Expect<ObservationList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/observations")))).Items;

    private async Task<int> CountAsync(Guid tenant, Func<AftoryDbContext, Guid, Task<int>> query)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await query(scope.ServiceProvider.GetRequiredService<AftoryDbContext>(), tenant);
    }

    private Task<int> StoredAsync(Guid tenant) => CountAsync(tenant, (db, t) => db.Observations.IgnoreQueryFilters().CountAsync(o => o.TenantId == t));

    private Task<int> AuditedAsync(Guid tenant, string action) =>
        CountAsync(tenant, (db, t) => db.AuditEvents.CountAsync(a => a.TenantId == t && a.Action == action));

    [Fact]
    public async Task A_new_integration_tries_its_events_safely_then_its_quarantined_events_are_rechecked_after_the_mapping()
    {
        var lab = await LabAsync();
        var pending = await HealthAsync(lab);
        Assert.Equal("not_activated", pending.State);
        Assert.Equal(["kinds", "scope", "credential"], pending.Onboarding.Where(s => s.Done).Select(s => s.Step));

        // Before activation: the dry run says what would happen and stores, audits and announces nothing.
        var tried = await Expect<DryRunResult>(await lab.Collector.PostAsync(U("/api/v1/ingest/events/dry-run"), Json(Runtime("try-1"))));
        Assert.Equal((true, "source_not_active", "resolved", "accepted"), (tried.DryRun, tried.Refusal, tried.Node, tried.Validation));
        Assert.Equal("unknown", tried.Recognition!.Status);
        var unknownNode = await Expect<DryRunResult>(await lab.Collector.PostAsync(U("/api/v1/ingest/events/dry-run"), Json(Runtime("try-2", node: "host-7f3a"))));
        Assert.Equal(("unmapped", "quarantined", (Recognition?)null), (unknownNode.Node, unknownNode.Validation, unknownNode.Recognition));
        Assert.Equal(["node_unknown"], unknownNode.ValidationReasons);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Collector.PostAsync(U("/api/v1/ingest/events/dry-run"),
            new StringContent("{\"kind\":\"runtime\"}", Encoding.UTF8, "application/json"))).StatusCode);
        // The same from a pipeline or an operator's machine: aftory-emit event --dry-run.
        var file = Path.Combine(Path.GetTempPath(), $"aftory-dry-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(file, Runtime("try-3").ToJsonString());
            var output = new StringWriter();
            Assert.Equal(0, await Aftory.Emitter.Cli.RunAsync(["event", "--file", file, "--dry-run"], output, output, n => n == "AFTORY_TOKEN" ? lab.Token : null,
                factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") }), CancellationToken.None));
            Assert.Contains("would be accepted once the source is activated", output.ToString(), StringComparison.Ordinal);
            await File.WriteAllTextAsync(file, Runtime("try-4", node: "host-7f3a").ToJsonString());
            var quarantine = new StringWriter();
            Assert.Equal(1, await Aftory.Emitter.Cli.RunAsync(["event", "--dry-run", "--file", file], quarantine, quarantine,
                n => n == "AFTORY_TOKEN" ? lab.Token : null, factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") }), CancellationToken.None));
            Assert.Contains("quarantined once the source is activated (node_unknown)", quarantine.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }

        Assert.Equal(0, await StoredAsync(lab.Tenant));
        Assert.Equal(0, await AuditedAsync(lab.Tenant, "ingest.denied"));
        Assert.Equal(0, await CountAsync(lab.Tenant, (db, t) => db.OutboxMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == t && m.Type.StartsWith("evidence."))));

        await Expect<JsonObject>(await lab.Admin.PostAsync(U($"/api/v1/sources/{lab.Source}/activate"), null));
        Assert.Equal("awaiting_first_event", (await HealthAsync(lab)).State);

        // The collector names the node by its host id, which nobody mapped yet: quarantine, and the status says so.
        var first = Runtime("host-1", node: "host-7f3a");
        var quarantined = await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"), Json(first)),
            HttpStatusCode.Accepted);
        Assert.Equal("quarantined", quarantined.Validation);
        var failing = await HealthAsync(lab);
        Assert.Equal(("quarantining", 0, 1), (failing.State, failing.Accepted, failing.Quarantined));
        Assert.Equal(["node_unknown"], failing.LastQuarantineReasons);
        Assert.NotNull(failing.LastQuarantinedAt);
        Assert.Null(failing.LastAcceptedAt);
        Assert.True(Assert.Single(await ObservationsAsync(lab)).Recheckable);

        // Checking again changes nothing until the configuration does.
        var still = await Expect<Recheck>(await lab.Admin.PostAsync(U($"/api/v1/observations/{quarantined.EvidenceId}/recheck"), null));
        Assert.Equal(("still_quarantined", (Observation?)null), (still.Outcome, still.Copy));
        Assert.Equal(1, await StoredAsync(lab.Tenant));

        // A Security Manager reads the status but does not recheck; only an administrator does.
        var smUser = await factory.UserAsync("sm");
        await factory.AddMemberAsync(lab.Tenant, smUser, Role.SecurityManager);
        var sm = await factory.SessionAsync(smUser);
        Assert.Equal(HttpStatusCode.OK, (await sm.GetAsync(U("/api/v1/integrations/status"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sm.PostAsync(U($"/api/v1/observations/{quarantined.EvidenceId}/recheck"), null)).StatusCode);

        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/node-identities"),
            new { externalRef = "host-7f3a", nodeId = lab.NodeA1 }), HttpStatusCode.Created);
        var accepted = await Expect<Recheck>(await lab.Admin.PostAsync(U($"/api/v1/observations/{quarantined.EvidenceId}/recheck"), null), HttpStatusCode.Created);
        Assert.Equal(("accepted", "accepted", quarantined.EvidenceId, (Guid?)lab.NodeA1),
            (accepted.Outcome, accepted.Copy!.Validation, accepted.Copy.RecheckOf, accepted.Copy.NodeId));
        var again = await Expect<Recheck>(await lab.Admin.PostAsync(U($"/api/v1/observations/{quarantined.EvidenceId}/recheck"), null));
        Assert.Equal(("already_accepted", accepted.Copy.Id), (again.Outcome, again.Copy!.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/observations/{accepted.Copy.Id}/recheck"), null)).StatusCode);

        // The original stays quarantined for the record; the copy is announced once, like any accepted event.
        var listed = await ObservationsAsync(lab);
        Assert.Equal(["accepted", "quarantined"], listed.Select(o => o.Validation).Order());
        Assert.Null(listed.Single(o => o.Validation == "quarantined").RecheckOf);
        Assert.False(listed.Single(o => o.Validation == "accepted").Recheckable);
        Assert.Equal(1, await CountAsync(lab.Tenant, (db, t) => db.OutboxMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == t && m.Type == "evidence.received")));
        Assert.Equal(2, await AuditedAsync(lab.Tenant, "ingest.rechecked"));

        var degraded = await HealthAsync(lab);
        Assert.Equal(("degraded", 1, 1), (degraded.State, degraded.Accepted, degraded.Quarantined));
        Assert.All(degraded.Onboarding, s => Assert.True(s.Done, s.Step));

        // A resend of what is already stored is reported by the dry run, without storing anything.
        var resent = await Expect<DryRunResult>(await lab.Collector.PostAsync(U("/api/v1/ingest/events/dry-run"), Json(first)));
        Assert.Equal(("same", "resolved"), (resent.AlreadyReceived, resent.Node));
        first["observedAt"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        Assert.Equal("conflict", (await Expect<DryRunResult>(await lab.Collector.PostAsync(U("/api/v1/ingest/events/dry-run"), Json(first)))).AlreadyReceived);
        Assert.Equal(2, await StoredAsync(lab.Tenant));
    }

    [Fact]
    public async Task Only_configuration_problems_can_be_rechecked_and_a_source_that_lost_its_scope_cannot_be()
    {
        var lab = await LabAsync();
        await Expect<JsonObject>(await lab.Admin.PostAsync(U($"/api/v1/sources/{lab.Source}/activate"), null));

        // A time in the future never becomes evidence by waiting for it.
        var future = Runtime("future-1", minutesAgo: -60);
        var inFuture = await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"), Json(future)), HttpStatusCode.Accepted);
        Assert.Equal(["observed_in_future"], inFuture.ValidationReasons);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/observations/{inFuture.EvidenceId}/recheck"), null)).StatusCode);

        // An accepted observation has nothing to recheck.
        var fine = await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"), Json(Runtime("fine-1"))), HttpStatusCode.Accepted);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/observations/{fine.EvidenceId}/recheck"), null)).StatusCode);

        // A method the policy did not list is curable, but not for a source an administrator suspended meanwhile.
        var method = await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"), Json(Runtime("method-1", method: "homegrown-v1"))),
            HttpStatusCode.Accepted);
        Assert.Equal(["method_not_in_policy"], method.ValidationReasons);
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/suspend"), new { reason = "Investigating" }));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/observations/{method.EvidenceId}/recheck"), null)).StatusCode);
        Assert.Equal(1, await AuditedAsync(lab.Tenant, "ingest.recheck_refused"));
        Assert.Equal("suspended", (await HealthAsync(lab)).State);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.PostAsync(U($"/api/v1/observations/{Guid.NewGuid()}/recheck"), null)).StatusCode);
    }

    [Fact]
    public async Task A_source_that_goes_silent_is_reported_and_a_refusal_shows_as_its_last_error()
    {
        var lab = await LabAsync();
        await Expect<JsonObject>(await lab.Admin.PostAsync(U($"/api/v1/sources/{lab.Source}/activate"), null));
        await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"), Json(Runtime("ok-1"))), HttpStatusCode.Accepted);
        Assert.Equal("healthy", (await HealthAsync(lab)).State);

        // A kind it may not send is refused and audited; the status shows it as the last error.
        var change = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = "change-1",
            ["kind"] = "change",
            ["installationExternalId"] = "lab-install-01",
            ["nodeExternalId"] = "lab-node-A",
            ["observedAt"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["change"] = new JsonObject { ["type"] = "deployment" },
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Collector.PostAsync(U("/api/v1/ingest/events"), Json(change))).StatusCode);
        var refused = await HealthAsync(lab);
        Assert.Equal(("degraded", "kind_not_allowed"), (refused.State, refused.LastDenial!.Reason));

        // No call for more than a day (moved back in the database): silent, here and on the overview.
        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("UPDATE aftory.sources SET last_seen_at = now() - interval '25 hours' WHERE id = @id", connection);
            command.Parameters.AddWithValue("id", lab.Source);
            await command.ExecuteNonQueryAsync();
        }

        var silent = await HealthAsync(lab);
        Assert.Equal("silent", silent.State);
        Assert.NotNull(silent.LastAcceptedAt);
        var overview = await Expect<OverviewDto>(await lab.Admin.GetAsync(U("/api/v1/overview")));
        Assert.Equal("silent", overview.Sources.Single(s => s.Id == lab.Source).Issue);
        Assert.Contains((await Expect<Status>(await lab.Admin.GetAsync(U("/api/v1/integrations/status")))).Sources, s => s.SourceId == lab.Source && s.State == "silent");
    }

    /// <summary>
    /// T-SEC-08: what a source credential can reach is a short, fixed list, and every entry sends data to Aftory or reads
    /// the source's own status and its own newest event. Nothing gives a source, or anyone through it, something to execute.
    /// </summary>
    [Fact]
    public void The_integration_surface_only_receives_data()
    {
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => (Pattern: e.RoutePattern.RawText!, Methods: e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []))
            .Where(r => r.Pattern.StartsWith("/api/v1/integration/", StringComparison.Ordinal) || r.Pattern.StartsWith("/api/v1/ingest/", StringComparison.Ordinal))
            .Select(r => $"{string.Join(",", r.Methods)} {r.Pattern}").Order(StringComparer.Ordinal).ToList();
        Assert.Equal([
            "GET /api/v1/integration/observations/latest",
            "GET /api/v1/integration/source",
            "POST /api/v1/ingest/environment",
            "POST /api/v1/ingest/events",
            "POST /api/v1/ingest/events/dry-run",
            "POST /api/v1/integration/installed-base",
            "POST /api/v1/integration/products/{productExternalId}/releases",
            "POST /api/v1/integration/products/{productExternalId}/releases/{releaseExternalId}/sbom-imports",
        ], routes);
    }
}
