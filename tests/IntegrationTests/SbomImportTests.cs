// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>SBOM import (FR-012/013, T-REG-02): validation, idempotency, revisions, isolation and immutability.</summary>
public class SbomImportTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Product(Guid Id);
    private sealed record Release(Guid Id);
    private sealed record Job(Guid Id, string Type, string State);
    private sealed record Issue(string Path, string Message);
    private sealed record Import(Guid Id, string Status, string DocumentSha256, string JobState, int? Revision, Issue[] Errors);
    private sealed record RevisionDto(Guid Id, int Revision, string SpecVersion, string DocumentSha256, int ComponentCount, string? SubjectName, bool Current);
    private sealed record ListOf<T>(T[] Items);
    private sealed record Component(int Ordinal, string Name, string? Version, string? Purl);
    private sealed record PageInfo(int Total, string? NextCursor);
    private sealed record ComponentPage(Component[] Items, PageInfo Page);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string id) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, id));

    private static StringContent Sbom(string json, string mediaType = "application/vnd.cyclonedx+json") => new(json, Encoding.UTF8, mediaType);

    private static string Sha(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

    private async Task<(Guid Tenant, HttpClient Client, Guid Release)> ReleaseAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" })).Content.ReadFromJsonAsync<Product>())!;
        var release = await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json"));
        return (tenant, client, (await release.Content.ReadFromJsonAsync<Release>())!.Id);
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        while (await runner.RunDueAsync(20, CancellationToken.None) > 0)
        {
        }
    }

    private static async Task<Import[]> ImportsAsync(HttpClient client, Guid release) =>
        (await client.GetFromJsonAsync<ListOf<Import>>(U($"/api/v1/releases/{release}/sbom-imports")))!.Items;

    private static async Task<RevisionDto[]> RevisionsAsync(HttpClient client, Guid release) =>
        (await client.GetFromJsonAsync<ListOf<RevisionDto>>(U($"/api/v1/releases/{release}/sbom-revisions")))!.Items;

    [Fact]
    public async Task A_valid_sbom_becomes_revision_1_with_its_components_and_the_original_kept()
    {
        var (_, client, release) = await ReleaseAsync();
        var sbom = Fixture("sbom", "lab-app-b101.cdx.json");

        var response = await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(sbom));
        var job = await response.Content.ReadFromJsonAsync<Job>();
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($"/api/v1/jobs/{job!.Id}", response.Headers.Location!.OriginalString);
        Assert.Equal("queued", Assert.Single(await ImportsAsync(client, release)).Status);

        await DrainAsync();

        var import = Assert.Single(await ImportsAsync(client, release));
        var revision = Assert.Single(await RevisionsAsync(client, release));
        Assert.Equal("accepted", import.Status);
        Assert.Equal("succeeded", import.JobState);
        Assert.Equal(1, import.Revision);
        Assert.Equal((1, "1.7", "lab-app", true), (revision.Revision, revision.SpecVersion, revision.SubjectName, revision.Current));
        Assert.Equal(Sha(sbom), revision.DocumentSha256);

        var components = await client.GetFromJsonAsync<ComponentPage>(U($"/api/v1/sbom-revisions/{revision.Id}/components?q=newtonsoft"));
        var newtonsoft = Assert.Single(components!.Items);
        Assert.Equal("12.0.3", newtonsoft.Version);
        Assert.StartsWith("pkg:nuget/Newtonsoft.Json@12.0.3", newtonsoft.Purl, StringComparison.Ordinal);

        var download = await client.GetAsync(U($"/api/v1/sbom-revisions/{revision.Id}/document"));
        Assert.Equal(sbom, await download.Content.ReadAsStringAsync());
        Assert.Equal("application/vnd.cyclonedx+json", download.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task The_same_document_again_changes_nothing_and_a_correction_is_a_new_revision()
    {
        var (tenant, client, release) = await ReleaseAsync();
        var first = Fixture("sbom", "lab-app-b101.cdx.json");
        var corrected = Fixture("sbom", "lab-app-b102.cdx.json");

        // Twice before the worker runs: one job, one import.
        var a = await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(first));
        var b = await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(first));
        Assert.Equal((await a.Content.ReadFromJsonAsync<Job>())!.Id, (await b.Content.ReadFromJsonAsync<Job>())!.Id);
        await DrainAsync();

        // After it ran: the current revision answers directly.
        var again = await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(first));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1, (await again.Content.ReadFromJsonAsync<RevisionDto>())!.Revision);

        await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(corrected));
        await DrainAsync();
        await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(first));
        await DrainAsync();

        var revisions = await RevisionsAsync(client, release);
        Assert.Equal([3, 2, 1], revisions.Select(r => r.Revision));
        Assert.Equal([Sha(first), Sha(corrected), Sha(first)], revisions.Select(r => r.DocumentSha256));
        Assert.True(revisions[0].Current);
        Assert.False(revisions[1].Current);
        Assert.Equal(3, (await ImportsAsync(client, release)).Length);

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.Equal(3, await db.OutboxMessages.CountAsync(m => m.TenantId == tenant && m.Type == "sbom.revision_created"));
    }

    [Fact]
    public async Task A_document_that_breaks_the_schema_is_rejected_with_reasons_and_no_revision()
    {
        var (tenant, client, release) = await ReleaseAsync();
        var doc = JsonNode.Parse(Fixture("sbom", "lab-app-b101.cdx.json"))!.AsObject();
        doc["components"]![0]!["type"] = "spaceship";

        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(doc.ToJsonString()))).StatusCode);
        await DrainAsync();

        var import = Assert.Single(await ImportsAsync(client, release));
        Assert.Equal("rejected", import.Status);
        Assert.Equal("succeeded", import.JobState);
        Assert.Contains(import.Errors, e => e.Path.StartsWith("components[0]", StringComparison.Ordinal));
        Assert.Empty(await RevisionsAsync(client, release));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.True(await db.AuditEvents.AnyAsync(e => e.TenantId == tenant && e.Action == "sbom.rejected"));
    }

    [Theory]
    [InlineData("{not json", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("""{"bomFormat":"CycloneDX","specVersion":"1.4","components":[]}""", "application/vnd.cyclonedx+json", HttpStatusCode.BadRequest)]
    [InlineData("""{"spdxVersion":"SPDX-2.3"}""", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("<bom/>", "application/xml", HttpStatusCode.UnsupportedMediaType)]
    public async Task Unsupported_documents_are_refused_before_anything_is_queued(string body, string mediaType, HttpStatusCode expected)
    {
        var (_, client, release) = await ReleaseAsync();

        var response = await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(body, mediaType));

        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(await ImportsAsync(client, release));
    }

    [Fact]
    public async Task An_sbom_over_the_limit_is_refused()
    {
        var (_, client, release) = await ReleaseAsync();
        var limit = factory.Services.GetRequiredService<StorageOptions>().MaxDocumentBytes;
        var huge = """{"bomFormat":"CycloneDX","specVersion":"1.6","x":" """ + new string('a', (int)limit) + "\"}";

        var response = await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(huge));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Viewers_read_sboms_but_cannot_import_and_other_tenants_see_nothing()
    {
        var (tenant, client, release) = await ReleaseAsync();
        await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(Fixture("sbom", "lab-app-b101.cdx.json")));
        await DrainAsync();
        var revision = Assert.Single(await RevisionsAsync(client, release));

        var viewerId = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewerId, Role.Viewer);
        var viewer = await factory.SessionAsync(viewerId);
        Assert.Single(await RevisionsAsync(viewer, release));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await viewer.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(Fixture("sbom", "lab-app-b102.cdx.json")))).StatusCode);

        var bob = await factory.UserAsync("bob");
        await factory.TenantAsync(bob);
        var other = await factory.SessionAsync(bob);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/releases/{release}/sbom-revisions"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/releases/{release}/sbom-imports"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/sbom-revisions/{revision.Id}/components"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/sbom-revisions/{revision.Id}/document"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(Fixture("sbom", "lab-app-b102.cdx.json")))).StatusCode);
    }

    [Theory]
    [InlineData("UPDATE aftory.sbom_revisions SET spec_version = '1.5'")]
    [InlineData("DELETE FROM aftory.sbom_revisions")]
    [InlineData("UPDATE aftory.sbom_components SET version = '99'")]
    [InlineData("DELETE FROM aftory.sbom_components")]
    [InlineData("DELETE FROM aftory.sbom_imports")]
    public async Task Accepted_revisions_cannot_be_changed_even_with_direct_sql(string sql)
    {
        var (_, client, release) = await ReleaseAsync();
        await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"), Sbom(Fixture("sbom", "lab-app-b101.cdx.json")));
        await DrainAsync();
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));

        Assert.Contains("immutable", ex.MessageText);
    }
}
