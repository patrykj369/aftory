// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Customers, installations, nodes and topology (FR-020–022/024) on real PostgreSQL, through the HTTP API.</summary>
public class InstalledBaseTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record PageInfo(int Total, string? NextCursor);
    private sealed record Customer(Guid Id, string ExternalId, string Name, string? CrmRef, string Status, int InstallationsInScope, int InstallationsTotal);
    private sealed record CustomerPage(Customer[] Items, PageInfo Page);
    private sealed record Topology(string State, bool BlocksFixConfirmation, int? Revision, DateTimeOffset? ValidUntil, string? Source, string[] MissingNodeExternalIds);
    private sealed record Installation(Guid Id, string ExternalId, Guid CustomerId, string CustomerName, Guid ProductId, string ProductName, string Environment,
        string? ProcessOwnerRef, string Status, bool InScope, int NodesInScope, Topology Topology);
    private sealed record InstallationPage(Installation[] Items, PageInfo Page);
    private sealed record Node(Guid Id, string ExternalId, Guid InstallationId, string NodeType, string? Role, string Status, bool InScope);
    private sealed record NodePage(Node[] Items, PageInfo Page);
    private sealed record Observation(Guid Id, int Revision, string Source, string[] NodeExternalIds);
    private sealed record HistoryEvent(string SubjectType, string? SubjectExternalId, string Kind, string? Reason, string? Evidence, JsonElement? Changes);
    private sealed record HistoryPage(HistoryEvent[] Items, PageInfo Page);
    private sealed record Problem(string? Detail, Dictionary<string, string[]>? Errors);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private async Task<(Guid Tenant, HttpClient Admin)> TenantAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        return (tenant, await factory.SessionAsync(admin));
    }

    private static async Task<T> Created<T>(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<T> Ok<T>(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>A customer with one production installation of a fresh product.</summary>
    private static async Task<(Guid ProductId, Customer Customer, Installation Installation)> InstallationAsync(HttpClient client, string suffix = "1")
    {
        var product = await Created<JsonElement>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = $"lab-app-{suffix}", name = "Lab App" }));
        var productId = product.GetProperty("id").GetGuid();
        var customer = await Created<Customer>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = $"cust-{suffix}", name = "Hospital North", crmRef = "CRM-77" }));
        var installation = await Created<Installation>(await client.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = $"inst-{suffix}", customerId = customer.Id, productId, environment = "production", processOwnerRef = "ops-team-a" }));
        return (productId, customer, installation);
    }

    private static async Task<Node> NodeAsync(HttpClient client, Guid installationId, string externalId, string nodeType = "server", string? role = null) =>
        await Created<Node>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installationId}/nodes"), new { externalId, nodeType, role }));

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient client, Guid installationId, string[] nodes, string? validUntil = null,
        string confirmedAt = "2026-11-30T09:00:00+01:00", string source = "customer-confirmation") =>
        client.PostAsJsonAsync(U($"/api/v1/installations/{installationId}/topology-observations"),
            new { nodeExternalIds = nodes, confirmedAt, validUntil, source });

    private static Task<Installation> GetAsync(HttpClient client, Guid installationId) =>
        client.GetFromJsonAsync<Installation>(U($"/api/v1/installations/{installationId}"))!;

    [Fact]
    public async Task One_customer_has_many_installations_each_of_one_product()
    {
        var (_, admin) = await TenantAsync();
        var (productId, customer, first) = await InstallationAsync(admin);

        var second = await Created<Installation>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "inst-2", customerId = customer.Id, productId, environment = "staging" }));

        Assert.Equal("Hospital North", first.CustomerName);
        Assert.Equal("Lab App", first.ProductName);
        Assert.Equal("production", first.Environment);
        Assert.Equal("ops-team-a", first.ProcessOwnerRef);
        Assert.Equal("active", first.Status);
        Assert.Null(second.ProcessOwnerRef);
        var page = await admin.GetFromJsonAsync<InstallationPage>(U($"/api/v1/installations?customerId={customer.Id}"));
        Assert.Equal(["inst-1", "inst-2"], page!.Items.Select(i => i.ExternalId));
        var detail = await admin.GetFromJsonAsync<Customer>(U($"/api/v1/customers/{customer.Id}"));
        Assert.Equal(2, detail!.InstallationsInScope);
        Assert.Equal("CRM-77", detail.CrmRef);
    }

    [Fact]
    public async Task External_ids_are_unique_and_validated()
    {
        var (_, admin) = await TenantAsync();
        var (productId, customer, installation) = await InstallationAsync(admin);
        await NodeAsync(admin, installation.Id, "srv-01");

        var dupCustomer = await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-1", name = "Other name" });
        var dupInstallation = await admin.PostAsJsonAsync(U("/api/v1/installations"), new { externalId = "inst-1", customerId = customer.Id, productId, environment = "test" });
        var dupNode = await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "srv-01", nodeType = "vm" });
        var badEnv = await admin.PostAsJsonAsync(U("/api/v1/installations"), new { externalId = "inst-9", customerId = customer.Id, productId, environment = "prod" });
        var badType = await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "srv-02", nodeType = "mainframe" });
        var unknownField = await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-2", name = "X", tenantId = Guid.NewGuid() });
        var unknownCustomer = await admin.PostAsJsonAsync(U("/api/v1/installations"), new { externalId = "inst-8", customerId = Guid.NewGuid(), productId, environment = "test" });

        Assert.Equal(HttpStatusCode.Conflict, dupCustomer.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, dupInstallation.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, dupNode.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badEnv.StatusCode);
        Assert.Contains("environment", (await badEnv.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownField.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownCustomer.StatusCode);
        Assert.Contains("customerId", (await unknownCustomer.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);

        // The same node id in another installation is a different node.
        var other = await Created<Installation>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "inst-2", customerId = customer.Id, productId, environment = "test" }));
        Assert.Equal("srv-01", (await NodeAsync(admin, other.Id, "srv-01")).ExternalId);
    }

    [Fact]
    public async Task Topology_is_unconfirmed_until_confirmed_and_incomplete_when_a_node_appears_later()
    {
        var (_, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        await NodeAsync(admin, installation.Id, "srv-01", role: "app");
        await NodeAsync(admin, installation.Id, "srv-02", role: "app");

        var before = await GetAsync(admin, installation.Id);
        Assert.Equal("unconfirmed", before.Topology.State);
        Assert.True(before.Topology.BlocksFixConfirmation);
        Assert.Equal(["srv-01", "srv-02"], before.Topology.MissingNodeExternalIds);

        var first = await Created<Observation>(await ConfirmAsync(admin, installation.Id, ["srv-02", "srv-01"], "2027-06-30T00:00:00Z"));
        Assert.Equal(1, first.Revision);
        Assert.Equal(["srv-01", "srv-02"], first.NodeExternalIds);
        var confirmed = await GetAsync(admin, installation.Id);
        Assert.Equal("confirmed", confirmed.Topology.State);
        Assert.False(confirmed.Topology.BlocksFixConfirmation);
        Assert.Equal("customer-confirmation", confirmed.Topology.Source);

        // The same confirmation again is idempotent: no new revision.
        var again = await Ok<Observation>(await ConfirmAsync(admin, installation.Id, ["srv-01", "srv-02"], "2027-06-30T00:00:00Z"));
        Assert.Equal(first.Id, again.Id);

        await NodeAsync(admin, installation.Id, "srv-03");
        var incomplete = await GetAsync(admin, installation.Id);
        Assert.Equal("incomplete", incomplete.Topology.State);
        Assert.True(incomplete.Topology.BlocksFixConfirmation);
        Assert.Equal(["srv-03"], incomplete.Topology.MissingNodeExternalIds);

        var second = await Created<Observation>(await ConfirmAsync(admin, installation.Id, ["srv-01", "srv-02", "srv-03"], source: "operator-inventory"));
        Assert.Equal(2, second.Revision);
        Assert.Equal("confirmed", (await GetAsync(admin, installation.Id)).Topology.State);
        var list = await admin.GetFromJsonAsync<Observation[]>(U($"/api/v1/installations/{installation.Id}/topology-observations"));
        Assert.Equal([2, 1], list!.Select(o => o.Revision));
    }

    [Fact]
    public async Task An_expired_confirmation_blocks_fix_confirmation()
    {
        var (tenant, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        var node = await NodeAsync(admin, installation.Id, "srv-01");
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var observation = Guid.NewGuid();
        // Recorded long ago with a validity that has since passed; the API refuses to record one already expired.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO aftory.topology_observations (id, tenant_id, installation_id, revision, source, confirmed_at, valid_until, recorded_at)
            VALUES ({observation}, {tenant}, {installation.Id}, 1, 'customer_confirmation', now() - interval '400 days', now() - interval '35 days', now() - interval '400 days');
            INSERT INTO aftory.topology_observation_nodes (tenant_id, observation_id, node_id) VALUES ({tenant}, {observation}, {node.Id});
            """);

        var expired = await GetAsync(admin, installation.Id);

        Assert.Equal("expired", expired.Topology.State);
        Assert.True(expired.Topology.BlocksFixConfirmation);
        var refused = await ConfirmAsync(admin, installation.Id, ["srv-01"], validUntil: "2026-01-01T00:00:00Z", confirmedAt: "2025-06-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("validUntil", (await refused.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);
    }

    [Fact]
    public async Task A_confirmation_naming_unknown_or_decommissioned_nodes_is_refused()
    {
        var (_, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        await NodeAsync(admin, installation.Id, "srv-01");
        var old = await NodeAsync(admin, installation.Id, "srv-old");
        await Ok<Node>(await admin.PostAsJsonAsync(U($"/api/v1/nodes/{old.Id}/decommission"), new { reason = "Replaced", evidence = "CHG-1042" }));

        var unknown = await ConfirmAsync(admin, installation.Id, ["srv-01", "srv-99"]);
        var removed = await ConfirmAsync(admin, installation.Id, ["srv-01", "srv-old"]);
        var future = await ConfirmAsync(admin, installation.Id, ["srv-01"], confirmedAt: "2099-01-01T00:00:00Z");
        var noOffset = await ConfirmAsync(admin, installation.Id, ["srv-01"], confirmedAt: "2026-11-30T09:00:00");
        var duplicate = await ConfirmAsync(admin, installation.Id, ["srv-01", "srv-01"]);
        var badSource = await ConfirmAsync(admin, installation.Id, ["srv-01"], source: "rumour");

        Assert.Contains("srv-99", string.Join(" ", (await unknown.Content.ReadFromJsonAsync<Problem>())!.Errors!["nodeExternalIds"]));
        Assert.Contains("decommissioned", string.Join(" ", (await removed.Content.ReadFromJsonAsync<Problem>())!.Errors!["nodeExternalIds"]));
        Assert.Contains("confirmedAt", (await future.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);
        Assert.Contains("confirmedAt", (await noOffset.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);
        Assert.Contains("nodeExternalIds", (await duplicate.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);
        Assert.Contains("source", (await badSource.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys);
        Assert.Null((await GetAsync(admin, installation.Id)).Topology.Revision);
    }

    [Fact]
    public async Task A_withdrawal_without_evidence_keeps_the_unit_in_scope()
    {
        var (_, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        var node = await NodeAsync(admin, installation.Id, "srv-01");
        await NodeAsync(admin, installation.Id, "srv-02");
        await Created<Observation>(await ConfirmAsync(admin, installation.Id, ["srv-01", "srv-02"]));

        var pending = await Ok<Node>(await admin.PostAsJsonAsync(U($"/api/v1/nodes/{node.Id}/decommission"), new { reason = "Customer says it was switched off" }));
        Assert.Equal("withdrawal_pending", pending.Status);
        Assert.True(pending.InScope);
        var stillTwo = await GetAsync(admin, installation.Id);
        Assert.Equal(2, stillTwo.NodesInScope);
        Assert.Equal("confirmed", stillTwo.Topology.State);

        var done = await Ok<Node>(await admin.PostAsJsonAsync(U($"/api/v1/nodes/{node.Id}/decommission"),
            new { reason = "Switched off", evidence = "Signed decommission protocol DP-2026-118" }));
        Assert.Equal("decommissioned", done.Status);
        Assert.False(done.InScope);
        var one = await GetAsync(admin, installation.Id);
        Assert.Equal(1, one.NodesInScope);
        // The confirmed scope still covers every node left in scope.
        Assert.Equal("confirmed", one.Topology.State);

        // The node stays listed with its history; nothing is deleted.
        var nodes = await admin.GetFromJsonAsync<NodePage>(U($"/api/v1/installations/{installation.Id}/nodes"));
        Assert.Equal(2, nodes!.Page.Total);
        var history = await admin.GetFromJsonAsync<HistoryPage>(U($"/api/v1/installations/{installation.Id}/history"));
        var kinds = history!.Items.Where(e => e.SubjectExternalId == "srv-01").Select(e => e.Kind).ToList();
        Assert.Equal(["decommissioned", "withdrawal_requested", "created"], kinds);
        var decommission = history.Items.First(e => e.Kind == "decommissioned");
        Assert.Equal("Signed decommission protocol DP-2026-118", decommission.Evidence);
        Assert.Equal("Switched off", decommission.Reason);
    }

    [Fact]
    public async Task A_decommissioned_installation_leaves_scope_and_accepts_no_new_nodes_until_reinstated()
    {
        var (_, admin) = await TenantAsync();
        var (_, customer, installation) = await InstallationAsync(admin);
        await NodeAsync(admin, installation.Id, "srv-01");

        var missingReason = await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/decommission"), new { evidence = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);

        var gone = await Ok<Installation>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/decommission"),
            new { reason = "Contract ended", evidence = "Termination letter 2026-11-15" }));
        Assert.Equal("decommissioned", gone.Status);
        Assert.False(gone.InScope);
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "srv-02", nodeType = "vm" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ConfirmAsync(admin, installation.Id, ["srv-01"])).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<InstallationPage>(U("/api/v1/installations")))!.Items);
        Assert.Single((await admin.GetFromJsonAsync<InstallationPage>(U("/api/v1/installations?includeDecommissioned=true")))!.Items);
        Assert.Equal(0, (await admin.GetFromJsonAsync<Customer>(U($"/api/v1/customers/{customer.Id}")))!.InstallationsInScope);

        var back = await Ok<Installation>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/reinstate"), new { reason = "Contract renewed" }));
        Assert.Equal("active", back.Status);
        await NodeAsync(admin, installation.Id, "srv-02");
    }

    [Fact]
    public async Task A_customer_with_installations_in_scope_cannot_be_archived()
    {
        var (_, admin) = await TenantAsync();
        var (productId, customer, installation) = await InstallationAsync(admin);

        var refused = await admin.PostAsJsonAsync(U($"/api/v1/customers/{customer.Id}/archive"), new { reason = "Left" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        await Ok<Installation>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/decommission"), new { reason = "Left", evidence = "Letter" }));
        var archived = await Ok<Customer>(await admin.PostAsJsonAsync(U($"/api/v1/customers/{customer.Id}/archive"), new { reason = "Left" }));
        Assert.Equal("archived", archived.Status);
        Assert.Equal(1, archived.InstallationsTotal);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "inst-new", customerId = customer.Id, productId, environment = "test" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/reinstate"), new { reason = "Back" })).StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<CustomerPage>(U("/api/v1/customers")))!.Items);

        var history = await admin.GetFromJsonAsync<HistoryPage>(U($"/api/v1/customers/{customer.Id}/history"));
        Assert.Equal(["archived", "created"], history!.Items.Select(e => e.Kind));
    }

    [Fact]
    public async Task Edits_are_recorded_with_what_changed()
    {
        var (_, admin) = await TenantAsync();
        var (_, customer, installation) = await InstallationAsync(admin);
        var node = await NodeAsync(admin, installation.Id, "srv-01", role: "app");

        var renamed = await Ok<Customer>(await admin.PatchAsJsonAsync(U($"/api/v1/customers/{customer.Id}"), new { name = "Hospital North-East", crmRef = "" }));
        var moved = await Ok<Installation>(await admin.PatchAsJsonAsync(U($"/api/v1/installations/{installation.Id}"), new { environment = "staging" }));
        var retyped = await Ok<Node>(await admin.PatchAsJsonAsync(U($"/api/v1/nodes/{node.Id}"), new { nodeType = "vm", role = "db" }));
        var immutable = await admin.PatchAsJsonAsync(U($"/api/v1/nodes/{node.Id}"), new { externalId = "srv-99" });

        Assert.Equal("Hospital North-East", renamed.Name);
        Assert.Null(renamed.CrmRef);
        Assert.Equal("staging", moved.Environment);
        Assert.Equal("ops-team-a", moved.ProcessOwnerRef);
        Assert.Equal(("vm", "db"), (retyped.NodeType, retyped.Role));
        Assert.Equal(HttpStatusCode.BadRequest, immutable.StatusCode);
        var history = await admin.GetFromJsonAsync<HistoryPage>(U($"/api/v1/installations/{installation.Id}/history"));
        var envChange = history!.Items.First(e => e.SubjectType == "installation" && e.Kind == "updated").Changes!.Value.GetProperty("environment");
        Assert.Equal("production", envChange.GetProperty("from").GetString());
        Assert.Equal("staging", envChange.GetProperty("to").GetString());
    }

    [Theory]
    [InlineData(Role.Viewer, false)]
    [InlineData(Role.Operator, true)]
    [InlineData(Role.SecurityManager, true)]
    public async Task Viewers_read_but_do_not_change_the_installed_base(Role role, bool canWrite)
    {
        var (tenant, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        var user = await factory.UserAsync("member");
        await factory.AddMemberAsync(tenant, user, role);
        var member = await factory.SessionAsync(user);

        var read = await member.GetAsync(U($"/api/v1/installations/{installation.Id}"));
        var customer = await member.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-x", name = "X" });
        var node = await member.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "srv-x", nodeType = "vm" });
        var decommission = await member.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/decommission"), new { reason = "r" });

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.Created : HttpStatusCode.Forbidden, customer.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.Created : HttpStatusCode.Forbidden, node.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.OK : HttpStatusCode.Forbidden, decommission.StatusCode);
    }

    [Fact]
    public async Task Another_tenants_installed_base_looks_missing()
    {
        var (_, alice) = await TenantAsync();
        var (_, bob) = await TenantAsync();
        var (productId, customer, installation) = await InstallationAsync(alice);
        var node = await NodeAsync(alice, installation.Id, "srv-01");
        var (_, bobCustomer, _) = await InstallationAsync(bob, "b");

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/customers/{customer.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/installations/{installation.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/installations/{installation.Id}/nodes"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/installations/{installation.Id}/history"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/nodes/{node.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync(U($"/api/v1/nodes/{node.Id}/decommission"), new { reason = "r", evidence = "e" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ConfirmAsync(bob, installation.Id, ["srv-01"])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "x", nodeType = "vm" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PatchAsJsonAsync(U($"/api/v1/customers/{customer.Id}"), new { name = "Mine" })).StatusCode);

        // Bob cannot attach his installation to Alice's product, even knowing its id.
        var foreign = await bob.PostAsJsonAsync(U("/api/v1/installations"), new { externalId = "steal", customerId = bobCustomer.Id, productId, environment = "test" });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.Equal(["inst-b"], (await bob.GetFromJsonAsync<InstallationPage>(U("/api/v1/installations")))!.Items.Select(i => i.ExternalId));
    }

    [Theory]
    [InlineData("UPDATE aftory.nodes SET external_id = 'renamed'")]
    [InlineData("UPDATE aftory.nodes SET installation_id = gen_random_uuid()")]
    [InlineData("DELETE FROM aftory.nodes")]
    [InlineData("UPDATE aftory.installations SET customer_id = gen_random_uuid()")]
    [InlineData("UPDATE aftory.installations SET product_id = gen_random_uuid()")]
    [InlineData("DELETE FROM aftory.installations")]
    [InlineData("UPDATE aftory.customers SET external_id = 'renamed'")]
    [InlineData("DELETE FROM aftory.customers")]
    [InlineData("UPDATE aftory.topology_observations SET valid_until = NULL")]
    [InlineData("DELETE FROM aftory.topology_observation_nodes")]
    [InlineData("UPDATE aftory.installed_base_events SET reason = 'rewritten'")]
    [InlineData("DELETE FROM aftory.installed_base_events")]
    [InlineData("TRUNCATE aftory.installed_base_events")]
    public async Task Identities_and_history_cannot_be_rewritten_even_with_direct_sql(string sql)
    {
        var (_, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        await NodeAsync(admin, installation.Id, "srv-01");
        await Created<Observation>(await ConfirmAsync(admin, installation.Id, ["srv-01"]));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteAsOwnerAsync(sql));

        Assert.Contains("immutable", ex.MessageText);
    }

    [Fact]
    public async Task A_version_is_declared_changed_and_cleared_with_its_history_and_wrong_input_is_refused()
    {
        var (_, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        var node = await NodeAsync(admin, installation.Id, "srv-01");
        var other = await Created<JsonElement>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "other-app", name = "Other" }));
        var foreign = await Created<JsonElement>(await admin.PostAsync(U($"/api/v1/products/{other.GetProperty("id").GetGuid()}/releases"), new StringContent(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")), System.Text.Encoding.UTF8, "application/json")));
        var path = U($"/api/v1/nodes/{node.Id}/declared-version");
        async Task<string[]> RefusedAsync(object body)
        {
            var response = await admin.PutAsJsonAsync(path, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return [.. (await response.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys];
        }

        Assert.Equal(["releaseId"], await RefusedAsync(new { releaseId = foreign.GetProperty("id").GetGuid() }));
        Assert.Equal(["version"], await RefusedAsync(new { releaseId = Guid.NewGuid(), version = "2.3" }));
        Assert.Equal(["version"], await RefusedAsync(new { version = new string('x', 101) }));
        Assert.Equal(["installedOn"], await RefusedAsync(new { installedOn = "2026-03-01" }));
        Assert.Equal(["installedOn"], await RefusedAsync(new { version = "2.3", installedOn = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }));

        await Ok<JsonElement>(await admin.PutAsJsonAsync(path, new { version = " 2.3 ", installedOn = "2026-03-01" }));
        await Ok<JsonElement>(await admin.PutAsJsonAsync(path, new { version = "2.3", installedOn = "2026-03-01" }));
        await Ok<JsonElement>(await admin.PutAsJsonAsync(path, new { version = "2.4" }));
        var cleared = await Ok<JsonElement>(await admin.PutAsJsonAsync(path, new { }));

        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("declaration").ValueKind);
        var list = await admin.GetFromJsonAsync<JsonElement>(U($"/api/v1/installations/{installation.Id}/declared-versions"));
        Assert.Equal(0, list.GetProperty("items").GetArrayLength());
        var history = await admin.GetFromJsonAsync<HistoryPage>(U($"/api/v1/installations/{installation.Id}/history"));
        var declared = history!.Items.Where(e => e.Kind == "version_declared").Select(e => e.Changes!.Value.GetProperty("version")).ToList();
        Assert.Equal([("2.4", null), ("2.3", "2.4"), (null, "2.3")], declared.Select(c => (c.GetProperty("from").GetString(), c.GetProperty("to").GetString())));
    }

    [Fact]
    public async Task Status_and_editable_fields_can_still_change_in_sql()
    {
        var (_, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        var updated = await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE aftory.installations SET process_owner_ref = 'ops-b' WHERE id = {installation.Id}");

        Assert.Equal(1, updated);
    }

    [Fact]
    public async Task Every_change_is_audited_and_announced_for_scope_recalculation()
    {
        var (tenant, admin) = await TenantAsync();
        var (_, _, installation) = await InstallationAsync(admin);
        await NodeAsync(admin, installation.Id, "srv-01");
        await Created<Observation>(await ConfirmAsync(admin, installation.Id, ["srv-01"]));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        var actions = await db.AuditEvents.IgnoreQueryFilters().Where(a => a.TenantId == tenant).Select(a => a.Action).ToListAsync();
        var events = await db.OutboxMessages.IgnoreQueryFilters().Where(o => o.TenantId == tenant && o.Type == "installation.scope_changed").CountAsync();

        Assert.Contains("customer.created", actions);
        Assert.Contains("installation.created", actions);
        Assert.Contains("node.created", actions);
        Assert.Contains("topology.confirmed", actions);
        Assert.Equal(3, events);
    }
}
