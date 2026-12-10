// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>T-SEC-07 (session cookie, CSRF, login redirect) and invitation handling (FR-003).</summary>
public class SessionSecurityTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Issued(Guid Id, string Token, string[] Roles, DateTimeOffset ExpiresAt);
    private sealed record Membership(Guid TenantId, string[] Roles);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task Session_cookie_is_host_prefixed_secure_httponly_and_samesite()
    {
        var user = await factory.UserAsync("cookie");
        var client = factory.CreateBrowserClient();

        var response = await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={user}"));

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-aftory=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.Contains("path=/", cookie);
        Assert.DoesNotContain("domain=", cookie);
    }

    [Fact]
    public async Task Writes_with_a_session_cookie_need_a_csrf_token()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var client = factory.CreateBrowserClient();
        await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={admin}"));

        var response = await client.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "viewer" } });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_csrf_token_of_another_user_is_rejected()
    {
        var admin = await factory.UserAsync("admin");
        var mallory = await factory.UserAsync("mallory");
        await factory.TenantAsync(admin);
        var malloryClient = await factory.SessionAsync(mallory);
        var stolen = malloryClient.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();
        var client = factory.CreateBrowserClient();
        await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={admin}"));
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", stolen);

        var response = await client.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "viewer" } });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Each_login_gets_a_new_csrf_token()
    {
        var user = await factory.UserAsync("twice");
        var first = (await factory.SessionAsync(user)).DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();
        var second = (await factory.SessionAsync(user)).DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();

        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBrowserClient().GetAsync(U("/api/v1/auth/csrf"))).StatusCode);
    }

    [Fact]
    public async Task Session_older_than_the_absolute_limit_is_rejected()
    {
        var user = await factory.UserAsync("stale");
        var client = factory.CreateBrowserClient();
        var issued = DateTimeOffset.UtcNow.AddHours(-13).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={user}&issued={Uri.EscapeDataString(issued)}"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(U("/api/v1/me"))).StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var user = await factory.UserAsync("leaving");
        var client = await factory.SessionAsync(user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(U("/api/v1/me"))).StatusCode);

        var logout = await client.PostAsync(U("/api/v1/auth/logout"), null);

        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(U("/api/v1/me"))).StatusCode);
    }

    [Fact]
    public async Task Login_without_a_configured_provider_is_a_clear_503()
    {
        var response = await factory.CreateBrowserClient().GetAsync(U("/api/v1/auth/login?returnUrl=/"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Invitation_is_single_use_and_stored_only_as_a_hash()
    {
        var admin = await factory.UserAsync("admin");
        var first = await factory.UserAsync("first");
        var second = await factory.UserAsync("second");
        var tenant = await factory.TenantAsync(admin);
        var adminClient = await factory.SessionAsync(admin);

        var created = await adminClient.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "operator", "viewer" }, note = "QA" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var issued = (await created.Content.ReadFromJsonAsync<Issued>())!;

        var accept1 = await (await factory.SessionAsync(first)).PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = issued.Token });
        var accept2 = await (await factory.SessionAsync(second)).PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = issued.Token });

        Assert.Equal(HttpStatusCode.OK, accept1.StatusCode);
        var membership = (await accept1.Content.ReadFromJsonAsync<Membership>())!;
        Assert.Equal(tenant, membership.TenantId);
        Assert.Equal(["operator", "viewer"], membership.Roles);
        Assert.Equal(HttpStatusCode.BadRequest, accept2.StatusCode);

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var row = await db.Invitations.IgnoreQueryFilters().SingleAsync(i => i.Id == issued.Id);
        Assert.NotEqual(issued.Token, row.TokenHash);
        Assert.Equal(first, row.AcceptedBy);
    }

    [Fact]
    public async Task Expired_and_unknown_invitations_give_the_same_answer()
    {
        var admin = await factory.UserAsync("admin");
        var joiner = await factory.UserAsync("joiner");
        await factory.TenantAsync(admin);
        var created = await (await factory.SessionAsync(admin)).PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "viewer" } });
        var issued = (await created.Content.ReadFromJsonAsync<Issued>())!;
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            await db.Invitations.IgnoreQueryFilters().Where(i => i.Id == issued.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        var client = await factory.SessionAsync(joiner);
        var expired = await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = issued.Token });
        var unknown = await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = new string('A', 43) });

        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Existing_member_cannot_accept_again_but_a_revoked_one_can_rejoin()
    {
        var admin = await factory.UserAsync("admin");
        var member = await factory.UserAsync("member");
        var tenant = await factory.TenantAsync(admin);
        await factory.AddMemberAsync(tenant, member, Role.Viewer);
        var adminClient = await factory.SessionAsync(admin);
        var memberClient = await factory.SessionAsync(member);

        var again = (await (await adminClient.PostAsJsonAsync(U("/api/v1/tenant/invitations"), new { roles = new[] { "operator" } })).Content.ReadFromJsonAsync<Issued>())!;
        Assert.Equal(HttpStatusCode.Conflict, (await memberClient.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = again.Token })).StatusCode);

        await adminClient.PostAsync(U($"/api/v1/tenant/members/{member}/revoke"), null);
        var rejoin = await memberClient.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = again.Token });

        Assert.Equal(HttpStatusCode.OK, rejoin.StatusCode);
        Assert.Equal(["operator"], (await rejoin.Content.ReadFromJsonAsync<Membership>())!.Roles);
    }

    [Fact]
    public async Task Create_tenant_command_prints_a_one_time_admin_invitation()
    {
        using var output = new StringWriter();

        var exit = await Aftory.Api.Commands.CreateTenantCommand.RunAsync(factory.Services, ["create-tenant", "acme-test", "Acme Test"], output);
        var duplicate = await Aftory.Api.Commands.CreateTenantCommand.RunAsync(factory.Services, ["create-tenant", "acme-test", "Acme Test"], TextWriter.Null);
        var invalid = await Aftory.Api.Commands.CreateTenantCommand.RunAsync(factory.Services, ["create-tenant", "Bad Slug!", "x"], TextWriter.Null);

        Assert.Equal(0, exit);
        Assert.Matches("/invite#token=[A-Za-z0-9_-]{43}", output.ToString());
        Assert.Equal(1, duplicate);
        Assert.Equal(2, invalid);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var created = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().AuditEvents
            .Join(scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Tenants, e => e.TenantId, t => t.Id, (e, t) => new { e, t })
            .Where(x => x.e.Action == "tenant.created" && x.t.Slug == "acme-test").Select(x => x.e).SingleAsync();
        Assert.Equal("operator", created.ActorType);
    }
}
