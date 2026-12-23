// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Release recognition and evidence quality at ingest, on the lab's real builds (FR-042/043, T-EV-01–03, PSCP-022).</summary>
public class RecognitionTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(Guid EvidenceId, string Validation);
    private sealed record Recognition(string Algorithm, string Status, Guid? ReleaseId, string? ReleaseExternalId, string? ReleaseVersionLabel, string Quality,
        string[] Reasons, string[] FlaggedArtifacts);
    private sealed record ObservationDto(Guid Id, string EventId, string NodeExternalId, string Validation, Recognition? Recognition);
    private sealed record ObservationList(ObservationDto[] Items);

    private sealed record Lab(Guid Tenant, HttpClient Admin, Guid Product, Guid Source, HttpClient Collector, Dictionary<string, Guid> Releases);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>The lab's installed base (docs/08 §2): A, B (partly updated), C (test), D (no source), all three builds registered.</summary>
    private async Task<Lab> LabAsync(bool registerReleases = true)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var releases = new Dictionary<string, Guid>();
        if (registerReleases)
        {
            foreach (var r in new[] { "lab-app-b101", "lab-app-b102", "lab-app-b103" })
            {
                releases[r] = (await Expect<Created>(await RegisterAsync(client, product.Id, Fixture("releases", $"{r}.json")), HttpStatusCode.Created)).Id;
            }
        }

        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "lab-customers", name = "Lab customers" }),
            HttpStatusCode.Created);
        var installations = new List<Guid>();
        foreach (var (installation, environment, nodes) in new[]
        {
            ("lab-cust-a-prod", "production", new[] { "a1" }),
            ("lab-cust-b-prod", "production", ["b1", "b2"]),
            ("lab-cust-c-test", "test", ["c1"]),
            ("lab-cust-d-prod", "production", ["d1"]),
        })
        {
            var id = (await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
                new { externalId = installation, customerId = customer.Id, productId = product.Id, environment }), HttpStatusCode.Created)).Id;
            installations.Add(id);
            foreach (var node in nodes)
            {
                await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{id}/nodes"), new { externalId = node, nodeType = "server" }),
                    HttpStatusCode.Created);
            }
        }

        var source = (await Expect<Detail>(await client.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime", "offline-runtime", "pipeline", "download", "manual", "change" } }),
            HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = installations, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Lab(tenant, client, product.Id, source, collector, releases);
    }

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, Guid product, string manifest) =>
        client.PostAsync(U($"/api/v1/products/{product}/releases"), new StringContent(manifest, Encoding.UTF8, "application/json"));

    private static async Task<Receipt> SendAsync(Lab lab, string dir, string name) =>
        await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"), new StringContent(Fixture(dir, name), Encoding.UTF8, "application/json")),
            HttpStatusCode.Accepted);

    private static async Task<Dictionary<string, ObservationDto>> ObservationsAsync(Lab lab) =>
        (await Expect<ObservationList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/observations?limit=200")))).Items.ToDictionary(o => o.EventId);

    [Fact]
    public async Task The_lab_nodes_are_recognised_by_mvid_not_by_their_version_label()
    {
        var lab = await LabAsync();
        var receipts = new Dictionary<string, Receipt>();
        foreach (var node in new[] { "a1", "b1", "b2", "c1" })
        {
            receipts[node] = await SendAsync(lab, "lab-events", $"{node}.json");
        }

        var seen = (await ObservationsAsync(lab)).Values.ToDictionary(o => o.NodeExternalId);

        Assert.All(receipts.Values, r => Assert.Equal("accepted", r.Validation));
        Assert.Equal(("lab-app-b102", "1.4.1", "verified_observation"), (seen["a1"].Recognition!.ReleaseExternalId, seen["a1"].Recognition!.ReleaseVersionLabel, seen["a1"].Recognition!.Quality));
        Assert.Equal("lab-app-b102", seen["b1"].Recognition!.ReleaseExternalId);
        Assert.Equal("lab-app-b101", seen["b2"].Recognition!.ReleaseExternalId);
        // c1 says 1.4.1 like b102 and is a different, vulnerable build (T-REG-01).
        Assert.Equal((lab.Releases["lab-app-b103"], "1.4.1"), (seen["c1"].Recognition!.ReleaseId!.Value, seen["c1"].Recognition!.ReleaseVersionLabel!));
        Assert.All(seen.Values, o => Assert.Equal("release-recognition-v1", o.Recognition!.Algorithm));

        var announced = await InDbAsync(db => db.OutboxMessages.IgnoreQueryFilters()
            .Where(m => m.TenantId == lab.Tenant && m.Type == "evidence.received").Select(m => m.Payload).ToListAsync());
        Assert.Equal(4, announced.Count);
        Assert.All(announced, p => Assert.Contains("verified_observation", p, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_release_of_thousands_of_source_files_is_recognised_by_its_trees()
    {
        // ADR-033, docs/85 §3.4: 9,000 files, most of them with a name that repeats, as three artifacts.
        static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        static string Tree(string content) => Sha("aftory-tree-v1\n" + string.Concat(Enumerable.Range(0, 3000).Select(i => $"pkg{i:D4}/__init__.py")
            .Select(path => $"{Sha(path + content)}  {path}\n")));
        static object Artifact(string name, string digest) => new { name, algorithm = "sha256", digest };
        var lab = await LabAsync(registerReleases: false);
        async Task<HttpResponseMessage> Register(string id, IEnumerable<object> artifacts) =>
            await lab.Admin.PostAsJsonAsync(U($"/api/v1/products/{lab.Product}/releases"), new { schemaVersion = 1, releaseExternalId = id, versionLabel = "2.0.0", artifacts });
        async Task<Recognition> Observe(string id, params object[] artifacts)
        {
            var now = DateTimeOffset.UtcNow;
            await Expect<Receipt>(await lab.Collector.PostAsJsonAsync(U("/api/v1/ingest/events"), new
            {
                schemaVersion = 1,
                eventId = id,
                kind = "runtime",
                installationExternalId = "lab-cust-a-prod",
                nodeExternalId = "a1",
                observedAt = now,
                processStartedAt = now.AddMinutes(-1),
                method = "collector-sdk-in-process-v1",
                artifacts,
            }), HttpStatusCode.Accepted);
            return (await ObservationsAsync(lab))[id].Recognition!;
        }

        var files = Enumerable.Range(0, 9000).Select(i => Artifact("__init__.py", Sha($"{i}")));
        Assert.Equal(HttpStatusCode.BadRequest, (await Register("by-file", files)).StatusCode);

        var (app, requests, urllib) = (Artifact("tree:app", Tree("app")), Artifact("tree:requests@2.32.3", Tree("requests")), Artifact("tree:urllib3@2.2.3", Tree("urllib3")));
        await Expect<Created>(await Register("by-tree", [app, requests, urllib]), HttpStatusCode.Created);

        var running = await Observe("tree-1", app, requests, urllib);
        Assert.Equal(("by-tree", "verified_observation"), (running.ReleaseExternalId, running.Quality));

        // One dependency with other content under the same version is not this release.
        var patched = await Observe("tree-2", app, Artifact("tree:requests@2.32.3", Tree("patched")), urllib);
        Assert.Equal((null, "unverified"), (patched.ReleaseExternalId, patched.Quality));

        // Replaced on disk while the process runs: still this release, for a person to look at.
        var replaced = await Observe("tree-3", app, new { name = "tree:requests@2.32.3", algorithm = "sha256", digest = Tree("requests"), diskChangedSinceStartup = true }, urllib);
        Assert.Equal(("by-tree", "review_required"), (replaced.ReleaseExternalId, replaced.Quality));
        Assert.Equal(["tree:requests@2.32.3"], replaced.FlaggedArtifacts);
    }

    [Fact]
    public async Task A_swap_without_restart_needs_review_and_a_mix_after_restart_is_unknown()
    {
        var lab = await LabAsync();

        await SendAsync(lab, "lab-swap-1", "a1.json");
        await SendAsync(lab, "lab-swap-2", "a1.json");
        var all = (await ObservationsAsync(lab)).Values.OrderBy(o => o.EventId, StringComparer.Ordinal).ToList();
        var swapped = Assert.Single(all, o => o.Recognition!.Status == "recognised").Recognition!;
        var mixed = Assert.Single(all, o => o.Recognition!.Status == "unknown").Recognition!;

        Assert.Equal(("lab-app-b102", "review_required"), (swapped.ReleaseExternalId, swapped.Quality));
        Assert.Equal(["LabApp.dll"], swapped.FlaggedArtifacts);
        Assert.Contains("disk_changed_since_startup", swapped.Reasons);
        Assert.Equal(("unverified", (Guid?)null), (mixed.Quality, mixed.ReleaseId));
        Assert.Equal(["no_release_matches"], mixed.Reasons);
    }

    [Fact]
    public async Task Pipeline_download_and_manual_events_are_kept_but_never_count_as_runtime_evidence()
    {
        var lab = await LabAsync();

        foreach (var fixture in new[] { "ingest-pipeline-deployment.json", "ingest-download.json", "ingest-manual.json", "ingest-change-rollback.json" })
        {
            await SendAsync(lab, "events", fixture);
        }

        var all = (await ObservationsAsync(lab)).Values.ToList();
        Assert.Equal(4, all.Count);
        Assert.All(all, o => Assert.Equal(("accepted", "not_applicable", "not_evidence"), (o.Validation, o.Recognition!.Status, o.Recognition.Quality)));
        Assert.All(all, o => Assert.Null(o.Recognition!.ReleaseId)); // a claimed release is never taken as the running one
    }

    [Fact]
    public async Task Only_releases_of_the_installations_product_are_candidates_and_an_unregistered_build_is_unknown()
    {
        var lab = await LabAsync(registerReleases: false);
        var other = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "other-app", name = "Other App" }),
            HttpStatusCode.Created);
        var copy = JsonNode.Parse(Fixture("releases", "lab-app-b102.json"))!.AsObject();
        copy["releaseExternalId"] = "other-app-1";
        await Expect<Created>(await RegisterAsync(lab.Admin, other.Id, copy.ToJsonString()), HttpStatusCode.Created);

        await SendAsync(lab, "lab-events", "a1.json");
        var observed = Assert.Single((await ObservationsAsync(lab)).Values).Recognition!;

        Assert.Equal(("unknown", "unverified"), (observed.Status, observed.Quality));
    }

    [Fact]
    public async Task Quarantined_events_are_not_recognised_and_recognitions_cannot_be_changed()
    {
        var lab = await LabAsync();
        var unknownNode = JsonNode.Parse(Fixture("lab-events", "a1.json"))!.AsObject();
        unknownNode["nodeExternalId"] = "a9";
        unknownNode["eventId"] = "lab-a9-1";
        var quarantined = await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(unknownNode.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted);
        await SendAsync(lab, "lab-events", "a1.json");

        var all = await ObservationsAsync(lab);
        Assert.Equal("quarantined", quarantined.Validation);
        Assert.Null(all["lab-a9-1"].Recognition);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE aftory.observation_recognitions SET quality = 'verified_observation'",
            "DELETE FROM aftory.observation_recognitions",
            "TRUNCATE aftory.observation_recognitions",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    private async Task<T> InDbAsync<T>(Func<AftoryDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await query(scope.ServiceProvider.GetRequiredService<AftoryDbContext>());
    }
}
