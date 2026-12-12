// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-080: IdP groups mapped to roles per organisation. Sign-ins go through the same identity service call as the
/// OIDC callback (groups from the ID token), sessions through the test sign-in. Covers: no mapping no access, other
/// issuer, removal from a group and from the mapping, invited members untouched, sticky manual revocation, last
/// administrator, roles that may read and change the mapping, validation and audit.
/// </summary>
public class IdpRoleMappingTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Rule(string Group, string[] Roles);
    private sealed record Mapping(int Revision, string? Issuer, string GroupsClaim, Rule[] Rules, DateTimeOffset? UpdatedAt, Guid? UpdatedBy);
    private sealed record Saved(Mapping Mapping, int Granted, int Changed, int Revoked);
    private sealed record Member(Guid UserId, string[] Roles, string Status, string Source);
    private sealed record MemberPage(Member[] Items);

    private const string OtherIssuer = "https://other-idp.test/realms/aftory";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private async Task<Guid> SignInAsync(string subject, string[]? groups, string issuer = IdentityFixture.Issuer)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
        return (await identity.SignInAsync(issuer, subject, null, subject, groups, CancellationToken.None)).Id;
    }

    private static async Task<HttpResponseMessage> PutAsync(HttpClient admin, int revision, params Rule[] rules)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/tenant/idp-role-mapping"))
        {
            Content = JsonContent.Create(new { rules }),
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{revision}\"");
        return await admin.SendAsync(request);
    }

    private async Task<(Guid Admin, Guid Tenant, HttpClient Client)> OrganisationAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        return (admin, tenant, await factory.SessionAsync(admin, tenant));
    }

    private static async Task<Member?> MemberAsync(HttpClient admin, Guid user) =>
        (await admin.GetFromJsonAsync<MemberPage>(U("/api/v1/tenant/members")))!.Items.SingleOrDefault(m => m.UserId == user);

    private async Task<string[]> AuditActionsAsync(Guid tenant) =>
        await factory.InTenantAsync(tenant, sp => sp.GetRequiredService<AftoryDbContext>().AuditEvents
            .Where(a => a.TenantId == tenant).OrderBy(a => a.OccurredAt).Select(a => a.Action).ToArrayAsync());

    [Fact]
    public async Task Without_a_mapping_groups_give_no_access()
    {
        var (_, tenant, _) = await OrganisationAsync();
        var user = await SignInAsync($"nomap-{Guid.NewGuid():N}", ["aftory-admins", "everyone"]);

        var client = await factory.SessionAsync(user, tenant);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(U("/api/v1/products"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.SessionAsync(user)).GetAsync(U("/api/v1/products"))).StatusCode);
    }

    [Fact]
    public async Task A_mapped_group_grants_the_union_of_its_roles_at_sign_in_and_is_audited()
    {
        var (admin, tenant, client) = await OrganisationAsync();
        var saved = await PutAsync(client, 0, new Rule("ops", ["operator"]), new Rule("readers", ["viewer"]));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("\"1\"", saved.Headers.ETag?.Tag);

        var subject = $"olga-{Guid.NewGuid():N}";
        var olga = await SignInAsync(subject, ["ops", "readers", "unrelated"]);

        var member = await MemberAsync(client, olga);
        Assert.Equal("active", member!.Status);
        Assert.Equal("idp-mapping", member.Source);
        Assert.Equal(["operator", "viewer"], member.Roles);
        var olgaClient = await factory.SessionAsync(olga, tenant);
        Assert.Equal(HttpStatusCode.OK, (await olgaClient.GetAsync(U("/api/v1/products"))).StatusCode);

        var mapping = await client.GetFromJsonAsync<Mapping>(U("/api/v1/tenant/idp-role-mapping"));
        Assert.Equal(1, mapping!.Revision);
        Assert.Equal(IdentityFixture.Issuer, mapping.Issuer);
        Assert.Equal("groups", mapping.GroupsClaim);
        Assert.Equal(admin, mapping.UpdatedBy);

        var actions = await AuditActionsAsync(tenant);
        Assert.Contains("idp_mapping.changed", actions);
        Assert.Contains("membership.idp_granted", actions);
    }

    [Fact]
    public async Task A_group_of_the_same_name_from_another_issuer_gives_nothing()
    {
        var (_, tenant, client) = await OrganisationAsync();
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, 0, new Rule("admins", ["administrator"]))).StatusCode);

        var stranger = await SignInAsync($"x-{Guid.NewGuid():N}", ["admins"], OtherIssuer);

        Assert.Null(await MemberAsync(client, stranger));
        Assert.Equal(HttpStatusCode.NotFound, (await (await factory.SessionAsync(stranger, tenant)).GetAsync(U("/api/v1/tenant/members"))).StatusCode);
    }

    [Fact]
    public async Task Leaving_the_group_revokes_at_the_next_sign_in_and_rejoining_restores()
    {
        var (_, tenant, client) = await OrganisationAsync();
        await PutAsync(client, 0, new Rule("ops", ["operator"]));
        var subject = $"leaver-{Guid.NewGuid():N}";
        var user = await SignInAsync(subject, ["ops"]);
        var session = await factory.SessionAsync(user, tenant);
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync(U("/api/v1/products"))).StatusCode);

        await SignInAsync(subject, ["other"]);

        // The open session loses access on its next request: memberships are read on every request.
        Assert.Equal(HttpStatusCode.NotFound, (await session.GetAsync(U("/api/v1/products"))).StatusCode);
        Assert.Equal("revoked", (await MemberAsync(client, user))!.Status);

        await SignInAsync(subject, null);
        Assert.Equal("revoked", (await MemberAsync(client, user))!.Status);

        await SignInAsync(subject, ["ops"]);
        Assert.Equal("active", (await MemberAsync(client, user))!.Status);
        Assert.Contains("membership.idp_revoked", await AuditActionsAsync(tenant));
    }

    [Fact]
    public async Task Changing_the_mapping_applies_at_once_to_mapped_members_and_known_users()
    {
        var (_, tenant, client) = await OrganisationAsync();
        // Group names of their own: every user of the issuer in a mapped group counts, also those of other tests.
        var (ops, sec) = ($"ops-{tenant:N}", $"sec-{tenant:N}");
        var earlier = await SignInAsync($"early-{Guid.NewGuid():N}", [sec]);
        var operatorUser = await SignInAsync($"ops-{Guid.NewGuid():N}", [ops]);
        await PutAsync(client, 0, new Rule(ops, ["operator"]));
        Assert.Null(await MemberAsync(client, earlier));
        Assert.Equal(["operator"], (await MemberAsync(client, operatorUser))!.Roles);

        var second = await (await PutAsync(client, 1, new Rule(ops, ["operator", "viewer"]), new Rule(sec, ["security-manager"])))
            .Content.ReadFromJsonAsync<Saved>();
        Assert.Equal((1, 1, 0), (second!.Granted, second.Changed, second.Revoked));
        Assert.Equal(["security-manager"], (await MemberAsync(client, earlier))!.Roles);
        Assert.Equal(["operator", "viewer"], (await MemberAsync(client, operatorUser))!.Roles);

        var off = await (await PutAsync(client, 2)).Content.ReadFromJsonAsync<Saved>();
        Assert.Equal(2, off!.Revoked);
        Assert.Equal("revoked", (await MemberAsync(client, earlier))!.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await (await factory.SessionAsync(operatorUser, tenant)).GetAsync(U("/api/v1/products"))).StatusCode);

        // Revisions are history; the database refuses to rewrite them.
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() =>
            factory.ExecuteAsOwnerAsync($"UPDATE aftory.idp_role_mappings SET issuer = 'x' WHERE tenant_id = '{tenant}'"));
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() =>
            factory.ExecuteAsOwnerAsync($"DELETE FROM aftory.idp_role_mappings WHERE tenant_id = '{tenant}'"));
    }

    [Fact]
    public async Task Invited_members_are_never_changed_by_the_mapping()
    {
        var (_, tenant, client) = await OrganisationAsync();
        var subject = $"invited-{Guid.NewGuid():N}";
        var invited = await SignInAsync(subject, null);
        await factory.AddMemberAsync(tenant, invited, Role.Viewer);
        await PutAsync(client, 0, new Rule("ops", ["operator"]));

        await SignInAsync(subject, ["ops"]);
        var member = await MemberAsync(client, invited);
        Assert.Equal(["viewer"], member!.Roles);
        Assert.Equal("invitation", member.Source);

        await PutAsync(client, 1);
        Assert.Equal("active", (await MemberAsync(client, invited))!.Status);
    }

    [Fact]
    public async Task Roles_of_a_mapped_member_cannot_be_edited_and_a_manual_revocation_sticks()
    {
        var (_, tenant, client) = await OrganisationAsync();
        await PutAsync(client, 0, new Rule("ops", ["operator"]));
        var subject = $"mapped-{Guid.NewGuid():N}";
        var user = await SignInAsync(subject, ["ops"]);

        var edit = await client.PutAsJsonAsync(U($"/api/v1/tenant/members/{user}/roles"), new { roles = new[] { "administrator" } });
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(U($"/api/v1/tenant/members/{user}/revoke"), null)).StatusCode);
        await SignInAsync(subject, ["ops"]);
        await PutAsync(client, 1, new Rule("ops", ["operator", "viewer"]));

        var member = await MemberAsync(client, user);
        Assert.Equal("revoked", member!.Status);
        Assert.Equal("invitation", member.Source);
        Assert.Equal(HttpStatusCode.NotFound, (await (await factory.SessionAsync(user, tenant)).GetAsync(U("/api/v1/products"))).StatusCode);
    }

    [Fact]
    public async Task The_last_administrator_is_kept_both_on_mapping_change_and_at_sign_in()
    {
        // An organisation whose only administrator comes from the mapping: the invited first administrator steps down.
        var (first, tenant, client) = await OrganisationAsync();
        await PutAsync(client, 0, new Rule("admins", ["administrator"]));
        var subject = $"boss-{Guid.NewGuid():N}";
        var boss = await SignInAsync(subject, ["admins"]);
        var bossClient = await factory.SessionAsync(boss, tenant);
        Assert.Equal(HttpStatusCode.OK, (await bossClient.PostAsync(U($"/api/v1/tenant/members/{first}/revoke"), null)).StatusCode);

        var refused = await PutAsync(bossClient, 1, new Rule("admins", ["viewer"]));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(1, (await bossClient.GetFromJsonAsync<Mapping>(U("/api/v1/tenant/idp-role-mapping")))!.Revision);

        await SignInAsync(subject, ["former-admins"]);
        var member = await MemberAsync(bossClient, boss);
        Assert.Equal("active", member!.Status);
        Assert.Equal(["administrator"], member.Roles);
        Assert.Contains("membership.idp_sync_blocked", await AuditActionsAsync(tenant));
    }

    [Fact]
    public async Task Only_administrators_change_and_administrators_or_security_managers_read_the_mapping()
    {
        var (_, tenant, admin) = await OrganisationAsync();
        foreach (var role in new[] { Role.Viewer, Role.Operator, Role.SecurityManager })
        {
            var user = await factory.UserAsync(role.ToString());
            await factory.AddMemberAsync(tenant, user, role);
            var client = await factory.SessionAsync(user, tenant);
            Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(client, 0, new Rule("x", ["administrator"]))).StatusCode);
            Assert.Equal(role == Role.SecurityManager ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                (await client.GetAsync(U("/api/v1/tenant/idp-role-mapping"))).StatusCode);
        }

        Assert.Equal(0, (await admin.GetFromJsonAsync<Mapping>(U("/api/v1/tenant/idp-role-mapping")))!.Revision);
        Assert.Contains("access.denied", await AuditActionsAsync(tenant));
    }

    [Fact]
    public async Task Invalid_rules_missing_or_stale_preconditions_are_refused()
    {
        var (_, _, client) = await OrganisationAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, 0, new Rule("ops", ["root"]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, 0, new Rule("ops", []))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, 0, new Rule(" ops", ["viewer"]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, 0, new Rule("ops", ["viewer"]), new Rule("ops", ["operator"]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(client, 0, new Rule("", ["viewer"]))).StatusCode);

        var noPrecondition = await client.PutAsJsonAsync(U("/api/v1/tenant/idp-role-mapping"), new { rules = Array.Empty<Rule>() });
        Assert.Equal((HttpStatusCode)428, noPrecondition.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await PutAsync(client, 0, new Rule("ops", ["viewer"]))).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await PutAsync(client, 0, new Rule("ops", ["operator"]))).StatusCode);
    }

    [Fact]
    public async Task A_mapping_in_one_organisation_grants_nothing_in_another()
    {
        var (_, ta, clientA) = await OrganisationAsync();
        var (_, tb, clientB) = await OrganisationAsync();
        await PutAsync(clientA, 0, new Rule("ops", ["operator"]));

        var user = await SignInAsync($"one-{Guid.NewGuid():N}", ["ops"]);

        Assert.NotNull(await MemberAsync(clientA, user));
        Assert.Null(await MemberAsync(clientB, user));
        Assert.Equal(0, (await clientB.GetFromJsonAsync<Mapping>(U("/api/v1/tenant/idp-role-mapping")))!.Revision);
        var me = await (await factory.SessionAsync(user)).GetStringAsync(U("/api/v1/me"));
        Assert.Contains(ta.ToString(), me);
        Assert.DoesNotContain(tb.ToString(), me);
    }
}
