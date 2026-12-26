// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Api.Commands;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>PSCP-155: accounts with a password kept in Aftory, from the invitation to a lost password (docs/105).</summary>
public class LocalAccountTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Password = "zielony rower stoi w kuchni";
    private const string Other = "trzy koty i jedna drabina";

    private sealed record Methods(bool Provider, bool Password, int PasswordMinLength);
    private sealed record Me(UserDto User, List<MembershipDto> Memberships);
    private sealed record UserDto(Guid Id, string? DisplayName, string? Email, string SignedInWith);
    private sealed record MembershipDto(Guid TenantId, string[] Roles);
    private sealed record Issued(Guid Id, string Token);
    private sealed record Link(Guid UserId, string Token, DateTimeOffset ExpiresAt);
    private sealed record Members(List<Member> Items);
    private sealed record Member(Guid UserId, string? Email, string SignsInWith, DateTimeOffset? LockedUntil);
    private sealed record Problem(string? Detail, string? Code, Dictionary<string, string[]>? Errors);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string NewLogin(string name) => $"{name}-{Guid.NewGuid():N}@halvorn.example";

    private async Task<string> InvitationAsync(Guid tenant, Role roles = Role.Viewer) =>
        (await factory.InTenantAsync(tenant, s => s.GetRequiredService<IdentityService>().InviteAsync(tenant, Guid.Empty, null, roles, null, null, CancellationToken.None))).Value!.Token;

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string token, string login, string password = Password, string name = "Anna Nowak") =>
        client.PostAsJsonAsync(U("/api/v1/auth/password/register"), new { token, displayName = name, login, password });

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string login, string password = Password) =>
        client.PostAsJsonAsync(U("/api/v1/auth/password/sign-in"), new { login, password });

    private static async Task<HttpClient> WithCsrfAsync(HttpClient client)
    {
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (await client.GetFromJsonAsync<IdentityFixture.CsrfDto>(U("/api/v1/auth/csrf")))!.Token);
        return client;
    }

    /// <summary>A person with a local account in a new organisation, signed in.</summary>
    private async Task<(HttpClient Client, string Login, Guid UserId, Guid Tenant, Guid Admin)> PersonAsync(string name, Role roles = Role.Viewer)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var login = NewLogin(name);
        var client = factory.CreateBrowserClient();
        var registered = await RegisterAsync(client, await InvitationAsync(tenant, roles), login);
        Assert.Equal(HttpStatusCode.NoContent, registered.StatusCode);
        var me = (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!;
        return (await WithCsrfAsync(client), login, me.User.Id, tenant, admin);
    }

    [Fact]
    public async Task An_invited_person_creates_an_account_and_signs_in_with_it_again()
    {
        var (client, login, userId, tenant, _) = await PersonAsync("anna", Role.Operator);

        var me = (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!;
        Assert.Equal((login, "Anna Nowak", "password"), (me.User.Email, me.User.DisplayName, me.User.SignedInWith));
        Assert.Equal((tenant, "operator"), (me.Memberships.Single().TenantId, me.Memberships.Single().Roles.Single()));

        var again = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(again, $" {login.ToUpperInvariant()} ")).StatusCode);
        Assert.Equal(userId, (await again.GetFromJsonAsync<Me>(U("/api/v1/me")))!.User.Id);
        Assert.Equal(new Methods(false, true, 15), await again.GetFromJsonAsync<Methods>(U("/api/v1/auth/methods")));
    }

    [Fact]
    public async Task Without_a_valid_invitation_there_is_no_account()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var token = await InvitationAsync(tenant);
        var (first, second) = (NewLogin("first"), NewLogin("second"));

        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(factory.CreateBrowserClient(), new string('A', 43), first)).StatusCode);
        // Two people with the same link at the same moment: one gets in, and the other leaves no account behind.
        var both = await Task.WhenAll(RegisterAsync(factory.CreateBrowserClient(), token, first), RegisterAsync(factory.CreateBrowserClient(), token, second));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.BadRequest], both.Select(r => r.StatusCode).Order());
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.Equal(1, await db.LocalAccounts.CountAsync(a => a.Login == first || a.Login == second));
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == first || u.Email == second));
    }

    [Fact]
    public async Task A_taken_login_a_weak_password_or_a_missing_name_leave_the_invitation_open()
    {
        var (_, taken, _, tenant, _) = await PersonAsync("taken");
        var token = await InvitationAsync(tenant);
        var client = factory.CreateBrowserClient();

        var conflict = await RegisterAsync(client, token, taken);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("login_taken", (await conflict.Content.ReadFromJsonAsync<Problem>())!.Code);
        foreach (var (password, name, login, field) in new[]
        {
            ("short", "Jan", NewLogin("jan"), "password"), ("Password-2026-12!", "Jan", NewLogin("jan"), "password"),
            (Password, " ", NewLogin("jan"), "displayName"), (Password, "Jan", "jan", "login"),
        })
        {
            var refused = await RegisterAsync(client, token, login, password, name);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(field, (await refused.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys.Single());
        }

        Assert.Equal(HttpStatusCode.NoContent, (await RegisterAsync(client, token, NewLogin("jan"))).StatusCode);
    }

    [Fact]
    public async Task Someone_with_an_account_joins_a_second_organisation_by_signing_in()
    {
        var (client, _, _, first, _) = await PersonAsync("both");
        var second = await factory.TenantAsync(await factory.UserAsync("admin"));

        var accepted = await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = await InvitationAsync(second) });

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(new[] { first, second }.Order(), (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!.Memberships.Select(m => m.TenantId).Order());
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_account_for_a_while_and_no_answer_tells_why()
    {
        var (client, login, userId, tenant, admin) = await PersonAsync("locked");
        var stranger = factory.CreateBrowserClient();
        var answers = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var wrong = await SignInAsync(stranger, login, "not the right password");
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            answers.Add((await wrong.Content.ReadFromJsonAsync<Problem>())!.Detail!);
        }

        var locked = await SignInAsync(stranger, login);
        var unknown = await SignInAsync(stranger, NewLogin("nobody"));
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (locked.StatusCode, unknown.StatusCode));
        answers.Add((await locked.Content.ReadFromJsonAsync<Problem>())!.Detail!);
        answers.Add((await unknown.Content.ReadFromJsonAsync<Problem>())!.Detail!);
        Assert.Single(answers.Distinct());

        // The session they already have goes on, and the administrator sees the lock.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(U("/api/v1/me"))).StatusCode);
        var members = (await (await factory.SessionAsync(admin, tenant)).GetFromJsonAsync<Members>(U("/api/v1/tenant/members")))!.Items;
        Assert.NotNull(members.Single(m => m.UserId == userId).LockedUntil);
        Assert.Equal("provider", members.Single(m => m.UserId == admin).SignsInWith);

        await SetAsync(userId, s => s.SetProperty(a => a.LockedUntil, DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(stranger, login)).StatusCode);
        Assert.Equal(0, await ReadAsync(userId, a => a.FailedAttempts));
    }

    [Fact]
    public async Task Attempts_sent_at_once_do_not_slip_past_the_lock()
    {
        var (_, login, userId, _, _) = await PersonAsync("burst");
        var client = factory.CreateBrowserClient();

        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SignInAsync(client, login, "not the right password")));

        // Each counted attempt is one look at the password; those after the lock never got one.
        Assert.Equal(5, await ReadAsync(userId, a => a.FailedAttempts));
    }

    [Fact]
    public async Task After_a_hundred_failures_only_a_new_password_helps()
    {
        var (_, login, userId, tenant, admin) = await PersonAsync("hundred");
        await SetAsync(userId, s => s.SetProperty(a => a.FailedAttempts, 100));
        var client = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(client, login)).StatusCode);

        var link = await LinkAsync(admin, tenant, userId);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(U("/api/v1/auth/password/reset"), new { token = link.Token, newPassword = Other })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(factory.CreateBrowserClient(), login, Other)).StatusCode);
    }

    [Fact]
    public async Task A_new_password_ends_every_other_session()
    {
        var (client, login, _, _, _) = await PersonAsync("change");
        var elsewhere = factory.CreateBrowserClient();
        await SignInAsync(elsewhere, login);

        var wrong = await client.PostAsJsonAsync(U("/api/v1/me/password"), new { currentPassword = "not the right password", newPassword = Other });
        Assert.Equal("wrong_password", (await wrong.Content.ReadFromJsonAsync<Problem>())!.Code);
        var changed = await client.PostAsJsonAsync(U("/api/v1/me/password"), new { currentPassword = Password, newPassword = Other });

        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(U("/api/v1/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await elsewhere.GetAsync(U("/api/v1/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(elsewhere, login)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(elsewhere, login, Other)).StatusCode);
    }

    [Fact]
    public async Task A_password_link_works_once_and_only_until_it_expires()
    {
        var (client, login, userId, tenant, admin) = await PersonAsync("lost");
        var old = await LinkAsync(admin, tenant, userId);
        var link = await LinkAsync(admin, tenant, userId);
        var stranger = factory.CreateBrowserClient();

        // Only the newest link works, a weak password does not use it up, and it works once.
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(stranger, old.Token, Other)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(stranger, link.Token, "short")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(stranger, link.Token, Other)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(factory.CreateBrowserClient(), link.Token, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(U("/api/v1/me"))).StatusCode);

        var expired = await LinkAsync(admin, tenant, userId);
        await SetAsync(userId, s => s.SetProperty(a => a.ResetExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(factory.CreateBrowserClient(), expired.Token, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(factory.CreateBrowserClient(), login, Other)).StatusCode);
    }

    [Fact]
    public async Task An_administrator_cannot_open_an_account_that_reaches_another_organisation()
    {
        var (client, login, userId, tenant, admin) = await PersonAsync("shared");
        var earlier = await LinkAsync(admin, tenant, userId);
        var second = await factory.TenantAsync(await factory.UserAsync("admin"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = await InvitationAsync(second) })).StatusCode);

        // Neither a new link nor the one issued before the person joined the other organisation.
        var refused = await (await factory.SessionAsync(admin, tenant)).PostAsync(U($"/api/v1/tenant/members/{userId}/password-link"), null);
        Assert.Equal("other_organisation", (await refused.Content.ReadFromJsonAsync<Problem>())!.Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(factory.CreateBrowserClient(), earlier.Token, Other)).StatusCode);

        // Whoever runs the server can.
        using var output = new StringWriter();
        Assert.Equal(0, await PasswordLinkCommand.RunAsync(factory.Services, ["password-link", login], output));
        var token = System.Text.RegularExpressions.Regex.Match(output.ToString(), "https://aftory.example.test/new-password#token=([A-Za-z0-9_-]{43})").Groups[1].Value;
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(factory.CreateBrowserClient(), token, Other)).StatusCode);
        Assert.Equal(1, await PasswordLinkCommand.RunAsync(factory.Services, ["password-link", "nobody@halvorn.example"], TextWriter.Null));
    }

    [Fact]
    public async Task There_is_no_link_for_a_person_of_another_organisation_or_from_the_identity_provider()
    {
        var (_, _, stranger, _, _) = await PersonAsync("stranger");
        var admin = await factory.UserAsync("admin");
        var client = await factory.SessionAsync(admin, await factory.TenantAsync(admin));

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(U($"/api/v1/tenant/members/{stranger}/password-link"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(U($"/api/v1/tenant/members/{admin}/password-link"), null)).StatusCode);
    }

    [Fact]
    public async Task The_password_is_in_no_table_and_no_log()
    {
        factory.Logs.Recording = true;
        var (client, login, userId, _, _) = await PersonAsync("hidden");
        await SignInAsync(factory.CreateBrowserClient(), login, Other);
        await client.PostAsJsonAsync(U("/api/v1/me/password"), new { currentPassword = Other, newPassword = Password });
        factory.Logs.Recording = false;

        var stored = await ReadAsync(userId, a => a.PasswordHash);

        Assert.DoesNotContain("pbkdf2", stored, StringComparison.Ordinal);
        Assert.NotEmpty(factory.Logs.Entries);
        Assert.DoesNotContain(factory.Logs.Entries, l => l.Contains(Password, StringComparison.Ordinal) || l.Contains(Other, StringComparison.Ordinal) || l.Contains(stored!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_address_that_tries_too_often_has_to_wait()
    {
        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting("Authentication:Local:AttemptsPerAddressPerMinute", "3"));
        var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            answers.Add((await SignInAsync(client, NewLogin("nobody"))).StatusCode);
        }

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], answers);
    }

    [Fact]
    public async Task Switched_off_there_is_no_way_in_and_no_way_to_stay()
    {
        var (client, login, _, tenant, _) = await PersonAsync("off");
        await using var off = factory.WithWebHostBuilder(b => b.UseSetting("Authentication:Local:Enabled", "false"));
        var offClient = off.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        Assert.False((await offClient.GetFromJsonAsync<Methods>(U("/api/v1/auth/methods")))!.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(offClient, login)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(offClient, await InvitationAsync(tenant), NewLogin("late"))).StatusCode);
        await using var scope = off.Services.CreateAsyncScope();
        var userId = (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!.User.Id;
        Assert.False(await scope.ServiceProvider.GetRequiredService<LocalAccountService>().SessionHoldsAsync(userId, await ReadAsync(userId, a => a.Stamp), CancellationToken.None));
    }

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string token, string password) =>
        client.PostAsJsonAsync(U("/api/v1/auth/password/reset"), new { token, newPassword = password });

    private async Task<Link> LinkAsync(Guid admin, Guid tenant, Guid userId)
    {
        var response = await (await factory.SessionAsync(admin, tenant)).PostAsync(U($"/api/v1/tenant/members/{userId}/password-link"), null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Link>())!;
    }

    private async Task<T> ReadAsync<T>(Guid userId, System.Linq.Expressions.Expression<Func<LocalAccount, T>> value)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().LocalAccounts.Where(a => a.UserId == userId).Select(value).SingleAsync();
    }

    private async Task SetAsync(Guid userId, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<LocalAccount>> change)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().LocalAccounts.Where(a => a.UserId == userId).ExecuteUpdateAsync(change);
    }
}
