// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Product Registry (FR-010/011, T-REG-01) on real PostgreSQL, through the HTTP API.</summary>
public class ProductRegistryTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Product(Guid Id, string ExternalId, string Name, bool Archived, int ReleaseCount);
    private sealed record PageInfo(int Total, string? NextCursor);
    private sealed record ProductPage(Product[] Items, PageInfo Page);
    private sealed record Artifact(string Name, Guid? Mvid, string Algorithm, string Digest);
    private sealed record Release(Guid Id, Guid ProductId, string ReleaseExternalId, string VersionLabel, string ManifestDigest, int ArtifactCount, Artifact[]? Artifacts);
    private sealed record ReleasePage(Release[] Items, PageInfo Page);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Lab(string id) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", $"{id}.json"));

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private async Task<(Guid Tenant, HttpClient Admin)> TenantAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        return (tenant, await factory.SessionAsync(admin));
    }

    private static async Task<Product> CreateProductAsync(HttpClient client, string externalId = "lab-app", string name = "Lab App")
    {
        var response = await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId, name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Product>())!;
    }

    [Fact]
    public async Task Two_builds_with_the_same_version_label_are_two_releases()
    {
        var (_, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);

        var b102 = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b102")));
        var b103 = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b103")));

        Assert.Equal(HttpStatusCode.Created, b102.StatusCode);
        Assert.Equal(HttpStatusCode.Created, b103.StatusCode);
        var r102 = (await b102.Content.ReadFromJsonAsync<Release>())!;
        var r103 = (await b103.Content.ReadFromJsonAsync<Release>())!;
        Assert.Equal("1.4.1", r102.VersionLabel);
        Assert.Equal("1.4.1", r103.VersionLabel);
        Assert.NotEqual(r102.Id, r103.Id);
        Assert.NotEqual(r102.ManifestDigest, r103.ManifestDigest);
        Assert.Equal($"/api/v1/releases/{r102.Id}", b102.Headers.Location!.OriginalString);

        var page = await admin.GetFromJsonAsync<ReleasePage>(U($"/api/v1/products/{product.Id}/releases"));
        Assert.Equal(2, page!.Page.Total);
        Assert.Equal([r103.Id, r102.Id], page.Items.Select(r => r.Id));

        var detail = await admin.GetFromJsonAsync<Release>(U($"/api/v1/releases/{r103.Id}"));
        Assert.Equal(["LabApp.dll", "Newtonsoft.Json.dll"], detail!.Artifacts!.Select(a => a.Name));
        Assert.All(detail.Artifacts!, a => Assert.NotNull(a.Mvid));
    }

    [Fact]
    public async Task The_same_manifest_again_is_idempotent_even_reformatted()
    {
        var (_, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);
        var first = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")));
        var created = (await first.Content.ReadFromJsonAsync<Release>())!;

        var node = JsonNode.Parse(Lab("lab-app-b101"))!.AsObject();
        var artifacts = node["artifacts"]!.AsArray().Reverse().Select(a => a!.DeepClone()).ToArray();
        node["artifacts"] = new JsonArray(artifacts);
        var again = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(node.ToJsonString()));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(created.Id, (await again.Content.ReadFromJsonAsync<Release>())!.Id);
        Assert.Equal(1, (await admin.GetFromJsonAsync<ReleasePage>(U($"/api/v1/products/{product.Id}/releases")))!.Page.Total);
    }

    [Fact]
    public async Task A_changed_manifest_under_a_known_id_or_a_reused_artifact_set_is_refused_and_audited()
    {
        var (tenant, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);
        await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")));

        var tampered = JsonNode.Parse(Lab("lab-app-b101"))!.AsObject();
        tampered["artifacts"]![0]!["digest"] = new string('a', 64);
        var sameIdOtherBuild = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(tampered.ToJsonString()));

        var renamed = JsonNode.Parse(Lab("lab-app-b101"))!.AsObject();
        renamed["releaseExternalId"] = "lab-app-b101-again";
        var sameBuildOtherId = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(renamed.ToJsonString()));

        Assert.Equal(HttpStatusCode.Conflict, sameIdOtherBuild.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, sameBuildOtherId.StatusCode);
        Assert.Contains("lab-app-b101", await sameBuildOtherId.Content.ReadAsStringAsync());
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.Equal(2, await db.AuditEvents.CountAsync(a => a.TenantId == tenant && a.Action == "release.rejected"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.TenantId == tenant && a.Action == "release.registered"));
    }

    [Fact]
    public async Task Concurrent_registrations_of_one_build_create_exactly_one_release()
    {
        var (_, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b102")))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, r.StatusCode.ToString()));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<Release>())!.Id));
        Assert.Single(ids.Distinct());
    }

    [Fact]
    public async Task An_archived_product_keeps_its_history_and_takes_no_new_releases_until_reactivated()
    {
        var (_, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);
        await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")));

        var archived = await (await admin.PostAsync(U($"/api/v1/products/{product.Id}/archive"), null)).Content.ReadFromJsonAsync<Product>();
        var refused = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b102")));
        var replay = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")));
        var defaultList = await admin.GetFromJsonAsync<ProductPage>(U("/api/v1/products"));
        var fullList = await admin.GetFromJsonAsync<ProductPage>(U("/api/v1/products?includeArchived=true"));
        var history = await admin.GetFromJsonAsync<ReleasePage>(U($"/api/v1/products/{product.Id}/releases"));

        Assert.True(archived!.Archived);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Empty(defaultList!.Items);
        Assert.Equal(product.Id, Assert.Single(fullList!.Items).Id);
        Assert.Single(history!.Items);

        var reactivated = await (await admin.PostAsync(U($"/api/v1/products/{product.Id}/reactivate"), null)).Content.ReadFromJsonAsync<Product>();
        Assert.False(reactivated!.Archived);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b102")))).StatusCode);
    }

    [Fact]
    public async Task Products_are_unique_by_external_id_renamed_and_paged_by_name()
    {
        var (_, admin) = await TenantAsync();
        await CreateProductAsync(admin, "c-product", "Charlie");
        var bravo = await CreateProductAsync(admin, "b-product", "Bravo");
        await CreateProductAsync(admin, "a-product", "Alpha");

        var duplicate = await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "b-product", name = "Other" });
        var unknownField = await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "d-product", name = "Delta", tenantId = Guid.NewGuid() });
        var badId = await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "has space", name = "Delta" });
        var renamed = await admin.PatchAsJsonAsync(U($"/api/v1/products/{bravo.Id}"), new { name = "Bravo Server" });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownField.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);
        Assert.Equal("Bravo Server", (await renamed.Content.ReadFromJsonAsync<Product>())!.Name);

        var first = await admin.GetFromJsonAsync<ProductPage>(U("/api/v1/products?limit=2"));
        var second = await admin.GetFromJsonAsync<ProductPage>(U($"/api/v1/products?limit=2&cursor={first!.Page.NextCursor}"));
        Assert.Equal(["Alpha", "Bravo Server"], first.Items.Select(p => p.Name));
        Assert.Equal(["Charlie"], second!.Items.Select(p => p.Name));
        Assert.Null(second.Page.NextCursor);
        Assert.Equal(3, first.Page.Total);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(U("/api/v1/products?cursor=garbage"))).StatusCode);
    }

    [Fact]
    public async Task An_invalid_manifest_is_refused_with_the_fields_named()
    {
        var (_, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);
        var node = JsonNode.Parse(Lab("lab-app-b101"))!.AsObject();
        node["verified"] = true;
        node["publishedAt"] = "2026-12-01T10:00:00";

        var response = await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(node.ToJsonString()));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"verified\"", body);
        Assert.Contains("\"publishedAt\"", body);
    }

    [Theory]
    [InlineData(Role.Viewer, false)]
    [InlineData(Role.Operator, true)]
    [InlineData(Role.SecurityManager, true)]
    public async Task Viewers_read_but_do_not_change_the_registry(Role role, bool canWrite)
    {
        var (tenant, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);
        var user = await factory.UserAsync("member");
        await factory.AddMemberAsync(tenant, user, role);
        var member = await factory.SessionAsync(user);

        var read = await member.GetAsync(U($"/api/v1/products/{product.Id}"));
        var create = await member.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "other", name = "Other" });
        var register = await member.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")));
        var archive = await member.PostAsync(U($"/api/v1/products/{product.Id}/archive"), null);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.Created : HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.Created : HttpStatusCode.Forbidden, register.StatusCode);
        Assert.Equal(canWrite ? HttpStatusCode.OK : HttpStatusCode.Forbidden, archive.StatusCode);
    }

    [Fact]
    public async Task Another_tenants_products_and_releases_look_missing()
    {
        var (_, alice) = await TenantAsync();
        var (_, bob) = await TenantAsync();
        var product = await CreateProductAsync(alice);
        var release = (await (await alice.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")))).Content.ReadFromJsonAsync<Release>())!;

        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/products/{product.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/products/{product.Id}/releases"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(U($"/api/v1/releases/{release.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b102")))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PatchAsJsonAsync(U($"/api/v1/products/{product.Id}"), new { name = "Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(U($"/api/v1/products/{product.Id}/archive"), null)).StatusCode);
        Assert.Empty((await bob.GetFromJsonAsync<ProductPage>(U("/api/v1/products?includeArchived=true")))!.Items);

        // Bob may register the same external ids in his own tenant: identifiers are per tenant.
        var own = await CreateProductAsync(bob);
        Assert.Equal(HttpStatusCode.Created, (await bob.PostAsync(U($"/api/v1/products/{own.Id}/releases"), Json(Lab("lab-app-b101")))).StatusCode);
    }

    [Theory]
    [InlineData("UPDATE aftory.releases SET version_label = 'rewritten'")]
    [InlineData("UPDATE aftory.releases SET manifest_digest = repeat('0', 64)")]
    [InlineData("DELETE FROM aftory.releases")]
    [InlineData("UPDATE aftory.release_artifacts SET digest = repeat('0', 64)")]
    [InlineData("DELETE FROM aftory.release_artifacts")]
    [InlineData("TRUNCATE aftory.release_artifacts")]
    [InlineData("DELETE FROM aftory.products")]
    public async Task Registered_releases_cannot_be_changed_even_with_direct_sql(string sql)
    {
        var (_, admin) = await TenantAsync();
        var product = await CreateProductAsync(admin);
        await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"), Json(Lab("lab-app-b101")));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteAsOwnerAsync(sql));

        Assert.Contains("immutable", ex.MessageText);
    }

    [Fact]
    public async Task A_release_cannot_point_at_another_tenants_product_even_in_sql()
    {
        var (ta, alice) = await TenantAsync();
        var (tb, bob) = await TenantAsync();
        var product = await CreateProductAsync(alice);
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO aftory.releases (id, tenant_id, product_id, external_id, version_label, manifest_digest, artifact_set_digest, registered_at)
            VALUES ({Guid.NewGuid()}, {tb}, {product.Id}, 'x', '1', {new string('0', 64)}, {new string('0', 64)}, now())
            """));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, ex.SqlState);
        Assert.NotEqual(ta, tb);
        _ = bob;
    }
}
