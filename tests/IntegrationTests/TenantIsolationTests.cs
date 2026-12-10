// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>T-SEC-01 (cross-tenant access) and RBAC on the first tenant resources.</summary>
public class TenantIsolationTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Membership(Guid TenantId, string Slug, string Name, string[] Roles);
    private sealed record Me(object User, Membership[] Memberships);
    private sealed record Member(Guid UserId, string[] Roles, string Status);
    private sealed record MemberPage(Member[] Items);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task Anonymous_requests_get_401_not_a_redirect()
    {
        var client = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(U("/api/v1/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(U("/api/v1/tenant/members"))).StatusCode);
    }

    [Fact]
    public async Task Me_lists_only_the_callers_own_memberships()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        var ta = await factory.TenantAsync(alice);
        await factory.TenantAsync(bob);

        var me = await (await factory.SessionAsync(alice)).GetFromJsonAsync<Me>(U("/api/v1/me"));

        var only = Assert.Single(me!.Memberships);
        Assert.Equal(ta, only.TenantId);
        Assert.Equal(["administrator"], only.Roles);
    }

    [Fact]
    public async Task Selecting_another_tenant_answers_404_like_a_missing_one()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        await factory.TenantAsync(alice);
        var tb = await factory.TenantAsync(bob);
        var client = await factory.SessionAsync(alice);

        using var foreign = new HttpRequestMessage(HttpMethod.Get, U("/api/v1/tenant/members"));
        foreign.Headers.Add("X-Aftory-Tenant", tb.ToString());
        using var missing = new HttpRequestMessage(HttpMethod.Get, U("/api/v1/tenant/members"));
        missing.Headers.Add("X-Aftory-Tenant", Guid.NewGuid().ToString());

        var a = await client.SendAsync(foreign);
        var b = await client.SendAsync(missing);

        Assert.Equal(HttpStatusCode.NotFound, a.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, b.StatusCode);
        Assert.DoesNotContain(tb.ToString(), await a.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Members_of_another_tenant_cannot_be_listed_changed_or_revoked()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        var carol = await factory.UserAsync("carol");
        await factory.TenantAsync(alice);
        var tb = await factory.TenantAsync(bob);
        await factory.AddMemberAsync(tb, carol, Role.Operator);
        var client = await factory.SessionAsync(alice);

        var page = await client.GetFromJsonAsync<MemberPage>(U("/api/v1/tenant/members"));
        var revoke = await client.PostAsync(U($"/api/v1/tenant/members/{carol}/revoke"), null);
        var roles = await client.PutAsJsonAsync(U($"/api/v1/tenant/members/{carol}/roles"), new { roles = new[] { "viewer" } });

        Assert.DoesNotContain(page!.Items, m => m.UserId == carol || m.UserId == bob);
        Assert.Equal(HttpStatusCode.NotFound, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, roles.StatusCode);
        var carolMe = await (await factory.SessionAsync(carol)).GetFromJsonAsync<Me>(U("/api/v1/me"));
        Assert.Equal(["operator"], Assert.Single(carolMe!.Memberships).Roles);
    }

    [Fact]
    public async Task Tenant_owned_queries_return_nothing_without_a_tenant_scope()
    {
        var alice = await factory.UserAsync("alice");
        await factory.TenantAsync(alice);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        Assert.Empty(await db.Memberships.ToListAsync());
        // Second barrier (PSCP-059): with the application filter switched off, row-level security still returns nothing.
        Assert.Empty(await db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == alice).ToListAsync());
        using (scope.ServiceProvider.GetRequiredService<TenantScope>().CrossTenant())
        {
            Assert.NotEmpty(await db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == alice).ToListAsync());
        }
    }

    [Fact]
    public async Task Tenant_scope_cannot_be_switched_within_a_request()
    {
        var scope = new TenantScope();
        scope.Enter(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => scope.Enter(Guid.NewGuid()));
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData(Role.Viewer, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData(Role.Operator, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData(Role.SecurityManager, HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData(Role.Administrator, HttpStatusCode.OK, HttpStatusCode.Created)]
    public async Task Roles_follow_the_docs_07_matrix(Role role, HttpStatusCode list, HttpStatusCode invite)
    {
        var owner = await factory.UserAsync("owner");
        var member = await factory.UserAsync("member");
        var tenant = await factory.TenantAsync(owner);
        await factory.AddMemberAsync(tenant, member, role);
        var client = await factory.SessionAsync(member);

        Assert.Equal(list, (await client.GetAsync(U("/api/v1/tenant/members"))).StatusCode);
        Assert.Equal(list, (await client.GetAsync(U("/api/v1/tenant/invitations"))).StatusCode);
        Assert.Equal(invite, (await client.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "viewer" } })).StatusCode);
    }

    [Fact]
    public async Task Several_memberships_require_an_explicit_tenant()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        await factory.TenantAsync(alice);
        var tb = await factory.TenantAsync(bob);
        await factory.AddMemberAsync(tb, alice, Role.SecurityManager);

        var plain = await factory.SessionAsync(alice);
        var chosen = await factory.SessionAsync(alice, tb);
        using var malformed = new HttpRequestMessage(HttpMethod.Get, U("/api/v1/tenant/members"));
        malformed.Headers.Add("X-Aftory-Tenant", "not-a-guid");

        Assert.Equal(HttpStatusCode.BadRequest, (await plain.GetAsync(U("/api/v1/tenant/members"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await plain.SendAsync(malformed)).StatusCode);
        var page = await chosen.GetFromJsonAsync<MemberPage>(U("/api/v1/tenant/members"));
        Assert.Contains(page!.Items, m => m.UserId == bob);
        // Security manager in B, administrator only in A: the role does not leak across tenants.
        Assert.Equal(HttpStatusCode.Forbidden, (await chosen.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "viewer" } })).StatusCode);
    }

    [Fact]
    public async Task Revoked_membership_ends_access_within_the_active_session()
    {
        var admin = await factory.UserAsync("admin");
        var sm = await factory.UserAsync("sm");
        var tenant = await factory.TenantAsync(admin);
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var smClient = await factory.SessionAsync(sm);
        Assert.Equal(HttpStatusCode.OK, (await smClient.GetAsync(U("/api/v1/tenant/members"))).StatusCode);

        var revoke = await (await factory.SessionAsync(admin)).PostAsync(U($"/api/v1/tenant/members/{sm}/revoke"), null);

        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await smClient.GetAsync(U("/api/v1/tenant/members"))).StatusCode);
        using var explicitTenant = new HttpRequestMessage(HttpMethod.Get, U("/api/v1/tenant/members"));
        explicitTenant.Headers.Add("X-Aftory-Tenant", tenant.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await smClient.SendAsync(explicitTenant)).StatusCode);
        Assert.Empty((await smClient.GetFromJsonAsync<Me>(U("/api/v1/me")))!.Memberships);
    }

    [Fact]
    public async Task Removed_role_takes_effect_on_the_next_request()
    {
        var admin = await factory.UserAsync("admin");
        var other = await factory.UserAsync("other");
        var tenant = await factory.TenantAsync(admin);
        await factory.AddMemberAsync(tenant, other, Role.Administrator);
        var otherClient = await factory.SessionAsync(other);

        var change = await (await factory.SessionAsync(admin)).PutAsJsonAsync(U($"/api/v1/tenant/members/{other}/roles"), new { roles = new[] { "viewer" } });

        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherClient.GetAsync(U("/api/v1/tenant/members"))).StatusCode);
    }

    [Fact]
    public async Task The_last_administrator_cannot_be_removed_or_demoted()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(U($"/api/v1/tenant/members/{admin}/revoke"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(U($"/api/v1/tenant/members/{admin}/roles"), new { roles = new[] { "security-manager" } })).StatusCode);
        // Adding a role to oneself while staying administrator is fine.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(U($"/api/v1/tenant/members/{admin}/roles"), new { roles = new[] { "administrator", "security-manager" } })).StatusCode);
    }

    [Fact]
    public async Task Unknown_roles_are_rejected_not_ignored()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);

        var response = await client.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "viewer", "root" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = Array.Empty<string>() })).StatusCode);
    }
}
