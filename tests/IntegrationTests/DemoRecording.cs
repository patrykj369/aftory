// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;
using Aftory.UnitTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aftory.IntegrationTests;

/// <summary>The API on a clock the recording moves through three months.</summary>
public sealed class DemoRecordingFactory : PostgresApiFactory
{
    public DemoClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Webhooks:AllowedHosts", "hooks.halvorn.example");
        builder.UseSetting("Webhooks:PublicUrl", "https://aftory.halvorn.example/");
        builder.UseSetting("Alerts:Smtp:From", "aftory@halvorn.example");
        // The sources the monitoring page lists; nothing is fetched, the records come from the scenario.
        builder.UseSetting("Advisories:MirrorPath", Path.GetTempPath());
        builder.ConfigureServices(services => services.AddSingleton<IClock>(Clock));
    }
}

public sealed class DemoClock : IClock
{
    private long _ticks = DateTimeOffset.UtcNow.UtcTicks;

    /// <summary>Moves on by a tenth of a millisecond with every look: the names of jobs hold the time, so a clock that stands still loses jobs.</summary>
    public DateTimeOffset UtcNow
    {
        get => new(Interlocked.Add(ref _ticks, TimeSpan.TicksPerMillisecond / 10), TimeSpan.Zero);
        set => Interlocked.Exchange(ref _ticks, value.UtcTicks);
    }
}

/// <summary>
/// Records the data of the browser demo on the website (PSCP-127, docs/96). Off unless AFTORY_DEMO_OUT names the file to
/// write: <c>scripts/demo-recording.sh</c>. An invented company, Halvorn Software, lives through three months on the real
/// API, engine and database; then every answer the interface can ask for is written down. Nothing in the file is made by hand.
/// </summary>
public sealed class DemoRecording(DemoRecordingFactory factory) : IClassFixture<DemoRecordingFactory>, IAsyncLifetime
{
    // Real advisories about real libraries; only the company, its products and its customers are invented.
    private const string Newtonsoft = "CVE-2024-21907";
    private const string SystemTextJson = "CVE-2024-30105";
    private const string SqlClient = "CVE-2024-0056";
    private const string JsonParser = "CVE-2024-43485";
    private const string Log4Shell = "CVE-2021-44228";
    private const string CommonsText = "CVE-2022-42889";
    private static readonly string? Out = Environment.GetEnvironmentVariable("AFTORY_DEMO_OUT");
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly DateTimeOffset _end = new(DateTimeOffset.UtcNow.Ticks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, TimeSpan.Zero);
    private readonly SortedDictionary<string, string> _polish = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, JsonNode?> _get = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Release> _releases = [];
    private readonly Dictionary<string, Guid> _products = [];
    private readonly Dictionary<string, Guid> _customers = [];
    private readonly Dictionary<string, Guid> _installations = [];
    private HttpClient _admin = null!, _security = null!, _operator = null!;
    private readonly List<Guid> _teams = [];
    private Guid _tenant, _adminId, _securityId, _operatorId, _developerId, _supportId, _slowList, _forwarding;
    private string _collector = "", _pipeline = "";
    private readonly List<string> _refused = [];
    private int _event;

    private sealed record Artifact(string Name, string Digest, Guid? Mvid);

    private sealed record Release(string Product, string Version, bool Java, Artifact[] Artifacts, (string Name, string Version)[] Components)
    {
        public Guid Id { get; set; }

        public string ExternalId => $"{Product}-{Version}";
    }

    /// <summary>One installation and how its machines behave; the engine draws the conclusions.</summary>
    private sealed record Site(string Customer, string Name, string Product, string Environment, string From, string To, int UpdatedDaysAgo, string Story, params string[] Nodes)
    {
        public string Id => $"{Customer}-{Name}";
    }

    private static readonly (string Id, string Name, string Language)[] Customers =
    [
        ("alder", "Alder Valley Hospital", "en"), ("brennik", "Brennik Logistics", "pl"), ("corvane", "Corvane Insurance", "en"),
        ("dolmar", "Dolmar Water Works", "pl"), ("estrel", "Estrel Rail", "en"), ("fenwold", "Fenwold City Council", "en"),
        ("gorani", "Gorani Foods", "pl"), ("hestmark", "Hestmark Energy", "en"), ("ilvena", "Ilvena Clinics", "pl"),
        ("jorvane", "Jorvane Shipping", "en"), ("keldor", "Keldor Bank", "en"), ("lumbria", "Lumbria University", "en"),
    ];

    // Stories: ok (reports today), rollback (one machine went back to the old version), stale (stopped reporting),
    // pending (deployed, never measured), silent (nothing at all), swapped (files replaced, process not restarted),
    // unconfirmed (nobody confirmed the list of machines).
    private static readonly Site[] Sites =
    [
        new("alder", "prod", "desk", "production", "4.2.0", "4.2.1", 19, "ok", "app-01", "app-02"),
        new("alder", "test", "desk", "test", "4.2.0", "4.2.1", 22, "ok", "test-01"),
        new("brennik", "prod", "desk", "production", "4.2.0", "4.2.1", 17, "rollback", "app-01", "app-02", "app-03"),
        new("corvane", "prod", "desk", "production", "4.2.0", "4.2.0", 0, "ok", "app-01", "app-02"),
        new("dolmar", "prod", "desk", "production", "4.2.0", "4.2.1", 18, "stale", "srv-1", "srv-2"),
        new("estrel", "prod", "desk", "production", "4.2.0", "4.2.1", 12, "ok", "node-a", "node-b", "node-c"),
        new("fenwold", "prod", "desk", "production", "4.1.0", "4.2.1", 9, "pending", "vm-10", "vm-11"),
        new("gorani", "prod", "desk", "production", "4.1.0", "4.1.0", 0, "silent", "host-1"),
        new("hestmark", "prod", "desk", "production", "4.2.0", "4.2.1", 15, "ok", "web-1", "web-2"),
        new("hestmark", "staging", "desk", "staging", "4.2.0", "4.2.1", 20, "ok", "stage-1"),
        new("ilvena", "prod", "desk", "production", "4.2.0", "4.2.1", 11, "unconfirmed", "app-01"),
        new("jorvane", "prod", "desk", "production", "4.2.0", "4.2.1", 6, "swapped", "app-01", "app-02"),
        new("keldor", "prod", "desk", "production", "4.2.0", "4.2.1", 21, "ok", "core-1", "core-2"),
        new("keldor", "dr", "desk", "other", "4.2.0", "4.2.0", 0, "stale", "dr-1"),
        new("lumbria", "prod", "desk", "production", "4.1.0", "4.2.1", 14, "ok", "lx-01", "lx-02"),
        new("alder", "gw", "gateway", "production", "1.6.0", "1.6.1", 5, "ok", "gw-1", "gw-2"),
        new("brennik", "gw", "gateway", "production", "1.6.0", "1.6.0", 0, "ok", "gw-1"),
        new("estrel", "gw", "gateway", "production", "1.6.0", "1.6.0", 0, "ok", "gw-1", "gw-2"),
        new("hestmark", "gw", "gateway", "production", "1.5.2", "1.5.2", 0, "stale", "gw-1"),
        new("jorvane", "gw", "gateway", "production", "1.6.0", "1.6.0", 0, "silent", "gw-1"),
        new("keldor", "gw", "gateway", "production", "1.6.0", "1.6.0", 0, "ok", "gw-1", "gw-2"),
        new("corvane", "sync", "connect", "production", "2.8.0", "2.9.0", 48, "ok", "sync-1"),
        new("dolmar", "sync", "connect", "production", "2.8.0", "2.9.0", 45, "ok", "sync-1"),
        new("fenwold", "sync", "connect", "production", "2.8.0", "2.9.0", 50, "ok", "sync-1"),
        new("keldor", "sync", "connect", "production", "2.8.0", "2.9.0", 47, "ok", "sync-1", "sync-2"),
    ];

