// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>FR-004 audit trail and T-SEC-03 (history cannot be modified).</summary>
public class AuditTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record AuditEventDto(Guid Id, string ActorType, string? ActorId, string Action, string? ObjectType, string? ObjectId,
        string Outcome, string? CorrelationId, JsonElement? Details, string? ActorName, string? ObjectName, PageRef? ObjectPage);

    private sealed record PageRef(string Type, Guid Id);

    private sealed record Created(Guid Id);

    private sealed record PageInfo(string? NextCursor);

    private sealed record AuditPage(AuditEventDto[] Items, PageInfo Page);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task Changes_are_audited_with_actor_tenant_object_and_correlation_id()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        using var request = new HttpRequestMessage(HttpMethod.Post, U("/api/v1/tenant/invitations"))
        {
            Content = JsonContent.Create(IdentityFixture.Invitation("operator")),
        };
        request.Headers.Add("X-Correlation-ID", "audit-test-0001");
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(request)).StatusCode);

        var page = await client.GetFromJsonAsync<AuditPage>(U("/api/v1/tenant/audit"));

        var created = Assert.Single(page!.Items, e => e.Action == "invitation.created" && e.CorrelationId == "audit-test-0001");
        Assert.Equal("user", created.ActorType);
        Assert.Equal(admin.ToString(), created.ActorId);
        Assert.Equal("invitation", created.ObjectType);
        Assert.Equal("succeeded", created.Outcome);
        Assert.Contains(page.Items, e => e.Action == "tenant.created");
        Assert.Contains(page.Items, e => e.Action == "invitation.accepted" && e.ObjectId == admin.ToString());
        // No token anywhere in the trail.
        Assert.DoesNotContain("token", JsonSerializer.Serialize(page), StringComparison.OrdinalIgnoreCase);
        _ = tenant;
    }

    [Fact]
    public async Task Denied_access_is_audited_in_the_tenant_where_it_happened()
    {
        var admin = await factory.UserAsync("admin");
        var viewer = await factory.UserAsync("viewer");
        var tenant = await factory.TenantAsync(admin);
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);

        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.SessionAsync(viewer)).GetAsync(U("/api/v1/tenant/members"))).StatusCode);

        var page = await (await factory.SessionAsync(admin)).GetFromJsonAsync<AuditPage>(U("/api/v1/tenant/audit"));
        var denied = Assert.Single(page!.Items, e => e.Action == "access.denied");
        Assert.Equal(viewer.ToString(), denied.ActorId);
        Assert.Equal("denied", denied.Outcome);
        Assert.Equal("GET /api/v1/tenant/members", denied.ObjectId);
    }

    [Fact]
    public async Task Cross_tenant_probe_is_recorded_without_showing_up_in_either_tenant()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        await factory.TenantAsync(alice);
        var tb = await factory.TenantAsync(bob);
        var probe = await factory.SessionAsync(alice, tb);

        Assert.Equal(HttpStatusCode.NotFound, (await probe.GetAsync(U("/api/v1/tenant/members"))).StatusCode);

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var row = await db.AuditEvents.SingleAsync(e => e.Action == "access.denied" && e.ActorId == alice.ToString());
        Assert.Null(row.TenantId);
        Assert.Contains(tb.ToString(), row.Details);
        var bobsAudit = await (await factory.SessionAsync(bob)).GetFromJsonAsync<AuditPage>(U("/api/v1/tenant/audit"));
        Assert.DoesNotContain(bobsAudit!.Items, e => e.ActorId == alice.ToString());
    }

    [Fact]
    public async Task Audit_of_one_tenant_is_invisible_to_another_and_pages_stably()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        var ta = await factory.TenantAsync(alice);
        await factory.TenantAsync(bob);
        var aliceClient = await factory.SessionAsync(alice);
        for (var i = 0; i < 3; i++)
        {
            await aliceClient.PostAsJsonAsync(U("/api/v1/tenant/invitations"), IdentityFixture.Invitation("viewer"));
        }

        var bobPage = await (await factory.SessionAsync(bob)).GetFromJsonAsync<AuditPage>(U("/api/v1/tenant/audit?limit=200"));
        var first = await aliceClient.GetFromJsonAsync<AuditPage>(U("/api/v1/tenant/audit?limit=2"));
        var second = await aliceClient.GetFromJsonAsync<AuditPage>(U($"/api/v1/tenant/audit?limit=2&cursor={first!.Page.NextCursor}"));

        Assert.DoesNotContain(bobPage!.Items, e => e.ActorId == alice.ToString());
        Assert.Equal(2, first.Items.Length);
        Assert.NotNull(first.Page.NextCursor);
        Assert.Empty(first.Items.Select(e => e.Id).Intersect(second!.Items.Select(e => e.Id)));
        Assert.Equal(HttpStatusCode.BadRequest, (await aliceClient.GetAsync(U("/api/v1/tenant/audit?cursor=garbage!"))).StatusCode);
        _ = ta;
    }

    [Fact]
    public async Task Objects_are_named_as_they_are_now_and_only_in_the_readers_organisation()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        var ta = await factory.TenantAsync(alice);
        await factory.TenantAsync(bob);
        var client = await factory.SessionAsync(alice);
        var bobs = await factory.SessionAsync(bob);
        var product = await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "shop", name = "Shop" })).Content.ReadFromJsonAsync<Created>();
        var foreign = await (await bobs.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "other", name = "Not yours" })).Content.ReadFromJsonAsync<Created>();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(ta);
            var audit = scope.ServiceProvider.GetRequiredService<AuditLog>();
            await audit.AppendAsync("product.renamed", ta, AuditOutcome.Succeeded, "product", foreign!.Id.ToString());
            await audit.AppendAsync("product.archived", ta, AuditOutcome.Succeeded, "product", "not-an-id");
        }

        var items = (await client.GetFromJsonAsync<AuditPage>(U("/api/v1/tenant/audit")))!.Items;

        var created = Assert.Single(items, e => e.Action == "product.created");
        Assert.Equal("Shop", created.ObjectName);
        Assert.Equal(new PageRef("product", product!.Id), created.ObjectPage);
        Assert.All(items.Where(e => e.Action is "product.renamed" or "product.archived"), e => Assert.Null(e.ObjectName));
        Assert.DoesNotContain("Not yours", JsonSerializer.Serialize(items), StringComparison.Ordinal);
        // The words for an invitation or the organisation come from its kind: there is no name to look up.
        Assert.Null(Assert.Single(items, e => e.Action == "tenant.created").ObjectName);
    }

    [Fact]
    public async Task Every_kind_of_named_object_can_be_looked_up()
    {
        var tenant = await factory.TenantAsync(await factory.UserAsync("admin"));
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
        var objects = scope.ServiceProvider.GetRequiredService<AuditObjects>();

        foreach (var type in AuditObjects.NamedTypes)
        {
            // A lookup the database cannot run throws here instead of breaking the page for whoever meets that object first.
            Assert.Empty(await objects.FindAsync([(type, Guid.CreateVersion7().ToString()), (type, null), (null, null)], CancellationToken.None));
        }
    }

    [Theory]
    [InlineData(Role.Viewer)]
    [InlineData(Role.Operator)]
    public async Task Only_administrators_and_security_managers_read_the_audit(Role role)
    {
        var admin = await factory.UserAsync("admin");
        var member = await factory.UserAsync("member");
        var tenant = await factory.TenantAsync(admin);
        await factory.AddMemberAsync(tenant, member, role);

        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.SessionAsync(member)).GetAsync(U("/api/v1/tenant/audit"))).StatusCode);
    }

    [Theory]
    [InlineData("UPDATE aftory.audit_events SET action = 'rewritten'")]
    [InlineData("DELETE FROM aftory.audit_events")]
    [InlineData("TRUNCATE aftory.audit_events")]
    public async Task Audit_history_cannot_be_changed_even_with_direct_sql(string sql)
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var before = await db.AuditEvents.CountAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteAsOwnerAsync(sql));

        Assert.Contains("append-only", ex.MessageText);
        Assert.Equal(before, await db.AuditEvents.CountAsync());
    }

    [Fact]
    public async Task Csrf_rejection_is_audited()
    {
        var user = await factory.UserAsync("csrf");
        var client = factory.CreateBrowserClient();
        await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={user}"));

        await client.PostAsJsonAsync(U("/api/v1/invitations/accept"), new { token = "x" });

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.True(await db.AuditEvents.AnyAsync(e => e.Action == "security.csrf_rejected" && e.ActorId == user.ToString()));
    }
}
