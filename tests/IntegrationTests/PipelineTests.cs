// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Emitter;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// The reference CI/CD contract (FR-072, PSCP-041) through the local emitter: manifest, SBOM and deployment are separate
/// inputs from a pipeline source, and a deployment never becomes proof of what runs.
/// </summary>
public class PipelineTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record ReleaseDto(Guid Id, string ReleaseExternalId, string VersionLabel);
    private sealed record ReleasePage(ReleaseDto[] Items);
    private sealed record SbomRevision(Guid Id, int Revision);
    private sealed record SbomList(SbomRevision[] Items);
    private sealed record ReleaseRef(Guid Id, string ExternalId);
    private sealed record Evidence(string State, ReleaseRef? Release, string[] Reasons, Guid[] InputObservationIds);
    private sealed record NodeDetail(Evidence Current);
    private sealed record Receipt(Guid EvidenceId, string Validation);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Product, Guid Node, Guid PipelineSource, string PipelineToken, HttpClient Collector);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string FixturePath(string dir, string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name);

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<(Guid Id, string Token)> SourceAsync(HttpClient admin, string name, string type, string[] kinds, Guid installation)
    {
        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"), new { name, type, allowedKinds = kinds }), HttpStatusCode.Created))
            .Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"),
            new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        return (source, (await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token);
    }

    private async Task<Lab> LabAsync()
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = (await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        var node = (await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = "a1", nodeType = "server" }),
            HttpStatusCode.Created)).Id;
        var pipeline = await SourceAsync(admin, "Azure DevOps lab-app", "pipeline", ["pipeline"], installation);
        var collector = await SourceAsync(admin, "Lab collector", "collector", ["runtime"], installation);
        return new Lab(tenant, admin, product.Id, node, pipeline.Id, pipeline.Token, Bearer(collector.Token));
    }

    private HttpClient Bearer(string token)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Runs aftory-emit as a pipeline step would, with the token in the environment and Aftory reached in process.</summary>
    private async Task<(int Exit, string Output, string Error)> EmitAsync(string token, params string[] args)
    {
        using var http = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await Cli.RunAsync(args, output, error, name => name == "AFTORY_TOKEN" ? token : null, http, CancellationToken.None);
        return (exit, output.ToString(), error.ToString());
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private static async Task<Evidence> NodeAsync(Lab lab) =>
        (await Expect<NodeDetail>(await lab.Admin.GetAsync(U($"/api/v1/nodes/{lab.Node}/evidence-state")))).Current;

    private async Task<long> CountAsync(string sql, Guid tenant)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("t", tenant);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task A_pipeline_sends_manifest_SBOM_and_deployment_separately_and_none_of_them_is_runtime()
    {
        var lab = await LabAsync();
        var manifest = FixturePath("releases", "lab-app-b102.json");
        var sbom = FixturePath("sbom", "lab-app-b102.cdx.json");

        // Each input is its own step; a retried step is recognised and changes nothing.
        Assert.Equal(0, (await EmitAsync(lab.PipelineToken, "release", "--product", "lab-app", "--manifest", manifest)).Exit);
        var again = await EmitAsync(lab.PipelineToken, "release", "--product", "lab-app", "--manifest", manifest);
        Assert.Equal((0, "release: AlreadyKnown (200)"), (again.Exit, again.Output.Trim()));
        var release = Assert.Single((await Expect<ReleasePage>(await lab.Admin.GetAsync(U($"/api/v1/products/{lab.Product}/releases")))).Items);
        Assert.Equal(("lab-app-b102", "1.4.1"), (release.ReleaseExternalId, release.VersionLabel));

        Assert.Equal(0, (await EmitAsync(lab.PipelineToken, "sbom", "--product", "lab-app", "--release", "lab-app-b102", "--file", sbom)).Exit);
        await DrainAsync();
        Assert.Equal("sbom: AlreadyKnown (200)",
            (await EmitAsync(lab.PipelineToken, "sbom", "--product", "lab-app", "--release", "lab-app-b102", "--file", sbom)).Output.Trim());
        Assert.Single((await Expect<SbomList>(await lab.Admin.GetAsync(U($"/api/v1/releases/{release.Id}/sbom-imports")))).Items);

        var deployedAt = DateTimeOffset.UtcNow.AddMinutes(-30);
        string[] deploy = ["deployment", "--installation", "lab-cust-a-prod", "--node", "a1", "--release", "lab-app-b102", "--run", "4711", "--at", At(deployedAt)];
        Assert.Equal(0, (await EmitAsync(lab.PipelineToken, deploy)).Exit);
        Assert.Equal("deployment: AlreadyKnown (200)", (await EmitAsync(lab.PipelineToken, deploy)).Output.Trim());
        await DrainAsync();

        // A successful deployment of b102 is not a measurement: the node has no runtime evidence and no release (FR-072).
        var afterDeployment = await NodeAsync(lab);
        Assert.Equal("missing", afterDeployment.State);
        Assert.Null(afterDeployment.Release);

        // Only a runtime observation decides what runs.
        var runtime = JsonNode.Parse(await File.ReadAllTextAsync(FixturePath("lab-events", "a1.json")))!.AsObject();
        runtime["eventId"] = "runtime-a1-1";
        runtime["installationExternalId"] = "lab-cust-a-prod";
        runtime["nodeExternalId"] = "a1";
        runtime["observedAt"] = At(DateTimeOffset.UtcNow.AddMinutes(-10));
        runtime["processStartedAt"] = At(DateTimeOffset.UtcNow.AddMinutes(-20));
        Assert.Equal("accepted", (await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(runtime.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted)).Validation);
        await DrainAsync();
        var measured = await NodeAsync(lab);
        Assert.Equal("verified_observation", measured.State);
        Assert.Equal("lab-app-b102", measured.Release!.ExternalId);

        // A later deployment of another build (attempt 2 of the run) makes that measurement old news, not a b101 node.
        Assert.Equal(0, (await EmitAsync(lab.PipelineToken, "deployment", "--installation", "lab-cust-a-prod", "--node", "a1", "--release", "lab-app-b101",
            "--run", "4711", "--attempt", "2", "--at", At(DateTimeOffset.UtcNow.AddMinutes(-1)))).Exit);
        await DrainAsync();
        var redeployed = await NodeAsync(lab);
        Assert.Equal("invalidated", redeployed.State);
        Assert.Contains("change_after_observation", redeployed.Reasons);
        Assert.NotEqual("lab-app-b101", redeployed.Release?.ExternalId);

        // The pipeline is the actor of what it registered.
        Assert.Equal(1, await CountAsync(
            $"SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND actor_type = 'integration' AND actor_id = '{lab.PipelineSource}' AND action LIKE 'release.%'",
            lab.Tenant));
    }

    [Fact]
    public async Task Only_an_active_source_allowed_to_send_pipeline_evidence_describes_builds()
    {
        var lab = await LabAsync();
        var manifest = FixturePath("releases", "lab-app-b101.json");
        var collectorToken = lab.Collector.DefaultRequestHeaders.Authorization!.Parameter!;

        // A runtime collector may not register builds; the refusal is audited.
        var refused = await EmitAsync(collectorToken, "release", "--product", "lab-app", "--manifest", manifest);
        Assert.Equal(1, refused.Exit);
        Assert.Contains("403", refused.Error, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'pipeline.denied'", lab.Tenant));

        // Unknown products are not created by a pipeline; a wrong token is not a source; a browser session is not either.
        Assert.Equal(1, (await EmitAsync(lab.PipelineToken, "release", "--product", "other-app", "--manifest", manifest)).Exit);
        Assert.Equal(1, (await EmitAsync("aft_wrong", "release", "--product", "lab-app", "--manifest", manifest)).Exit);
        Assert.Equal(HttpStatusCode.Unauthorized, (await lab.Admin.PostAsync(U("/api/v1/integration/products/lab-app/releases"),
            new StringContent(await File.ReadAllTextAsync(manifest), Encoding.UTF8, "application/json"))).StatusCode);
        // And a source token reaches no screen endpoint.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(lab.PipelineToken).GetAsync(U("/api/v1/products"))).StatusCode);

        // The same release id with another build is a conflict, never an overwrite.
        Assert.Equal(0, (await EmitAsync(lab.PipelineToken, "release", "--product", "lab-app", "--manifest", manifest)).Exit);
        var changed = JsonNode.Parse(await File.ReadAllTextAsync(FixturePath("releases", "lab-app-b103.json")))!.AsObject();
        changed["releaseExternalId"] = "lab-app-b101";
        var changedPath = Path.Combine(Path.GetTempPath(), $"aftory-manifest-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(changedPath, changed.ToJsonString());
        try
        {
            var conflict = await EmitAsync(lab.PipelineToken, "release", "--product", "lab-app", "--manifest", changedPath);
            Assert.Equal(1, conflict.Exit);
            Assert.Contains("409", conflict.Error, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(changedPath);
        }

        // An SBOM for a release the product does not have is refused, and an invalid SBOM stores nothing.
        Assert.Equal(1, (await EmitAsync(lab.PipelineToken, "sbom", "--product", "lab-app", "--release", "lab-app-b999", "--file",
            FixturePath("sbom", "lab-app-b101.cdx.json"))).Exit);
        Assert.Equal(1, (await EmitAsync(lab.PipelineToken, "sbom", "--product", "lab-app", "--release", "lab-app-b101", "--file", manifest)).Exit);

        // A deployment to a node Aftory does not know is kept for review, and the step says so.
        var outside = await EmitAsync(lab.PipelineToken, "deployment", "--installation", "other-installation", "--node", "x1", "--release", "lab-app-b101",
            "--run", "1");
        Assert.Equal(0, outside.Exit);
        Assert.Contains("quarantined", outside.Output, StringComparison.Ordinal);

        // Suspended: nothing more is accepted from the pipeline.
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.PipelineSource}/suspend"), new { reason = "Pipeline rebuilt" }));
        var suspended = await EmitAsync(lab.PipelineToken, "release", "--product", "lab-app", "--manifest", manifest);
        Assert.Equal(1, suspended.Exit);
        Assert.Contains("not active", suspended.Error, StringComparison.Ordinal);
    }
}
