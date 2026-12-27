// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-149 (docs/104): every table says what a limited member sees of it and the database agrees; and how a limit is given,
/// changed and lifted: on the member, in an invitation, by a group from the identity provider.
/// </summary>
public class ProductPermissionTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record ProductRow(Guid Id, string Name);
    private sealed record ProductPage(ProductRow[] Items);
    private sealed record Member(Guid UserId, string[] Roles, string Source, Guid[]? ProductIds);
    private sealed record MemberPage(Member[] Items);
    private sealed record Lab(Guid Tenant, Guid AdminId, HttpClient Admin, Guid One, Guid Two);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin, tenant);
        async Task<Guid> Product(string name) =>
            (await Expect<Created>(await client.PostAsJsonAsync(U("products"), new { externalId = name.ToLowerInvariant(), name }), HttpStatusCode.Created)).Id;
        return new(tenant, admin, client, await Product("One"), await Product("Two"));
    }

    private async Task<(Guid Id, HttpClient Client)> MemberAsync(Lab lab, Role role = Role.Operator)
    {
        var user = await factory.UserAsync("member");
        await factory.AddMemberAsync(lab.Tenant, user, role);
        return (user, await factory.SessionAsync(user, lab.Tenant));
    }

    private static async Task<string[]> SeesAsync(HttpClient client) => [.. (await Expect<ProductPage>(await client.GetAsync(U("products")))).Items.Select(p => p.Name).Order()];

    private static Task<HttpResponseMessage> LimitAsync(HttpClient by, Guid user, params Guid[]? products) =>
        by.PutAsJsonAsync(U($"tenant/members/{user}/products"), new { productIds = products });

    private static async Task<Member> MemberRowAsync(HttpClient admin, Guid user) =>
        (await Expect<MemberPage>(await admin.GetAsync(U("tenant/members")))).Items.Single(m => m.UserId == user);

    private async Task<List<string>> SqlAsync(string sql, string? connectionString = null)
    {
        await using var connection = new NpgsqlConnection(connectionString ?? factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        do
        {
            while (await reader.ReadAsync())
            {
                rows.Add(reader.GetValue(0).ToString()!);
            }
        }
        while (await reader.NextResultAsync());

        return rows;
    }

    // ---- the tables ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Every_table_of_an_organisation_says_what_a_limited_member_sees_and_the_database_agrees()
    {
        var tables = await SqlAsync("""
            SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace JOIN pg_attribute a ON a.attrelid = c.oid
             WHERE n.nspname = 'aftory' AND c.relkind = 'r' AND a.attname = 'tenant_id' AND NOT a.attisdropped
            """);
        // A new table: decide what a limited member sees, add it to ProductScopes and give it the policy in its migration.
        Assert.Equal(tables.Order(StringComparer.Ordinal), ProductScopes.Tables.Select(t => t.Table).Order(StringComparer.Ordinal));

        // Restrictive: it narrows what tenant_isolation admits. A permissive one would add to it.
        var policies = await SqlAsync("SELECT tablename FROM pg_policies WHERE schemaname = 'aftory' AND policyname = 'product_scope' AND permissive = 'RESTRICTIVE'");
        Assert.Equal(ProductScopes.Tables.Where(t => t.Kind != ProductScopeKind.Shared).Select(t => t.Table).Order(StringComparer.Ordinal), policies.Order(StringComparer.Ordinal));

        // Everybody's actions are recorded, and an import may bring a vulnerability nobody had; only the reading is limited.
        Assert.Equal(["audit_events", "vulnerabilities"], await SqlAsync("SELECT tablename FROM pg_policies WHERE schemaname = 'aftory' AND policyname = 'product_scope' AND with_check IS NULL ORDER BY 1"));

        var columns = (await SqlAsync("SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema = 'aftory'")).ToHashSet();
        var triggers = (await SqlAsync("SELECT c.relname || '.' || t.tgname FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE NOT t.tgisinternal")).ToHashSet();
        Assert.All(ProductScopes.Tables.Where(t => t.Kind == ProductScopeKind.Inherited), t =>
        {
            Assert.Contains($"{t.Table}.{ProductScopes.Column}", columns);
            Assert.Contains($"{t.Table}.{t.Key}", columns);
            Assert.Contains($"{t.Table}.{t.Table}_product", triggers);
            Assert.True(ProductScopes.Of(t.Parent)?.Kind is ProductScopeKind.Product or ProductScopeKind.Inherited, $"{t.Table}: {t.Parent} has no product to give.");
        });
        Assert.All(ProductScopes.Tables.Where(t => t.Kind is ProductScopeKind.Related or ProductScopeKind.Shared), t => Assert.False(string.IsNullOrWhiteSpace(t.Reason), t.Table));
    }

    [Fact]
    public async Task The_database_alone_hides_and_refuses_the_other_products()
    {
        var lab = await LabAsync();
        var session = $"SELECT set_config('aftory.tenant_id', '{lab.Tenant}', false);";
        async Task<string[]> Products(string? limit) =>
            [.. (await SqlAsync($"{session} {(limit is null ? "" : $"SELECT set_config('aftory.products', '{limit}', false);")} SELECT 'row ' || name FROM aftory.products",
                factory.RuntimeConnectionString)).Where(r => r.StartsWith("row ", StringComparison.Ordinal)).Order()];

        // Whoever forgets to say what may be seen sees nothing.
        Assert.Empty(await Products(null));
        Assert.Empty(await Products(""));
        Assert.Equal(["row One", "row Two"], await Products("all"));
        Assert.Equal(["row One"], await Products(lab.One.ToString()));

        var limited = $"{session} SELECT set_config('aftory.products', '{lab.One}', false);";
        async Task<string> Refused(string sql) => (await Assert.ThrowsAsync<PostgresException>(() => SqlAsync($"{limited} {sql}", factory.RuntimeConnectionString))).SqlState;
        Assert.Equal("42501", await Refused("""
            INSERT INTO aftory.products SELECT (jsonb_populate_record(p, jsonb_build_object('id', gen_random_uuid(), 'external_id', 'new'))).* FROM aftory.products p
            """));
        Assert.NotEqual(["0"], await SqlAsync($"SELECT count(*) FROM aftory.audit_events WHERE tenant_id = '{lab.Tenant}'"));
        Assert.Equal("0", (await SqlAsync($"{limited} SELECT count(*) FROM aftory.audit_events", factory.RuntimeConnectionString))[^1]);
        await SqlAsync($"{limited} UPDATE aftory.products SET name = 'Mine' WHERE id = '{lab.Two}'", factory.RuntimeConnectionString);
        Assert.Equal(["Two"], await SqlAsync($"SELECT name FROM aftory.products WHERE id = '{lab.Two}'"));
    }

    // ---- giving and lifting -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_limit_holds_from_the_next_request_in_open_sessions_and_for_api_tokens()
    {
        var lab = await LabAsync();
        var (id, member) = await MemberAsync(lab, Role.SecurityManager);
        var token = (await Expect<JsonObject>(await member.PostAsJsonAsync(U("api-tokens"), new { name = "Export", lifetimeDays = 30 }), HttpStatusCode.Created))["token"]!.GetValue<string>();
        using var script = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        script.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(["One", "Two"], await SeesAsync(member));
        Assert.Equal(["One", "Two"], await SeesAsync(script));
        Assert.Null((await MemberRowAsync(lab.Admin, id)).ProductIds);

        Assert.Equal(new[] { lab.One }, (await Expect<Member>(await LimitAsync(lab.Admin, id, lab.One, lab.One))).ProductIds);
        Assert.Equal(["One"], await SeesAsync(member));
        Assert.Equal(["One"], await SeesAsync(script));
        Assert.Equal(HttpStatusCode.NotFound, (await script.GetAsync(U($"products/{lab.Two}"))).StatusCode);
        var me = await Expect<JsonObject>(await member.GetAsync(U("me")));
        Assert.Equal("One", Assert.Single(me["memberships"]![0]!["products"]!.AsArray())!["name"]!.GetValue<string>());
        Assert.Null((await Expect<JsonObject>(await lab.Admin.GetAsync(U("me"))))["memberships"]![0]!["products"]);

        Assert.Equal(new[] { lab.One, lab.Two }.Order(), (await Expect<Member>(await LimitAsync(lab.Admin, id, lab.One, lab.Two))).ProductIds);
        Assert.Equal(["One", "Two"], await SeesAsync(member));
        // Two products named is still a limit: a third one will not be seen.
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(U("tenant/members"))).StatusCode);

        Assert.Null((await Expect<Member>(await LimitAsync(lab.Admin, id, null))).ProductIds);
        Assert.Equal(3, (await SqlAsync($"SELECT 1 FROM aftory.audit_events WHERE tenant_id = '{lab.Tenant}' AND action = 'membership.products_changed'")).Count);
        Assert.Equal(["limited_to_products"], await SqlAsync($"SELECT DISTINCT details->>'reason' FROM aftory.audit_events WHERE tenant_id = '{lab.Tenant}' AND outcome = 'denied' AND actor_id = '{id}'"));
    }

    [Fact]
    public async Task Only_an_administrator_limits_only_to_own_products_and_never_another_administrator()
    {
        var lab = await LabAsync();
        var other = await LabAsync();
        var (id, member) = await MemberAsync(lab, Role.SecurityManager);
        Assert.Equal(HttpStatusCode.Forbidden, (await LimitAsync(member, id, lab.One)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LimitAsync(lab.Admin, id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LimitAsync(lab.Admin, id, lab.One, other.One)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LimitAsync(lab.Admin, lab.AdminId, lab.One)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await LimitAsync(other.Admin, id, other.One)).StatusCode);
        Assert.Null((await MemberRowAsync(lab.Admin, id)).ProductIds);

        // Becoming an administrator lifts the limit for good: taking the role back does not bring it back in silence.
        await Expect<Member>(await LimitAsync(lab.Admin, id, lab.One));
        async Task<Member> Roles(params string[] roles) => await Expect<Member>(await lab.Admin.PutAsJsonAsync(U($"tenant/members/{id}/roles"), new { roles }));
        Assert.Equal(new[] { lab.One }, (await Roles("viewer")).ProductIds);
        Assert.Null((await Roles("administrator")).ProductIds);
        Assert.Equal(["One", "Two"], await SeesAsync(member));
        Assert.Null((await Roles("viewer")).ProductIds);
    }

    [Fact]
    public async Task An_invitation_carries_the_limit_and_replaces_an_older_one()
    {
        var lab = await LabAsync();
        var (id, member) = await MemberAsync(lab);
        await Expect<Member>(await LimitAsync(lab.Admin, id, lab.One));
        Assert.Equal(HttpStatusCode.OK, (await lab.Admin.PostAsync(U($"tenant/members/{id}/revoke"), null)).StatusCode);

        Task<HttpResponseMessage> Invite(string role, params Guid[]? products) => lab.Admin.PostAsJsonAsync(U("tenant/invitations"),
            new { firstName = "Ida", lastName = "Nowak", email = $"ida-{lab.Tenant:N}@halvorn.example", roles = new[] { role }, productIds = products });
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite("operator")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite("operator", Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite("administrator", lab.Two)).StatusCode);
        var issued = await Expect<JsonObject>(await Invite("operator", lab.Two), HttpStatusCode.Created);
        Assert.Equal(lab.Two, Assert.Single(issued["productIds"]!.AsArray())!.GetValue<Guid>());
        var pending = await Expect<JsonObject>(await lab.Admin.GetAsync(U("tenant/invitations")));
        Assert.Equal(lab.Two, Assert.Single(pending["items"]!.AsArray())!["productIds"]![0]!.GetValue<Guid>());

        var accepted = await Expect<JsonObject>(await member.PostAsJsonAsync(U("invitations/accept"), new { token = issued["token"]!.GetValue<string>() }));
        Assert.Equal("Two", accepted["products"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(["Two"], await SeesAsync(member));
        Assert.Equal(new[] { lab.Two }, (await MemberRowAsync(lab.Admin, id)).ProductIds);
    }

    [Fact]
    public async Task A_group_from_the_identity_provider_gives_the_limit_like_a_role()
    {
        var lab = await LabAsync();
        var other = await LabAsync();
        async Task<HttpResponseMessage> Map(int revision, params object[] rules)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, U("tenant/idp-role-mapping")) { Content = JsonContent.Create(new { rules }) };
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{revision}\"");
            return await lab.Admin.SendAsync(request);
        }

        var subject = $"ida-{Guid.NewGuid():N}";
        async Task<Guid> SignIn(params string[] groups)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return (await scope.ServiceProvider.GetRequiredService<IdentityService>().SignInAsync(IdentityFixture.Issuer, subject, null, subject, groups, CancellationToken.None)).Id;
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await Map(0, new { group = "one", roles = new[] { "operator" }, productIds = new[] { other.One } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Map(0, new { group = "one", roles = new[] { "administrator" }, productIds = new[] { lab.One } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Map(0, new { group = "one", roles = new[] { "operator" }, productIds = new[] { lab.One } },
            new { group = "two", roles = new[] { "viewer" }, productIds = new[] { lab.Two } }, new { group = "all", roles = new[] { "viewer" } })).StatusCode);

        var ida = await SignIn("one");
        var client = await factory.SessionAsync(ida, lab.Tenant);
        Assert.Equal(["One"], await SeesAsync(client));
        await SignIn("one", "two");
        Assert.Equal(["One", "Two"], await SeesAsync(client));
        // A wide group beside a narrow one does not make the person an operator of everything.
        await SignIn("one", "all");
        Assert.Equal(["One"], await SeesAsync(client));
        await SignIn("all");
        Assert.Null((await MemberRowAsync(lab.Admin, ida)).ProductIds);

        // The mapping manages the limit, so it is not edited on the member; a changed mapping holds at once.
        Assert.Equal(HttpStatusCode.Conflict, (await LimitAsync(lab.Admin, ida, lab.One)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Map(1, new { group = "all", roles = new[] { "viewer" }, productIds = new[] { lab.Two } })).StatusCode);
        Assert.Equal(["Two"], await SeesAsync(client));
    }

    [Fact]
    public async Task An_answer_of_the_ai_made_with_wider_access_is_withheld()
    {
        var lab = await LabAsync();
        var (id, member) = await MemberAsync(lab);
        async Task<Guid> Task(params Guid[]? products) => await factory.InTenantAsync(lab.Tenant, async sp =>
        {
            var db = sp.GetRequiredService<AftoryDbContext>();
            var now = DateTimeOffset.UtcNow;
            var task = new AiTask
            {
                Id = Guid.NewGuid(),
                TenantId = lab.Tenant,
                RequestedBy = id,
                Feature = "data_question",
                FeatureVersion = 1,
                Refs = "{}",
                SettingsRevision = 1,
                ProductIds = products,
                Provider = "scripted",
                Language = "en",
                State = AiTaskState.Completed,
                MaxAttempts = 1,
                RunAfter = now,
                CreatedAt = now,
                FinishedAt = now,
                ExpiresAt = now.AddDays(1),
            };
            db.Add(task);
            await db.SaveChangesAsync();
            return task.Id;
        });
        var wide = await Task(null);
        var both = await Task(lab.One, lab.Two);
        var one = await Task(lab.One);
        async Task<Guid[]> Listed() => [.. (await Expect<JsonObject>(await member.GetAsync(U("ai/tasks"))))["items"]!.AsArray().Select(t => t!["id"]!.GetValue<Guid>()).Order()];

        Assert.Equal(new[] { wide, both, one }.Order(), await Listed());
        await Expect<Member>(await LimitAsync(lab.Admin, id, lab.One));
        Assert.Equal([one], await Listed());
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(U($"ai/tasks/{both}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(U($"ai/tasks/{wide}"))).StatusCode);
    }
}
