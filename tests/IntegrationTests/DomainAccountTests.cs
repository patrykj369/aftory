// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Api.Commands;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

public sealed class DomainApiFactory : PostgresApiFactory
{
    internal FakeDomainController Controller { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddSingleton(new DomainOptions
        {
            Name = FakeDomainController.Domain,
            // The first one is down: every sign-in here also shows that the next controller takes over.
            Controllers = [new("localhost", 1), new("localhost", Controller.Port)],
            TrustedRoot = Controller.Root,
        }));
    }

    public override async ValueTask DisposeAsync()
    {
        await Controller.DisposeAsync();
        await base.DisposeAsync();
    }
}

/// <summary>PSCP-156: signing in with a Windows domain account, and an account in Aftory linked to one (docs/105 §6).</summary>
public class DomainAccountTests(DomainApiFactory factory) : IClassFixture<DomainApiFactory>, IAsyncLifetime
{
    private const string Password = "zielony rower stoi w kuchni";
    private const string Windows = "Wiosna2026!";

    private sealed record Methods(bool Provider, bool Password, bool Domain, int PasswordMinLength);
    private sealed record Me(UserDto User, List<MembershipDto> Memberships);
    private sealed record UserDto(Guid Id, string? DisplayName, string? Email, string SignedInWith, string? DomainAccount);
    private sealed record MembershipDto(Guid TenantId, string[] Roles);
    private sealed record Members(List<Member> Items);
    private sealed record Member(Guid UserId, string SignsInWith);
    private sealed record Problem(string? Detail, string? Code);
    private sealed record Mapping(string? Issuer);
    private sealed record Saved(Mapping Mapping, int Granted);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Account(string name) => $"{name}{Guid.NewGuid():N}"[..20];

