// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Evidence sources, scope, node identities, credentials and policy (FR-040, T-SEC-02, PSCP-020).</summary>
public class SourceTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceDto(Guid Id, string Name, string Type, string Status, string[] AllowedKinds, int TrustRevision, int ScopeEntries,
        int UsableCredentials, int NodeIdentities, string? StatusReason);
    private sealed record ScopeEntry(Guid InstallationId, string InstallationExternalId, Guid? NodeId, string? NodeExternalId);
    private sealed record Identity(Guid Id, string ExternalRef, Guid NodeId, string NodeExternalId);
    private sealed record Credential(Guid Id, string Prefix, string State);
    private sealed record Detail(SourceDto Source, ScopeEntry[] Scope, Identity[] NodeIdentities, Credential[] Credentials);
    private sealed record Issued(Credential Credential, string Token);
    private sealed record Self(Guid SourceId, string Status, string[] AllowedKinds, string CredentialPrefix, bool AcceptsObservations);
    private sealed record Policy(int Revision, int RuntimeValidityHours, int FutureToleranceSeconds, int ConflictWindowMinutes, string[] RuntimeMethods,
        bool IsDefault);
    private sealed record PolicyView(Policy Current, Policy[] History);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid InstallationA, Guid NodeA1, Guid NodeA2, Guid InstallationB, Guid NodeB1);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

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
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-1", name = "Hospital North" }), HttpStatusCode.Created);
        async Task<Guid> Installation(string id) => (await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = id, customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        async Task<Guid> Node(Guid installation, string id) => (await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"),
            new { externalId = id, nodeType = "server" }), HttpStatusCode.Created)).Id;
        var a = await Installation("lab-install-01");
        var b = await Installation("lab-install-02");
        return new Lab(tenant, client, a, await Node(a, "lab-node-A"), await Node(a, "lab-node-B"), b, await Node(b, "lab-node-A"));
    }

    private static async Task<Detail> SourceAsync(HttpClient admin, string name = "Lab collector", params string[] kinds) =>
        await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name, type = "collector", allowedKinds = kinds.Length == 0 ? new[] { "runtime", "change" } : kinds }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> ScopeAsync(HttpClient admin, Guid source, Guid[] installations, Guid[]? nodes = null) =>
        admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = installations, nodeIds = nodes ?? [] });

    private HttpClient Integration(string token)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private Task<NodeResolution> ResolveAsync(Guid tenant, Guid source, string installation, string node) =>
        factory.InTenantAsync(tenant, sp => sp.GetRequiredService<SourceDirectory>().ResolveNodeAsync(source, installation, node, CancellationToken.None));

    private async Task<List<string>> AuditAsync(Guid tenant, string action)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var rows = await db.AuditEvents.Where(a => a.TenantId == tenant && a.Action == action).OrderBy(a => a.OccurredAt).Select(a => a.Details).ToListAsync();
        return rows.Select(d => d ?? "").ToList();
    }

    [Fact]
    public async Task A_new_source_is_trusted_with_nothing_until_an_administrator_scopes_and_activates_it()
    {
        var lab = await LabAsync();
        var created = await SourceAsync(lab.Admin);
        var id = created.Source.Id;

        var early = await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/activate"), null);
        var pendingResolution = await ResolveAsync(lab.Tenant, id, "lab-install-01", "lab-node-A");
        await Expect<Detail>(await ScopeAsync(lab.Admin, id, [lab.InstallationA]));
        var active = await Expect<Detail>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/activate"), null));

        Assert.Equal(("pending", 0), (created.Source.Status, created.Source.ScopeEntries));
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal(NodeResolutionStatus.OutOfScope, pendingResolution.Status); // the node exists, the source has no say over it
        Assert.Equal("active", active.Source.Status);
        Assert.Equal(["lab-install-01"], active.Scope.Select(s => s.InstallationExternalId));

        var inScope = await ResolveAsync(lab.Tenant, id, "lab-install-01", "lab-node-B");
        var otherInstallation = await ResolveAsync(lab.Tenant, id, "lab-install-02", "lab-node-A");
        var unknown = await ResolveAsync(lab.Tenant, id, "lab-install-01", "lab-node-Z");
        Assert.Equal((NodeResolutionStatus.Resolved, lab.NodeA2, "registry"), (inScope.Status, inScope.NodeId, inScope.Via));
        Assert.Equal(NodeResolutionStatus.OutOfScope, otherInstallation.Status);
        Assert.Equal(NodeResolutionStatus.Unmapped, unknown.Status);

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var source = await db.Sources.IgnoreQueryFilters().SingleAsync(s => s.Id == id);
        Assert.True(SourceDirectory.Permits(source, EvidenceKinds.Runtime));
        Assert.False(SourceDirectory.Permits(source, EvidenceKinds.Download));
        Assert.Equal(2, await db.OutboxMessages.IgnoreQueryFilters().CountAsync(m => m.TenantId == lab.Tenant && m.Type == "source.trust_changed"));
    }

    [Fact]
    public async Task A_node_level_scope_covers_only_that_node()
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;

        var detail = await Expect<Detail>(await ScopeAsync(lab.Admin, id, [], [lab.NodeA1]));

        Assert.Equal([("lab-install-01", "lab-node-A")], detail.Scope.Select(s => (s.InstallationExternalId, s.NodeExternalId!)));
        Assert.Equal(NodeResolutionStatus.Resolved, (await ResolveAsync(lab.Tenant, id, "lab-install-01", "lab-node-A")).Status);
        Assert.Equal(NodeResolutionStatus.OutOfScope, (await ResolveAsync(lab.Tenant, id, "lab-install-01", "lab-node-B")).Status);
        var unknownNode = await ScopeAsync(lab.Admin, id, [], [Guid.NewGuid()]);
        Assert.Equal(HttpStatusCode.BadRequest, unknownNode.StatusCode);
    }

    [Fact]
    public async Task Credentials_are_shown_once_and_revoked_or_expired_ones_are_refused_and_audited()
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;
        var first = await Expect<Issued>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/credentials"), new { expiresInDays = 90 }), HttpStatusCode.Created);
        var second = await Expect<Issued>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null), HttpStatusCode.Created);
        var third = await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null);

        var self = await Expect<Self>(await Integration(first.Token).GetAsync(U("/api/v1/integration/source")));
        Assert.Equal((id, "pending", false), (self.SourceId, self.Status, self.AcceptsObservations));
        Assert.StartsWith("aft_src_", first.Token, StringComparison.Ordinal);
        Assert.Equal(first.Token[..12], first.Credential.Prefix);
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode); // at most two at a time: issue, switch, revoke

        var detail = await Expect<Detail>(await lab.Admin.GetAsync(U($"/api/v1/sources/{id}")));
        Assert.DoesNotContain(first.Token, JsonSerializer.Serialize(detail), StringComparison.Ordinal);
        Assert.All(await AuditAsync(lab.Tenant, "source.credential_issued"), d => Assert.DoesNotContain(first.Token[12..], d, StringComparison.Ordinal));

        await Expect<Credential>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials/{first.Credential.Id}/revoke"), null));
        var revoked = await Integration(first.Token).GetAsync(U("/api/v1/integration/source"));
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE aftory.source_credentials SET expires_at = now() - interval '1 minute' WHERE id = {second.Credential.Id}");
        }

        var expired = await Integration(second.Token).GetAsync(U("/api/v1/integration/source"));
        var forged = await Integration("aft_src_" + new string('A', 43)).GetAsync(U("/api/v1/integration/source"));

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (revoked.StatusCode, expired.StatusCode, forged.StatusCode));
        Assert.Equal("Bearer", revoked.Headers.WwwAuthenticate.Single().Scheme);
        var denied = await AuditAsync(lab.Tenant, "integration.denied");
        Assert.Contains(denied, d => d.Contains("credential_revoked", StringComparison.Ordinal));
        Assert.Contains(denied, d => d.Contains("credential_expired", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_source_token_is_not_a_user_and_a_user_session_is_not_a_source()
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;
        var token = (await Expect<Issued>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null), HttpStatusCode.Created)).Token;
        var integration = Integration(token);
        integration.DefaultRequestHeaders.Add("X-Aftory-Tenant", lab.Tenant.ToString());

        Assert.Equal(HttpStatusCode.Unauthorized, (await integration.GetAsync(U("/api/v1/products"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await integration.GetAsync(U($"/api/v1/sources/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await lab.Admin.GetAsync(U("/api/v1/integration/source"))).StatusCode);
    }

    [Fact]
    public async Task Suspending_keeps_the_credential_but_stops_observations_and_revoking_ends_everything()
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;
        await Expect<Detail>(await ScopeAsync(lab.Admin, id, [lab.InstallationA]));
        await Expect<Detail>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/activate"), null));
        var token = (await Expect<Issued>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null), HttpStatusCode.Created)).Token;

        var noReason = await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/suspend"), new { reason = "" });
        var suspended = await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/suspend"), new { reason = "Collector host reimaged" }));
        var selfSuspended = await Expect<Self>(await Integration(token).GetAsync(U("/api/v1/integration/source")));
        var revoked = await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/revoke"), new { reason = "Credential leaked in a log" }));
        var afterRevoke = await Integration(token).GetAsync(U("/api/v1/integration/source"));
        var reactivate = await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/activate"), null);
        var newCredential = await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null);

        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(("suspended", "Collector host reimaged"), (suspended.Source.Status, suspended.Source.StatusReason));
        Assert.Equal(("suspended", false), (selfSuspended.Status, selfSuspended.AcceptsObservations));
        Assert.Equal("revoked", revoked.Source.Status);
        Assert.All(revoked.Credentials, c => Assert.Equal("revoked", c.State));
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (reactivate.StatusCode, newCredential.StatusCode));
        Assert.True(revoked.Source.TrustRevision > suspended.Source.TrustRevision);
        Assert.Contains(await AuditAsync(lab.Tenant, "integration.denied"), d => d.Contains("source_revoked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_source_speaks_about_nodes_under_its_own_names_only_through_mappings_an_administrator_made()
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;
        await Expect<Detail>(await ScopeAsync(lab.Admin, id, [lab.InstallationA]));

        var outside = await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/node-identities"), new { externalRef = "host-9c1e", nodeId = lab.NodeB1 });
        var mapped = await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/node-identities"),
            new { externalRef = "host-7f3a", nodeId = lab.NodeA1 }), HttpStatusCode.Created);
        var duplicate = await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/node-identities"), new { externalRef = "host-7f3a", nodeId = lab.NodeA2 });
        var badRef = await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/node-identities"), new { externalRef = " spaced out", nodeId = lab.NodeA2 });

        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badRef.StatusCode);
        var identity = Assert.Single(mapped.NodeIdentities);
        Assert.Equal(("host-7f3a", "lab-node-A"), (identity.ExternalRef, identity.NodeExternalId));

        var viaMapping = await ResolveAsync(lab.Tenant, id, "lab-install-01", "host-7f3a");
        var wrongInstallation = await ResolveAsync(lab.Tenant, id, "lab-install-02", "host-7f3a");
        Assert.Equal((NodeResolutionStatus.Resolved, lab.NodeA1, "identity"), (viaMapping.Status, viaMapping.NodeId, viaMapping.Via));
        Assert.Equal(NodeResolutionStatus.Mismatch, wrongInstallation.Status);

        await Expect<Detail>(await ScopeAsync(lab.Admin, id, [lab.InstallationB]));
        Assert.Equal(NodeResolutionStatus.OutOfScope, (await ResolveAsync(lab.Tenant, id, "lab-install-01", "host-7f3a")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await lab.Admin.DeleteAsync(U($"/api/v1/sources/{id}/node-identities/{identity.Id}"))).StatusCode);
        Assert.Equal(NodeResolutionStatus.Unmapped, (await ResolveAsync(lab.Tenant, id, "lab-install-01", "host-7f3a")).Status);
    }

    [Fact]
    public async Task Only_administrators_manage_sources_security_managers_read_and_other_tenants_see_nothing()
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;
        var security = await factory.UserAsync("security");
        await factory.AddMemberAsync(lab.Tenant, security, Role.SecurityManager);
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(lab.Tenant, op, Role.Operator);
        var sm = await factory.SessionAsync(security);
        var operatorClient = await factory.SessionAsync(op);
        var other = await LabAsync();

        Assert.Equal(HttpStatusCode.OK, (await sm.GetAsync(U($"/api/v1/sources/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sm.GetAsync(U("/api/v1/evidence-policy"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sm.PostAsJsonAsync(U("/api/v1/sources"), new { name = "x", type = "other", allowedKinds = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sm.PostAsync(U($"/api/v1/sources/{id}/credentials"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorClient.GetAsync(U("/api/v1/sources"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/sources/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null)).StatusCode);
        var foreignScope = await ScopeAsync(lab.Admin, id, [other.InstallationA]);
        Assert.Equal(HttpStatusCode.BadRequest, foreignScope.StatusCode);
        Assert.Empty((await other.Admin.GetFromJsonAsync<JsonElement>(U("/api/v1/sources"))).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Sources_validate_their_settings_and_names_stay_unique()
    {
        var lab = await LabAsync();
        await SourceAsync(lab.Admin, "Azure DevOps", "pipeline");

        var duplicate = await lab.Admin.PostAsJsonAsync(U("/api/v1/sources"), new { name = "Azure DevOps", type = "pipeline", allowedKinds = new[] { "pipeline" } });
        var badKind = await lab.Admin.PostAsJsonAsync(U("/api/v1/sources"), new { name = "X", type = "other", allowedKinds = new[] { "verified" } });
        var badType = await lab.Admin.PostAsJsonAsync(U("/api/v1/sources"), new { name = "X", type = "magic", allowedKinds = Array.Empty<string>() });
        var tenantField = await lab.Admin.PostAsJsonAsync(U("/api/v1/sources"), new { name = "X", type = "other", allowedKinds = Array.Empty<string>(), tenantId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (badKind.StatusCode, badType.StatusCode, tenantField.StatusCode));
    }

    [Fact]
    public async Task The_evidence_policy_starts_from_documented_defaults_and_changes_only_as_a_new_revision()
    {
        var lab = await LabAsync();
        var initial = await lab.Admin.GetAsync(U("/api/v1/evidence-policy"));
        var view = await Expect<PolicyView>(initial);
        var body = new { runtimeValidityHours = 12, futureToleranceSeconds = 120, conflictWindowMinutes = 30, runtimeMethods = new[] { "application-runtime-manifest-v1" } };

        var missing = await lab.Admin.PutAsJsonAsync(U("/api/v1/evidence-policy"), body);
        var invalid = await Put(new { runtimeValidityHours = 0, futureToleranceSeconds = 120, conflictWindowMinutes = 30, runtimeMethods = new[] { "Bad Method" } }, "0");
        var revised = await Expect<Policy>(await Put(body, "0"));
        var stale = await Put(body, "0");
        var after = await Expect<PolicyView>(await lab.Admin.GetAsync(U("/api/v1/evidence-policy")));

        Assert.Equal((0, 24, 300, 60, true), (view.Current.Revision, view.Current.RuntimeValidityHours, view.Current.FutureToleranceSeconds, view.Current.ConflictWindowMinutes, view.Current.IsDefault));
        Assert.Equal("\"0\"", initial.Headers.ETag!.Tag);
        Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("runtimeMethods", await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal((1, 12, false), (revised.Revision, revised.RuntimeValidityHours, revised.IsDefault));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal((1, 1), (after.Current.Revision, after.History.Length));

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.True(await db.OutboxMessages.IgnoreQueryFilters().AnyAsync(m => m.TenantId == lab.Tenant && m.Type == "policy.changed"));
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE aftory.evidence_policies SET runtime_validity_hours = 720"));

        Task<HttpResponseMessage> Put(object content, string revision)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy")) { Content = JsonContent.Create(content) };
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{revision}\""));
            return lab.Admin.SendAsync(request);
        }
    }

    [Theory]
    [InlineData("DELETE FROM aftory.sources")]
    [InlineData("DELETE FROM aftory.source_credentials")]
    [InlineData("UPDATE aftory.source_credentials SET token_hash = repeat('0', 64)")]
    [InlineData("UPDATE aftory.source_node_identities SET node_id = gen_random_uuid()")]
    public async Task Trust_records_cannot_be_rewritten_with_direct_sql(string sql)
    {
        var lab = await LabAsync();
        var id = (await SourceAsync(lab.Admin)).Source.Id;
        await Expect<Detail>(await ScopeAsync(lab.Admin, id, [lab.InstallationA]));
        await Expect<Issued>(await lab.Admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null), HttpStatusCode.Created);
        await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{id}/node-identities"), new { externalRef = "host-7f3a", nodeId = lab.NodeA1 }),
            HttpStatusCode.Created);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
    }

    [Fact]
    public async Task A_flood_of_requests_without_a_key_is_counted_instead_of_filling_the_audit()
    {
        // Its own process, so refusals of other tests are not in the count.
        await using var fresh = factory.WithWebHostBuilder(_ => { });
        var client = fresh.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        for (var i = 0; i < 60; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri("/api/v1/integration/source", UriKind.Relative))).StatusCode);
        }

        await fresh.Services.GetRequiredService<DeniedAccess>().FlushAsync(all: true, CancellationToken.None);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT count(*) FROM aftory.audit_events WHERE action = 'integration.denied' AND tenant_id IS NULL AND details->>'more' = '50'", connection);
        Assert.Equal(1L, (long)(await query.ExecuteScalarAsync())!);
    }
}
