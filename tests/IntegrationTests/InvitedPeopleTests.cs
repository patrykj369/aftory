// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-159 and PSCP-158: the administrator gives a person's name, address and login once, the link asks for a password only,
/// and the invitation goes out by email from the organisation's mailbox or the installation's mail server (docs/105, docs/106).
/// </summary>
public sealed partial class InvitedPeopleTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Password = "zielony rower stoi w kuchni";

    private sealed record Person(string FirstName, string LastName, string Email, string Login);
    private sealed record Mail(string Status, string? Address, string? Reason);
    private sealed record Issued(Guid Id, string Token, Person? Person, bool HasAccount, Mail Mail);
    private sealed record Pending(List<PendingItem> Items);
    private sealed record PendingItem(Guid Id, Person? Person, bool Expired);
    private sealed record Open(string Organisation, Person? Person, bool HasAccount);
    private sealed record Me(UserDto User);
    private sealed record UserDto(Guid Id, string? DisplayName, string? Email);
    private sealed record Members(List<Member> Items);
    private sealed record Member(Guid UserId, string? DisplayName, string? Email, string? Login);
    private sealed record Link(string Token, Mail Mail);
    private sealed record Mailbox(string Host, int Port, bool StartTls, string? UserName, bool PasswordSet, string FromAddress, string? FromName, string? ReplyTo);
    private sealed record MailSettings(Mailbox? Mailbox, string? InstallationSender, bool LinksReady);
    private sealed record Problem(string? Code, Dictionary<string, string[]>? Errors);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static Person NewPerson(string first = "Jan", string last = "Kowalski")
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        return new(first, last, $"{first}.{id}@halvorn.example".ToLowerInvariant(), $"{first[0]}{last}-{id}".ToLowerInvariant());
    }

    private async Task<(HttpClient Admin, Guid Tenant)> OrganisationAsync()
    {
        var admin = await factory.UserAsync("anna");
        var tenant = await factory.TenantAsync(admin);
        return (await factory.SessionAsync(admin, tenant), tenant);
    }

    private static Task<HttpResponseMessage> PostInvitationAsync(HttpClient admin, Person p, string? language = null) => admin.PostAsJsonAsync(U("/api/v1/tenant/invitations"),
        new { p.FirstName, p.LastName, p.Email, p.Login, roles = new[] { "operator" }, language });

    private static async Task<Issued> InviteAsync(HttpClient admin, Person p, string? language = null)
    {
        var response = await PostInvitationAsync(admin, p, language);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Issued>())!;
    }

    private static async Task<Open?> OpenAsync(HttpClient client, string token)
    {
        var response = await client.PostAsJsonAsync(U("/api/v1/auth/invitation"), new { token });
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<Open>() : null;
    }

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string token, object? more = null) =>
        client.PostAsJsonAsync(U("/api/v1/auth/password/register"), more ?? new { token, password = Password });

    private static Task<HttpResponseMessage> SignInAsync(HttpClient client, string login) =>
        client.PostAsJsonAsync(U("/api/v1/auth/password/sign-in"), new { login, password = Password });

    [GeneratedRegex("#token=([A-Za-z0-9_-]{43})")]
    private static partial Regex TokenPattern();

    [Fact]
    public async Task The_link_asks_for_a_password_only_and_the_person_is_who_the_administrator_said()
    {
        var (admin, _) = await OrganisationAsync();
        var jan = NewPerson();

        var issued = await InviteAsync(admin, jan, "pl");

        Assert.Equal((new Mail("sent", jan.Email, null), jan, false), (issued.Mail, issued.Person, issued.HasAccount));
        var mail = Assert.Single(FakeSmtpServer.Instance.To(jan.Email));
        var text = FakeSmtpServer.Text(mail);
        Assert.Contains("Zaproszenie do Aftory", text, StringComparison.Ordinal);
        Assert.Contains($"Twój login: {jan.Login}", text, StringComparison.Ordinal);
        Assert.Contains($"https://aftory.example.test/invite#token={issued.Token}", text, StringComparison.Ordinal);

        var client = factory.CreateBrowserClient();
        Assert.Equal(new Open("Test organisation", jan, false), await OpenAsync(client, issued.Token));
        // A name or login in the request does not count: the administrator's do.
        var registered = await RegisterAsync(client, issued.Token, new { token = issued.Token, displayName = "Prezes", login = "prezes@halvorn.example", password = Password });
        Assert.Equal(HttpStatusCode.NoContent, registered.StatusCode);
        var me = (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!.User;
        Assert.Equal(("Jan Kowalski", jan.Email), (me.DisplayName, me.Email));

        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(factory.CreateBrowserClient(), jan.Login.ToUpperInvariant())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(factory.CreateBrowserClient(), jan.Email)).StatusCode);
        Assert.Contains(new Member(me.Id, "Jan Kowalski", jan.Email, jan.Login), (await admin.GetFromJsonAsync<Members>(U("/api/v1/tenant/members")))!.Items);

        // The used link opens nothing, and the invitation keeps nothing about the person.
        Assert.Null(await OpenAsync(client, issued.Token));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var row = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Invitations.IgnoreQueryFilters().SingleAsync(i => i.Id == issued.Id);
        Assert.Equal((null, null, null, null), (row.FirstName, row.LastName, row.Email, row.Login));
    }

    [Fact]
    public async Task A_login_belongs_to_one_person_and_wrong_data_names_the_field()
    {
        var (admin, _) = await OrganisationAsync();
        var jan = NewPerson();
        var issued = await InviteAsync(admin, jan);

        async Task<Problem> RefusedAsync(Person p, HttpStatusCode status)
        {
            var response = await PostInvitationAsync(admin, p);
            Assert.Equal(status, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<Problem>())!;
        }

        Assert.Equal("already_invited", (await RefusedAsync(jan with { Email = "other@halvorn.example" }, HttpStatusCode.Conflict)).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await RegisterAsync(factory.CreateBrowserClient(), issued.Token)).StatusCode);
        Assert.Equal("login_taken", (await RefusedAsync(NewPerson() with { Login = jan.Login }, HttpStatusCode.Conflict)).Code);
        foreach (var (person, field) in new[]
        {
            (NewPerson() with { FirstName = " " }, "firstName"), (NewPerson() with { LastName = "" }, "lastName"),
            (NewPerson() with { Email = "jan" }, "email"), (NewPerson() with { Login = "jan kowalski" }, "login"),
        })
        {
            Assert.Equal(field, (await RefusedAsync(person, HttpStatusCode.BadRequest)).Errors!.Keys.Single());
        }
    }

    [Fact]
    public async Task Someone_with_an_account_elsewhere_is_told_to_sign_in()
    {
        var (first, _) = await OrganisationAsync();
        var (second, _) = await OrganisationAsync();
        var jan = NewPerson();
        await RegisterAsync(factory.CreateBrowserClient(), (await InviteAsync(first, jan)).Token);

        var issued = await InviteAsync(second, jan, "en");

        Assert.True(issued.HasAccount);
        Assert.Contains("sign in with the password you have", FakeSmtpServer.Text(FakeSmtpServer.Instance.To(jan.Email)[^1]).ReplaceLineEndings(" "), StringComparison.Ordinal);
        var client = factory.CreateBrowserClient();
        Assert.True((await OpenAsync(client, issued.Token))!.HasAccount);
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(client, issued.Token)).StatusCode);
        await SignInAsync(client, jan.Login);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", (await client.GetFromJsonAsync<IdentityFixture.CsrfDto>(U("/api/v1/auth/csrf")))!.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = issued.Token })).StatusCode);
    }

    [Fact]
    public async Task An_address_two_accounts_share_signs_in_neither()
    {
        var (admin, _) = await OrganisationAsync();
        var (jan, ola) = (NewPerson(), NewPerson("Ola"));
        ola = ola with { Email = jan.Email };
        await RegisterAsync(factory.CreateBrowserClient(), (await InviteAsync(admin, jan)).Token);
        await RegisterAsync(factory.CreateBrowserClient(), (await InviteAsync(admin, ola)).Token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateBrowserClient(), jan.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SignInAsync(factory.CreateBrowserClient(), ola.Login)).StatusCode);
    }

    [Fact]
    public async Task A_new_link_replaces_the_old_one_and_a_withdrawn_invitation_is_gone()
    {
        var (admin, tenant) = await OrganisationAsync();
        var jan = NewPerson();
        var issued = await InviteAsync(admin, jan);
        await factory.InTenantAsync(tenant, s => s.GetRequiredService<AftoryDbContext>().Invitations.Where(i => i.Id == issued.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.CreatedAt, DateTimeOffset.UtcNow.AddDays(-7)).SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        var anyone = factory.CreateBrowserClient();
        Assert.Null(await OpenAsync(anyone, issued.Token));
        // Expired, it still shows: somebody is waiting for a link.
        Assert.True((await admin.GetFromJsonAsync<Pending>(U("/api/v1/tenant/invitations")))!.Items.Single(i => i.Id == issued.Id).Expired);

        var renewed = await (await admin.PostAsJsonAsync(U($"/api/v1/tenant/invitations/{issued.Id}/renew"), new { language = "pl" })).Content.ReadFromJsonAsync<Issued>();

        Assert.Equal((jan, "sent"), (renewed!.Person, renewed.Mail.Status));
        Assert.Equal(2, FakeSmtpServer.Instance.To(jan.Email).Count);
        Assert.Null(await OpenAsync(anyone, issued.Token));
        Assert.NotNull(await OpenAsync(anyone, renewed.Token));

        // Another organisation's administrator reaches neither.
        var (stranger, _) = await OrganisationAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsJsonAsync(U($"/api/v1/tenant/invitations/{issued.Id}/renew"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(U($"/api/v1/tenant/invitations/{issued.Id}"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(U($"/api/v1/tenant/invitations/{issued.Id}"))).StatusCode);
        Assert.Null(await OpenAsync(anyone, renewed.Token));
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAsync(anyone, renewed.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(U($"/api/v1/tenant/invitations/{issued.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostInvitationAsync(admin, jan)).StatusCode);
    }

    [Fact]
    public async Task A_message_that_does_not_go_out_is_told_and_the_link_still_works()
    {
        var (admin, _) = await OrganisationAsync();
        var jan = NewPerson();
        FakeSmtpServer.Instance.Refused[jan.Email] = true;

        var issued = await InviteAsync(admin, jan);

        Assert.Equal(new Mail("failed", jan.Email, "recipient_refused"), issued.Mail);
        Assert.Equal(HttpStatusCode.NoContent, (await RegisterAsync(factory.CreateBrowserClient(), issued.Token)).StatusCode);
    }

    [Fact]
    public async Task A_password_link_goes_to_the_persons_address_too()
    {
        var (admin, _) = await OrganisationAsync();
        var jan = NewPerson();
        var client = factory.CreateBrowserClient();
        await RegisterAsync(client, (await InviteAsync(admin, jan)).Token);
        var id = (await client.GetFromJsonAsync<Me>(U("/api/v1/me")))!.User.Id;

        var link = await (await admin.PostAsJsonAsync(U($"/api/v1/tenant/members/{id}/password-link"), new { language = "pl" })).Content.ReadFromJsonAsync<Link>();

        Assert.Equal(new Mail("sent", jan.Email, null), link!.Mail);
        var text = FakeSmtpServer.Text(FakeSmtpServer.Instance.To(jan.Email)[^1]);
        Assert.Contains("nowe hasło", text, StringComparison.Ordinal);
        Assert.Equal(link.Token, TokenPattern().Match(text).Groups[1].Value);
    }

    [Fact]
    public async Task An_organisations_own_mailbox_is_saved_after_a_test_message_and_carries_its_mail()
    {
        var (admin, _) = await OrganisationAsync();
        var (other, _) = await OrganisationAsync();
        var port = FakeSmtpServer.Instance.Port;
        var to = $"admin-{Guid.NewGuid():N}@halvorn.example";
        object Box(string testTo, int p, string host = "127.0.0.1", bool startTls = false, string? userName = null, string? password = null) =>
            new { host, port = p, startTls, userName, password, fromAddress = "aftory@halvorn.example", fromName = "Aftory w Halvorn", replyTo = "it@halvorn.example", testTo, language = "pl" };

        Assert.Equal(new MailSettings(null, "aftory@relay.test", true), await admin.GetFromJsonAsync<MailSettings>(U("/api/v1/tenant/mailbox")));

        async Task<string> FieldAsync(object body)
        {
            var response = await admin.PutAsJsonAsync(U("/api/v1/tenant/mailbox"), body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<Problem>())!.Errors!.Keys.Single();
        }

        Assert.Equal("port", await FieldAsync(Box(to, 5432)));
        Assert.Equal("port", await FieldAsync(Box(to, 465)));
        Assert.Equal("host", await FieldAsync(Box(to, 587, "smtp.elsewhere.example")));
        Assert.Equal("startTls", await FieldAsync(Box(to, port, userName: "aftory", password: "secret")));
        Assert.Equal("password", await FieldAsync(Box(to, port, startTls: true, userName: "aftory")));
        Assert.Equal("testTo", await FieldAsync(Box("nobody", port)));

        // The server refuses the test message: nothing is stored.
        FakeSmtpServer.Instance.Refused[to] = true;
        var refused = await admin.PutAsJsonAsync(U("/api/v1/tenant/mailbox"), Box(to, port));
        Assert.Equal((HttpStatusCode.BadGateway, "recipient_refused"), (refused.StatusCode, (await refused.Content.ReadFromJsonAsync<Problem>())!.Code));
        // The fake relay speaks no STARTTLS, so an encrypted connection is not possible and the password is not sent.
        var plain = await admin.PutAsJsonAsync(U("/api/v1/tenant/mailbox"), Box(to, port, startTls: true, userName: "aftory", password: "secret"));
        Assert.Equal((HttpStatusCode.BadGateway, "tls"), (plain.StatusCode, (await plain.Content.ReadFromJsonAsync<Problem>())!.Code));
        Assert.Null((await admin.GetFromJsonAsync<MailSettings>(U("/api/v1/tenant/mailbox")))!.Mailbox);

        FakeSmtpServer.Instance.Refused.TryRemove(to, out _);
        var saved = await admin.PutAsJsonAsync(U("/api/v1/tenant/mailbox"), Box(to, port));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(new Mailbox("127.0.0.1", port, false, null, false, "aftory@halvorn.example", "Aftory w Halvorn", "it@halvorn.example"), (await saved.Content.ReadFromJsonAsync<MailSettings>())!.Mailbox);
        Assert.Equal("aftory@halvorn.example", Assert.Single(FakeSmtpServer.Instance.To(to)).From);

        var (mine, theirs) = (NewPerson(), NewPerson());
        await InviteAsync(admin, mine);
        await InviteAsync(other, theirs);
        var sent = Assert.Single(FakeSmtpServer.Instance.To(mine.Email));
        Assert.Equal("aftory@halvorn.example", sent.From);
        Assert.Contains("Reply-To: it@halvorn.example", sent.Data, StringComparison.OrdinalIgnoreCase);
        // Another organisation keeps using the installation's server and sees nothing of this one.
        Assert.Equal("aftory@relay.test", Assert.Single(FakeSmtpServer.Instance.To(theirs.Email)).From);
        Assert.Null((await other.GetFromJsonAsync<MailSettings>(U("/api/v1/tenant/mailbox")))!.Mailbox);

        // Confirming an address for alerts happens outside any organisation and still finds the mailbox.
        var address = $"alerts-{Guid.NewGuid():N}@halvorn.example";
        var code = await admin.PutAsJsonAsync(U("/api/v1/me/alert-contacts/email"), new { address });
        Assert.True(code.IsSuccessStatusCode, code.StatusCode.ToString());
        Assert.Equal("aftory@halvorn.example", Assert.Single(FakeSmtpServer.Instance.To(address)).From);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(U("/api/v1/tenant/mailbox"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(U("/api/v1/tenant/mailbox"))).StatusCode);
    }

    [Fact]
    public async Task The_operator_can_name_the_first_administrator()
    {
        using var output = new StringWriter();
        var anna = NewPerson("Anna", "Nowak");
        var slug = $"t-{Guid.NewGuid():N}"[..20];

        Assert.Equal(2, await Aftory.Api.Commands.CreateTenantCommand.RunAsync(factory.Services, ["create-tenant", slug, "Halvorn", "Anna", "Nowak", "no-address"], TextWriter.Null));
        var exit = await Aftory.Api.Commands.CreateTenantCommand.RunAsync(factory.Services, ["create-tenant", slug, "Halvorn", "Anna", "Nowak", anna.Email, anna.Login], output);

        Assert.Equal(0, exit);
        Assert.Contains($"Also sent to {anna.Email}.", output.ToString(), StringComparison.Ordinal);
        var token = TokenPattern().Match(output.ToString()).Groups[1].Value;
        Assert.Contains(token, FakeSmtpServer.Text(Assert.Single(FakeSmtpServer.Instance.To(anna.Email))), StringComparison.Ordinal);
        Assert.Equal(new Open("Halvorn", anna, false), await OpenAsync(factory.CreateBrowserClient(), token));
    }
}