    private async Task<string> InvitationAsync(Guid tenant, Role roles = Role.Viewer) =>
        (await factory.InTenantAsync(tenant, s => s.GetRequiredService<IdentityService>().InviteAsync(tenant, Guid.Empty, null, roles, null, null, CancellationToken.None))).Value!.Token;

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string login, string password) =>
        client.PostAsJsonAsync(U("/api/v1/auth/password/sign-in"), new { login, password });

    private static async Task<Me> MeAsync(HttpClient client) => (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!;

    private static async Task<HttpClient> WithCsrfAsync(HttpClient client)
    {
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (await client.GetFromJsonAsync<IdentityFixture.CsrfDto>(U("/api/v1/auth/csrf")))!.Token);
        return client;
    }

    private async Task<HttpClient> DomainSessionAsync(string login, string password = Windows)
    {
        var client = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(client, login, password)).StatusCode);
        return await WithCsrfAsync(client);
    }

    /// <summary>A person with a password in Aftory in a new organisation, signed in.</summary>
    private async Task<(HttpClient Client, string Login, Guid UserId, Guid Tenant)> LocalAsync(Role roles = Role.Administrator)
    {
        var tenant = await factory.TenantAsync(await factory.UserAsync("admin"));
        var login = $"{Guid.NewGuid():N}@halvorn.example";
        var client = factory.CreateBrowserClient();
        var registered = await client.PostAsJsonAsync(U("/api/v1/auth/password/register"), new { token = await InvitationAsync(tenant, roles), displayName = "Anna Nowak", login, password = Password });
        Assert.Equal(HttpStatusCode.NoContent, registered.StatusCode);
        return (await WithCsrfAsync(client), login, (await MeAsync(client)).User.Id, tenant);
    }

    private static Task<HttpResponseMessage> LinkAsync(HttpClient client, string login, string password = Windows, string current = Password) =>
        client.PostAsJsonAsync(U("/api/v1/me/domain"), new { currentPassword = current, login, password });

    [Fact]
    public async Task A_domain_account_signs_in_under_any_of_its_names_as_one_person_without_access()
    {
        var jan = factory.Controller.Add(Account("jan"), Windows, "jan@firma.test");

        var ids = new List<Guid>();
        foreach (var login in new[] { jan.Account, $"{jan.Account}@firma.test", $"FIRMA\\{jan.Account.ToUpperInvariant()}" })
        {
            var me = await MeAsync(await DomainSessionAsync(login));
            Assert.Equal((jan.DisplayName, "jan@firma.test", "domain", (string?)null), (me.User.DisplayName, me.User.Email, me.User.SignedInWith, me.User.DomainAccount));
            Assert.Empty(me.Memberships);
            ids.Add(me.User.Id);
        }

        Assert.Single(ids.Distinct());
        Assert.Contains($"{jan.Account}@firma.test", factory.Controller.Binds);
        Assert.Equal(new Methods(false, true, true, 15), await factory.CreateBrowserClient().GetFromJsonAsync<Methods>(U("/api/v1/auth/methods")));
    }

    [Fact]
    public async Task An_invited_person_joins_with_the_domain_account_they_have()
    {
        var jan = factory.Controller.Add(Account("jan"), Windows);
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await DomainSessionAsync(jan.Account);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = await InvitationAsync(tenant, Role.Operator) })).StatusCode);

        var me = await MeAsync(client);
        Assert.Equal((tenant, "operator"), (me.Memberships.Single().TenantId, me.Memberships.Single().Roles.Single()));
        var members = (await (await factory.SessionAsync(admin, tenant)).GetFromJsonAsync<Members>(U("/api/v1/tenant/members")))!.Items;
        Assert.Equal("domain", members.Single(m => m.UserId == me.User.Id).SignsInWith);
    }

    [Fact]
    public async Task Wrong_empty_or_too_many_passwords_are_refused_and_the_domain_is_asked_four_times_at_most()
    {
        var jan = factory.Controller.Add(Account("jan"), Windows);
        var client = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(client, jan.Account, "")).StatusCode);
        var wrong = await Task.WhenAll(Enumerable.Range(0, 9).Select(i => SignInAsync(client, i % 2 == 0 ? jan.Account : $"FIRMA\\{jan.Account}", "wrong")));
        Assert.All(wrong, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));

        // The right password waits as well, with the same words as a wrong one.
        var waiting = await SignInAsync(client, jan.Account, Windows);
        Assert.Equal((await wrong[0].Content.ReadFromJsonAsync<Problem>())!.Detail, (await waiting.Content.ReadFromJsonAsync<Problem>())!.Detail);
        Assert.Equal(DomainAttempts.Limit, factory.Controller.Binds.Count(b => b.Contains(jan.Account, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_account_of_a_trusted_domain_is_not_the_person_with_the_same_short_name_here()
    {
        var account = Account("jan");
        factory.Controller.People[account] = new(account, Windows, Guid.NewGuid(), "Somebody else", null, [], NetBios: "OTHER");

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateBrowserClient(), $"OTHER\\{account}", Windows)).StatusCode);
    }

    [Fact]
    public async Task A_linked_account_keeps_its_organisation_and_signs_in_only_with_the_domain_password()
    {
        var (client, login, userId, tenant) = await LocalAsync();
        var other = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(other, login, Password)).StatusCode);
        var jan = factory.Controller.Add(Account("jan"), Windows, "jan.kowalski@firma.test");
        // Trying the domain login first leaves a person without access; linking takes its place.
        var tried = await DomainSessionAsync(jan.Account);

        Assert.Equal(HttpStatusCode.NoContent, (await LinkAsync(client, jan.Account)).StatusCode);

        var me = await MeAsync(client);
        Assert.Equal((userId, "domain", $"FIRMA\\{jan.Account}"), (me.User.Id, me.User.SignedInWith, me.User.DomainAccount));
        Assert.Equal(tenant, me.Memberships.Single().TenantId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync(U("/api/v1/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tried.GetAsync(U("/api/v1/me"))).StatusCode);
        // The e-mail address goes on working as a login, with the domain password; the old password is gone.
        Assert.Equal(userId, (await MeAsync(await DomainSessionAsync(login))).User.Id);
        Assert.Equal(userId, (await MeAsync(await DomainSessionAsync(jan.Account))).User.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateBrowserClient(), login, Password)).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().LocalAccounts.AsNoTracking().SingleAsync(a => a.UserId == userId)).PasswordHash);
    }

    [Fact]
    public async Task Linking_needs_both_passwords_and_a_domain_account_nobody_uses()
    {
        var (client, _, _, _) = await LocalAsync();
        var jan = factory.Controller.Add(Account("jan"), Windows);
        var used = factory.Controller.Add(Account("used"), Windows);
        var tenant = await factory.TenantAsync(await factory.UserAsync("admin"));
        await (await DomainSessionAsync(used.Account)).PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = await InvitationAsync(tenant) });

        async Task RefusedAsync(string code, Task<HttpResponseMessage> request)
        {
            var response = await request;
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<Problem>())!.Code);
        }

        await RefusedAsync("wrong_password", LinkAsync(client, jan.Account, current: "not the right password"));
        await RefusedAsync("domain_refused", LinkAsync(client, jan.Account, "wrong"));
        await RefusedAsync("domain_taken", LinkAsync(client, used.Account));
        Assert.Equal("password", (await MeAsync(client)).User.SignedInWith);
        Assert.Equal(HttpStatusCode.NotFound, (await LinkAsync(await DomainSessionAsync(jan.Account), jan.Account)).StatusCode);
    }

    [Fact]
    public async Task A_name_given_to_somebody_else_does_not_open_the_linked_account()
    {
        var (client, login, _, _) = await LocalAsync();
        var jan = factory.Controller.Add(Account("jan"), Windows);
        Assert.Equal(HttpStatusCode.NoContent, (await LinkAsync(client, jan.Account)).StatusCode);

        factory.Controller.People[jan.Account] = jan with { Id = Guid.NewGuid(), Password = "NowaOsoba1!" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateBrowserClient(), login, "NowaOsoba1!")).StatusCode);
        Assert.Empty((await MeAsync(await DomainSessionAsync(jan.Account, "NowaOsoba1!"))).Memberships);
    }

    [Fact]
    public async Task Groups_of_the_domain_give_roles_and_an_own_password_ends_them()
    {
        var (admin, _, _, tenant) = await LocalAsync();
        var team = $"Aftory {Guid.NewGuid():N}";
        admin.DefaultRequestHeaders.Add("If-Match", "\"0\"");
        var saved = await admin.PutAsJsonAsync(U("/api/v1/tenant/idp-role-mapping"), new { rules = new[] { new { group = team, roles = new[] { "operator" } } } });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(LocalAccount.DomainIssuer, (await saved.Content.ReadFromJsonAsync<Saved>())!.Mapping.Issuer);

        var jan = factory.Controller.Add(Account("jan"), Windows, null, "Domain Users", team);
        var client = await DomainSessionAsync(jan.Account);
        Assert.Equal((tenant, "operator"), ((await MeAsync(client)).Memberships.Single().TenantId, (await MeAsync(client)).Memberships.Single().Roles.Single()));

        // The same for an account that is linked, and back: the access from the group goes with the link.
        var (linked, login, _, own) = await LocalAsync(Role.Viewer);
        var ewa = factory.Controller.Add(Account("ewa"), Windows, null, team);
        Assert.Equal(HttpStatusCode.NoContent, (await LinkAsync(linked, ewa.Account)).StatusCode);
        Assert.Equal(new[] { own, tenant }.Order(), (await MeAsync(linked)).Memberships.Select(m => m.TenantId).Order());

        await WithCsrfAsync(linked);
        Assert.Equal(HttpStatusCode.Conflict, (await linked.PostAsJsonAsync(U("/api/v1/me/password"), new { currentPassword = Password, newPassword = "trzy koty i jedna drabina" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await linked.PostAsJsonAsync(U("/api/v1/me/password"), new { currentPassword = Windows, newPassword = "trzy koty i jedna drabina" })).StatusCode);
        var back = await MeAsync(linked);
        Assert.Equal(("password", (string?)null, own), (back.User.SignedInWith, back.User.DomainAccount, back.Memberships.Single().TenantId));
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(factory.CreateBrowserClient(), login, "trzy koty i jedna drabina")).StatusCode);
    }

    [Fact]
    public async Task When_the_domain_is_gone_the_answer_says_so_and_the_operator_can_give_a_password_back()
    {
        var (client, login, userId, _) = await LocalAsync();
        var jan = factory.Controller.Add(Account("jan"), Windows);
        Assert.Equal(HttpStatusCode.NoContent, (await LinkAsync(client, jan.Account)).StatusCode);
        await using var away = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(new DomainOptions { Name = "firma.test", Controllers = [new("localhost", 1)] })));
        var stranger = away.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        for (var i = 0; i < DomainAttempts.Limit + 2; i++)
        {
            // Not an attempt at the password, so it never turns into waiting.
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await SignInAsync(stranger, login, Windows)).StatusCode);
        }

        var output = new StringWriter();
        Assert.Equal(0, await PasswordLinkCommand.RunAsync(away.Services, ["password-link", login], output));
        var token = output.ToString().Split("#token=")[1].Split('\n')[0].Trim();
        Assert.Equal(HttpStatusCode.NoContent, (await stranger.PostAsJsonAsync(U("/api/v1/auth/password/reset"), new { token, newPassword = Password })).StatusCode);
        Assert.Equal((userId, "password"), ((await MeAsync(stranger)).User.Id, (await MeAsync(stranger)).User.SignedInWith));
    }

    [Fact]
    public async Task Without_the_setting_there_is_no_domain_and_its_sessions_end()
    {
        var jan = factory.Controller.Add(Account("jan"), Windows);
        var id = (await MeAsync(await DomainSessionAsync(jan.Account))).User.Id;
        await using var off = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(new DomainOptions())));
        var client = off.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        Assert.False((await client.GetFromJsonAsync<Methods>(U("/api/v1/auth/methods")))!.Domain);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(client, jan.Account, Windows)).StatusCode);
        await using var scope = off.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<LocalAccountService>().SessionHoldsAsync(id, Guid.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task The_operator_sees_which_controller_works_and_why_another_does_not()
    {
        await using var stranger = new FakeDomainController("dc9.firma.test");
        var output = new StringWriter();
        await using var mixed = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(new DomainOptions
        {
            Name = "firma.test",
            Controllers = [new("localhost", factory.Controller.Port), new("localhost", 1), new("localhost", stranger.Port)],
            TrustedRoot = factory.Controller.Root,
        })));

        Assert.Equal(0, await DomainCheckCommand.RunAsync(mixed.Services, output));
        var lines = output.ToString().Trim().Split('\n');
        Assert.EndsWith("ok, serves firma.test", lines[0].Trim(), StringComparison.Ordinal);
        Assert.Contains("no connection", lines[1], StringComparison.Ordinal);
        Assert.Contains("the certificate is not accepted", lines[2], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 0x48, 0x54, 0x54, 0x50, 0x2F, 0x31 })]
    [InlineData(new byte[] { 0x30, 0x84, 0x7F, 0xFF, 0xFF, 0xFF, 0x02 })]
    [InlineData(new byte[] { 0x30, 0x80, 0x02, 0x01, 0x01, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x30, 0x03, 0x02, 0x05, 0x01 })]
    [InlineData(new byte[] { 0x30, 0x05, 0x02, 0x01, 0x01, 0x05, 0x00 })]
    public async Task A_server_that_does_not_answer_like_a_directory_lets_nobody_in(byte[] garbage)
    {
        await using var broken = new FakeDomainController { Garbage = garbage };
        var directory = new DomainDirectory(new DomainOptions { Name = "firma.test", Controllers = [new("localhost", broken.Port)], TrustedRoot = broken.Root },
            factory.Services.GetRequiredService<Aftory.Domain.Time.IClock>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<DomainDirectory>.Instance);

        Assert.Equal(DomainAnswer.Unavailable, (await directory.CheckAsync("jan", Windows, CancellationToken.None)).Answer);
    }

    [Fact]
    public async Task The_short_name_and_the_mail_name_share_their_attempts_once_the_domain_has_shown_whose_they_are()
    {
        var jan = factory.Controller.Add(Account("jan"), Windows);
        var mailName = $"mail.{jan.Account}@firma.test";
        factory.Controller.People[jan.Account] = jan with { PrincipalName = mailName };
        await DomainSessionAsync(jan.Account);
        var asked = Asked();

        var client = factory.CreateBrowserClient();
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(client, i % 2 == 0 ? jan.Account : mailName, "wrong")).StatusCode);
        }

        Assert.Equal(DomainAttempts.Limit, Asked() - asked);
        int Asked() => factory.Controller.Binds.Count(b => b.Contains(jan.Account, StringComparison.Ordinal));
    }
}
