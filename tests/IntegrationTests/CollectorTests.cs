// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Runtime.Loader;
using System.Text.Json.Nodes;
using Aftory.Collector;
using Aftory.Emitter;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// The Collector SDK against a real Aftory (FR-076–079, PSCP-045). The application is an assembly loaded into this test
/// process from its own directory, so the SDK reads a real loaded module from memory, exactly as inside a customer's
/// ASP.NET Core or worker process. T-SDK-01: start, update with restart, file swapped without restart. T-SDK-02: replay,
/// a node outside the scope, a revoked credential, no network, a payload over the limit.
/// </summary>
public sealed class CollectorTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string AppDll = "Aftory.MeasureTarget.dll";
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record CredentialRef(Guid Id);
    private sealed record Issued(CredentialRef Credential, string Token);
    private sealed record ReleaseRef(Guid Id, string ExternalId);
    private sealed record Evidence(string State, ReleaseRef? Release, string[] Reasons);
    private sealed record NodeDetail(Evidence Current);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Product, Guid Node, Guid Source, Guid CredentialId, string Token);

    private readonly List<DirectoryInfo> _dirs = [];
    private readonly List<AssemblyLoadContext> _contexts = [];

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync()
    {
        foreach (var context in _contexts)
        {
            context.Unload();
        }

        foreach (var dir in _dirs)
        {
            try
            {
                dir.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A file still mapped by an unloading context; the temp directory is cleaned by the system.
            }
        }

        return Task.CompletedTask;
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>A published application: its own directory with the application assembly, as the vendor ships it.</summary>
    private DirectoryInfo Publish(byte[]? assembly = null)
    {
        var dir = Directory.CreateTempSubdirectory("aftory-collector-app-");
        _dirs.Add(dir);
        var path = Path.Combine(dir.FullName, AppDll);
        if (assembly is null)
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, AppDll), path);
        }
        else
        {
            File.WriteAllBytes(path, assembly);
        }

        return dir;
    }

    /// <summary>"Starts" the application: loads its assembly from its directory into its own load context.</summary>
    private void Start(DirectoryInfo app)
    {
        var context = new AssemblyLoadContext($"app-{Guid.NewGuid():N}", isCollectible: true);
        _contexts.Add(context);
        context.LoadFromAssemblyPath(Path.Combine(app.FullName, AppDll));
    }

    private AftoryCollector Collector(Lab lab, DirectoryInfo app, DateTimeOffset started, string node = "a1", string? token = null, HttpClient? http = null,
        int maxEventBytes = 1024 * 1024) =>
        new(new CollectorOptions
        {
            Enabled = true,
            Endpoint = new Uri("https://localhost"),
            Token = token ?? lab.Token,
            InstallationExternalId = "lab-cust-a-prod",
            NodeExternalId = node,
            ApplicationDirectory = app.FullName,
            HeartbeatInterval = TimeSpan.FromMinutes(1),
            MaxEventBytes = maxEventBytes,
        }, http ?? factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") }), new InProcessReader(started), environment: _ => null);

    private async Task<Lab> LabAsync()
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created);
        var node = await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "a1", nodeType = "server" }),
            HttpStatusCode.Created);
        // A second node the source has no scope over.
        await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "a2", nodeType = "server" }),
            HttpStatusCode.Created);
        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab App collector SDK", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"),
            new { installationIds = Array.Empty<Guid>(), nodeIds = new[] { node.Id } }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var issued = await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created);
        return new Lab(tenant, admin, product.Id, node.Id, source, issued.Credential.Id, issued.Token);
    }

    private static async Task RegisterAsync(Lab lab, string release, string label, DirectoryInfo app) =>
        await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/products/{lab.Product}/releases"), ReleaseManifestBuilder.Build(release, label, app.FullName)),
            HttpStatusCode.Created);

    private async Task<Evidence> NodeAsync(Lab lab)
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }

        return (await Expect<NodeDetail>(await lab.Admin.GetAsync(U($"/api/v1/nodes/{lab.Node}/evidence-state")))).Current;
    }

    private async Task<int> ObservationsAsync(Lab lab)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Observations.IgnoreQueryFilters().CountAsync(o => o.TenantId == lab.Tenant);
    }

    /// <summary>Another build of the same assembly: the same bytes with a new MVID, as a rebuild gives.</summary>
    private static byte[] Rebuilt(DirectoryInfo app)
    {
        var bytes = File.ReadAllBytes(Path.Combine(app.FullName, AppDll));
        var manifest = ReleaseManifestBuilder.Build("probe", "0", app.FullName);
        var mvid = Guid.Parse((string)manifest["artifacts"]!.AsArray().Single(a => (string)a!["name"]! == AppDll)!["mvid"]!).ToByteArray();
        Guid.NewGuid().ToByteArray().CopyTo(bytes, bytes.AsSpan().IndexOf(mvid));
        return bytes;
    }

    [Fact]
    public async Task Start_update_with_restart_and_a_file_swapped_without_restart_are_each_reported_truthfully()
    {
        var lab = await LabAsync();
        var b1 = Publish();
        var b2 = Publish(Rebuilt(b1));
        await RegisterAsync(lab, "app-b1", "1.0.0", b1);
        await RegisterAsync(lab, "app-b2", "1.1.0", b2);

        // Start-up: the running b1 is recognised from memory.
        Start(b1);
        var started = DateTimeOffset.UtcNow.AddMinutes(-2);
        var collector = Collector(lab, b1, started);
        Assert.True(collector.Observe());
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal((null, 0, 0L), (collector.Status.LastFailure, collector.Status.Queued, collector.Status.Dropped));
        var running = await NodeAsync(lab);
        Assert.Equal(("verified_observation", "app-b1"), (running.State, running.Release?.ExternalId));

        // A heartbeat of the same process is a new observation, not a replay.
        Assert.True(collector.Observe());
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal(2, await ObservationsAsync(lab));

        // b2 is copied over b1 without a restart: the process still runs b1 and Aftory says review, never "updated".
        // Replaced the way a deployment does: a new file under the same name, the old one still mapped by the process.
        var path = Path.Combine(b1.FullName, AppDll);
        File.Copy(Path.Combine(b2.FullName, AppDll), path + ".new");
        File.Move(path, path + ".old");
        File.Move(path + ".new", path);
        Assert.True(collector.Observe());
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));
        var swapped = await NodeAsync(lab);
        Assert.Equal("review_required", swapped.State);
        Assert.Contains("file_changed_under_process", swapped.Reasons);

        // Restarted on b2 (its own directory, started after the last observation of b1): the update is visible, not a conflict.
        Start(b2);
        var restarted = Collector(lab, b2, DateTimeOffset.UtcNow);
        Assert.True(restarted.Observe());
        Assert.Null(await restarted.DeliverAsync(CancellationToken.None));
        var updated = await NodeAsync(lab);
        Assert.Equal(("verified_observation", "app-b2"), (updated.State, updated.Release?.ExternalId));
    }

    [Fact]
    public async Task Replays_foreign_nodes_revoked_credentials_lost_networks_and_large_payloads_never_count_and_never_stop_the_application()
    {
        var lab = await LabAsync();
        var app = Publish();
        await RegisterAsync(lab, "app-b1", "1.0.0", app);
        Start(app);
        var started = DateTimeOffset.UtcNow.AddMinutes(-2);

        // Replay: the same observation sent twice is stored once.
        var handler = new Recording(factory.Server.CreateHandler());
        var collector = Collector(lab, app, started, http: new HttpClient(handler) { BaseAddress = new Uri("https://localhost") });
        Assert.True(collector.Observe());
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));
        using var http = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var replay = new HttpRequestMessage(HttpMethod.Post, U("/api/v1/ingest/events")) { Content = new StringContent(handler.Bodies.Single(), System.Text.Encoding.UTF8, "application/json") };
        replay.Headers.Authorization = new("Bearer", lab.Token);
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(replay)).StatusCode);
        Assert.Equal(1, await ObservationsAsync(lab));
        Assert.DoesNotContain(lab.Token, handler.Bodies.Single(), StringComparison.Ordinal);

        // A node outside the source's scope: refused, not retried, nothing stored.
        var foreign = Collector(lab, app, started, node: "a2");
        Assert.True(foreign.Observe());
        Assert.Null(await foreign.DeliverAsync(CancellationToken.None));
        Assert.Equal((CollectorFailures.Forbidden, 0, 1L), (foreign.Status.LastFailure, foreign.Status.Queued, foreign.Status.Dropped));

        // A payload over the limit is never sent.
        var large = Collector(lab, app, started, maxEventBytes: 200);
        Assert.False(large.Observe());
        Assert.Equal((CollectorFailures.TooLarge, 0), (large.Status.LastFailure, large.Status.Queued));

        // No network: the observation waits in the bounded queue and the next attempt is scheduled; nothing throws.
        var offline = Collector(lab, app, started, http: new HttpClient(new Unreachable()) { BaseAddress = new Uri("https://localhost") });
        Assert.True(offline.Observe());
        var retry = await offline.DeliverAsync(CancellationToken.None);
        Assert.NotNull(retry);
        Assert.Equal((CollectorFailures.Unreachable, 1), (offline.Status.LastFailure, offline.Status.Queued));

        // Revoked credential: 401, dropped, and the application carries on.
        await Expect<JsonObject>(await lab.Admin.PostAsync(U($"/api/v1/sources/{lab.Source}/credentials/{lab.CredentialId}/revoke"), null));
        Assert.True(collector.Observe());
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal((CollectorFailures.Unauthorized, 0), (collector.Status.LastFailure, collector.Status.Queued));
        Assert.Equal(1, await ObservationsAsync(lab));
        Assert.Equal(("verified_observation", "app-b1"), ((await NodeAsync(lab)).State, (await NodeAsync(lab)).Release?.ExternalId));
    }

    private sealed class Recording(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class Unreachable : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused");
    }
}
