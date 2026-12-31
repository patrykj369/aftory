// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// A synthetic organisation for the tests of docs/114–116: people in every role, products with releases that have their own
/// build identifiers, customers, installations with servers, and a collector whose measurements the real engine evaluates.
/// Nothing is written past the API.
/// </summary>
internal sealed class FleetLab
{
    private readonly PostgresApiFactory _factory;
    private readonly Dictionary<string, (Guid Id, Guid Mvid, string Name, string Digest)> _releases = [];
    private readonly Dictionary<string, Guid> _products = [];
    private readonly Dictionary<string, Guid> _customers = [];
    private readonly Dictionary<string, Guid> _installations = [];
    private readonly Dictionary<string, Guid> _nodes = [];
    private string _source = "";
    private HttpClient? _collector;

    private FleetLab(PostgresApiFactory factory) => _factory = factory;

    public Guid Tenant { get; private set; }
    public Guid AdminId { get; private set; }
    public HttpClient Admin { get; private set; } = null!;
    public HttpClient Security { get; private set; } = null!;
    public HttpClient Operator { get; private set; } = null!;
    public HttpClient Viewer { get; private set; } = null!;

    public Guid Product(string key) => _products[key];

    public Guid Release(string key) => _releases[key].Id;

    public Guid Customer(string key) => _customers[key];

    public Guid Installation(string key) => _installations[key];

    public Guid Node(string key) => _nodes[key];

    public string SourceId => _source;

    public static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    public static string S(JsonNode? node) => node!.GetValue<string>();

    public static int N(JsonNode? node) => node!.GetValue<int>();

    public static Guid G(JsonNode? node) => node!.GetValue<Guid>();

