// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-NFR-01 and T-NFR-02 measured at pilot scale (NFR-03–07, PSCP-051, docs/48). Runs only from scripts/scale.sh, which
/// sets AFTORY_SCALE to the output directory; without it the test does nothing, so the gate stays fast.
/// Five organisations, each with 500 installations, 1500 nodes, 50 releases and 100 000 runtime events sent over real
/// HTTP by 32 parallel senders, while one worker loop evaluates. Then ten users read for a minute while ingest goes on,
/// the planner gets a large campaign, a fleet report is made, the database is backed up and restored into a second
/// database, and the compaction runs once. Every number goes to results.md; nothing is asserted beyond "it ran", because
/// the targets of docs/07 §3 are working goals to compare against, not pass marks.
/// </summary>
public sealed class ScaleTests : IClassFixture<PostgresApiFactory>, IAsyncLifetime, IDisposable
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private static readonly string? Out = Environment.GetEnvironmentVariable("AFTORY_SCALE");
    private static readonly int Tenants = Size("AFTORY_SCALE_TENANTS", 5);
    private static readonly int Installations = Size("AFTORY_SCALE_INSTALLATIONS", 500);
    private static readonly int NodesPerInstallation = Size("AFTORY_SCALE_NODES_PER_INSTALLATION", 3);
    private static readonly int Releases = Size("AFTORY_SCALE_RELEASES", 50);
    private static readonly int Events = Size("AFTORY_SCALE_EVENTS", 100_000);
    private static readonly int Senders = Size("AFTORY_SCALE_SENDERS", 32);
    /// <summary>Worker loops side by side (PSCP-082), each with its own job runner identity, as separate worker containers have.</summary>
    private static readonly int Workers = Size("AFTORY_SCALE_WORKERS", 1);

    private static readonly TimeSpan ReadPhase = TimeSpan.FromSeconds(Size("AFTORY_SCALE_READ_SECONDS", 60));

    /// <summary>
    /// Events per second, all organisations together, while people read. The SDK's default heartbeat is 15 minutes
    /// (docs/41), so five pilot organisations with 1500 nodes each send about 8 a second; 25 is a five-minute heartbeat everywhere.
    /// </summary>
    private static readonly int ReadIngestRate = Size("AFTORY_SCALE_READ_INGEST_RATE", 25);

    private readonly PostgresApiFactory _factory;
    private readonly StringBuilder _md = new();
    private readonly List<Org> _orgs = [];
    private Uri _base = null!;
    private long _sqlCommands;
    private long _sqlTicks;
    private ActivityListener? _sql;

    private sealed record Rel(string Id, string App, string Lib, Guid AppMvid, Guid LibMvid);

    private sealed record Org(Guid Tenant, Guid Admin, HttpClient Client, Guid Product, Guid Source, string Token, List<Guid> Installations, List<string> Nodes,
        List<Rel> Releases)
    {
        public Guid Campaign { get; set; }

        /// <summary>When the processes started: before the run, and after the update a third of the nodes receive.</summary>
        public DateTimeOffset OldStart { get; set; }

        public DateTimeOffset NewStart { get; set; }
    }

    private static int Size(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;

    public ScaleTests(PostgresApiFactory factory)
    {
        _factory = factory;
        if (Out is not null)
        {
            // Quotas are a separate feature with their own tests; here the load is the point, so the per-source limit is lifted.
            Environment.SetEnvironmentVariable("Ingest__EventsPerMinute", "100000000");
            _factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        }
    }

    public async Task InitializeAsync()
    {
        if (Out is null)
        {
            return;
        }

        await _factory.EnsureMigratedAsync();
        _base = new Uri(_factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        _sql = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.PropagationData,
            ActivityStarted = _ => Interlocked.Increment(ref _sqlCommands),
            ActivityStopped = a => Interlocked.Add(ref _sqlTicks, a.Duration.Ticks),
        };
        ActivitySource.AddActivityListener(_sql);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _sql?.Dispose();

    [Fact]
    public async Task Pilot_scale_is_measured_and_written_down()
    {
        if (Out is null)
        {
            return;
        }

        Directory.CreateDirectory(Out);
        Header();
        await using (var connection = new NpgsqlConnection(_factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var settings = new NpgsqlCommand("""
                SELECT string_agg(name || '=' || current_setting(name), ', ' ORDER BY name) FROM pg_settings
                 WHERE name IN ('shared_buffers', 'work_mem', 'random_page_cost', 'jit', 'fsync', 'synchronous_commit', 'full_page_writes', 'max_wal_size')
                """, connection);
            _md.AppendLine(CultureInfo.InvariantCulture, $"Database settings in effect: {await settings.ExecuteScalarAsync()}").AppendLine();
        }

        using var stop = new CancellationTokenSource();
        var worker = Task.WhenAll(Enumerable.Range(0, Workers).Select(i => Task.Run(() => WorkerLoopAsync(i, stop.Token))));
        try
        {
            await SeedAsync();
            await IngestAsync();
            await ReadUnderLoadAsync();
            await AnalysesAsync();
            await File.WriteAllTextAsync(Path.Combine(Out, "results.md"), _md.ToString());
            await PlannerAndReportsAsync();
        }
        finally
        {
            await stop.CancelAsync();
            await worker;
        }

        await BackupRestoreAsync();
        await CompactionAsync();
        await File.WriteAllTextAsync(Path.Combine(Out, "results.md"), _md.ToString());
    }

    // ---- environment ---------------------------------------------------------------------------------------------------

    private void Header()
    {
        var memory = File.Exists("/proc/meminfo") ? File.ReadLines("/proc/meminfo").First().Split(':')[1].Trim() : "unknown";
        var cpu = File.Exists("/proc/cpuinfo") ? File.ReadLines("/proc/cpuinfo").FirstOrDefault(l => l.StartsWith("model name", StringComparison.Ordinal))?.Split(':')[1].Trim() : null;
        _md.AppendLine("# Aftory scale run (PSCP-051)").AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"- Date: {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC")
            .AppendLine(CultureInfo.InvariantCulture, $"- Machine: {Environment.ProcessorCount} logical CPUs ({cpu ?? "unknown"}), {memory} RAM, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}")
            .AppendLine(CultureInfo.InvariantCulture, $"- .NET {Environment.Version}; PostgreSQL 17 (postgres:17-alpine) in Docker on the same machine, settings: {Environment.GetEnvironmentVariable("AFTORY_SCALE_PG") ?? "test (fsync off)"}; API on Kestrel over loopback HTTP; {Workers} worker loop(s) in the same process")
            .AppendLine(CultureInfo.InvariantCulture, $"- Data: {Tenants} organisations × {Installations} installations × {NodesPerInstallation} nodes, {Releases} releases, {Events:N0} runtime events each (synthetic)")
            .AppendLine();
    }

    /// <summary>What the worker process does, in a loop: outbox (evaluations), jobs, heartbeat.</summary>
    private async Task WorkerLoopAsync(int index, CancellationToken ct)
    {
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        var jobs = index == 0 ? _factory.Services.GetRequiredService<JobRunner>() : ActivatorUtilities.CreateInstance<JobRunner>(_factory.Services);
        var started = DateTimeOffset.UtcNow;
        var nextBeat = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow >= nextBeat)
                {
                    await using var scope = _factory.Services.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<OperationsMonitor>().BeatAsync($"scale-worker-{index}", started, ct);
                    nextBeat = DateTimeOffset.UtcNow.AddSeconds(10);
                }

                var worked = await outbox.DispatchAsync(50, ct) + await jobs.RunDueAsync(20, ct);
                if (worked == 0)
                {
                    await Task.Delay(200, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }
    }

    // ---- seed ----------------------------------------------------------------------------------------------------------

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.RequestUri}: {response.StatusCode}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static string Hex(string seed) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));

    private static Guid Mvid(string seed) => new(SHA256.HashData(Encoding.UTF8.GetBytes("mvid:" + seed)).AsSpan(0, 16));

    private async Task<HttpClient> SessionAsync(Guid userId)
    {
        var client = new HttpClient(new CookieJar { InnerHandler = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, MaxConnectionsPerServer = 64 } })
        {
            BaseAddress = _base,
            Timeout = TimeSpan.FromMinutes(5),
        };
        (await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={userId}"))).EnsureSuccessStatusCode();
        var csrf = await Json(await client.GetAsync(U("/api/v1/auth/csrf")));
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf["token"]!.GetValue<string>());
        return client;
    }

    private static async Task WaitForImportAsync(HttpClient client, string path)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromMinutes(10))
        {
            var status = (await Json(await client.GetAsync(U(path))))["status"]!.GetValue<string>();
            if (status is "committed" or "failed" or "rejected" or "imported")
            {
                Assert.True(status is "committed" or "imported", $"{path}: {status}");
                return;
            }

            await Task.Delay(500);
        }

        throw new TimeoutException(path);
    }

    private async Task SeedAsync()
    {
        var watch = Stopwatch.StartNew();
        var findings = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "findings", "findings-import-b101.json"));
        for (var t = 0; t < Tenants; t++)
        {
            var admin = await _factory.UserAsync($"scale-admin-{t}");
            var tenant = await _factory.TenantAsync(admin);
            var client = await SessionAsync(admin);
            var product = (await Json(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "scale-app", name = $"Scale App {t}" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

            var releases = new List<Rel>();
            for (var r = 0; r < Releases; r++)
            {
                var id = $"scale-r{r:000}";
                var rel = new Rel(id, Hex($"{t}-{r}-app"), Hex($"{t}-{r}-lib"), Mvid($"{t}-{r}-app"), Mvid($"{t}-{r}-lib"));
                var manifest = new JsonObject
                {
                    ["schemaVersion"] = 1,
                    ["releaseExternalId"] = id,
                    ["versionLabel"] = $"1.{r}.0",
                    ["identity"] = "every listed assembly loaded with the listed MVID",
                    ["artifacts"] = new JsonArray(
                        new JsonObject { ["name"] = "Scale.App.dll", ["mvid"] = rel.AppMvid.ToString(), ["algorithm"] = "sha256", ["digest"] = rel.App },
                        new JsonObject { ["name"] = "Scale.Lib.dll", ["mvid"] = rel.LibMvid.ToString(), ["algorithm"] = "sha256", ["digest"] = rel.Lib }),
                };
                var release = (await Json(await client.PostAsync(U($"/api/v1/products/{product}/releases"),
                    new StringContent(manifest.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
                releases.Add(rel);
                if (r % 2 == 0)
                {
                    // Every other release carries the advisory, so a campaign has a real mix of affected and fixed.
                    var doc = JsonNode.Parse(findings)!;
                    doc["importId"] = $"scale-{t}-{r}";
                    doc["releaseExternalId"] = id;
                    var accepted = await Json(await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"),
                        new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted);
                    Assert.NotNull(accepted);
                }
            }

            var customers = new StringBuilder("customer_external_id,customer_name,crm_ref\n");
            for (var c = 0; c < Math.Max(1, Installations / 10); c++)
            {
                customers.Append(CultureInfo.InvariantCulture, $"c{c:0000},Synthetic customer {c},\n");
            }

            var installations = new StringBuilder("installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n");
            var nodes = new StringBuilder("node_external_id,installation_external_id,node_type,role,status\n");
            var nodeIds = new List<string>();
            for (var i = 0; i < Installations; i++)
            {
                installations.Append(CultureInfo.InvariantCulture, $"i{i:0000},c{i % Math.Max(1, Installations / 10):0000},scale-app,production,ops,{DateTimeOffset.UtcNow.AddHours(-1):yyyy-MM-ddTHH:mm:ssZ},customer-confirmation\n");
                for (var n = 0; n < NodesPerInstallation; n++)
                {
                    nodes.Append(CultureInfo.InvariantCulture, $"n{i:0000}-{n},i{i:0000},server,web,active\n");
                    nodeIds.Add($"n{i:0000}-{n}");
                }
            }

            using var form = new MultipartFormDataContent();
            foreach (var (name, text) in new[] { ("customers", customers), ("installations", installations), ("nodes", nodes) })
            {
                var part = new ByteArrayContent(Encoding.UTF8.GetBytes(text.ToString()));
                part.Headers.ContentType = new("text/csv");
                form.Add(part, name, $"{name}.csv");
            }

            var preview = await Json(await client.PostAsync(U("/api/v1/installation-imports"), form), HttpStatusCode.Created);
            var importId = preview["id"]!.GetValue<Guid>();
            await Json(await client.PostAsync(U($"/api/v1/installation-imports/{importId}/commit"), null), HttpStatusCode.Accepted);
            await WaitForImportAsync(client, $"/api/v1/installation-imports/{importId}");

            var installationIds = new List<Guid>();
            string? cursor = null;
            do
            {
                var page = await Json(await client.GetAsync(U($"/api/v1/installations?limit=200{(cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}")}")));
                installationIds.AddRange(page["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()));
                cursor = page["page"]?["nextCursor"]?.GetValue<string>();
            }
            while (cursor is not null);

            var source = (await Json(await client.PostAsJsonAsync(U("/api/v1/sources"),
                new { name = "Collector SDK", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created))["source"]!["id"]!.GetValue<Guid>();
            await Json(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds, nodeIds = Array.Empty<Guid>() }));
            await Json(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
            var token = (await Json(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>();
            _orgs.Add(new Org(tenant, admin, client, product, source, token, installationIds, nodeIds, releases));
        }

        _md.AppendLine("## Seed").AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Products, {Releases} releases with manifests, findings on every other release, and the installed base as one CSV import per organisation ({Installations} installations, {Installations * NodesPerInstallation} nodes): {watch.Elapsed.TotalSeconds:F0} s for all {Tenants}.")
            .AppendLine();
    }

    // ---- ingest --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Heartbeats as a collector sends them: per node in time order, <paramref name="step"/> apart. In the first phase a
    /// third of the nodes switch to the next release half way (a restart), so the evaluations record real changes; in later
    /// phases every node keeps the process it has.
    /// </summary>
    private static IEnumerable<string> Plan(Org org, int beats, DateTimeOffset origin, TimeSpan step, bool firstPhase, string phase)
    {
        for (var b = 0; b < beats; b++)
        {
            for (var n = 0; n < org.Nodes.Count; n++)
            {
                var node = org.Nodes[n];
                var updates = n % 3 == 0;
                var updated = updates && (!firstPhase || b >= beats / 2);
                var release = org.Releases[(n % (org.Releases.Count / 2) * 2 + (updated ? 1 : 0)) % org.Releases.Count];
                var observed = origin + step * b + TimeSpan.FromMilliseconds(n % 997);
                yield return Event($"{phase}-{node}-{b}", node, "i" + node[1..5], observed, updated ? org.NewStart : org.OldStart, release);
            }
        }
    }

    private static string Utc(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    private static string Event(string eventId, string node, string installation, DateTimeOffset observed, DateTimeOffset started, Rel release) =>
        new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = eventId,
            ["kind"] = "runtime",
            ["installationExternalId"] = installation,
            ["nodeExternalId"] = node,
            ["observedAt"] = Utc(observed),
            ["processStartedAt"] = Utc(started),
            ["method"] = "collector-sdk-in-process-v1",
            ["runtime"] = ".NET 10",
            ["claimedReleaseExternalId"] = release.Id,
            ["artifacts"] = new JsonArray(
                new JsonObject { ["name"] = "Scale.App.dll", ["mvid"] = release.AppMvid.ToString(), ["algorithm"] = "sha256", ["digest"] = release.App, ["diskChangedSinceStartup"] = false },
                new JsonObject { ["name"] = "Scale.Lib.dll", ["mvid"] = release.LibMvid.ToString(), ["algorithm"] = "sha256", ["digest"] = release.Lib, ["diskChangedSinceStartup"] = false }),
        }.ToJsonString();

    private async Task<(int Sent, int Failed, TimeSpan Took, List<double> Latencies)> SendAsync(IEnumerable<(Org Org, string Body)> events, int? perSecond = null,
        CancellationToken ct = default)
    {
        long scheduled = -1;
        // Generated while sending: half a million event bodies held at once would measure the test, not Aftory.
        using var source = events.GetEnumerator();
        var gate = new Lock();
        bool Next(out (Org Org, string Body) e)
        {
            lock (gate)
            {
                var more = source.MoveNext();
                e = more ? source.Current : default;
                return more;
            }
        }

        var latencies = new ConcurrentBag<double>();
        var failed = 0;
        var sent = 0;
        var clients = _orgs.ToDictionary(o => o.Tenant, o =>
        {
            var c = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = Senders }) { BaseAddress = _base, Timeout = TimeSpan.FromMinutes(2) };
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", o.Token);
            return c;
        });
        var watch = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, Senders).Select(_ => Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested && Next(out var e))
            {
                if (perSecond is { } rate)
                {
                    var due = TimeSpan.FromSeconds((double)Interlocked.Increment(ref scheduled) / rate) - watch.Elapsed;
                    if (due > TimeSpan.Zero)
                    {
                        try
                        {
                            await Task.Delay(due, ct);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }

                var started = Stopwatch.GetTimestamp();
                using var response = await clients[e.Org.Tenant].PostAsync(U("/api/v1/ingest/events"), new StringContent(e.Body, Encoding.UTF8, "application/json"), CancellationToken.None);
                latencies.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                Interlocked.Increment(ref sent);
                if (response.StatusCode != HttpStatusCode.Accepted)
                {
                    if (Interlocked.Increment(ref failed) <= 3)
                    {
                        Console.WriteLine($"ingest {response.StatusCode}: {await response.Content.ReadAsStringAsync(CancellationToken.None)}");
                    }
                }
            }
        }, CancellationToken.None)));
        foreach (var c in clients.Values)
        {
            c.Dispose();
        }

        return (sent, failed, watch.Elapsed, [.. latencies]);
    }

    /// <summary>One from each organisation in turn, as their collectors send at the same time.</summary>
    private static IEnumerable<T> Interleave<T>(IEnumerable<IEnumerable<T>> sequences)
    {
        var enumerators = sequences.Select(s => s.GetEnumerator()).ToList();
        try
        {
            while (enumerators.Count > 0)
            {
                foreach (var e in enumerators.ToList())
                {
                    if (e.MoveNext())
                    {
                        yield return e.Current;
                    }
                    else
                    {
                        e.Dispose();
                        enumerators.Remove(e);
                    }
                }
            }
        }
        finally
        {
            enumerators.ForEach(e => e.Dispose());
        }
    }

    private async Task<OperationsSnapshot> SnapshotAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OperationsMonitor>().SnapshotAsync(CancellationToken.None);
    }

    private async Task<TimeSpan> DrainAsync()
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromHours(2))
        {
            var s = await SnapshotAsync();
            if (s.OutboxDue == 0 && s.JobsDue == 0 && s.JobsRunning == 0)
            {
                return watch.Elapsed;
            }

            await Task.Delay(1000);
        }

        throw new TimeoutException("The worker did not catch up within two hours.");
    }

    private static string Stats(List<double> values) => values.Count == 0 ? "n/a" :
        string.Create(CultureInfo.InvariantCulture, $"p50 {Percentile(values, 0.5):F0} ms, p95 {Percentile(values, 0.95):F0} ms, max {values.Max():F0} ms");

    private static double Percentile(List<double> values, double p)
    {
        var sorted = values.Order().ToList();
        return sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
    }

    private async Task IngestAsync()
    {
        // One heartbeat a minute per node, ending a minute ago; organisations interleaved, as their collectors send at once.
        var beats = Math.Max(2, Events / (Installations * NodesPerInstallation));
        var origin = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(beats + 1);
        foreach (var org in _orgs)
        {
            org.OldStart = origin - TimeSpan.FromHours(2);
            org.NewStart = origin + TimeSpan.FromMinutes(beats / 2) - TimeSpan.FromSeconds(20);
        }

        var events = Interleave(_orgs.Select(org => Plan(org, beats, origin, TimeSpan.FromMinutes(1), firstPhase: true, "s").Select(e => (org, e))));
        var (sent, failed, took, latencies) = await SendAsync(events);
        var afterSend = await SnapshotAsync();
        var (commandsBefore, processedBefore) = (Interlocked.Read(ref _sqlCommands), await ProcessedAsync());
        var drained = await DrainAsync();
        var perEvent = (double)(Interlocked.Read(ref _sqlCommands) - commandsBefore) / Math.Max(1, await ProcessedAsync() - processedBefore);
        var settled = await SnapshotAsync();
        await using var connection = new NpgsqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        async Task<long> Count(string table)
        {
            await using var c = new NpgsqlCommand($"SELECT count(*) FROM aftory.{table}", connection);
            return (long)(await c.ExecuteScalarAsync())!;
        }

        _md.AppendLine("## Ingest and evaluation (NFR-03, NFR-06)").AppendLine()
            .AppendLine("| Measure | Result |").AppendLine("|---|---|")
            .AppendLine(CultureInfo.InvariantCulture, $"| Events sent | {sent:N0} by {Senders} parallel senders, {failed} not accepted |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Ingest throughput | {sent / took.TotalSeconds:F0} events/s ({took.TotalSeconds:F0} s) |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Ingest response time | {Stats(latencies)} |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Evaluation backlog when sending ended | {afterSend.OutboxDue:N0} events, oldest {afterSend.OldestDueOutboxSeconds ?? 0:F0} s |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Worker caught up after sending ended | {drained.TotalSeconds:F0} s, {afterSend.OutboxDue / Math.Max(1, drained.TotalSeconds):F0} messages/s, about {perEvent:F0} SQL commands per message |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Event to evaluation, p95 over the last hour | {settled.OutboxDelayP95Seconds1h ?? 0:F1} s |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Stored | {await Count("observations"):N0} observations, {await Count("node_evaluations"):N0} node evaluations, {await Count("nodes"):N0} nodes |")
            .AppendLine();
    }

    // ---- reads ---------------------------------------------------------------------------------------------------------

    private async Task ReadUnderLoadAsync()
    {
        foreach (var org in _orgs)
        {
            org.Campaign = (await Json(await org.Client.PostAsJsonAsync(U("/api/v1/campaigns"), new { productId = org.Product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }),
                HttpStatusCode.Created))["campaign"]!["id"]!.GetValue<Guid>();
        }

        // Ten users, two per organisation, each with their own session.
        var users = new List<(Org Org, HttpClient Client)>();
        foreach (var org in _orgs)
        {
            for (var u = 0; u < 10 / _orgs.Count + (users.Count < 10 % _orgs.Count ? 1 : 0); u++)
            {
                users.Add((org, await SessionAsync(org.Admin)));
            }
        }

        var reads = new (string Name, Func<Org, Random, string> Path)[]
        {
            ("installations list (50)", (o, _) => "/api/v1/installations?limit=50"),
            ("installation detail", (o, r) => $"/api/v1/installations/{o.Installations[r.Next(o.Installations.Count)]}"),
            ("vulnerability exposure list", (o, _) => $"/api/v1/exposures?vulnerabilityId={Ghsa}&productId={o.Product}"),
            ("campaign detail", (o, _) => $"/api/v1/campaigns/{o.Campaign}"),
            ("fleet dashboard", (o, _) => $"/api/v1/fleet?productId={o.Product}"),
            ("overview", (o, _) => "/api/v1/overview"),
            ("source observations (50)", (o, _) => $"/api/v1/sources/{o.Source}/observations?limit=50"),
        };
        // First alone, one request at a time: what a read costs by itself, and how many SQL commands it sends.
        _md.AppendLine("## Reads alone (one request at a time, nothing else running)").AppendLine()
            .AppendLine("| Read | Median of 5 | SQL commands per request | Time in SQL per request |").AppendLine("|---|---|---|---|");
        var quiet = users[0];
        foreach (var (name, path) in reads)
        {
            var times = new List<double>();
            var commands = 0;
            var sql = TimeSpan.Zero;
            for (var k = 0; k < 5; k++)
            {
                var (before, ticks) = (Interlocked.Read(ref _sqlCommands), Interlocked.Read(ref _sqlTicks));
                var started = Stopwatch.GetTimestamp();
                using var response = await quiet.Client.GetAsync(U(path(quiet.Org, new Random(k))));
                times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                commands = (int)(Interlocked.Read(ref _sqlCommands) - before);
                sql = TimeSpan.FromTicks(Interlocked.Read(ref _sqlTicks) - ticks);
            }

            _md.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {Percentile(times, 0.5):F0} ms | {commands} | {sql.TotalMilliseconds:F0} ms |");
        }

        _md.AppendLine();
        var timings = reads.ToDictionary(r => r.Name, _ => new ConcurrentBag<double>());
        var errors = new ConcurrentDictionary<string, int>();

        // Collectors keep sending while people read: the API must not block (T-NFR-01).
        using var stopIngest = new CancellationTokenSource();
        // More heartbeats per node at a steady rate, after the last of the first phase and not in the future.
        var extraOrigin = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(55);
        var extra = Interleave(_orgs.Select(o => Plan(o, 10, extraOrigin, TimeSpan.FromSeconds(5), firstPhase: false, "r").Select(e => (o, e))));
        var readStarted = DateTimeOffset.UtcNow;
        var background = SendAsync(extra, ReadIngestRate, stopIngest.Token);
        var until = DateTimeOffset.UtcNow + ReadPhase;
        await Task.WhenAll(users.Select((u, i) => Task.Run(async () =>
        {
            var random = new Random(i);
            while (DateTimeOffset.UtcNow < until)
            {
                var (name, path) = reads[random.Next(reads.Length)];
                var started = Stopwatch.GetTimestamp();
                using var response = await u.Client.GetAsync(U(path(u.Org, random)));
                timings[name].Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                if (!response.IsSuccessStatusCode)
                {
                    errors.AddOrUpdate($"{name} {(int)response.StatusCode}", 1, (_, n) => n + 1);
                }
            }
        })));
        await stopIngest.CancelAsync();
        var (sent, failed, took, ingestLatencies) = await background;
        await DrainAsync();
        var delays = await OutboxDelaysAsync(readStarted);

        _md.AppendLine("## Reads by ten users while collectors send (NFR-04)").AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"{users.Count} users, {ReadPhase.TotalSeconds:F0} s, each request waits for the previous one. In parallel collectors send at a steady {ReadIngestRate} events/s: {sent:N0} events ({Stats(ingestLatencies)}), {failed} not accepted; event to evaluation in this phase {Stats(delays)} (NFR-06).")
            .AppendLine().AppendLine("| Read | Requests | Response time |").AppendLine("|---|---|---|");
        foreach (var (name, _) in reads)
        {
            var list = timings[name].ToList();
            _md.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {list.Count} | {Stats(list)} |");
        }

        _md.AppendLine().AppendLine(errors.IsEmpty ? "No request failed." : $"Failed: {string.Join(", ", errors.Select(e => $"{e.Key} ×{e.Value}"))}.").AppendLine();
    }

    private async Task<long> ProcessedAsync()
    {
        await using var connection = new NpgsqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM aftory.outbox_messages WHERE status = 'processed'", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>From an event's arrival to its evaluation, for the observations that arrived since <paramref name="since"/>.</summary>
    private async Task<List<double>> OutboxDelaysAsync(DateTimeOffset since)
    {
        await using var connection = new NpgsqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT extract(epoch FROM processed_at - occurred_at) * 1000 FROM aftory.outbox_messages WHERE occurred_at >= @since AND processed_at IS NOT NULL", connection);
        command.Parameters.AddWithValue("since", since.ToUniversalTime());
        var delays = new List<double>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            delays.Add(Convert.ToDouble(reader.GetValue(0), CultureInfo.InvariantCulture));
        }

        return delays;
    }

    // ---- planner, export, reports --------------------------------------------------------------------------------------

    /// <summary>Known issues, ways to a release and patch strategies (NFR-13): 20 components at every installation, 5 channels, 8 strategies.</summary>
    private async Task AnalysesAsync()
    {
        const int Components = 20, Channels = 5;
        var org = _orgs[0];
        async Task<JsonNode> Write(HttpMethod method, string path, object body, int? revision = null, HttpStatusCode status = HttpStatusCode.OK)
        {
            using var request = new HttpRequestMessage(method, U("/api/v1/" + path)) { Content = JsonContent.Create(body) };
            if (revision is { } r)
            {
                request.Headers.TryAddWithoutValidation("If-Match", $"\"{r}\"");
            }

            return await Json(await org.Client.SendAsync(request), status);
        }

        var releases = new Dictionary<string, Guid>();
        string? cursor = null;
        do
        {
            var page = await Json(await org.Client.GetAsync(U($"/api/v1/products/{org.Product}/releases?limit=200{(cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}")}")));
            foreach (var r in page["items"]!.AsArray())
            {
                releases[r!["releaseExternalId"]!.GetValue<string>()] = r["id"]!.GetValue<Guid>();
            }

            cursor = page["page"]?["nextCursor"]?.GetValue<string>();
        }
        while (cursor is not null);

        var ids = org.Releases.Select(r => releases[r.Id]).ToList();
        var keys = Enumerable.Range(0, Components).Select(i => $"part-{i:00}").ToList();
        await Write(HttpMethod.Put, "environment-components", new { components = keys.Select(k => new { key = k, name = $"Part {k}", kind = "database", comparison = "dotted" }) }, 0);
        await Parallel.ForEachAsync(org.Installations.Index(), new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (i, _) =>
            await Write(HttpMethod.Post, $"installations/{i.Item}/environment",
                new { items = keys.Select((k, n) => new { componentKey = k, value = $"{10 + ((i.Index + n) % 7)}.{n}" }) }, status: HttpStatusCode.Created));
        await Write(HttpMethod.Put, $"products/{org.Product}/lifecycle-policy", new
        {
            channels = ids.Chunk((int)Math.Ceiling(ids.Count / (double)Channels)).Select((c, i) => new
            {
                name = $"v{i + 1}",
                isDefault = i == 0,
                releases = c.Select(r => new { releaseId = r, supportUntil = (string?)null }),
                allowedReleaseIds = Array.Empty<Guid>(),
            }),
            exceptions = Array.Empty<object>(),
        }, 0);
        await Write(HttpMethod.Put, $"products/{org.Product}/upgrade-policy", new
        {
            releases = ids.Select((r, i) => new
            {
                releaseId = r,
                complete = true,
                needs = keys.Select((k, n) => new { anyOf = new[] { new { componentKey = k, from = $"{8 + (i * (n % 4) / ids.Count)}" } } }),
            }),
            transitions = ids.SelectMany((r, i) => new[] { 1, 2, 7 }.Where(d => i + d < ids.Count)
                .Select(d => new { fromReleaseId = r, toReleaseId = ids[i + d], rule = "allowed", schemaMigration = "automatic", reversible = "no" })),
        }, 0);
        var issue = (await Write(HttpMethod.Post, "known-issues", new
        {
            productId = org.Product,
            externalId = "SCALE-1",
            content = new { category = "regression", severity = "high", title = "Synthetic fault", symptoms = "Synthetic symptoms of the scale run." },
        }, status: HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        await Write(HttpMethod.Put, $"known-issues/{issue}/assessments", new
        {
            approve = true,
            issueRevision = 1,
            items = ids.Select((r, i) => new { releaseId = r, revision = 0, outcome = i == ids.Count - 1 ? "fixed" : i % 9 == 8 ? "not_affected" : "affected", reason = "Synthetic decision of the scale run." }),
        });

        object Hours(int from, int to) => new { from, to, source = "synthetic" };
        var names = Enumerable.Range(1, Channels).Select(i => $"v{i}").ToList();
        var question = new
        {
            productId = org.Product,
            knownIssueId = issue,
            startsOn = "2027-01-04",
            branches = names.Select(n => new { name = n, fix = "possible", development = Hours(20, 40), testing = Hours(8, 16), release = Hours(2, 4), maintenance = Hours(4, 6), maintenanceMonths = 6 }),
            costs = new { rolloutDirect = Hours(2, 4), rolloutViaIntermediate = Hours(6, 8), rolloutWithEnvironment = Hours(16, 40), customerService = Hours(1, 2) },
            capacity = new { development = 40, testing = 20, rollout = 40, service = 20 },
            // The newest channel always gets the fix; the other four in eight different sets.
            strategies = Enumerable.Range(0, 8).Select(s => new
            {
                name = $"Set {s}",
                branches = names.Select((n, i) => i == Channels - 1 || (s >> i & 1) == 1
                    ? new { branch = n, action = "fix_here", moveTo = (string?)null }
                    : new { branch = n, action = "move_to", moveTo = (string?)names[^1] }),
            }),
        };
        var target = ids[^1];
        var reads = new (string Name, Func<Task<HttpResponseMessage>> Send)[]
        {
            ("Whom a known issue concerns", () => org.Client.GetAsync(U($"/api/v1/known-issues/{issue}/impact"))),
            ("Way of one installation to a release", () => org.Client.GetAsync(U($"/api/v1/installations/{org.Installations[Random.Shared.Next(org.Installations.Count)]}/upgrade-path?targetReleaseId={target}"))),
            ("Readiness of the whole base", () => org.Client.GetAsync(U($"/api/v1/products/{org.Product}/upgrade-readiness?targetReleaseId={target}"))),
            ("Comparison of 8 strategies", () => org.Client.PostAsJsonAsync(U("/api/v1/patch-strategies/preview"), question)),
        };
        _md.AppendLine("## Known issues, ways to a release and strategies (NFR-13)").AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"{org.Installations.Count} installations, {ids.Count} releases, {Components} components at each, {Channels} channels, 8 strategies; each read 20 times.").AppendLine()
            .AppendLine("| Read | Response time | Largest answer |").AppendLine("|---|---|---|");
        foreach (var (name, send) in reads)
        {
            var took = new List<double>();
            var bytes = 0;
            for (var i = 0; i < 20; i++)
            {
                var watch = Stopwatch.StartNew();
                using var response = await send();
                var body = await response.Content.ReadAsByteArrayAsync();
                took.Add(watch.Elapsed.TotalMilliseconds);
                bytes = Math.Max(bytes, body.Length);
                Assert.True(response.IsSuccessStatusCode, $"{name}: {response.StatusCode}: {Encoding.UTF8.GetString(body)}");
            }

            _md.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {Stats(took)} | {bytes / 1024} KiB |");
        }

        _md.AppendLine();
    }

    private async Task PlannerAndReportsAsync()
    {
        var org = _orgs[0];
        // A catalogue as a vendor would keep it: most actions belong to one customer (their monitoring, their report,
        // their contact), a few work across the product. 500 actions, as NFR-05 sizes the larger problem.
        var customers = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await Json(await org.Client.GetAsync(U($"/api/v1/customers?limit=200{(cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}")}")));
            customers.AddRange(page["items"]!.AsArray().Select(c => c!["id"]!.GetValue<Guid>()));
            cursor = page["page"]?["nextCursor"]?.GetValue<string>();
        }
        while (cursor is not null);

        var types = new[] { "monitoring_read", "runtime_measurement", "customer_report", "topology_confirmation" };
        for (var a = 0; a < 500; a++)
        {
            var productWide = a < 10;
            await Json(await org.Client.PostAsJsonAsync(U("/api/v1/actions"), new
            {
                name = $"Action {a:000}",
                type = productWide ? (a % 2 == 0 ? "api_bulk_read" : "runtime_measurement") : types[a % types.Length],
                ownerRef = $"team-{a % 7}",
                expectedMinutes = productWide ? 15 + a : 5 + (a % 60),
                productId = org.Product,
                customerId = productWide ? (Guid?)null : customers[a % customers.Count],
            }), HttpStatusCode.Created);
        }

        var gaps = await Json(await org.Client.GetAsync(U($"/api/v1/gaps?vulnerabilityId={Ghsa}&productId={org.Product}")));
        var watch = Stopwatch.StartNew();
        var plan = (await Json(await org.Client.PostAsJsonAsync(U($"/api/v1/campaigns/{org.Campaign}/plans"), new { allowCustomerContact = true, allowOfflineReports = true }),
            HttpStatusCode.Accepted))["plan"]!["id"]!.GetValue<Guid>();
        JsonNode detail;
        do
        {
            await Task.Delay(1000);
            detail = await Json(await org.Client.GetAsync(U($"/api/v1/plans/{plan}")));
        }
        while (detail["status"]!.GetValue<string>() == "computing" && watch.Elapsed < TimeSpan.FromMinutes(10));

        var plannerTook = watch.Elapsed;
        watch.Restart();
        await Json(await org.Client.GetAsync(U($"/api/v1/plans/{plan}")));
        var openPlan = watch.Elapsed;
        watch.Restart();
        using var export = await org.Client.GetAsync(U($"/api/v1/exposures/export?vulnerabilityId={Ghsa}&productId={org.Product}"));
        var exportBytes = (await export.Content.ReadAsByteArrayAsync()).Length;
        var exportTook = watch.Elapsed;
        watch.Restart();
        await Json(await org.Client.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = org.Product }), HttpStatusCode.Created);
        var fleetReportTook = watch.Elapsed;
        watch.Restart();
        await Json(await org.Client.PostAsync(U($"/api/v1/campaigns/{org.Campaign}/reports"), null), HttpStatusCode.Created);
        var campaignReportTook = watch.Elapsed;

        // The periodic sweeps of the worker, over every organisation, as PlatformWorker runs them.
        watch.Restart();
        await _factory.Services.GetRequiredService<FleetSweep>().SweepAsync(CancellationToken.None);
        var fleetSweepTook = watch.Elapsed;
        await DrainAsync();
        watch.Restart();
        await _factory.Services.GetRequiredService<CampaignReviewSweep>().SweepAsync(CancellationToken.None);
        var reviewSweepTook = watch.Elapsed;

        _md.AppendLine("## Planner, export and reports (NFR-04, NFR-05)").AppendLine()
            .AppendLine("| Measure | Result |").AppendLine("|---|---|")
            .AppendLine(CultureInfo.InvariantCulture, $"| Planner, 500 actions, {CountGaps(gaps)} gaps | {detail["status"]}, mode {detail["mode"]}{(detail["heuristicReason"] is { } reason ? $" ({reason})" : "")}, solver {detail["elapsedMs"]} ms, request to result {plannerTook.TotalMilliseconds:F0} ms (polled every second), opening the ready plan {openPlan.TotalMilliseconds:F0} ms |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Exposure CSV export, {Installations} installations | {exportTook.TotalMilliseconds:F0} ms, {exportBytes / 1024.0:F0} KiB, HTTP {(int)export.StatusCode} |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Fleet report snapshot, {Installations} installations | {fleetReportTook.TotalMilliseconds:F0} ms |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Campaign report snapshot | {campaignReportTook.TotalMilliseconds:F0} ms |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Worker fleet sweep, all {Tenants} organisations ({Tenants * Installations * NodesPerInstallation:N0} nodes) | {fleetSweepTook.TotalSeconds:F1} s |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Worker review of closed campaigns, all organisations | {reviewSweepTook.TotalMilliseconds:F0} ms |")
            .AppendLine();
    }

    private static int CountGaps(JsonNode gaps) => gaps["items"] is JsonArray items ? items.Count : gaps["total"]?.GetValue<int>() ?? 0;

    // ---- backup, restore, compaction -----------------------------------------------------------------------------------

    private async Task BackupRestoreAsync()
    {
        var watch = Stopwatch.StartNew();
        await _factory.ExecInDatabaseAsync("pg_dump", "-U", "postgres", "-d", "aftory_test", "-Fc", "--no-owner", "-f", "/tmp/scale.dump");
        var dumpTook = watch.Elapsed;
        var size = (await _factory.ExecInDatabaseAsync("stat", "-c", "%s", "/tmp/scale.dump")).Trim();
        var database = (await _factory.ExecInDatabaseAsync("psql", "-U", "postgres", "-tAc", "SELECT pg_database_size('aftory_test')")).Trim();
        var raw = Directory.Exists(_factory.RawPath) ? Directory.EnumerateFiles(_factory.RawPath, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;
        await _factory.ExecInDatabaseAsync("createdb", "-U", "postgres", "aftory_restore");
        watch.Restart();
        await _factory.ExecInDatabaseAsync("pg_restore", "-U", "postgres", "-d", "aftory_restore", "--no-owner", "--exit-on-error", "/tmp/scale.dump");
        var restoreTook = watch.Elapsed;
        var mismatches = new List<string>();
        foreach (var table in Aftory.Api.Commands.VerifyCommand.CountedTables)
        {
            var a = (await _factory.ExecInDatabaseAsync("psql", "-U", "postgres", "-d", "aftory_test", "-tAc", $"SELECT count(*) FROM aftory.\"{table}\"")).Trim();
            var b = (await _factory.ExecInDatabaseAsync("psql", "-U", "postgres", "-d", "aftory_restore", "-tAc", $"SELECT count(*) FROM aftory.\"{table}\"")).Trim();
            if (a != b)
            {
                mismatches.Add($"{table} {a}≠{b}");
            }
        }

        _md.AppendLine("## Backup and restore (NFR-07, T-NFR-02)").AppendLine()
            .AppendLine("| Measure | Result |").AppendLine("|---|---|")
            .AppendLine(CultureInfo.InvariantCulture, $"| Database size | {long.Parse(database, CultureInfo.InvariantCulture) / 1048576.0:F0} MiB; raw documents {raw / 1048576.0:F1} MiB |")
            .AppendLine(CultureInfo.InvariantCulture, $"| pg_dump (custom format) | {dumpTook.TotalSeconds:F1} s, {long.Parse(size, CultureInfo.InvariantCulture) / 1048576.0:F0} MiB |")
            .AppendLine(CultureInfo.InvariantCulture, $"| pg_restore into an empty database | {restoreTook.TotalSeconds:F1} s |")
            .AppendLine(CultureInfo.InvariantCulture, $"| Row counts after restore | {(mismatches.Count == 0 ? $"equal in all {Aftory.Api.Commands.VerifyCommand.CountedTables.Length} checked tables" : string.Join(", ", mismatches))} |")
            .AppendLine();
    }

    private async Task CompactionAsync()
    {
        var org = _orgs[0];
        var watch = Stopwatch.StartNew();
        var result = await _factory.InTenantAsync(org.Tenant, sp =>
        {
            sp.GetRequiredService<AuditContext>().Set(AuditContext.System, "scale:retention", null);
            return new RetentionCompaction(sp.GetRequiredService<AftoryDbContext>(), sp.GetRequiredService<AuditLog>(), sp.GetRequiredService<IClock>(),
                new RetentionOptions { CompactAfterDays = 0, MaxEvaluationsPerRun = 1_000_000 }).CompactAsync(org.Tenant, CancellationToken.None);
        });
        _md.AppendLine("## Retention by compaction (docs/48 §4)").AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"One organisation, cut-off set to now so that all of its history qualifies: {result.Evaluations:N0} node evaluations and {result.Observations:N0} observations removed in {watch.Elapsed.TotalSeconds:F1} s, one transaction.")
            .AppendLine();
        await File.WriteAllTextAsync(Path.Combine(Out!, "compaction.json"), JsonSerializer.Serialize(result));
    }

    private sealed class CookieJar : DelegatingHandler
    {
        private readonly ConcurrentDictionary<string, string> _cookies = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!_cookies.IsEmpty)
            {
                request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var pair in values.Select(v => v.Split(';')[0]))
                {
                    var eq = pair.IndexOf('=', StringComparison.Ordinal);
                    _cookies[pair[..eq]] = pair[(eq + 1)..];
                }
            }

            return response;
        }
    }
}
