// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Personal API tokens (PSCP-087, docs/56): read only, one organisation, the owner's current roles, always expiring,
/// revocable by the owner and the administrator, revoked with the membership, and every use in the audit.
/// </summary>
public class ApiTokenTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record Token(Guid Id, Guid OwnerId, string? OwnerName, bool Mine, string Name, string Prefix, string Scope, DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt, string? RevokedReason, bool Active);
    private sealed record TokenList(Token[] Items, int[] LifetimeDays, int DefaultLifetimeDays, string[] Scopes, int MaxActive);
    private sealed record Issued(Token ApiToken, string Token);
    private sealed record Problem(Dictionary<string, string[]>? Errors);

    private sealed record Lab(Guid Tenant, Guid AdminId, HttpClient Admin, Guid ViewerId, HttpClient Viewer, Guid OperatorId, HttpClient Operator);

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
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, op, Role.Operator);
        return new(tenant, admin, await factory.SessionAsync(admin), viewer, await factory.SessionAsync(viewer), op, await factory.SessionAsync(op));
    }

    private HttpClient Bearer(string token, Guid? tenant = null)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (tenant is { } t)
        {
            client.DefaultRequestHeaders.Add("X-Aftory-Tenant", t.ToString());
        }

        return client;
    }

    private static async Task<Issued> IssueAsync(HttpClient session, string name, int? lifetimeDays = null) =>
        await Expect<Issued>(await session.PostAsJsonAsync(U("/api/v1/api-tokens"), new { name, lifetimeDays }), HttpStatusCode.Created);

    private async Task<List<string>> AuditAsync(Guid tenant, string tokenId)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT action || ' ' || outcome || ' ' || coalesce(details->>'route', details->>'reason', '') FROM aftory.audit_events WHERE tenant_id = @t AND object_id = @o ORDER BY occurred_at, id",
            connection);
        command.Parameters.AddWithValue("t", tenant);
        command.Parameters.AddWithValue("o", tokenId);
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    [Fact]
    public async Task A_token_reads_what_its_owner_may_read_and_every_use_is_in_the_audit()
    {
        var lab = await LabAsync();
        await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "token-app", name = "Token App" }), HttpStatusCode.Created);

        var issued = await IssueAsync(lab.Operator, "Nightly export", 30);
        Assert.StartsWith("aft_pat_", issued.Token, StringComparison.Ordinal);
        Assert.Equal(issued.Token[..12], issued.ApiToken.Prefix);
        Assert.Equal("read", issued.ApiToken.Scope);
        Assert.InRange(issued.ApiToken.ExpiresAt - issued.ApiToken.CreatedAt, TimeSpan.FromDays(30), TimeSpan.FromDays(30));
        var reader = Bearer(issued.Token);

        var products = await reader.GetStringAsync(U("/api/v1/products"));
        Assert.Contains("token-app", products, StringComparison.Ordinal);
        await reader.GetStringAsync(U("/api/v1/products"));

        // Reading only: a write the operator may do in a session is refused with the token, also with a CSRF header.
        reader.DefaultRequestHeaders.Add("X-CSRF-TOKEN", "anything");
        var write = await reader.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "from-token", name = "No" });
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        // An administrator's read stays an administrator's read: the operator's token does not open it (recorded against
        // the endpoint, like a session's refusal).
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(U("/api/v1/webhooks"))).StatusCode);
        // Tokens are managed by a person only, and a session-only route stays closed.
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(U("/api/v1/api-tokens"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(U("/api/v1/me"))).StatusCode);

        var list = await lab.Operator.GetFromJsonAsync<TokenList>(U("/api/v1/api-tokens"));
        var mine = Assert.Single(list!.Items);
        Assert.True(mine.Mine && mine.Active);
        Assert.NotNull(mine.LastUsedAt);
        Assert.Equal([7, 30, 90, 180, 365], list.LifetimeDays);
        Assert.DoesNotContain(issued.Token, await lab.Operator.GetStringAsync(U("/api/v1/api-tokens")), StringComparison.Ordinal);

        var audit = await AuditAsync(lab.Tenant, issued.ApiToken.Id.ToString());
        Assert.Equal(
        [
            "api_token.created succeeded ",
            "api_token.used succeeded /api/v1/products",
            "api_token.used succeeded /api/v1/products",
            "access.denied denied /api/v1/products",
            "access.denied denied /api/v1/api-tokens",
            "access.denied denied /api/v1/me",
        ], audit);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var stored = new NpgsqlCommand("SELECT count(*) FROM aftory.api_tokens WHERE token_hash = @h", connection);
        stored.Parameters.AddWithValue("h", ApiTokenRules.Hash(issued.Token));
        Assert.Equal(1L, await stored.ExecuteScalarAsync());
        await using var plain = new NpgsqlCommand("SELECT count(*) FROM aftory.audit_events WHERE details::text LIKE '%' || @t || '%'", connection);
        plain.Parameters.AddWithValue("t", issued.Token[8..]);
        Assert.Equal(0L, await plain.ExecuteScalarAsync());
    }

    [Fact]
    public async Task A_token_stays_in_its_organisation()
    {
        var lab = await LabAsync();
        var other = await factory.TenantAsync(await factory.UserAsync("admin-b"));
        await factory.AddMemberAsync(other, lab.ViewerId, Role.Viewer);
        var issued = await IssueAsync(await factory.SessionAsync(lab.ViewerId, lab.Tenant), "Two organisations");

        // Without a header the token's organisation is meant, though its owner belongs to two.
        Assert.Equal(HttpStatusCode.OK, (await Bearer(issued.Token).GetAsync(U("/api/v1/products"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(issued.Token, lab.Tenant).GetAsync(U("/api/v1/products"))).StatusCode);
        // The owner's other organisation is not reachable with this token: like an organisation that does not exist.
        Assert.Equal(HttpStatusCode.NotFound, (await Bearer(issued.Token, other).GetAsync(U("/api/v1/products"))).StatusCode);
    }

    [Fact]
    public async Task Revoked_expired_and_unknown_tokens_are_refused()
    {
        var lab = await LabAsync();
        var revoked = await IssueAsync(lab.Viewer, "Revoked");
        var expired = await IssueAsync(lab.Viewer, "Expired", 7);
        var byAdmin = await IssueAsync(lab.Viewer, "Revoked by the administrator");

        // Only the owner or an administrator revokes; to anyone else someone's token does not exist.
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Operator.PostAsync(U($"/api/v1/api-tokens/{revoked.ApiToken.Id}/revoke"), null)).StatusCode);
        var own = await Expect<Token>(await lab.Viewer.PostAsync(U($"/api/v1/api-tokens/{revoked.ApiToken.Id}/revoke"), null));
        Assert.Equal("owner", own.RevokedReason);
        Assert.False(own.Active);
        var all = await lab.Admin.GetFromJsonAsync<TokenList>(U("/api/v1/api-tokens?all=true"));
        Assert.Equal(3, all!.Items.Count(t => t.OwnerId == lab.ViewerId && !t.Mine));
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.GetAsync(U("/api/v1/api-tokens?all=true"))).StatusCode);
        var admin = await Expect<Token>(await lab.Admin.PostAsync(U($"/api/v1/api-tokens/{byAdmin.ApiToken.Id}/revoke"), null));
        Assert.Equal("administrator", admin.RevokedReason);
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.api_tokens SET expires_at = now() - interval '1 minute' WHERE id = '{expired.ApiToken.Id}'");

        foreach (var token in new[] { revoked.Token, expired.Token, byAdmin.Token, ApiTokenRules.Create(), "aft_pat_short" })
        {
            var response = await Bearer(token).GetAsync(U("/api/v1/products"));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
        }

        Assert.Contains("api_token.denied denied revoked", await AuditAsync(lab.Tenant, revoked.ApiToken.Id.ToString()));
        Assert.Contains("api_token.denied denied expired", await AuditAsync(lab.Tenant, expired.ApiToken.Id.ToString()));
    }

    [Fact]
    public async Task Ending_a_membership_revokes_the_members_tokens_for_good()
    {
        var lab = await LabAsync();
        var issued = await IssueAsync(lab.Viewer, "Leaves with the person");
        Assert.Equal(HttpStatusCode.OK, (await Bearer(issued.Token).GetAsync(U("/api/v1/products"))).StatusCode);

        await Expect<object>(await lab.Admin.PostAsync(U($"/api/v1/tenant/members/{lab.ViewerId}/revoke"), null));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(issued.Token).GetAsync(U("/api/v1/products"))).StatusCode);

        // Invited again, the person is a member again, but the old token stays revoked.
        await factory.AddMemberAsync(lab.Tenant, lab.ViewerId, Role.Viewer);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(issued.Token).GetAsync(U("/api/v1/products"))).StatusCode);
        var list = await (await factory.SessionAsync(lab.ViewerId)).GetFromJsonAsync<TokenList>(U("/api/v1/api-tokens"));
        Assert.Equal("membership_revoked", Assert.Single(list!.Items).RevokedReason);
    }

    [Fact]
    public async Task Tokens_always_expire_read_only_and_are_limited_per_member()
    {
        var lab = await LabAsync();
        foreach (var (body, field) in new (object Body, string Field)[]
                 {
                     (new { name = "" }, "name"),
                     (new { name = new string('x', 101) }, "name"),
                     (new { name = "Forever", lifetimeDays = 0 }, "lifetimeDays"),
                     (new { name = "Two years", lifetimeDays = 730 }, "lifetimeDays"),
                     (new { name = "Writer", scope = "write" }, "scope"),
                 })
        {
            var problem = await Expect<Problem>(await lab.Viewer.PostAsJsonAsync(U("/api/v1/api-tokens"), body), HttpStatusCode.BadRequest);
            Assert.True(problem.Errors!.ContainsKey(field), field);
        }

        var first = await IssueAsync(lab.Viewer, "Default lifetime");
        Assert.Equal(TimeSpan.FromDays(90), first.ApiToken.ExpiresAt - first.ApiToken.CreatedAt);
        for (var i = 1; i < ApiTokenRules.MaxActivePerMember; i++)
        {
            await IssueAsync(lab.Viewer, $"Script {i}");
        }

        Assert.Equal(HttpStatusCode.Conflict, (await lab.Viewer.PostAsJsonAsync(U("/api/v1/api-tokens"), new { name = "One too many" })).StatusCode);
        await lab.Viewer.PostAsync(U($"/api/v1/api-tokens/{first.ApiToken.Id}/revoke"), null);
        await IssueAsync(lab.Viewer, "After revoking one");
    }
}