    public static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    public static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {body}");
        return body.Length == 0 || body[0] is not ('{' or '[') ? new JsonObject() : JsonNode.Parse(body)!;
    }

    public static async Task<JsonNode> Get(HttpClient client, string path) => await Json(await client.GetAsync(U(path)));

    public static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object? body = null, int? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, U(path)) { Content = body is null ? null : JsonContent.Create(body) };
        if (ifMatch is { } revision)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{revision.ToString(CultureInfo.InvariantCulture)}\""));
        }

        return await client.SendAsync(request);
    }

    public static async Task<JsonNode> Post(HttpClient client, string path, object? body = null, HttpStatusCode status = HttpStatusCode.OK, int? ifMatch = null) =>
        await Json(await Send(client, HttpMethod.Post, path, body, ifMatch), status);

    public static async Task<JsonNode> Put(HttpClient client, string path, object body, int? ifMatch = null, HttpStatusCode status = HttpStatusCode.OK) =>
        await Json(await Send(client, HttpMethod.Put, path, body, ifMatch), status);

    public static async Task Refused(HttpStatusCode status, HttpClient client, HttpMethod method, string path, object? body = null, int? ifMatch = null, string? field = null)
    {
        using var response = await Send(client, method, path, body, ifMatch);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {text}");
        if (field is not null)
        {
            Assert.True(JsonNode.Parse(text)!["errors"]?.AsObject().ContainsKey(field) == true, $"No error for {field}: {text}");
        }
    }

    public static async Task<FleetLab> CreateAsync(PostgresApiFactory factory, string product = "app")
    {
        await factory.EnsureMigratedAsync();
        var lab = new FleetLab(factory) { AdminId = await factory.UserAsync("admin") };
        lab.Tenant = await factory.TenantAsync(lab.AdminId);
        lab.Admin = await factory.SessionAsync(lab.AdminId, lab.Tenant);
        lab.Security = await lab.MemberAsync("security", Role.SecurityManager);
        lab.Operator = await lab.MemberAsync("operator", Role.Operator);
        lab.Viewer = await lab.MemberAsync("viewer", Role.Viewer);
        await lab.AddProductAsync(product);
        return lab;
    }

    public async Task<HttpClient> MemberAsync(string name, Role role) => await _factory.SessionAsync(await AddMemberAsync(name, role), Tenant);

    public async Task<Guid> AddMemberAsync(string name, Role role)
    {
        var user = await _factory.UserAsync(name);
        await _factory.AddMemberAsync(Tenant, user, role);
        return user;
    }

    /// <summary>A member who sees only the named products (docs/104).</summary>
    public async Task<HttpClient> LimitedAsync(string name, Role role, params string[] products)
    {
        var user = await AddMemberAsync(name, role);
        await Put(Admin, $"tenant/members/{user}/products", new { productIds = products.Select(Product).ToArray() });
        return await _factory.SessionAsync(user, Tenant);
    }

    public async Task<Guid> AddProductAsync(string key) => _products[key] =
        G((await Post(Admin, "products", new { externalId = $"prod-{key}", name = $"Product {key}" }, HttpStatusCode.Created))["id"]);

    /// <summary>A release with one assembly of its own; the key is also its version label unless one is given.</summary>
    public async Task<Guid> AddReleaseAsync(string key, string product = "app", string? version = null, string? sbom = null)
    {
        var mvid = Guid.NewGuid();
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{product}/{key}")));
        var name = $"{product}.dll";
        var created = await Post(Admin, $"products/{Product(product)}/releases", new
        {
            schemaVersion = 1,
            releaseExternalId = key,
            versionLabel = version ?? key,
            identity = "every listed assembly loaded with the listed MVID",
            artifacts = new[] { new { name, mvid, algorithm = "sha256", digest } },
        }, HttpStatusCode.Created);
        var id = G(created["id"]);
        _releases[key] = (id, mvid, name, digest);
        if (sbom is not null)
        {
            using var response = await Admin.PostAsync(U($"releases/{id}/sbom-imports"), new StringContent(sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"));
            await Json(response, HttpStatusCode.Accepted);
            await DrainAsync();
        }

        return id;
    }

    public async Task<Guid> AddCustomerAsync(string key) => _customers[key] =
        G((await Post(Admin, "customers", new { externalId = $"cust-{key}", name = $"Customer {key}" }, HttpStatusCode.Created))["id"]);

    /// <summary>
    /// An installation with its servers ("web", "web:database"), each running a release or nothing known (null). With a
    /// confirmed list of servers the engine can decide it; without one it never says "fixed".
    /// </summary>
    public async Task<Guid> AddInstallationAsync(string key, string customer, IReadOnlyDictionary<string, string?> servers, string product = "app", bool confirmed = true,
        string? channel = null)
    {
        if (!_customers.ContainsKey(customer))
        {
            await AddCustomerAsync(customer);
        }

        var id = _installations[key] = G((await Post(Admin, "installations",
            new { externalId = key, customerId = Customer(customer), productId = Product(product), environment = "production" }, HttpStatusCode.Created))["id"]);
        if (channel is not null)
        {
            await Json(await Send(Admin, HttpMethod.Patch, $"installations/{id}", new { channel }));
        }

        foreach (var (server, _) in servers)
        {
            var parts = server.Split(':');
            _nodes[$"{key}/{parts[0]}"] = G((await Post(Admin, $"installations/{id}/nodes",
                new { externalId = parts[0], nodeType = "server", role = parts.Length > 1 ? parts[1] : null }, HttpStatusCode.Created))["id"]);
        }

        await ScopeAsync();
        foreach (var (server, release) in servers)
        {
            if (release is not null)
            {
                await RunsAsync(key, server.Split(':')[0], release);
            }
        }

        if (confirmed)
        {
            await ConfirmServersAsync(key, [.. servers.Keys.Select(s => s.Split(':')[0])]);
        }

        return id;
    }

    public async Task ConfirmServersAsync(string installation, string[] servers) =>
        await Post(Admin, $"installations/{Installation(installation)}/topology-observations",
            new { nodeExternalIds = servers, confirmedAt = At(DateTimeOffset.UtcNow.AddMinutes(-1)), source = "customer-confirmation" }, HttpStatusCode.Created);

    private async Task ScopeAsync()
    {
        if (_source.Length == 0)
        {
            _source = S((await Post(Admin, "sources", new { name = "Collector", type = "collector", allowedKinds = new[] { "runtime" } }, HttpStatusCode.Created))["source"]!["id"]);
            await Put(Admin, $"sources/{_source}/scope", new { installationIds = _installations.Values, nodeIds = Array.Empty<Guid>() });
            await Post(Admin, $"sources/{_source}/activate");
            _collector = Bearer(S((await Post(Admin, $"sources/{_source}/credentials", null, HttpStatusCode.Created))["token"]));
            return;
        }

        await Put(Admin, $"sources/{_source}/scope", new { installationIds = _installations.Values, nodeIds = Array.Empty<Guid>() });
    }

    public HttpClient Bearer(string token)
    {
        var client = _factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>The collector reports what a server runs; a null release is an unknown build.</summary>
    public async Task RunsAsync(string installation, string node, string? release, DateTimeOffset? observedAt = null)
    {
        var at = observedAt ?? DateTimeOffset.UtcNow.AddSeconds(-1);
        var r = release is null ? (Id: Guid.Empty, Mvid: Guid.NewGuid(), Name: "app.dll", Digest: new string('0', 64)) : _releases[release];
        await Json(await _collector!.PostAsync(U("ingest/events"), JsonContent.Create(new
        {
            schemaVersion = 1,
            eventId = $"m-{Guid.NewGuid():N}",
            kind = "runtime",
            installationExternalId = installation,
            nodeExternalId = node,
            observedAt = At(at),
            processStartedAt = At(at.AddSeconds(-1)),
            method = "application-runtime-manifest-v1",
            artifacts = new[] { new { name = r.Name, mvid = r.Mvid, algorithm = "sha256", digest = r.Digest, diskChangedSinceStartup = false } },
        })), HttpStatusCode.Accepted);
    }

    public async Task DrainAsync()
    {
        var runner = _factory.Services.GetRequiredService<JobRunner>();
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        for (var idle = 0; idle < 3;)
        {
            if (await runner.RunDueAsync(50, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
            {
                idle = 0;
            }
            else
            {
                idle++;
                await Task.Delay(30);
            }
        }
    }

    // ---- environment -------------------------------------------------------------------------------------------------

    /// <summary>Writes the dictionary: "key:kind:comparison", for example "database:database:dotted".</summary>
    public async Task ComponentsAsync(params string[] components)
    {
        var revision = N((await Get(Admin, "environment-components"))["revision"]);
        await Put(Admin, "environment-components", new
        {
            components = components.Select(c => c.Split(':')).Select(c => new { key = c[0], name = $"The {c[0]}", kind = c[1], comparison = c[2] }).ToArray(),
        }, revision);
        await DrainAsync();
    }

    /// <summary>A source that may send facts about the environment of the named installations.</summary>
    public async Task<(string Id, HttpClient Client)> EnvironmentSourceAsync(string name, params string[] installations)
    {
        var id = S((await Post(Admin, "sources", new { name, type = "other", allowedKinds = new[] { "environment" } }, HttpStatusCode.Created))["source"]!["id"]);
        await Put(Admin, $"sources/{id}/scope", new { installationIds = installations.Select(Installation).ToArray(), nodeIds = Array.Empty<Guid>() });
        await Post(Admin, $"sources/{id}/activate");
        return (id, Bearer(S((await Post(Admin, $"sources/{id}/credentials", null, HttpStatusCode.Created))["token"])));
    }

    /// <summary>The source says "component = version"; a null version says that the component is absent.</summary>
    public async Task<JsonNode> SeenAsync(HttpClient source, string installation, string component, string? version, string? node = null, DateTimeOffset? at = null)
    {
        var answer = await Post(source, "ingest/environment", new
        {
            schemaVersion = 1,
            items = new[]
            {
                new { installationExternalId = installation, nodeExternalId = node, componentKey = component, value = version, absent = version is null, observedAt = At(at ?? DateTimeOffset.UtcNow.AddMinutes(-1)) },
            },
        });
        await DrainAsync();
        return answer;
    }

    /// <summary>A person enters "component = version".</summary>
    public async Task EnteredAsync(string installation, string component, string? version, string? node = null)
    {
        await Post(Operator, $"installations/{Installation(installation)}/environment", new
        {
            items = new[] { new { componentKey = component, nodeId = node is null ? (Guid?)null : Node($"{installation}/{node}"), value = version, absent = version is null } },
        }, HttpStatusCode.Created);
        await DrainAsync();
    }

    // ---- known issues ------------------------------------------------------------------------------------------------

    public static object IssueContent(string title = "Invoice import drops lines", string? conditionNote = null, string severity = "high", string category = "regression",
        string[]? componentPurls = null, Guid[]? relatedIssueIds = null, object[]? conditions = null) => new
        {
            category,
            severity,
            title,
            symptoms = "After the update an imported invoice misses its last line.",
            businessImpact = "Internal: two customers may stop paying.",
            workaround = "available",
            workaroundText = "Import the invoice again with the old importer.",
            componentPurls,
            relatedIssueIds,
            conditionNote,
            conditions,
        };

    public async Task<Guid> AddIssueAsync(string number, string product = "app", object? content = null, params (string Release, string Outcome)[] decisions)
    {
        var id = G((await Post(Security, "known-issues", new { productId = Product(product), externalId = number, content = content ?? IssueContent() }, HttpStatusCode.Created))["id"]);
        if (decisions.Length > 0)
        {
            await DecideAsync(id, decisions);
        }

        return id;
    }

    /// <summary>Approved decisions about releases, written on top of whatever there is.</summary>
    public async Task DecideAsync(Guid issue, params (string Release, string Outcome)[] decisions)
    {
        var latest = (await Get(Security, $"known-issues/{issue}/releases"))["items"]!.AsArray().ToDictionary(r => G(r!["releaseId"]), r => N(r!["latestRevision"]));
        await Put(Security, $"known-issues/{issue}/assessments", new
        {
            approve = true,
            issueRevision = N((await Get(Security, $"known-issues/{issue}"))["issue"]!["revision"]),
            items = decisions.Select(d => new
            {
                releaseId = Release(d.Release),
                revision = latest[Release(d.Release)],
                outcome = d.Outcome,
                reason = $"Checked by the lab: {d.Outcome}.",
            }).ToArray(),
        });
        await DrainAsync();
    }
}
