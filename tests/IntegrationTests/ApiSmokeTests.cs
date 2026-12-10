// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

public class ApiSmokeTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>
{
    private sealed record SystemInfo(string Product, string Version, string ApiVersion);

    [Fact]
    public async Task Migrations_apply_and_are_idempotent()
    {
        Assert.Equal(0, await DatabaseMigrator.MigrateAsync(factory.Services));
        Assert.Equal(0, await DatabaseMigrator.MigrateAsync(factory.Services));

        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
        // Every model change ships with a migration (contracts/README.md, migration model).
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Liveness_and_readiness_report_healthy_with_database()
    {
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/live", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/ready", UriKind.Relative))).StatusCode);
    }

    [Fact]
    public async Task System_info_returns_tenant_free_metadata_with_security_headers()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/api/v1/system/info", UriKind.Relative));

        response.EnsureSuccessStatusCode();
        var info = await response.Content.ReadFromJsonAsync<SystemInfo>();
        Assert.Equal("Aftory", info?.Product);
        Assert.Equal("v1", info?.ApiVersion);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.True(response.Headers.Contains("X-Correlation-ID"));
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details_with_correlation_id()
    {
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/does-not-exist", UriKind.Relative));
        request.Headers.Add("X-Correlation-ID", "smoke-test-0001");

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("smoke-test-0001", response.Headers.GetValues("X-Correlation-ID").Single());
        Assert.Contains("smoke-test-0001", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unsafe_correlation_id_is_replaced()
    {
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/health/live", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", "<bad id>");

        var response = await client.SendAsync(request);

        Assert.NotEqual("<bad id>", response.Headers.GetValues("X-Correlation-ID").Single());
    }

    [Fact]
    public async Task OpenApi_document_is_not_exposed_outside_development()
    {
        var client = factory.CreateClient();
        var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
