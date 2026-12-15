// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Emitter;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-089, T-SDK-01 for the JVM: the three Java lab builds run as real JVM processes with the Collector SDK as a Java
/// agent, against a real Aftory on 127.0.0.1 (Kestrel, PostgreSQL). Start, heartbeat, a JAR swapped without restart, a
/// restart on the mixed files, another build with the same version label, a policy without the method and the opt-out.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh java</c>, which builds the agent and the lab builds and sets AFTORY_LAB_JAVA to the lab
/// directory; without it the test returns. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla
/// JVM". Results and the events the agent sent go to lab/fixtures/java/collector/; every divergence fails the test.
/// </remarks>
public sealed class JavaCollectorTests : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Method = "collector-sdk-jvm-v1";
    private const string Installation = "lab-java-prod";
    private const string Node = "j1";
    private const int Port = 9131;
    private static readonly string? LabDir = Environment.GetEnvironmentVariable("AFTORY_LAB_JAVA");
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(45);

    private readonly PostgresApiFactory _factory;
    private readonly List<Result> _results = [];
    private readonly Dictionary<string, Guid> _releases = [];
    private Uri _base = null!;
    private string _out = null!;
    private string _fixtures = null!;
    private Process? _process;
    private HttpClient _admin = null!;
    private Guid _source;
    private Guid _tenant;
    private string _token = null!;
    private int _sent;

    private sealed record Result(string Step, string Expected, string Actual, bool Ok);

    public JavaCollectorTests(PostgresApiFactory factory)
    {
        _factory = factory;
        if (LabDir is not null)
        {
            _factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        }
    }

    public async Task InitializeAsync()
    {
        if (LabDir is null)
        {
            return;
        }

        await _factory.EnsureMigratedAsync();
        _base = new Uri(_factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        _out = Path.Combine(LabDir, "out", "java");
        _fixtures = Path.Combine(LabDir, "fixtures", "java", "collector");
        Directory.CreateDirectory(_fixtures);
    }

    public Task DisposeAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_JVM_collector_reports_what_the_JVM_runs_as_written_in_EXPECTED()
    {
        if (LabDir is null)
        {
            return;
        }

        try
        {
            await RunAsync();
        }
        catch (Exception e)
        {
            _results.Add(new Result("run", "the scenario runs to the end", $"stopped: {e.GetType().Name}: {e.Message}", false));
            throw;
        }
        finally
        {
            Stop();
            await WriteResultsAsync();
        }

        var failed = _results.Where(r => !r.Ok).ToList();
        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed.Select(r => $"{r.Step}: expected {r.Expected}, got {r.Actual}")));
    }

    private async Task RunAsync()
    {
        var adminUser = await _factory.UserAsync("admin");
        _tenant = await _factory.TenantAsync(adminUser);
        _admin = await SessionAsync(adminUser);
        var product = (await Json(await _admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-java-app", name = "Lab Java App" }),
            HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var customer = (await Json(await _admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "lab-cust-j", name = "Customer J" }),
            HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var installation = (await Json(await _admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = Installation, customerId = customer, productId = product, environment = "production" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var node = (await Json(await _admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = Node, nodeType = "server" }),
            HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        _source = (await Json(await _admin.PostAsJsonAsync(U("/api/v1/sources"), new { name = "Lab Java App collector", type = "collector", allowedKinds = new[] { "runtime" } }),
            HttpStatusCode.Created))["source"]!["id"]!.GetValue<Guid>();
        await Json(await _admin.PutAsJsonAsync(U($"/api/v1/sources/{_source}/scope"), new { installationIds = Array.Empty<Guid>(), nodeIds = new[] { node } }));
        await Json(await _admin.PostAsync(U($"/api/v1/sources/{_source}/activate"), null));
        _token = (await Json(await _admin.PostAsync(U($"/api/v1/sources/{_source}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>();

        // Releases: the manifests aftory-emit wrote in java-build, checked against the files that are shipped.
        foreach (var build in new[] { "lab-java-b101", "lab-java-b102", "lab-java-b103" })
        {
            var fixture = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(LabDir!, "fixtures", "java", "releases", $"{build}.json")))!;
            var computed = ReleaseManifestBuilder.BuildJvm(build, fixture["versionLabel"]!.GetValue<string>(), Path.Combine(_out, build));
            var same = JsonNode.DeepEquals(fixture, computed);
            Record($"0 manifest {build}", "identical to fixtures/java/releases", same ? "identical" : "differs", same);
            var created = await Json(await _admin.PostAsJsonAsync(U($"/api/v1/products/{product}/releases"), computed), HttpStatusCode.Created);
            _releases[build] = created["id"]!.GetValue<Guid>();
        }

        // 6. The default policy does not list the JVM method yet: the observation is kept but quarantined.
        var dir = Path.Combine(_out, "nodes", "policy");
        Copy("lab-java-b102", dir);
        Launch(dir, request: false);
        var quarantined = await NextObservationAsync("6-method-not-in-policy");
        var reasons = string.Join(",", quarantined["validationReasons"]!.AsArray().Select(r => r!.GetValue<string>()));
        Record("6 policy without the method", "quarantined, method_not_in_policy", $"{quarantined["validation"]}, {reasons}",
            quarantined["validation"]!.GetValue<string>() == "quarantined" && reasons.Contains("method_not_in_policy", StringComparison.Ordinal));
        Stop();
        await AllowMethodAsync();

        // 1. Start b102, no request yet: Commons Text is not loaded, its start-up digest still matches.
        dir = Path.Combine(_out, "nodes", Node);
        Copy("lab-java-b102", dir);
        Launch(dir, request: false);
        var first = await NextObservationAsync("1-startup");
        var firstEvent = await PayloadAsync(first);
        var notLoaded = Artifact(firstEvent, "commons-text-1.10.0.jar")?["loaded"]?.GetValue<bool>() == false;
        ExpectRecognition("1 start b102", first, "verified_observation", "lab-java-b102",
            also: notLoaded, alsoText: notLoaded ? "commons-text loaded: false" : "commons-text reported as loaded");
        var state = await NodeStateAsync(node);
        Record("1 node evidence", "verified_observation, lab-java-b102", state, state == "verified_observation, lab-java-b102");

        // 2. Heartbeat after real traffic: a new observation of the same process.
        await RequestAsync();
        var second = await NextObservationAsync("2-heartbeat");
        var secondEvent = await PayloadAsync(second);
        var sameProcess = secondEvent["processStartedAt"]!.GetValue<string>() == firstEvent["processStartedAt"]!.GetValue<string>()
            && secondEvent["eventId"]!.GetValue<string>() != firstEvent["eventId"]!.GetValue<string>();
        var loadedNow = Artifact(secondEvent, "commons-text-1.10.0.jar")?["loaded"] is null;
        ExpectRecognition("2 heartbeat", second, "verified_observation", "lab-java-b102", also: sameProcess && loadedNow,
            alsoText: $"same processStartedAt: {Yes(sameProcess)}, commons-text loaded: {Yes(loadedNow)}");

        // 3. Commons Text 1.9 put in place of 1.10.0 without a restart, under the same file name.
        var target = Path.Combine(dir, "lib", "commons-text-1.10.0.jar");
        File.Copy(Path.Combine(_out, "lab-java-b101", "lib", "commons-text-1.9.jar"), target + ".new");
        File.Move(target, target + ".old");
        File.Move(target + ".new", target);
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        var flagged = string.Join(",", swapped["recognition"]?["flaggedArtifacts"]?.AsArray().Select(a => a!.GetValue<string>()) ?? []);
        var answering = await RequestAsync();
        ExpectRecognition("3 swap without restart", swapped, "review_required", "lab-java-b102", also: flagged == "commons-text-1.10.0.jar" && answering,
            alsoText: $"flagged {flagged}, app answering: {Yes(answering)}");

        // 4. Restart on the mixed files: no registered release.
        Stop();
        Launch(dir, request: true);
        var restarted = await NextObservationAsync("4-after-restart");
        ExpectRecognition("4 restart on the mixed files", restarted, "unverified", null);

        // 5. b103: the same version label as b102, another build.
        Stop();
        dir = Path.Combine(_out, "nodes", "j1-b103");
        Copy("lab-java-b103", dir);
        Launch(dir, request: true);
        ExpectRecognition("5 start b103 (label 2.0.1)", await NextObservationAsync("5-b103"), "verified_observation", "lab-java-b103");

        // 7. Opt-out: the application starts and answers, nothing is sent.
        Stop();
        var before = await CountAsync();
        Launch(dir, request: true, optOut: true);
        await Task.Delay(TimeSpan.FromSeconds(15));
        var after = await CountAsync();
        var answers = await RequestAsync();
        Record("7 opt-out", "no observation, app answering", $"{after - before} observations, app answering: {Yes(answers)}", after == before && answers);
    }

    // ---- the lab process ----------------------------------------------------------------------------------------------

    private void Copy(string build, string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        Directory.CreateDirectory(Path.Combine(dir, "lib"));
        var from = Path.Combine(_out, build);
        File.Copy(Path.Combine(from, "lab-java-app.jar"), Path.Combine(dir, "lab-java-app.jar"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(from, "lib")))
        {
            File.Copy(file, Path.Combine(dir, "lib", Path.GetFileName(file)));
        }
    }

    private void Launch(string dir, bool request, bool optOut = false)
    {
        var start = new ProcessStartInfo("java")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[]
                 {
                     $"-javaagent:{Path.Combine(_out, "aftory-collector.jar")}", "-Daftory.collector.enabled=true", $"-Daftory.collector.endpoint={_base}",
                     $"-Daftory.collector.installationExternalId={Installation}", $"-Daftory.collector.nodeExternalId={Node}",
                     "-Daftory.collector.heartbeatInterval=10", "-jar", "lab-java-app.jar",
                 })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["AFTORY_COLLECTOR_TOKEN"] = _token;
        start.Environment["LAB_PORT"] = Port.ToString(CultureInfo.InvariantCulture);
        start.Environment["LAB_INSTALLATION_ID"] = Installation;
        start.Environment["LAB_NODE_ID"] = Node;
        if (optOut)
        {
            start.Environment["AFTORY_COLLECTOR_DISABLED"] = "true";
        }

        var log = new StringBuilder();
        _process = Process.Start(start)!;
        _process.OutputDataReceived += (_, e) => { lock (log) { log.AppendLine(e.Data); } };
        _process.ErrorDataReceived += (_, e) => { lock (log) { log.AppendLine(e.Data); } };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            try
            {
                // Only a TCP connect: no request, so nothing beyond start-up is loaded unless the step asks for traffic.
                using var probe = new System.Net.Sockets.TcpClient();
                probe.Connect(IPAddress.Loopback, Port);
                if (request)
                {
                    RequestAsync().GetAwaiter().GetResult();
                }

                return;
            }
            catch (System.Net.Sockets.SocketException)
            {
                Thread.Sleep(200);
            }
        }

        throw new InvalidOperationException($"The Java lab app did not start: {log}");
    }

    private static async Task<bool> RequestAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            return (await http.GetAsync(new Uri($"http://127.0.0.1:{Port}/"))).IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private void Stop()
    {
        if (_process is { } p)
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(10_000);
            }

            p.Dispose();
            _process = null;
        }
    }

    // ---- reading Aftory -----------------------------------------------------------------------------------------------

    private async Task AllowMethodAsync()
    {
        var policy = await _admin.GetAsync(U("/api/v1/evidence-policy"));
        var current = (await Json(policy))["current"]!;
        using var put = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy"));
        put.Content = JsonContent.Create(new
        {
            runtimeValidityHours = current["runtimeValidityHours"]!.GetValue<int>(),
            futureToleranceSeconds = current["futureToleranceSeconds"]!.GetValue<int>(),
            conflictWindowMinutes = current["conflictWindowMinutes"]!.GetValue<int>(),
            runtimeMethods = current["runtimeMethods"]!.AsArray().Select(m => m!.GetValue<string>()).Append(Method).ToArray(),
            note = "Lab: the JVM collector is allowed for this organisation (docs/58 §4).",
        });
        put.Headers.IfMatch.Add(policy.Headers.ETag!);
        var revised = await Json(await _admin.SendAsync(put));
        Record("0 evidence policy", $"{Method} added as a new revision", $"revision {revised["revision"]}",
            revised["runtimeMethods"]!.AsArray().Any(m => m!.GetValue<string>() == Method));
    }

    /// <summary>The next observation of this source, newer than every one seen so far; its event is saved as a fixture.</summary>
    private async Task<JsonNode> NextObservationAsync(string name)
    {
        var until = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < until)
        {
            var items = (await Json(await _admin.GetAsync(U($"/api/v1/sources/{_source}/observations?limit=100"))))["items"]!.AsArray();
            if (items.Count > _sent)
            {
                _sent = items.Count;
                var newest = items.OrderByDescending(i => i!["receivedAt"]!.GetValue<DateTimeOffset>()).First()!;
                var payload = await PayloadAsync(newest);
                await File.WriteAllTextAsync(Path.Combine(_fixtures, $"{name}.json"), payload.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
                return newest;
            }

            await Task.Delay(500);
        }

        throw new TimeoutException($"No new observation for {name} within {Patience.TotalSeconds} s.");
    }

    private async Task<int> CountAsync() =>
        (await Json(await _admin.GetAsync(U($"/api/v1/sources/{_source}/observations?limit=100"))))["items"]!.AsArray().Count;

    private async Task<JsonNode> PayloadAsync(JsonNode observation)
    {
        var id = observation["id"]!.GetValue<Guid>();
        await using var scope = _factory.Services.CreateCrossTenantScope();
        var payload = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Observations.IgnoreQueryFilters()
            .Where(o => o.TenantId == _tenant && o.Id == id).Select(o => o.Payload).SingleAsync();
        return JsonNode.Parse(payload)!;
    }

    private static JsonNode? Artifact(JsonNode evt, string name) =>
        evt["artifacts"]!.AsArray().SingleOrDefault(a => a!["name"]!.GetValue<string>() == name);

    private async Task<string> NodeStateAsync(Guid node)
    {
        var runner = _factory.Services.GetRequiredService<JobRunner>();
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }

        var current = (await Json(await _admin.GetAsync(U($"/api/v1/nodes/{node}/evidence-state"))))["current"]!;
        return $"{current["state"]}, {current["release"]?["externalId"]}";
    }

    private void ExpectRecognition(string step, JsonNode observation, string quality, string? release, bool also = true, string? alsoText = null)
    {
        var r = observation["recognition"];
        var actualQuality = r?["quality"]?.GetValue<string>() ?? "none";
        var actualRelease = r?["releaseExternalId"]?.GetValue<string>();
        var reasons = string.Join(",", r?["reasons"]?.AsArray().Select(x => x!.GetValue<string>()) ?? []);
        Record(step, $"{quality}, {release ?? "no release"}", $"{actualQuality}, {actualRelease ?? "no release"} ({reasons}){(alsoText is null ? "" : "; " + alsoText)}",
            actualQuality == quality && actualRelease == release && also && observation["validation"]!.GetValue<string>() == "accepted");
    }

    private static string Yes(bool value) => value ? "yes" : "no";

    private void Record(string step, string expected, string actual, bool ok) => _results.Add(new Result(step, expected, actual, ok));

    private async Task WriteResultsAsync()
    {
        var md = new StringBuilder();
        md.AppendLine("# Collector SDK dla JVM: wynik przebiegu (PSCP-089)");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture,
            $"Przebieg {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC, {Environment.OSVersion.Platform}, {JavaVersion()}. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"Zgodne z oczekiwaniem: {_results.Count(r => r.Ok)} z {_results.Count}.");
        md.AppendLine();
        md.AppendLine("| Krok | Oczekiwane | Rzeczywiste | Zgodne |");
        md.AppendLine("|---|---|---|---|");
        foreach (var r in _results)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"| {r.Step} | {r.Expected} | {r.Actual.Replace("|", "/", StringComparison.Ordinal)} | {(r.Ok ? "tak" : "**nie**")} |");
        }

        await File.WriteAllTextAsync(Path.Combine(_fixtures, "results.md"), md.ToString());
    }

    private static string JavaVersion()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("java", "-version") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false })!;
            var text = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return text.Split('\n').FirstOrDefault(l => l.Contains("version", StringComparison.Ordinal))?.Trim() ?? "java";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "java";
        }
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }

    private async Task<HttpClient> SessionAsync(Guid userId)
    {
        var client = new HttpClient(new CookieJar { InnerHandler = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false } }) { BaseAddress = _base };
        (await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={userId}"))).EnsureSuccessStatusCode();
        var csrf = await Json(await client.GetAsync(U("/api/v1/auth/csrf")));
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf["token"]!.GetValue<string>());
        return client;
    }

    private sealed class CookieJar : DelegatingHandler
    {
        private readonly Dictionary<string, string> _cookies = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_cookies.Count > 0)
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