    public async Task InitializeAsync()
    {
        if (Out is not null)
        {
            await factory.EnsureMigratedAsync();
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Records_the_website_demo()
    {
        if (Out is null)
        {
            return;
        }

        await LiveAsync();
        await RecordAsync();
    }

    /// <summary>The three months, without writing anything down: other tests ask their own questions about this world.</summary>
    internal async Task LiveAsync()
    {
        At(-92);
        await PeopleAsync();
        await RegistryAsync();
        await SourcesAsync();
        await LifeAsync();
    }

    internal Guid Tenant => _tenant;

    internal HttpClient Administrator => _admin;

    internal IReadOnlyDictionary<string, Guid> Products => _products;

    internal Task CatchUpAsync() => DrainAsync();

    // ---- small helpers -------------------------------------------------------------------------------------------------

    private DateTimeOffset Now => factory.Clock.UtcNow;

    private void At(double days, double hours = 0) => factory.Clock.UtcNow = _end.AddDays(days).AddHours(hours);

    /// <summary>A text a person of the invented company typed, with the Polish one shown in the Polish demo.</summary>
    private string T(string english, string polish)
    {
        _polish[english] = polish;
        return english;
    }

    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    private static string Utc(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static string S(JsonNode? node) => node!.GetValue<string>();

    private static int N(JsonNode? node) => node!.GetValue<int>();

    private static Guid G(JsonNode? node) => node!.GetValue<Guid>();

    private static string Hash(string seed) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("aftory-demo:" + seed)));

    private static async Task<JsonNode> Json(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return body.Length == 0 ? new JsonObject() : JsonNode.Parse(body)!;
    }

    private static Task<JsonNode> Post(HttpClient client, string path, object? body = null) =>
        Json(body is null ? client.PostAsync(U(path), null) : client.PostAsJsonAsync(U(path), body));

    private static Task<JsonNode> Put(HttpClient client, string path, object body, int? revision = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, U(path)) { Content = JsonContent.Create(body) };
        if (revision is { } r)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{r}\""));
        }

        return Json(client.SendAsync(request));
    }

    private static Task<JsonNode> Get(HttpClient client, string path) => Json(client.GetAsync(U(path)));

    private static Task<JsonNode> Upload(HttpClient client, string path, string document, string type) =>
        Json(client.PostAsync(U(path), new ByteArrayContent(Encoding.UTF8.GetBytes(document)) { Headers = { ContentType = new MediaTypeHeaderValue(type) } }));

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(50, CancellationToken.None) + await outbox.DispatchAsync(100, CancellationToken.None) > 0)
        {
        }
    }

    /// <summary>What the worker does on its own between two moments of the story.</summary>
    private async Task WorkAsync()
    {
        // Halvorn Connect reports every hour. Without that the engine rightly reopens its closed campaign.
        if ((Now - _end).TotalDays > -44)
        {
            foreach (var site in Sites.Where(s => s.Product == "connect"))
            {
                foreach (var node in site.Nodes)
                {
                    await RunsAsync(site, node, site.To, _end.AddDays(-site.UpdatedDaysAgo).AddMinutes(20));
                }
            }
        }

        await DrainAsync();
        await factory.Services.GetRequiredService<AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        await factory.Services.GetRequiredService<FleetSweep>().SweepAsync(CancellationToken.None);
        await factory.Services.GetRequiredService<CampaignReviewSweep>().SweepAsync(CancellationToken.None);
        await factory.Services.GetRequiredService<AlertDeadlineSweep>().SweepAsync(CancellationToken.None);
        await factory.Services.GetRequiredService<FleetReportScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
    }

    // ---- the company ---------------------------------------------------------------------------------------------------

    private async Task<Guid> PersonAsync(string name, string mailbox)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IdentityService>()
            .SignInAsync(IdentityFixture.Issuer, $"demo-{mailbox}", $"{mailbox}@halvorn.example", name, CancellationToken.None)).Id;
    }

    private async Task PeopleAsync()
    {
        _adminId = await PersonAsync("Nina Falk", "nina.falk");
        _securityId = await PersonAsync("Oskar Wendt", "oskar.wendt");
        _operatorId = await PersonAsync("Lena Brandt", "lena.brandt");
        _developerId = await PersonAsync("Jonas Reuter", "jonas.reuter");
        _supportId = await PersonAsync("Ines Carvalho", "ines.carvalho");
        var viewer = await PersonAsync("Tomas Rehn", "tomas.rehn");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<IdentityService>();
            var created = await identity.CreateTenantAsync("halvorn", "Halvorn Software", null, CancellationToken.None);
            Assert.True(created.Ok);
            Assert.True((await identity.AcceptInvitationAsync(_adminId, created.Value!.Token, CancellationToken.None)).Ok);
            _tenant = created.Value.TenantId;
        }

        await factory.AddMemberAsync(_tenant, _securityId, Role.SecurityManager);
        await factory.AddMemberAsync(_tenant, _operatorId, Role.Operator);
        await factory.AddMemberAsync(_tenant, _developerId, Role.Operator);
        await factory.AddMemberAsync(_tenant, _supportId, Role.Operator);
        await factory.AddMemberAsync(_tenant, viewer, Role.Viewer);
        _admin = await factory.SessionAsync(_adminId, _tenant);
        _security = await factory.SessionAsync(_securityId, _tenant);
        _operator = await factory.SessionAsync(_operatorId, _tenant);
    }

    private static Release NetRelease(string product, string version, string main, params (string Name, string Version)[] components) =>
        new(product, version, false,
            [.. new[] { ($"{main}.dll", version) }.Concat(components.Select(c => ($"{c.Name}.dll", c.Version)))
                .Select(a => new Artifact(a.Item1, Hash($"{a.Item1}@{a.Item2}"), new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"mvid:{a.Item1}@{a.Item2}")).AsSpan(0, 16))))],
            components);

    private static Release JavaRelease(string product, string version, params (string Name, string Version)[] components) =>
        new(product, version, true,
            [.. new[] { ($"halvorn-{product}.jar", version) }.Concat(components.Select(c => ($"{c.Name.Split('/')[1]}-{c.Version}.jar", c.Version)))
                .Select(a => new Artifact(a.Item1, Hash($"{a.Item1}@{a.Item2}"), null))],
            components);

    private async Task RegistryAsync()
    {
        foreach (var (id, name) in new[] { ("desk", "Halvorn Desk"), ("gateway", "Halvorn Gateway"), ("connect", "Halvorn Connect") })
        {
            _products[id] = G((await Post(_admin, "products", new { externalId = id, name }))["id"]);
        }

        await ReleaseAsync(NetRelease("desk", "4.1.0", "Halvorn.Desk", ("Newtonsoft.Json", "12.0.3"), ("Microsoft.Data.SqlClient", "5.1.1"), ("Dapper", "2.1.35"), ("Serilog", "3.1.1")));
        await ReleaseAsync(NetRelease("desk", "4.2.0", "Halvorn.Desk", ("Newtonsoft.Json", "12.0.3"), ("Microsoft.Data.SqlClient", "5.1.2"), ("Dapper", "2.1.66"), ("Serilog", "4.2.0")));
        await ReleaseAsync(NetRelease("gateway", "1.5.2", "Halvorn.Gateway", ("System.Text.Json", "8.0.0"), ("Polly", "8.2.0")));
        await ReleaseAsync(NetRelease("gateway", "1.6.0", "Halvorn.Gateway", ("System.Text.Json", "8.0.3"), ("Polly", "8.5.0")));
        await ReleaseAsync(JavaRelease("connect", "2.8.0", ("org.apache.logging.log4j/log4j-core", "2.14.1"), ("org.apache.commons/commons-text", "1.9")));

        var customers = new StringBuilder("customer_external_id,customer_name,crm_ref\n");
        var number = 1040;
        foreach (var c in Customers)
        {
            customers.Append(CultureInfo.InvariantCulture, $"{c.Id},{c.Name},CRM-{number += 7}\n");
        }

        var installations = new StringBuilder("installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n");
        var nodes = new StringBuilder("node_external_id,installation_external_id,node_type,role,status\n");
        foreach (var s in Sites)
        {
            var confirmed = s.Story == "unconfirmed" ? "," : $"{Now.AddHours(-3).UtcDateTime:yyyy-MM-ddTHH:mm:ssZ},customer-confirmation";
            installations.Append(CultureInfo.InvariantCulture, $"{s.Id},{s.Customer},{s.Product},{s.Environment},field-team,{confirmed}\n");
            foreach (var node in s.Nodes)
            {
                nodes.Append(CultureInfo.InvariantCulture, $"{node},{s.Id},{(node.StartsWith("vm", StringComparison.Ordinal) ? "vm" : "server")},{s.Product},active\n");
            }
        }

        using var form = new MultipartFormDataContent();
        foreach (var (name, text) in new[] { ("customers", customers), ("installations", installations), ("nodes", nodes) })
        {
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text.ToString())) { Headers = { ContentType = new MediaTypeHeaderValue("text/csv") } }, name, $"{name}.csv");
        }

        var preview = await Json(_admin.PostAsync(U("installation-imports"), form));
        Assert.True(N(preview["errorCount"]) == 0, preview.ToJsonString());
        await Post(_admin, $"installation-imports/{S(preview["id"])}/commit");
        await DrainAsync();
        foreach (var c in (await Get(_admin, "customers?limit=200"))["items"]!.AsArray())
        {
            _customers[S(c!["externalId"])] = G(c["id"]);
        }

        foreach (var i in (await Get(_admin, "installations?limit=200"))["items"]!.AsArray())
        {
            _installations[S(i!["externalId"])] = G(i["id"]);
        }

        Assert.Equal(Sites.Length, _installations.Count);
        foreach (var c in Customers)
        {
            await Post(_admin, $"customers/{_customers[c.Id]}/security-contacts", new
            {
                name = T("Security desk", "Zespół bezpieczeństwa"),
                email = $"security@{c.Id}.example",
                role = "security",
                language = c.Language,
                verified = c.Id != "gorani",
                verificationNote = c.Id == "gorani" ? null : T("Confirmed by phone with the IT lead.", "Potwierdzone telefonicznie z kierownikiem IT."),
            });
        }
    }

    private async Task ReleaseAsync(Release r)
    {
        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["releaseExternalId"] = r.ExternalId,
            ["versionLabel"] = r.Version,
            ["identity"] = r.Java ? "every listed JAR loaded with the listed SHA-256" : "every listed assembly loaded with the listed MVID",
            ["artifacts"] = new JsonArray([.. r.Artifacts.Select(a => (JsonNode)ArtifactJson(a))]),
        };
        r.Id = G((await Upload(_admin, $"products/{_products[r.Product]}/releases", manifest.ToJsonString(), "application/json"))["id"]);
        _releases[r.ExternalId] = r;
        string Purl((string Name, string Version) c) => $"pkg:{(r.Java ? "maven" : "nuget")}/{c.Name}@{c.Version}";
        var sbom = new JsonObject
        {
            ["bomFormat"] = "CycloneDX",
            ["specVersion"] = "1.6",
            ["version"] = 1,
            ["serialNumber"] = $"urn:uuid:{Guid.NewGuid()}",
            ["metadata"] = new JsonObject { ["component"] = new JsonObject { ["type"] = "application", ["bom-ref"] = "app", ["name"] = $"halvorn-{r.Product}", ["version"] = r.Version } },
            ["components"] = new JsonArray([.. r.Components.Select(c => (JsonNode)new JsonObject
            {
                ["type"] = "library",
                ["bom-ref"] = Purl(c),
                ["name"] = c.Name.Split('/')[^1],
                ["version"] = c.Version,
                ["purl"] = Purl(c),
            })]),
        };
        await Upload(_admin, $"releases/{r.Id}/sbom-imports", sbom.ToJsonString(), "application/vnd.cyclonedx+json");
        await DrainAsync();
    }

    private static JsonObject ArtifactJson(Artifact a)
    {
        var o = new JsonObject { ["name"] = a.Name, ["algorithm"] = "sha256", ["digest"] = a.Digest };
        if (a.Mvid is { } mvid)
        {
            o["mvid"] = mvid.ToString();
        }

        return o;
    }

    private async Task<string> SourceAsync(string name, string type, string[] kinds, IEnumerable<Guid> scope)
    {
        var id = S((await Post(_admin, "sources", new { name, type, allowedKinds = kinds }))["source"]!["id"]);
        await Put(_admin, $"sources/{id}/scope", new { installationIds = scope, nodeIds = Array.Empty<Guid>() });
        await Post(_admin, $"sources/{id}/activate");
        return S((await Post(_admin, $"sources/{id}/credentials"))["token"]);
    }

    private async Task SourcesAsync()
    {
        await Put(_admin, "evidence-policy", new
        {
            runtimeValidityHours = 24,
            futureToleranceSeconds = 300,
            conflictWindowMinutes = 60,
            runtimeMethods = new[] { "collector-sdk-in-process-v1", "collector-sdk-jvm-v1" },
            note = T("Java agent added for Halvorn Connect.", "Dodany agent dla Javy, potrzebny w Halvorn Connect."),
        }, 0);
        var measured = Sites.Where(s => s.Story is not "silent").Select(s => _installations[s.Id]).ToArray();
        _collector = await SourceAsync("Collector SDK", "collector", ["runtime"], measured);
        _pipeline = await SourceAsync("Azure DevOps", "pipeline", ["pipeline"], _installations.Values);
        foreach (var (name, type, minutes, mode, contact) in new[]
        {
            ("Read the monitoring export", "monitoring_read", 45, "once", false),
            ("Measure on the server", "runtime_measurement", 45, "per_installation", false),
            ("Ask the customer for a report", "customer_report", 60, "per_installation", true),
            ("Confirm the list of servers", "topology_confirmation", 15, "per_installation", true),
        })
        {
            await Post(_admin, "actions", new
            {
                name = T(name, name switch
                {
                    "Read the monitoring export" => "Odczyt eksportu z monitoringu",
                    "Measure on the server" => "Pomiar na serwerze",
                    "Ask the customer for a report" => "Prośba do klienta o raport",
                    _ => "Potwierdzenie listy serwerów",
                }),
                type,
                ownerRef = contact ? "account-team" : "field-team",
                costMode = mode,
                expectedMinutes = minutes,
                requiresCustomerContact = contact,
                // Only Gateway sends what it runs to the monitoring.
                productId = type == "monitoring_read" ? _products["gateway"] : (Guid?)null,
            });
        }

        var since = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var (name, description, lead, members, products) in new[]
        {
            (T("Product security", "Bezpieczeństwo produktu"), T("Assesses vulnerabilities and runs campaigns", "Ocenia podatności i prowadzi kampanie"), _securityId, new[] { _securityId, _operatorId }, new[] { "desk", "gateway" }),
            (T("Connect development", "Rozwój Connect"), T("Builds and fixes Halvorn Connect", "Rozwija i naprawia Halvorn Connect"), _developerId, [_developerId, _securityId], ["connect"]),
            (T("Customer support", "Wsparcie klientów"), T("Talks to customers and plans maintenance windows", "Rozmawia z klientami i umawia okna serwisowe"), _supportId, [_supportId, _operatorId], []),
        })
        {
            _teams.Add(G((await Post(_admin, "teams", new
            {
                name,
                description,
                leadId = lead,
                memberIds = members,
                productIds = products.Select(p => _products[p]),
                rotation = members,
                shiftDays = 7,
                rotationStart = since,
                handoverTime = "09:00",
                timeZone = "Europe/Warsaw",
            }))["id"]));
        }

        // The first tells the leader of every deadline that was missed; the second acts when an attack is known.
        await Post(_admin, "alert-flows", new
        {
            name = T("Deadline missed: the leader hears of it", "Minął termin: wie o tym prowadzący"),
            triggers = new[] { "deadline_missed" },
            actions = new object[] { new { kind = "notify", responsibleTeam = true, reach = "lead" } },
        });
        await Post(_admin, "alert-flows", new
        {
            name = T("Exploited in attacks: support and a notice", "Wykorzystywana w atakach: wsparcie i komunikat"),
            triggers = new[] { "raised", "kev_added" },
            onlyKev = true,
            actions = new object[]
            {
                new { kind = "notify", responsibleTeam = true, reach = "everyone", teamIds = new[] { _teams[2] } },
                new { kind = "propose_notice" },
            },
        });

        await Post(_admin, "fleet-report-schedules", new { name = T("Weekly installation report", "Cotygodniowy raport o instalacjach"), cadence = "weekly", timeOfDay = "07:00", dayOfWeek = 1, timeZone = "Europe/Warsaw", active = true });
        await Put(_admin, "response-targets", new
        {
            items = new object[]
            {
                new { priority = "immediate", acknowledgeHours = 4, assessHours = 24, closeHours = 168 },
                new { priority = "high", acknowledgeHours = 24, assessHours = 72, closeHours = 720 },
                new { priority = "normal", acknowledgeHours = 72, assessHours = 336 },
            },
            revision = 0,
        });
        foreach (var (name, priority, channels) in new[] { ("Security team, everything new", "normal", new[] { "in_app" }), ("On call, urgent only", "immediate", ["in_app", "email"]) })
        {
            var urgent = priority == "immediate";
            await Post(_admin, "alert-rules", new
            {
                name = T(name, urgent ? "Dyżur, tylko pilne" : "Zespół bezpieczeństwa, wszystko nowe"),
                minPriority = priority,
                roles = urgent ? [] : new[] { "administrator", "security-manager" },
                responsibleTeam = urgent,
                reach = "on_call",
                channels,
                escalation = urgent
                    ? new object[] { new { afterMinutes = 30, responsibleTeam = true, reach = "lead" }, new { afterMinutes = 120, roles = new[] { "administrator" } } }
                    : [new { afterMinutes = 480, responsibleTeam = true, reach = "lead" }, new { afterMinutes = 1440, roles = new[] { "administrator" } }],
            });
        }
    }

    // ---- three months --------------------------------------------------------------------------------------------------

    private async Task IngestAsync(string token, JsonObject body, string kind = "events")
    {
        using var client = factory.CreateBrowserClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await Json(client.PostAsync(U($"ingest/{kind}"), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")));
    }

    private Task RunsAsync(Site site, string node, string version, DateTimeOffset started, bool swapped = false)
    {
        var release = _releases[$"{site.Product}-{version}"];
        return IngestAsync(_collector, new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = $"demo-{++_event:00000}",
            ["kind"] = "runtime",
            ["installationExternalId"] = site.Id,
            ["nodeExternalId"] = node,
            ["observedAt"] = Utc(Now),
            ["processStartedAt"] = Utc(started),
            ["method"] = release.Java ? "collector-sdk-jvm-v1" : "collector-sdk-in-process-v1",
            ["runtime"] = release.Java ? "Java 21.0.9" : ".NET 10.0.2",
            ["artifacts"] = new JsonArray([.. release.Artifacts.Select(a =>
            {
                var o = ArtifactJson(a);
                o["diskChangedSinceStartup"] = swapped;
                return (JsonNode)o;
            })]),
        });
    }

    private Task DeployedAsync(Site site, string node, string version) => IngestAsync(_pipeline, new JsonObject
    {
        ["schemaVersion"] = 1,
        ["eventId"] = $"demo-{++_event:00000}",
        ["kind"] = "pipeline",
        ["installationExternalId"] = site.Id,
        ["nodeExternalId"] = node,
        ["observedAt"] = Utc(Now),
        ["claimedReleaseExternalId"] = $"{site.Product}-{version}",
        ["pipeline"] = new JsonObject { ["system"] = "azure-devops", ["runId"] = $"{2000 + _event}", ["stage"] = "deployment", ["result"] = "succeeded" },
    });

    /// <summary>An advisory reaches the local mirror, then the worker compares it with every SBOM.</summary>
    private async Task AdvisoryAsync(string id, string? json = null)
    {
        var dir = Directory.CreateTempSubdirectory("aftory-demo-mirror-").FullName;
        json ??= await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "osv", $"{id}.json"));
        await File.WriteAllTextAsync(Path.Combine(dir, $"{id}.json"), json);
        var sync = new AdvisorySync(factory.Services.GetRequiredService<IServiceScopeFactory>(), new AdvisoryOptions { MirrorPath = dir },
            new AdvisoryTransport(new FakeOsvFeed()), factory.Clock, NullLogger<AdvisorySync>.Instance);
        Assert.Equal(AdvisorySyncOutcome.Succeeded, (await sync.RunSourceAsync("mirror", CancellationToken.None)).Outcome);
        Directory.Delete(dir, recursive: true);
        await WorkAsync();
    }

    private static string Maven(string id, string cve, string summary, string package, string published, string introduced, string last, string listed) =>
        Advisory("Maven", "CRITICAL", id, cve, summary, package, published, introduced, last, listed);

    private static string Nuget(string id, string cve, string summary, string package, string published, string introduced, string last, params string[] listed) =>
        Advisory("NuGet", "HIGH", id, cve, summary, package, published, introduced, last, listed);

    /// <summary>The published facts of an advisory (GitHub Advisory Database), without its long text.</summary>
    private static string Advisory(string ecosystem, string severity, string id, string cve, string summary, string package, string published, string introduced, string last, params string[] listed) => new JsonObject
    {
        ["id"] = id,
        ["published"] = published,
        ["modified"] = published,
        ["aliases"] = new JsonArray(cve),
        ["summary"] = summary,
        ["affected"] = new JsonArray(new JsonObject
        {
            ["package"] = new JsonObject { ["ecosystem"] = ecosystem, ["name"] = package },
            ["ranges"] = new JsonArray(new JsonObject
            {
                ["type"] = "ECOSYSTEM",
                ["events"] = new JsonArray(new JsonObject { ["introduced"] = introduced }, new JsonObject { ["fixed"] = last }),
            }),
            ["versions"] = new JsonArray([.. listed.Select(v => (JsonNode)v)]),
        }),
        ["references"] = new JsonArray(new JsonObject { ["type"] = "ADVISORY", ["url"] = $"https://github.com/advisories/{id}" }),
        ["database_specific"] = new JsonObject { ["severity"] = severity },
    }.ToJsonString();

    private async Task AssessAsync(string release, string vulnerability, string outcome, string reason, string evidence)
    {
        var draft = await Put(_security, $"releases/{_releases[release].Id}/assessments/{vulnerability}", new { outcome, reason, evidenceRefs = new[] { evidence } }, 0);
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"assessments/{S(draft["id"])}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{N(draft["revision"])}\""));
        await Json(_security.SendAsync(approve));
        await DrainAsync();
    }

    private async Task<string> AlertAsync(string vulnerability) =>
        S((await Get(_security, "security-alerts?state=new,acknowledged&limit=200"))["items"]!.AsArray().Single(a => S(a!["vulnerabilityId"]) == vulnerability)!["id"]);

    private async Task<Guid> CampaignAsync(string product, string vulnerability, string target, double dueInDays) =>
        G((await Post(_security, "campaigns", new
        {
            productId = _products[product],
            vulnerabilityId = vulnerability,
            title = T($"{vulnerability} in Halvorn {CultureInfo.InvariantCulture.TextInfo.ToTitleCase(product)}", $"{vulnerability} w Halvorn {CultureInfo.InvariantCulture.TextInfo.ToTitleCase(product)}"),
            ownerRef = "Oskar Wendt",
            targetReleaseId = _releases[target].Id,
            dueAt = Utc(Now.AddDays(dueInDays)),
        }))["campaign"]!["id"]);

    private Task<JsonNode> PolicyAsync(string product, int revision, string recommended, double deadlineInDays, params (string Version, double? SupportDays)[] releases) =>
        PolicyAsync(product, revision, [("stable", recommended, releases)], deadlineInDays);

    // The first channel is the one an installation is in when nobody chose another.
    private Task<JsonNode> PolicyAsync(string product, int revision, (string Name, string Recommended, (string Version, double? SupportDays)[] Releases)[] channels, double deadlineInDays) =>
        Put(_security, $"products/{_products[product]}/lifecycle-policy", new
        {
            channels = channels.Select((c, n) => new
            {
                name = c.Name,
                isDefault = n == 0,
                releases = c.Releases.Select(r => new { releaseId = _releases[$"{product}-{r.Version}"].Id, supportUntil = r.SupportDays is { } d ? Utc(Now.AddDays(d)) : null }),
                recommendedReleaseId = _releases[$"{product}-{c.Recommended}"].Id,
                allowedReleaseIds = Array.Empty<Guid>(),
                updateDeadline = Utc(Now.AddDays(deadlineInDays)),
            }),
            exceptions = Array.Empty<object>(),
        }, revision);

    private async Task BeatsAsync(double day, Func<Site, bool>? only = null)
    {
        At(day);
        var minute = 0;
        foreach (var site in Sites.Where(s => s.Story is not "silent" && (only is null || only(s))))
        {
            for (var n = 0; n < site.Nodes.Length; n++)
            {
                At(day, -(++minute % 40) / 60.0);
                var updated = site.UpdatedDaysAgo > 0 && day > -site.UpdatedDaysAgo;
                var version = updated ? site.To : site.From;
                var started = updated ? _end.AddDays(-site.UpdatedDaysAgo).AddMinutes(20) : _end.AddDays(-95);
                switch (site.Story)
                {
                    case "stale" when day > -4 && n == site.Nodes.Length - 1:
                    case "pending" when updated:
                        continue;
                    case "rollback" when n == 1 && day > -5:
                        (version, started) = (site.From, _end.AddDays(-5));
                        break;
                    case "swapped" when updated && n == 1:
                        await RunsAsync(site, site.Nodes[n], site.From, _end.AddDays(-95), swapped: true);
                        continue;
                }

                await RunsAsync(site, site.Nodes[n], version, started);
            }
        }

        At(day);
        await WorkAsync();
    }

    private async Task LifeAsync()
    {
        await BeatsAsync(-88);
        await PolicyAsync("desk", 0, "4.2.0", 60, ("4.1.0", 120), ("4.2.0", null));
        await PolicyAsync("gateway", 0, "1.6.0", 45, ("1.5.2", 70), ("1.6.0", null));

        // Halvorn Connect: Log4Shell in an old Java service, found, fixed everywhere and closed.
        At(-62);
        await Upload(_admin, "exploit-data/kev?fileName=known_exploited_vulnerabilities.json", Kev(), "application/json");
        await AdvisoryAsync("GHSA-jfh8-c2jp-5v3q", Maven("GHSA-jfh8-c2jp-5v3q", Log4Shell, "Remote code injection in Log4j", "org.apache.logging.log4j:log4j-core", "2021-12-10T00:40:56Z", "2.13.0", "2.15.0", "2.14.1"));
        await AdvisoryAsync("GHSA-599f-7c49-w659", Maven("GHSA-599f-7c49-w659", CommonsText, "Arbitrary code execution in Apache Commons Text", "org.apache.commons:commons-text", "2022-10-13T19:00:17Z", "1.5", "1.10.0", "1.9"));
        await Post(_security, $"security-alerts/{await AlertAsync(Log4Shell)}/acknowledge", new { takeOwnership = true });
        await AssessAsync("connect-2.8.0", Log4Shell, "affected", T("log4j-core 2.14.1 is loaded and logs text sent by users.", "Biblioteka log4j-core 2.14.1 jest ładowana i zapisuje teksty od użytkowników."), "HAL-311");
        await AssessAsync("connect-2.8.0", CommonsText, "not_affected", T("StringSubstitutor is never called; only WordUtils is used.", "StringSubstitutor nie jest nigdzie wywoływany, używane jest tylko WordUtils."), "HAL-312");
        await Post(_security, $"security-alerts/{await AlertAsync(CommonsText)}/resolve", new { note = T("Not affected, see the decision for 2.8.0.", "Bez wpływu, patrz decyzja dla 2.8.0.") });
        At(-55);
        await ReleaseAsync(JavaRelease("connect", "2.9.0", ("org.apache.logging.log4j/log4j-core", "2.17.1"), ("org.apache.commons/commons-text", "1.10.0")));
        await AssessAsync("connect-2.9.0", Log4Shell, "fixed", T("Updated to log4j-core 2.17.1, checked in the release build.", "Aktualizacja do log4j-core 2.17.1, sprawdzona w zbudowanym wydaniu."), "HAL-314");
        var closed = await CampaignAsync("connect", Log4Shell, "connect-2.9.0", 20);
        await PolicyAsync("connect", 0, "2.9.0", 30, ("2.8.0", 25), ("2.9.0", null));
        foreach (var site in Sites.Where(s => s.Product == "connect"))
        {
            At(-site.UpdatedDaysAgo);
            foreach (var node in site.Nodes)
            {
                await DeployedAsync(site, node, site.To);
            }
        }

        await BeatsAsync(-40);
        await Post(_security, $"campaigns/{closed}/close", new { reason = T("Every installation runs 2.9.0, confirmed on each server.", "Każda instalacja działa na 2.9.0, potwierdzone na każdym serwerze.") });
        await Post(_security, $"campaigns/{closed}/reports");
        await Post(_security, $"security-alerts/{await AlertAsync(Log4Shell)}/resolve", new { note = T("Fixed in 2.9.0, which runs at every customer.", "Naprawione w 2.9.0, które działa u każdego klienta.") });

        // Halvorn Desk: the campaign the demo is about.
        At(-30);
        await AdvisoryAsync("GHSA-5crp-9r3c-p9vr");
        await Post(_security, $"security-alerts/{await AlertAsync(Newtonsoft)}/acknowledge", new { takeOwnership = true });
        foreach (var version in new[] { "4.1.0", "4.2.0" })
        {
            await AssessAsync($"desk-{version}", Newtonsoft, "affected", T("The import screen parses JSON files from users with Newtonsoft.Json 12.0.3.", "Ekran importu czyta pliki JSON od użytkowników biblioteką Newtonsoft.Json 12.0.3."), "HAL-402");
        }

        At(-24);
        await ReleaseAsync(NetRelease("desk", "4.2.1", "Halvorn.Desk", ("Newtonsoft.Json", "13.0.3"), ("Microsoft.Data.SqlClient", "5.2.2"), ("Dapper", "2.1.66"), ("Serilog", "4.2.0")));
        await AssessAsync("desk-4.2.1", Newtonsoft, "fixed", T("Updated to Newtonsoft.Json 13.0.3; the import test with deep nesting passes.", "Aktualizacja do Newtonsoft.Json 13.0.3; test importu z głębokim zagnieżdżeniem przechodzi."), "HAL-407");
        var campaign = await CampaignAsync("desk", Newtonsoft, "desk-4.2.1", 31);
        await PolicyAsync("desk", 1, "4.2.1", 21, ("4.1.0", 30), ("4.2.0", 90), ("4.2.1", null));
        await NoticeAsync();

        foreach (var site in Sites.Where(s => s.Product == "desk" && s.UpdatedDaysAgo > 0).OrderByDescending(s => s.UpdatedDaysAgo))
        {
            At(-site.UpdatedDaysAgo);
            foreach (var node in site.Nodes)
            {
                await DeployedAsync(site, node, site.To);
            }
        }

        // Corvane scanned its servers and was answered before the next advisory came out, so one answer is out of date by now.
        At(-14);
        var scan = await ScanAsync("corvane", "corvane-server-scan.csv", """
            CVE,Severity,Package,Installed version,Host
            CVE-2024-21907,High,Newtonsoft.Json,12.0.3,cv-app-01
            CVE-2024-21907,High,Newtonsoft.Json,12.0.3,cv-app-02
            CVE-2024-0056,High,Microsoft.Data.SqlClient,5.1.2,cv-app-01
            CVE-2021-44228,Critical,Apache Log4j,2.17.1,cv-sync-01
            CVE-2023-0286,High,OpenSSL,3.0.2,cv-app-01
            CVE-2023-38545,Critical,curl,8.1.2,cv-app-02
            CVE-2022-42889,Critical,commons-text,1.10.0,cv-sync-01
            """);
        await Json(_security.PutAsJsonAsync(U($"customer-scans/{scan}/notes"), new { row = 4, text = T("OpenSSL comes with the operating system of the server. Please update it there.", "OpenSSL należy do systemu operacyjnego serwera. Prosimy zaktualizować go w systemie.") }));
        await Post(_security, $"customer-scans/{scan}/replies");

        // Two more running campaigns, so that one check can answer several of them: the same servers run Desk with both
        // vulnerable libraries, and Gateway has a fix that one customer already installed.
        At(-13);
        await AdvisoryAsync("GHSA-98g6-xh36-x2p7", Nuget("GHSA-98g6-xh36-x2p7", SqlClient, "Microsoft.Data.SqlClient and System.Data.SqlClient vulnerable to SQL Data Provider Security Feature Bypass", "Microsoft.Data.SqlClient", "2024-01-09T18:30:27Z", "5.0.0", "5.1.3", "5.1.1", "5.1.2"));
        await Post(_security, $"security-alerts/{await AlertAsync(SqlClient)}/hand-over", new { teamId = _teams[2], note = T("Six customers have to plan a maintenance window for 4.2.1. Please arrange the dates.", "Sześciu klientów musi zaplanować okno serwisowe dla 4.2.1. Umówcie proszę terminy.") });
        await Post(_operator, $"security-alerts/{await AlertAsync(SqlClient)}/acknowledge", new { takeOwnership = true });
        foreach (var version in new[] { "4.1.0", "4.2.0" })
        {
            await AssessAsync($"desk-{version}", SqlClient, "affected", T("Customers connect to their own SQL Server over the network with this library.", "Klienci łączą się tą biblioteką przez sieć z własnym SQL Serverem."), "HAL-415");
        }

        await AssessAsync("desk-4.2.1", SqlClient, "fixed", T("Ships Microsoft.Data.SqlClient 5.2.2, checked in the release build.", "Zawiera Microsoft.Data.SqlClient 5.2.2, sprawdzone w zbudowanym wydaniu."), "HAL-416");
        await CampaignAsync("desk", SqlClient, "desk-4.2.1", 26);
        await AdvisoryAsync("GHSA-8g4q-xg66-9fp4", Nuget("GHSA-8g4q-xg66-9fp4", JsonParser, "Microsoft Security Advisory CVE-2024-43485 | .NET Denial of Service Vulnerability", "System.Text.Json", "2024-10-08T20:25:19Z", "8.0.0", "8.0.5", "8.0.0", "8.0.3"));
        await Post(_security, $"security-alerts/{await AlertAsync(JsonParser)}/acknowledge", new { takeOwnership = true });
        foreach (var version in new[] { "1.5.2", "1.6.0" })
        {
            await AssessAsync($"gateway-{version}", JsonParser, "affected", T("Partner messages are read with System.Text.Json into types with extension data.", "Wiadomości partnerów czyta System.Text.Json do typów z danymi rozszerzonymi."), "HAL-421");
        }

        await ReleaseAsync(NetRelease("gateway", "1.6.1", "Halvorn.Gateway", ("System.Text.Json", "8.0.5"), ("Polly", "8.5.0")));
        await AssessAsync("gateway-1.6.1", JsonParser, "fixed", T("Updated to System.Text.Json 8.0.5, checked in the release build.", "Aktualizacja do System.Text.Json 8.0.5, sprawdzona w zbudowanym wydaniu."), "HAL-423");
        await CampaignAsync("gateway", JsonParser, "gateway-1.6.1", 33);
        await PolicyAsync("gateway", 1, "1.6.1", 40, ("1.5.2", 57), ("1.6.0", 120), ("1.6.1", null));
        await KnownIssuesAsync();

        At(-10);
        await Post(_operator, $"campaigns/{campaign}/communications", new
        {
            installationId = _installations["corvane-prod"],
            channel = "phone",
            occurredAt = Utc(Now.AddHours(-2)),
            outcome = T("They can update in the maintenance window at the end of the month.", "Mogą zaktualizować w oknie serwisowym pod koniec miesiąca."),
        });
        var call = await Post(_operator, $"campaigns/{campaign}/tasks", new { type = "contact", title = T("Agree the update window with Corvane", "Ustalić okno aktualizacji z Corvane"), installationId = _installations["corvane-prod"], ownerRef = "account-team" });
        await Json(_operator.PatchAsJsonAsync(U($"campaign-tasks/{S(call["id"])}"), new { status = "in_progress" }));
        await Json(_operator.PatchAsJsonAsync(U($"campaign-tasks/{S(call["id"])}"), new { status = "done", result = T("Window agreed for the last weekend of the month.", "Okno ustalone na ostatni weekend miesiąca.") }));
        await Post(_operator, $"campaigns/{campaign}/tasks", new { type = "update", title = T("Install 4.2.1 at Corvane", "Zainstalować 4.2.1 u Corvane"), installationId = _installations["corvane-prod"], ownerRef = "field-team", dueAt = Utc(Now.AddDays(18)) });
        await Post(_security, $"campaigns/{campaign}/exceptions", new
        {
            installationId = _installations["keldor-dr"],
            reason = T("Backup site, switched off and without network until the yearly test.", "Ośrodek zapasowy, wyłączony i bez sieci do corocznego testu."),
            expiresAt = Utc(Now.AddDays(60)),
        });
        await Post(_security, "planning-constraints", new { kind = "no_customer_contact", customerId = _customers["dolmar"], reason = T("Contact only through their service desk until the new contract.", "Kontakt tylko przez ich serwis do czasu nowej umowy.") });

        await BeatsAsync(-8);
        await IntakeAsync();
        foreach (var site in Sites.Where(s => s.Product == "gateway" && s.UpdatedDaysAgo > 0))
        {
            At(-site.UpdatedDaysAgo);
            foreach (var node in site.Nodes)
            {
                await DeployedAsync(site, node, site.To);
            }
        }

        await BeatsAsync(-3);
        await NextLineAsync();
        await Post(_operator, $"campaigns/{campaign}/tasks", new { type = "verification", title = T("Find out why app-02 at Brennik runs 4.2.0 again", "Wyjaśnić, dlaczego app-02 u Brennika znów działa na 4.2.0"), installationId = _installations["brennik-prod"], ownerRef = "field-team", dueAt = Utc(Now.AddDays(5)) });
        await BeatsAsync(-1);

        await PlanAsync(campaign, 120, contact: true, offline: false);

        // This morning: a new advisory hits Halvorn Gateway. Nobody has looked at it yet.
        At(0, -3);
        await AdvisoryAsync("GHSA-hh2w-p6rv-4g7w");
        await BeatsAsync(0);
        await ScanAsync("brennik", T("E-mail from Brennik", "E-mail od Brennik"), "Our auditor asks about CVE-2024-21907, CVE-2024-43485 and GHSA-hh2w-p6rv-4g7w. Do they concern us?");
        await Post(_security, $"campaigns/{campaign}/reports");
        await Post(_security, "fleet-reports", new { });
        await WorkAsync();
    }

    private async Task<JsonNode> PlanAsync(Guid campaign, int? budget, bool contact, bool offline)
    {
        var accepted = await Post(_security, $"campaigns/{campaign}/plans", new { minutesBudget = budget, allowCustomerContact = contact, allowOfflineReports = offline });
        await DrainAsync();
        var plan = await Get(_security, $"plans/{S(accepted["plan"]!["id"])}");
        Assert.Equal("ready", S(plan["status"]));
        return plan;
    }

    private static string Kev() => new JsonObject
    {
        ["title"] = "CISA Catalog of Known Exploited Vulnerabilities",
        ["catalogVersion"] = "2026.10.20",
        ["dateReleased"] = "2026-10-20T16:00:00.0000Z",
        ["count"] = 1,
        ["vulnerabilities"] = new JsonArray(new JsonObject
        {
            ["cveID"] = "CVE-2021-44228",
            ["vendorProject"] = "Apache",
            ["product"] = "Log4j2",
            ["vulnerabilityName"] = "Apache Log4j2 Remote Code Execution Vulnerability",
            ["dateAdded"] = "2021-12-10",
            ["shortDescription"] = "Apache Log4j2 contains a vulnerability that allows remote code execution.",
            ["requiredAction"] = "Apply updates.",
            ["dueDate"] = "2021-12-24",
            ["knownRansomwareCampaignUse"] = "Known",
            ["notes"] = "",
            ["cwes"] = new JsonArray(),
        }),
    }.ToJsonString();

    /// <summary>The notice to the customers: written from the template, approved, sent to the fake relay, then made public.</summary>
    private async Task<Guid> ScanAsync(string customer, string title, string list) =>
        G((await Upload(_security, $"customer-scans?customerId={_customers[customer]}&title={Uri.EscapeDataString(title)}", list, "application/octet-stream"))["id"]);

    private async Task NoticeAsync()
    {
        var settings = await Get(_admin, "customer-notice-settings");
        await Put(_admin, "customer-notice-settings", new { senderIds = new[] { _adminId, _securityId }, revision = N(settings["revision"]) });
        await DrainAsync();
        var detail = await Post(_security, "customer-notices", new { productId = _products["desk"], vulnerabilityId = Newtonsoft });
        var id = S(detail["notice"]!["id"]);
        await Post(_security, $"customer-notices/{id}/submit", new { revision = N(detail["notice"]!["revision"]) });
        detail = await Get(_security, $"customer-notices/{id}");
        await Post(_security, $"customer-notices/{id}/approve", new { revision = N(detail["notice"]!["revision"]), sha256 = S(detail["current"]!["sha256"]) });
        await Post(_security, $"customer-notices/{id}/send", new { revision = N(detail["notice"]!["revision"]) });
        await DrainAsync();

        var key = new TestPgp(Now.AddDays(-400), owner: "Halvorn Security <security@halvorn.example>");
        await Put(_admin, "public-advisory-settings", new
        {
            revision = 0,
            publisherName = "Halvorn Software",
            publisherNamespace = "https://halvorn.example",
            baseUrl = "https://halvorn.example/advisories",
            idPrefix = "HAL-SA",
            contactDetails = "security@halvorn.example",
            signingKey = key.PublicKey,
        });
        var advisory = await Post(_security, "public-advisories", new { noticeId = id, language = "en" });
        var path = $"public-advisories/{S(advisory["advisory"]!["id"])}";
        advisory = await Post(_security, $"{path}/prepare", new { revision = N(advisory["advisory"]!["revision"]), summary = "First version" });
        var document = await _security.GetByteArrayAsync(U($"{path}/prepared/json"));
        await Post(_security, $"{path}/publish", new { revision = N(advisory["advisory"]!["revision"]), sha256 = S(advisory["prepared"]!["sha256"]), signature = key.Sign(document) });
    }

    /// <summary>Faults that are not vulnerabilities: one fixed in the newest Desk, one without a fix yet, one of Gateway.</summary>
    private async Task KnownIssuesAsync()
    {
        var import = await IssueAsync("desk", "HD-1183", "data_integrity", "high",
            T("Invoice import drops the last line", "Import faktur gubi ostatnią pozycję"),
            T("After an import of an invoice with more than 100 lines the last line is missing. The total on the screen is right, the list is not.", "Po imporcie faktury z ponad 100 pozycjami brakuje ostatniej z nich. Suma na ekranie jest poprawna, lista nie."),
            T("Import the invoice in two parts, or enter the last line by hand.", "Zaimportować fakturę w dwóch częściach albo dopisać ostatnią pozycję ręcznie."),
            ("4.1.0", "not_affected", T("The new importer came with 4.2.0.", "Nowy import pojawił się w 4.2.0.")),
            ("4.2.0", "affected", T("Reproduced with the invoice of a customer.", "Błąd odtworzony na fakturze klienta.")),
            ("4.2.1", "fixed", T("The importer reads the last line, covered by a test.", "Import czyta ostatnią pozycję, sprawdza to test.")));
        await Post(_security, $"known-issues/{import}/references", new { system = "jira", key = "HD-1183", url = "https://halvorn.example/browse/HD-1183" });
        _slowList = await IssueAsync("desk", "HD-1207", "performance", "medium",
            T("The customer list opens slowly", "Lista klientów otwiera się powoli"),
            T("With more than 20 000 customers the list needs about 15 seconds to open.", "Przy ponad 20 000 klientów lista otwiera się około 15 sekund."),
            null,
            ("4.2.1", "affected", T("Measured on a copy of a large database.", "Zmierzone na kopii dużej bazy.")));
        _forwarding = await IssueAsync("gateway", "HG-88", "integration", "high",
            T("Messages with an empty subject are not forwarded", "Wiadomości bez tematu nie są przekazywane"),
            T("Gateway accepts such a message and never sends it on. The log shows no error.", "Gateway przyjmuje taką wiadomość i nigdy jej nie wysyła. Dziennik nie pokazuje błędu."),
            T("Ask the partner to send a subject.", "Poprosić partnera o wysyłanie tematu."),
            ("1.6.0", "affected", T("Reproduced in the lab.", "Błąd odtworzony w laboratorium.")),
            ("1.6.1", "fixed", T("Fixed and checked with the partner.", "Naprawione i sprawdzone z partnerem.")));

        await SaidAsync(import, "corvane-prod", "occurrence_reported", T("Phone call with the accounting lead", "Rozmowa z kierownikiem księgowości"),
            T("Two invoices were short by one line this month.", "W tym miesiącu w dwóch fakturach zabrakło jednej pozycji."));
        await SaidAsync(import, "alder-prod", "resolution_confirmed", T("Answer to ticket HD-1183", "Odpowiedź w zgłoszeniu HD-1183"),
            T("Imported the same invoice again after the update: complete.", "Ta sama faktura zaimportowana ponownie po aktualizacji: kompletna."));
        // The campaigns a decision starts are named after the issue.
        T("HD-1207: The customer list opens slowly", "HD-1207: Lista klientów otwiera się powoli");
        T("HG-88: Messages with an empty subject are not forwarded", "HG-88: Wiadomości bez tematu nie są przekazywane");
        await SaidAsync(_forwarding, "brennik-gw", "occurrence_reported", T("E-mail from the integration team", "E-mail od zespołu integracji"), null);
        await Post(_security, "campaigns", new
        {
            knownIssueId = import,
            productId = _products["desk"],
            title = T("Invoice import: 4.2.1 at every customer", "Import faktur: 4.2.1 u każdego klienta"),
            ownerRef = "Oskar Wendt",
            targetReleaseId = _releases["desk-4.2.1"].Id,
            dueAt = Utc(Now.AddDays(40)),
        });
        await DrainAsync();
    }

    /// <summary>
    /// Halvorn Desk 4.3 comes out in a channel of its own. It needs a newer database and a newer Gateway, so the company looks
    /// who can move, plans it with one customer and decides where the fix for the slow customer list goes.
    /// </summary>
    private async Task NextLineAsync()
    {
        await BeatsAsync(-2.5);
        await Put(_admin, "environment-components", new
        {
            components = new[]
            {
                new { key = "sql-server", name = "Microsoft SQL Server", kind = "database", comparison = "dotted" },
                new { key = "dotnet-runtime", name = ".NET", kind = "runtime", comparison = "dotted" },
            },
        }, 0);
        // The company's register of machines tells the versions; two customers were asked by phone.
        var register = await SourceAsync("Machine register", "other", ["environment"], _installations.Values);
        var sql = new (string Site, string Version)[]
        {
            ("alder-prod", "16.0.4165"), ("alder-test", "16.0.4165"), ("brennik-prod", "13.0.6300"), ("corvane-prod", "15.0.4415"), ("dolmar-prod", "13.0.6300"), ("estrel-prod", "15.0.4415"),
            ("hestmark-prod", "16.0.4165"), ("hestmark-staging", "16.0.4165"), ("jorvane-prod", "14.0.3485"), ("keldor-prod", "15.0.4415"), ("lumbria-prod", "15.0.4415"),
        };
        var facts = sql.Select(f => Fact(f.Site, "sql-server", f.Version)).Concat(Sites.Where(s => s.Product == "gateway" && s.Customer != "jorvane").Select(s => Fact(s.Id, "dotnet-runtime", s.Customer == "hestmark" ? "6.0.36" : "8.0.11")));
        await IngestAsync(register, new JsonObject { ["schemaVersion"] = 1, ["items"] = new JsonArray([.. facts]) }, "environment");
        await Post(_operator, $"installations/{_installations["fenwold-prod"]}/environment",
            new { items = new[] { new { componentKey = "sql-server", value = "15.0", note = T("Told by their administrator on the phone.", "Podał ich administrator przez telefon.") } } });
        await Post(_operator, $"installations/{_installations["jorvane-gw"]}/environment", new { items = new[] { new { componentKey = "dotnet-runtime", value = "8.0", note = (string?)null } } });
        foreach (var customer in new[] { "alder", "brennik", "estrel", "hestmark", "keldor" })
        {
            await Post(_operator, $"installations/{_installations[$"{customer}-prod"]}/links", new { usesInstallationId = _installations[$"{customer}-gw"] });
        }

        await Post(_operator, $"installations/{_installations["alder-test"]}/links", new { usesInstallationId = _installations["alder-gw"] });
        await Post(_operator, $"installations/{_installations["hestmark-staging"]}/links", new { usesInstallationId = _installations["hestmark-gw"] });

        await Post(_operator, $"installations/{_installations["keldor-gw"]}/links", new { usesInstallationId = _installations["keldor-sync"] });

        await BeatsAsync(-2);
        await ReleaseAsync(NetRelease("desk", "4.3.0", "Halvorn.Desk", ("Newtonsoft.Json", "13.0.3"), ("Microsoft.Data.SqlClient", "5.2.2"), ("Dapper", "2.1.66"), ("Serilog", "4.2.0")));
        await PolicyAsync("desk", 2, [("stable", "4.2.1", [("4.1.0", 8), ("4.2.0", 68), ("4.2.1", null)]), ("next", "4.3.0", [("4.3.0", null)])], -1);
        object Needs(string release, string component, string from, params string[] gateway) => new
        {
            releaseId = _releases[release].Id,
            complete = true,
            needs = new[] { new { anyOf = new[] { new { componentKey = component, from } } } },
            products = gateway.Length == 0 ? [] : new[] { new { productId = _products["gateway"], releaseIds = gateway.Select(g => _releases[g].Id) } },
        };
        object Step(string from, string to, string rule = "allowed", string? note = null) =>
            new { fromReleaseId = _releases[from].Id, toReleaseId = _releases[to].Id, rule, schemaMigration = "automatic", reversible = "unknown", note };
        Task<JsonNode> DeskNeedsAsync(int revision, params string[] gateway) => Put(_security, $"products/{_products["desk"]}/upgrade-policy", new
        {
            releases = new[] { Needs("desk-4.2.0", "sql-server", "13.0"), Needs("desk-4.2.1", "sql-server", "13.0"), Needs("desk-4.3.0", "sql-server", "15.0", gateway) },
            transitions = new[]
            {
                Step("desk-4.1.0", "desk-4.2.0"), Step("desk-4.1.0", "desk-4.2.1"), Step("desk-4.2.0", "desk-4.2.1"), Step("desk-4.2.1", "desk-4.3.0"),
                Step("desk-4.1.0", "desk-4.3.0", "forbidden", T("The database has to be converted by 4.2 first.", "Bazę musi najpierw przekształcić wersja 4.2.")),
            },
        }, revision);
        await DeskNeedsAsync(0);
        await Put(_security, $"products/{_products["gateway"]}/upgrade-policy", new
        {
            releases = new[] { Needs("gateway-1.6.0", "dotnet-runtime", "8.0"), Needs("gateway-1.6.1", "dotnet-runtime", "8.0") },
            transitions = new[] { Step("gateway-1.5.2", "gateway-1.6.0"), Step("gateway-1.6.0", "gateway-1.6.1") },
        }, 0);
        await Post(_operator, $"customers/{_customers["corvane"]}/upgrade-plans", new { targetReleaseId = _releases["desk-4.3.0"].Id });
        await Post(_operator, $"customers/{_customers["jorvane"]}/upgrade-plans", new { targetReleaseId = _releases["gateway-1.6.1"].Id });
        await FixedAsync(_slowList, "desk-4.3.0", T("The list reads one page at a time; 40 000 customers open in under a second.", "Lista czyta po jednej stronie; 40 000 klientów otwiera się w niecałą sekundę."));
        var first = await StrategyAsync("desk", _slowList, "stable", "newest_only", T("4.3.0 is ready, so everybody moves there.", "4.3.0 jest gotowe, więc wszyscy przechodzą na nie."));

        // Half a day later it turns out that 4.3.0 does not work with every Gateway, and the decision is made again.
        await BeatsAsync(-1.5);
        await DeskNeedsAsync(1, "gateway-1.6.0", "gateway-1.6.1");
        await Post(_operator, $"customers/{_customers["brennik"]}/upgrade-plans", new { targetReleaseId = _releases["desk-4.3.0"].Id });
        await StrategyAsync("desk", _slowList, "stable", "newest_and_lts",
            T("Some customers cannot change their database this quarter, so the fix also goes into 4.2.", "Część klientów nie zmieni bazy w tym kwartale, więc poprawka trafi też do 4.2."), first);
        await PolicyAsync("gateway", 2, [("stable", "1.6.1", [("1.6.0", 109), ("1.6.1", null)]), ("v1-5", "1.5.2", [("1.5.2", 46)])], 29);
        await Json(_operator.PatchAsJsonAsync(U($"installations/{_installations["hestmark-gw"]}"), new { channel = "v1-5" }));
        await StrategyAsync("gateway", _forwarding, "v1-5", "newest_only", T("One customer still runs 1.5, and its support ends soon.", "Tylko jeden klient ma jeszcze 1.5, a jego wsparcie wkrótce się kończy."));
        await DrainAsync();
    }

    private JsonObject Fact(string installation, string component, string version) => new JsonObject
    {
        ["installationExternalId"] = installation,
        ["componentKey"] = component,
        ["value"] = version,
        ["absent"] = false,
        ["observedAt"] = Utc(Now.AddMinutes(-20)),
    };

    private async Task FixedAsync(Guid issue, string release, string reason)
    {
        await Put(_security, $"known-issues/{issue}/assessments", new { approve = true, items = new[] { new { releaseId = _releases[release].Id, revision = 0, outcome = "fixed", reason } } });
        await DrainAsync();
    }

    /// <summary>Compares the strategies with the hours the team gave and approves one of them.</summary>
    private async Task<Guid> StrategyAsync(string product, Guid issue, string older, string template, string reason, Guid? replaces = null)
    {
        static object Hours(int from, int to) => new { from, to, source = "team" };
        var branches = new[] { new { name = older, fix = "possible", development = Hours(24, 40), testing = Hours(16, 24), release = Hours(4, 6), maintenance = Hours(6, 10), maintenanceMonths = 9 } };
        var saved = await Post(_operator, "patch-strategies", new
        {
            productId = _products[product],
            knownIssueId = issue,
            ltsBranch = older,
            undecidedLimitPercent = 60,
            branches,
            costs = new { rolloutDirect = Hours(2, 3), rolloutViaIntermediate = Hours(4, 6), rolloutWithEnvironment = Hours(16, 30), customerService = Hours(1, 2) },
            capacity = new { development = 60, testing = 30, rollout = 40, service = 20 },
        });
        var chosen = saved["document"]!["strategies"]!.AsArray().Single(s => (string?)s!["template"] == template)!;
        var approved = await Post(_security, $"patch-strategies/{S(saved["summary"]!["id"])}/approve",
            new { strategyKey = S(chosen["key"]), reason, inputSha256 = S(saved["summary"]!["inputSha256"]), replacesDecisionId = replaces, campaignOwnerRef = "Oskar Wendt" });
        return G(approved["decision"]!["id"]);
    }

    private Task<JsonNode> SaidAsync(Guid issue, string installation, string kind, string source, string? note) =>
        Post(_operator, $"known-issues/{issue}/statements", new { installationId = _installations[installation], kind, statedAt = Utc(Now.AddHours(-20)), source, note });

    private async Task<Guid> IssueAsync(string product, string number, string category, string severity, string title, string symptoms, string? workaround,
        params (string Version, string Outcome, string Reason)[] decisions)
    {
        var id = G((await Post(_operator, "known-issues", new
        {
            productId = _products[product],
            externalId = number,
            content = new { category, severity, title, symptoms, workaround = workaround is null ? "none" : "available", workaroundText = workaround },
        }))["id"]);
        await Put(_security, $"known-issues/{id}/assessments", new
        {
            approve = true,
            issueRevision = 1,
            items = decisions.Select(d => new { releaseId = _releases[$"{product}-{d.Version}"].Id, revision = 0, outcome = d.Outcome, reason = d.Reason }),
        });
        await DrainAsync();
        return id;
    }

    private async Task IntakeAsync()
    {
        await Put(_admin, "vulnerability-intake", new
        {
            revision = 0,
            contacts = new[] { "security@halvorn.example" },
            policyUrl = "https://halvorn.example/security",
            languages = new[] { "en", "pl" },
            securityTxtExpiresAt = Utc(Now.AddDays(300)),
            acknowledgeDays = 5,
            decisionDays = 30,
            publicForm = false,
        });
        var report = await Post(_security, "vulnerability-reports", new
        {
            channel = "email",
            receivedAt = Utc(Now.AddHours(-20)),
            title = T("Ticket attachments open without signing in", "Załączniki zgłoszeń otwierają się bez logowania"),
            description = T("The address of an attachment works in a private window, without an account.", "Adres załącznika działa w prywatnym oknie, bez konta."),
            affectedProduct = "Halvorn Desk",
            affectedVersion = "4.2.0",
            exploitationClaimed = false,
            reporterName = "R. Imai",
            reporterContact = "r.imai@research.example",
        });
        await Post(_security, $"vulnerability-reports/{S(report["id"])}/steps", new { type = "acknowledged", occurredAt = Utc(Now.AddHours(-1)) });

        // A CRA case for an incident of the company's own.
        var opened = await Post(_security, "cra-cases", new
        {
            kind = "severe_incident",
            title = T("Access to the build server with a stolen password", "Dostęp do serwera budowania na skradzione hasło"),
            criterion = "malicious_code",
            productId = _products["desk"],
            awareAt = Utc(Now.AddHours(-30)),
            awarenessSource = "internal_monitoring",
            awarenessNote = T("Sign-in from an unknown address at night; the account was locked.", "Nocne logowanie z nieznanego adresu; konto zablokowane."),
        });
        await Post(_security, $"cra-cases/{S(opened["id"])}/steps", new { type = "early_warning_sent", occurredAt = Utc(Now.AddHours(-10)), memberStates = new[] { "PL" } });
        At(-7);
        await Post(_security, $"cra-cases/{S(opened["id"])}/steps", new { type = "notification_sent", occurredAt = Utc(Now.AddHours(-1)) });
    }

    // ---- writing it down -----------------------------------------------------------------------------------------------

    private async Task<JsonNode?> KeepAsync(string path)
    {
        if (_get.TryGetValue(path, out var known))
        {
            return known;
        }

        using var response = await _admin.GetAsync(U(path));
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            _refused.Add($"GET {path}: {(int)response.StatusCode} {body}");
            return null;
        }

        // Two answers are plain text (security.txt and the policy); they are kept as a JSON string.
        return _get[path] = response.Content.Headers.ContentType?.MediaType?.EndsWith("json", StringComparison.Ordinal) == true ? JsonNode.Parse(body) : JsonValue.Create(body);
    }

    private async Task<Guid[]> IdsAsync(string path) => [.. ((await KeepAsync(path))?["items"]?.AsArray() ?? []).Select(i => G(i!["id"] ?? (i["advisory"] ?? i["notice"] ?? i["alert"] ?? i["campaign"])?["id"]))];

    private async Task RecordAsync()
    {
        At(0);
        await Post(_admin, "system/release-notes/seen");
        // Somebody who has not opened the invitation yet.
        await Post(_admin, "tenant/invitations", new { firstName = "Lena", lastName = "Brandt", email = "lena.brandt@halvorn.example", login = "lbrandt", roles = new[] { "operator" }, language = "en" });
        string[] vulnerabilities = [Newtonsoft, SystemTextJson, SqlClient, JsonParser, Log4Shell, CommonsText];
        foreach (var path in new[]
        {
            "me", "system/info", "system/release-notes?lang=en", "system/release-notes?lang=pl", "overview", "waiting", "products", "products?includeArchived=true", "customers", "customers?includeArchived=true",
            "installations", "installations?includeDecommissioned=true", "installation-imports", "campaigns", "campaigns?sort=priority",
            "actions", "planning-constraints", "sources", "integrations/status", "integrations/dependency-track", "integrations/dependency-track/mappings", "integrations/jira",
            "evidence-policy", "advisory-monitoring", "exploit-data", "alerting", "alert-rules", "response-targets", "teams", "alert-flows", "alerting/preferences", "me/alert-contacts", "webhooks", "api-tokens", "assistant-access", "license",
            "ai/status", "ai/profiles", "ai/tasks", "tenant/members", "tenant/invitations", "tenant/mailbox", "tenant/audit", "tenant/idp-role-mapping", "cra-cases", "cra-candidates",
            "vulnerability-reports", "vulnerability-intake", "vulnerability-intake/security-txt", "vulnerability-intake/policy?language=en", "vulnerability-intake/policy?language=pl", "customer-notices", "customer-notice-settings", "public-advisories", "public-advisory-settings",
            "fleet-report-schedules", "fleet-reports", "known-issues", "environment-components",
        })
        {
            await KeepAsync(path);
        }

        foreach (var flow in await IdsAsync("alert-flows"))
        {
            await KeepAsync($"alert-flows/{flow}/runs");
        }

        foreach (var contact in new[] { "false", "true" })
        {
            foreach (var offline in new[] { "false", "true" })
            {
                await KeepAsync($"planner?allowCustomerContact={contact}&allowOfflineReports={offline}");
                foreach (var c in await IdsAsync("campaigns"))
                {
                    await KeepAsync($"planner?allowCustomerContact={contact}&allowOfflineReports={offline}&campaignId={c}");
                }
            }
        }

        // Every component with every version it could be fixed in: the choices the drill offers a visitor.
        foreach (var c in (await KeepAsync("drill/components"))!["items"]!.AsArray())
        {
            foreach (var to in ((bool)c!["ranges"]! ? c["versions"]!.AsArray().Select(v => S(v)) : []).Prepend(""))
            {
                await KeepAsync($"drill?ecosystem={Uri.EscapeDataString(S(c["ecosystem"]))}&name={Uri.EscapeDataString(S(c["name"]))}{(to.Length == 0 ? "" : $"&fixedIn={Uri.EscapeDataString(to)}")}&allowCustomerContact=true&allowOfflineReports=true");
            }
        }

        foreach (var p in _products.Values)
        {
            foreach (var tail in new[] { "", "/releases", "/lifecycle", "/lifecycle-policy", "/upgrade-policy", "/release-discovery?days=30", "/release-discovery?days=90" })
            {
                await KeepAsync($"products/{p}{tail}");
            }

            await KeepAsync($"installations?productId={p}");
        }

        foreach (var r in _releases.Values)
        {
            foreach (var tail in new[] { "", "/assessments", "/finding-imports", "/findings", "/sbom-imports", "/sbom-revisions", "/technical-file", "/vex/imports", "/known-issues" })
            {
                await KeepAsync($"releases/{r.Id}{tail}");
            }

            foreach (var a in (await KeepAsync($"releases/{r.Id}/assessments"))?["items"]?.AsArray() ?? [])
            {
                await KeepAsync($"releases/{r.Id}/assessments/{S(a!["vulnerabilityId"])}");
            }

            foreach (var f in await IdsAsync($"releases/{r.Id}/finding-imports"))
            {
                await KeepAsync($"data-questions/report_review?reportKind=finding_import&reportId={f}");
            }

            foreach (var s in await IdsAsync($"releases/{r.Id}/sbom-revisions"))
            {
                await KeepAsync($"sbom-revisions/{s}/components");
            }
        }

        Guid?[] products = [null, .. _products.Values.Cast<Guid?>()];
        Guid?[] customers = [null, .. _customers.Values.Cast<Guid?>()];
        static string Q(params (string Key, object? Value)[] parts)
        {
            var q = string.Join('&', parts.Where(p => p.Value is not null).Select(p => $"{p.Key}={p.Value}"));
            return q.Length == 0 ? "" : "?" + q;
        }

        foreach (var p in products)
        {
            foreach (var filter in new[] { "all", "to_assess", "affected" })
            {
                await KeepAsync($"vulnerabilities{Q(("filter", filter), ("productId", p))}");
            }
        }

        foreach (var c in _customers.Values)
        {
            foreach (var tail in new[] { "", "/history", "/security-contacts", "/access-links", "/customer-view", "/evidence-packs", "/upgrade-plans" })
            {
                await KeepAsync($"customers/{c}{tail}");
            }

            await KeepAsync($"installations?customerId={c}&includeDecommissioned=true");
            await KeepAsync($"installations?customerId={c}");
            await KeepAsync($"customer-scans?customerId={c}");
        }

        foreach (var p in products)
        {
            foreach (var c in customers)
            {
                await KeepAsync($"fleet{Q(("productId", p), ("customerId", c), ("vulnerabilities", "true"))}");
                await KeepAsync($"fleet{Q(("productId", p), ("customerId", c), ("sort", "urgency"), ("vulnerabilities", "true"))}");
                await KeepAsync($"fleet{Q(("productId", p), ("customerId", c), ("backlog", "true"), ("vulnerabilities", "true"))}");
                foreach (var question in new[] { "affected_customers", "stale_evidence", "fleet_backlog" })
                {
                    await KeepAsync($"data-questions/{question}{Q(("productId", p), ("customerId", c))}");
                }

                foreach (var v in vulnerabilities)
                {
                    await KeepAsync($"exposures{Q(("vulnerabilityId", v), ("productId", p), ("customerId", c))}");
                    await KeepAsync($"data-questions/affected_customers{Q(("vulnerabilityId", v), ("productId", p), ("customerId", c))}");
                }
            }
        }

        foreach (var i in _installations.Values)
        {
            foreach (var tail in new[] { "", "/history", "/nodes?limit=200", "/topology-observations", "/node-evidence", "/declared-versions", "/lifecycle", "/fleet", "/known-issues", "/environment", "/links" })
            {
                await KeepAsync($"installations/{i}{tail}");
            }

            await KeepAsync($"data-questions/stale_evidence?installationId={i}");
            foreach (var v in vulnerabilities)
            {
                await KeepAsync($"installations/{i}/exposure?vulnerabilityId={v}");
                await KeepAsync($"data-questions/installation_state?installationId={i}&vulnerabilityId={v}");
            }
        }

        foreach (var v in vulnerabilities)
        {
            await KeepAsync($"remediation-advice?vulnerabilityId={v}");
            foreach (var p in _products.Values)
            {
                await KeepAsync($"remediation-advice?vulnerabilityId={v}&productId={p}");
                await KeepAsync($"data-questions/release_assessments?productId={p}&vulnerabilityId={v}");
            }
        }

        foreach (var audience in new[] { "management", "operator", "technical" })
        {
            foreach (var p in products)
            {
                foreach (var c in customers)
                {
                    await KeepAsync($"report-briefs/evidence_gaps{Q(("audience", audience), ("productId", p), ("customerId", c))}");
                }

                foreach (var v in vulnerabilities)
                {
                    await KeepAsync($"report-briefs/vulnerability{Q(("audience", audience), ("vulnerabilityId", v), ("productId", p))}");
                }
            }
        }

        foreach (var c in await IdsAsync("campaigns"))
        {
            foreach (var tail in new[] { "", "/coverage", "/plans", "/communications", "/status-history", "/scope-history", "/jira-links", "/remediation-advice", "/reports", "/patch-decisions" })
            {
                await KeepAsync($"campaigns/{c}{tail}");
            }

            foreach (var plan in await IdsAsync($"campaigns/{c}/plans"))
            {
                await KeepAsync($"plans/{plan}");
            }

            await KeepAsync($"data-questions/campaign_blockers?campaignId={c}");
            foreach (var r in await IdsAsync($"campaigns/{c}/reports"))
            {
                await KeepAsync($"campaign-reports/{r}");
                await ReviewAsync("campaign_report", r);
            }
        }

        foreach (var r in await IdsAsync("fleet-reports"))
        {
            await KeepAsync($"fleet-reports/{r}");
            await ReviewAsync("fleet_report", r);
        }

        foreach (var s in await IdsAsync("sources"))
        {
            foreach (var tail in new[] { "", "/health", "/observations", "/offline-keys" })
            {
                await KeepAsync($"sources/{s}{tail}");
            }
        }

        await KeepAsync("advisory-matches?state=matched,candidate,confirmed,dismissed,resolved&limit=200");
        foreach (var a in await IdsAsync("security-alerts?state=new,acknowledged,resolved&limit=200"))
        {
            await KeepAsync($"security-alerts/{a}");
        }

        foreach (var c in await IdsAsync("cra-cases"))
        {
            await KeepAsync($"cra-cases/{c}");
            foreach (var stage in new[] { "early_warning", "notification", "final_report" })
            {
                await KeepAsync($"cra-cases/{c}/report-material/{stage}");
            }
        }

        foreach (var r in await IdsAsync("vulnerability-reports"))
        {
            await KeepAsync($"vulnerability-reports/{r}");
        }

        foreach (var n in await IdsAsync("customer-notices"))
        {
            foreach (var customer in (await KeepAsync($"customer-notices/{n}"))!["recipients"]!["customers"]!.AsArray().Where(c => (bool)c!["included"]!))
            {
                await KeepAsync($"customer-notices/{n}/preview?customerId={S(customer!["customerId"])}&language=en");
                await KeepAsync($"customer-notices/{n}/preview?customerId={S(customer["customerId"])}&language=pl");
            }
        }

        await KeepAsync("customer-scans/changes");
        foreach (var scan in await IdsAsync("customer-scans"))
        {
            await KeepAsync($"customer-scans/{scan}");
        }

        foreach (var a in await IdsAsync("public-advisories"))
        {
            await KeepAsync($"public-advisories/{a}");
        }

        await RecordNextLineAsync(vulnerabilities, customers);

        // The evidence trail: every observation an answer names.
        var observations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var answer in _get.Values)
        {
            Collect(answer, observations);
        }

        foreach (var o in observations.Order(StringComparer.Ordinal))
        {
            await KeepAsync($"evidence/{o}");
        }

        var plans = await PlansAsync();
        var refused = string.Join("\n", _refused);
        // One answer per line, so a change between two recordings can be read.
        var file = new StringBuilder("{\n\"recordedAt\":").Append(JsonSerializer.Serialize(Utc(_end), Compact))
            .Append(",\n\"polish\":").Append(Lines(_polish.Select(e => KeyValuePair.Create(e.Key, (JsonNode?)e.Value))))
            .Append(",\n\"plans\":").Append(Lines(plans))
            .Append(",\n\"get\":").Append(Lines(_get.Select(e => KeyValuePair.Create(e.Key, (JsonNode?)e.Value))))
            .Append("\n}\n");
        await File.WriteAllTextAsync(Out!, file.ToString());
        Assert.True(refused.Length == 0, refused);
    }

    /// <summary>Known issues, ways to a release and strategies: every question their screens ask about the invented company.</summary>
    private async Task RecordNextLineAsync(string[] vulnerabilities, Guid?[] customers)
    {
        var issues = (await KeepAsync("known-issues"))!["items"]!.AsArray().Select(i => i!["issue"]!).ToArray();
        foreach (var issue in issues)
        {
            foreach (var tail in new[] { "", "/releases", "/history", "/statements" })
            {
                await KeepAsync($"known-issues/{S(issue["id"])}{tail}");
            }

            foreach (var c in S(issue["status"]) == "approved" ? customers : [])
            {
                await KeepAsync($"known-issues/{S(issue["id"])}/impact{(c is null ? "" : $"?customerId={c}")}");
            }
        }

        foreach (var (name, product) in _products)
        {
            foreach (var r in _releases.Where(r => r.Key.StartsWith(name + "-", StringComparison.Ordinal)).Select(r => r.Value.Id))
            {
                foreach (var unsupported in new[] { "", "&allowUnsupported=true" })
                {
                    // A release after its end of support is refused as a target until somebody means it, and the demo refuses the same.
                    if (await AnswersAsync($"products/{product}/upgrade-readiness?targetReleaseId={r}{unsupported}"))
                    {
                        await KeepAsync($"products/{product}/upgrade-readiness?targetReleaseId={r}{unsupported}");
                        foreach (var i in (await KeepAsync($"installations?productId={product}"))!["items"]!.AsArray())
                        {
                            await KeepAsync($"installations/{S(i!["id"])}/upgrade-path?targetReleaseId={r}{unsupported}");
                        }
                    }
                }
            }

            foreach (var (kind, subject) in vulnerabilities.Select(v => ("vulnerabilityId", v))
                .Concat(issues.Where(i => G(i["product"]!["id"]) == product && S(i["status"]) == "approved").Select(i => ("knownIssueId", S(i["id"])))))
            {
                foreach (var saved in (await KeepAsync($"patch-strategies?productId={product}&{kind}={subject}"))!.AsArray())
                {
                    await KeepAsync($"patch-strategies/{S(saved!["id"])}");
                }

                // The first question, before a person says anything about hours: which channels there are and who runs what.
                using var first = await _operator.PostAsJsonAsync(U("patch-strategies/preview"), new Dictionary<string, string> { ["productId"] = product.ToString(), [kind] = subject });
                if (first.IsSuccessStatusCode)
                {
                    _get[$"patch-strategies/preview?productId={product}&{kind}={subject}"] = JsonNode.Parse(await first.Content.ReadAsStringAsync());
                }
            }
        }

        foreach (var c in _customers.Values)
        {
            foreach (var plan in (await KeepAsync($"customers/{c}/upgrade-plans"))!.AsArray())
            {
                await KeepAsync($"upgrade-plans/{S(plan!["id"])}");
            }
        }
    }

    private async Task<bool> AnswersAsync(string path)
    {
        using var response = await _admin.GetAsync(U(path));
        return response.IsSuccessStatusCode;
    }

    private static string Lines(IEnumerable<KeyValuePair<string, JsonNode?>> entries) =>
        "{\n" + string.Join(",\n", entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{JsonSerializer.Serialize(e.Key, Compact)}:{e.Value?.ToJsonString(Compact) ?? "null"}")) + "\n}";

    private static void Collect(JsonNode? node, HashSet<string> found)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                Collect(item, found);
            }
        }
        else if (node is JsonObject o)
        {
            foreach (var (key, value) in o)
            {
                if (key.EndsWith("ObservationIds", StringComparison.OrdinalIgnoreCase) && value is JsonArray ids)
                {
                    found.UnionWith(ids.Select(S));
                }
                else if (key.EndsWith("ObservationId", StringComparison.OrdinalIgnoreCase) && value is JsonValue id)
                {
                    found.Add(S(id));
                }
                else
                {
                    Collect(value, found);
                }
            }
        }
    }

    /// <summary>
    /// The solver's answer for every setting a visitor can choose. Every action costs a multiple of 15 minutes, so a budget
    /// between two steps has the answer of the step below it; the demo looks it up there.
    /// </summary>
    private async Task<JsonObject> PlansAsync()
    {
        var all = new JsonObject();
        foreach (var campaign in (await KeepAsync("campaigns"))!["items"]!.AsArray().Select(i => i!["campaign"]!).Where(c => S(c["status"]) != "closed"))
        {
            var id = G(campaign["id"]);
            foreach (var contact in new[] { false, true })
            {
                foreach (var offline in new[] { false, true })
                {
                    var full = await PlanAsync(id, null, contact, offline);
                    all[$"{id}|{contact}|{offline}|".ToLowerInvariant()] = full;
                    for (var budget = 0; budget < N(full["expectedMinutes"]); budget += 15)
                    {
                        all[$"{id}|{contact}|{offline}|{budget}".ToLowerInvariant()] = await PlanAsync(id, budget, contact, offline);
                    }
                }
            }
        }

        return all;
    }

    private async Task ReviewAsync(string kind, Guid report)
    {
        await KeepAsync($"data-questions/report_review?reportKind={kind}&reportId={report}");
        foreach (var audience in new[] { "management", "operator", "technical" })
        {
            await KeepAsync($"report-briefs/{kind}?audience={audience}&reportId={report}");
        }
    }
}
