// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// What differs between the lab runs of the Collector SDKs (PSCP-089, PSCP-106). The language names the directories under
/// out/ and fixtures/; the lab directory comes from lab/lab.sh, and without it nothing runs.
/// </summary>
public sealed record CollectorLabSetup(string Language, string Title, string? LabDir, string Method, string Node, int Port)
{
    public string Installation => $"lab-{Language}-prod";
}

/// <summary>
/// A real application process with a Collector SDK against a real Aftory on 127.0.0.1 (Kestrel, PostgreSQL). The steps and
/// the build are the language's; the organisation, its source, the reading of observations and the report are here.
/// </summary>
public abstract class CollectorLab : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(45);

    private readonly PostgresApiFactory _factory;
    private readonly CollectorLabSetup _setup;
    private readonly List<Result> _results = [];
    private readonly StringBuilder _log = new();
    private string _fixtures = null!;
    private Process? _process;
    private HttpClient _admin = null!;
    private Guid _source;
    private Guid _tenant;
    private Guid _product;
    private int _sent;

    private sealed record Result(string Step, string Expected, string Actual, bool Ok);

    protected CollectorLab(PostgresApiFactory factory, CollectorLabSetup setup)
    {
        _factory = factory;
        _setup = setup;
        if (setup.LabDir is not null)
        {
            _factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        }
    }

    /// <summary>The builds, and the directories the nodes run in.</summary>
    protected string Out { get; private set; } = null!;

    protected Uri Aftory { get; private set; } = null!;

    protected string Token { get; private set; } = null!;

    protected Guid NodeId { get; private set; }

    protected int ProcessId => _process!.Id;

    public async Task InitializeAsync()
    {
        if (_setup.LabDir is null)
        {
            return;
        }

        await _factory.EnsureMigratedAsync();
        Aftory = new Uri(_factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        Out = Path.Combine(_setup.LabDir, "out", _setup.Language);
        _fixtures = Path.Combine(_setup.LabDir, "fixtures", _setup.Language, "collector");
        Directory.CreateDirectory(_fixtures);
    }

    public Task DisposeAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    protected abstract Task RunAsync();

    /// <summary>The runtime and its version, for the report.</summary>
    protected abstract string RuntimeVersion();

    protected async Task RunLabAsync()
    {
        if (_setup.LabDir is null)
        {
            return;
        }

        try
        {
            await SetUpAsync();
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

    private async Task SetUpAsync()
    {
        var app = $"lab-{_setup.Language}-app";
        var adminUser = await _factory.UserAsync("admin");
        _tenant = await _factory.TenantAsync(adminUser);
        _admin = await SessionAsync(Aftory, adminUser);
        _product = await CreateAsync("/api/v1/products", new { externalId = app, name = $"{_setup.Title} lab app" });
        var customer = await CreateAsync("/api/v1/customers", new { externalId = $"lab-cust-{_setup.Language}", name = $"Customer {_setup.Title}" });
        var installation = await CreateAsync("/api/v1/installations",
            new { externalId = _setup.Installation, customerId = customer, productId = _product, environment = "production" });
        NodeId = await CreateAsync($"/api/v1/installations/{installation}/nodes", new { externalId = _setup.Node, nodeType = "server" });
        _source = (await Json(await _admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = $"{app} collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created))["source"]!["id"]!.GetValue<Guid>();
        await Json(await _admin.PutAsJsonAsync(U($"/api/v1/sources/{_source}/scope"), new { installationIds = Array.Empty<Guid>(), nodeIds = new[] { NodeId } }));
        await Json(await _admin.PostAsync(U($"/api/v1/sources/{_source}/activate"), null));
        Token = (await Json(await _admin.PostAsync(U($"/api/v1/sources/{_source}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>();
    }

    private async Task<Guid> CreateAsync(string path, object body) =>
        (await Json(await _admin.PostAsJsonAsync(U(path), body), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    /// <summary>Registers a build; its manifest, computed again from the files that run, must be the one in the fixtures.</summary>
    protected async Task RegisterAsync(string build, Func<string, Task<JsonNode>> compute)
    {
        var fixture = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(_setup.LabDir!, "fixtures", _setup.Language, "releases", $"{build}.json")))!;
        var computed = await compute(fixture["versionLabel"]!.GetValue<string>());
        var same = JsonNode.DeepEquals(fixture, computed);
        Record($"0 manifest {build}", $"identical to fixtures/{_setup.Language}/releases", same ? "identical" : "differs", same);
        await Json(await _admin.PostAsJsonAsync(U($"/api/v1/products/{_product}/releases"), computed), HttpStatusCode.Created);
    }

    // ---- the lab process ----------------------------------------------------------------------------------------------

    protected async Task LaunchAsync(ProcessStartInfo start, bool request, bool optOut = false)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        start.UseShellExecute = false;
        start.Environment["AFTORY_COLLECTOR_TOKEN"] = Token;
        start.Environment["LAB_PORT"] = _setup.Port.ToString(CultureInfo.InvariantCulture);
        start.Environment["LAB_INSTALLATION_ID"] = _setup.Installation;
        start.Environment["LAB_NODE_ID"] = _setup.Node;
        if (optOut)
        {
            start.Environment["AFTORY_COLLECTOR_DISABLED"] = "true";
        }

        lock (_log)
        {
            _log.Clear();
        }

        _process = Process.Start(start)!;
        _process.OutputDataReceived += (_, e) => Log(e.Data);
        _process.ErrorDataReceived += (_, e) => Log(e.Data);
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        var until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            try
            {
                // Only a TCP connect: no request, so nothing beyond start-up is loaded unless the step asks for traffic.
                using var probe = new System.Net.Sockets.TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, _setup.Port);
                // A worker of the application before this one may take the connection with it when it ends.
                if (!request || await RequestAsync())
                {
                    return;
                }
            }
            catch (System.Net.Sockets.SocketException)
            {
            }

            await Task.Delay(200);
        }

        throw new InvalidOperationException($"The {_setup.Title} lab app did not start: {ProcessLog()}");
    }

    private void Log(string? line)
    {
        lock (_log)
        {
            _log.AppendLine(line);
        }
    }

    protected string ProcessLog()
    {
        lock (_log)
        {
            return _log.ToString();
        }
    }

    /// <summary>The page of the application; null when it does not answer.</summary>
    protected async Task<string?> PageAsync()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await http.GetAsync(new Uri($"http://127.0.0.1:{_setup.Port}/"));
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    protected async Task<bool> RequestAsync() => await PageAsync() is not null;

    protected void Stop()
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

    protected async Task AllowMethodAsync()
    {
        var policy = await _admin.GetAsync(U("/api/v1/evidence-policy"));
        var current = (await Json(policy))["current"]!;
        using var put = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy"));
        put.Content = JsonContent.Create(new
        {
            runtimeValidityHours = current["runtimeValidityHours"]!.GetValue<int>(),
            futureToleranceSeconds = current["futureToleranceSeconds"]!.GetValue<int>(),
            conflictWindowMinutes = current["conflictWindowMinutes"]!.GetValue<int>(),
            runtimeMethods = current["runtimeMethods"]!.AsArray().Select(m => m!.GetValue<string>()).Append(_setup.Method).ToArray(),
            note = $"Lab: the {_setup.Title} collector is allowed for this organisation.",
        });
        put.Headers.IfMatch.Add(policy.Headers.ETag!);
        var revised = await Json(await _admin.SendAsync(put));
        Record("0 evidence policy", $"{_setup.Method} added as a new revision", $"revision {revised["revision"]}",
            revised["runtimeMethods"]!.AsArray().Any(m => m!.GetValue<string>() == _setup.Method));
    }

    /// <summary>The next observation of this source, newer than every one seen so far; its event is saved as a fixture.</summary>
    protected async Task<JsonNode> NextObservationAsync(string name)
    {
        var until = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < until)
        {
            var items = await ObservationsAsync();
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

        throw new TimeoutException($"No new observation for {name} within {Patience.TotalSeconds} s. The application's log: {ProcessLog()}");
    }

    private async Task<JsonArray> ObservationsAsync() =>
        (await Json(await _admin.GetAsync(U($"/api/v1/sources/{_source}/observations?limit=100"))))["items"]!.AsArray();

    protected async Task<int> CountAsync() => (await ObservationsAsync()).Count;

    protected async Task<JsonNode> PayloadAsync(JsonNode observation)
    {
        var id = observation["id"]!.GetValue<Guid>();
        await using var scope = _factory.Services.CreateCrossTenantScope();
        var payload = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Observations.IgnoreQueryFilters()
            .Where(o => o.TenantId == _tenant && o.Id == id).Select(o => o.Payload).SingleAsync();
        return JsonNode.Parse(payload)!;
    }

    protected static JsonNode? Artifact(JsonNode evt, string name) =>
        evt["artifacts"]!.AsArray().SingleOrDefault(a => a!["name"]!.GetValue<string>() == name);

    protected static string Flagged(JsonNode observation) =>
        string.Join(",", observation["recognition"]?["flaggedArtifacts"]?.AsArray().Select(a => a!.GetValue<string>()) ?? []);

    /// <summary>The same process observed again: one start time, another event.</summary>
    protected static bool SameProcess(JsonNode first, JsonNode second) =>
        second["processStartedAt"]!.GetValue<string>() == first["processStartedAt"]!.GetValue<string>()
        && second["eventId"]!.GetValue<string>() != first["eventId"]!.GetValue<string>();

    protected async Task<string> NodeStateAsync()
    {
        var runner = _factory.Services.GetRequiredService<JobRunner>();
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }

        var current = (await Json(await _admin.GetAsync(U($"/api/v1/nodes/{NodeId}/evidence-state"))))["current"]!;
        return $"{current["state"]}, {current["release"]?["externalId"]}";
    }

    protected void ExpectQuarantine(string step, JsonNode observation)
    {
        var reasons = string.Join(",", observation["validationReasons"]!.AsArray().Select(r => r!.GetValue<string>()));
        Record(step, "quarantined, method_not_in_policy", $"{observation["validation"]}, {reasons}",
            observation["validation"]!.GetValue<string>() == "quarantined" && reasons.Contains("method_not_in_policy", StringComparison.Ordinal));
    }

    protected void ExpectRecognition(string step, JsonNode observation, string quality, string? release, bool also = true, string? alsoText = null)
    {
        var r = observation["recognition"];
        var actualQuality = r?["quality"]?.GetValue<string>() ?? "none";
        var actualRelease = r?["releaseExternalId"]?.GetValue<string>();
        var reasons = string.Join(",", r?["reasons"]?.AsArray().Select(x => x!.GetValue<string>()) ?? []);
        Record(step, $"{quality}, {release ?? "no release"}", $"{actualQuality}, {actualRelease ?? "no release"} ({reasons}){(alsoText is null ? "" : "; " + alsoText)}",
            actualQuality == quality && actualRelease == release && also && observation["validation"]!.GetValue<string>() == "accepted");
    }

    /// <summary>Opt-out: the application starts and answers, nothing is sent.</summary>
    protected async Task ExpectOptOutAsync(string step, Func<Task> launch)
    {
        var before = await CountAsync();
        await launch();
        await Task.Delay(TimeSpan.FromSeconds(15));
        var after = await CountAsync();
        var answers = await RequestAsync();
        Record(step, "no observation, app answering", $"{after - before} observations, app answering: {Yes(answers)}", after == before && answers);
    }

    protected static string Yes(bool value) => value ? "yes" : "no";

    protected void Record(string step, string expected, string actual, bool ok) => _results.Add(new Result(step, expected, actual, ok));

    private async Task WriteResultsAsync()
    {
        var md = new StringBuilder();
        md.AppendLine(CultureInfo.InvariantCulture, $"# Collector SDK, {_setup.Title}: wynik przebiegu");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture,
            $"Przebieg {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC, {Environment.OSVersion.Platform}, {RuntimeVersion()}. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).");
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

    /// <summary>Runs a tool to its end and returns what it printed; standard error when there was nothing else.</summary>
    protected static async Task<string> ToolAsync(string command, params string[] arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(command, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        var error = p.StandardError.ReadToEndAsync();
        var output = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.True(p.ExitCode == 0, $"{command} {string.Join(' ', arguments)}: {await error}");
        return output.Length > 0 ? output : await error;
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    internal static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }

    /// <summary>A signed-in browser over plain http on 127.0.0.1, where the secure cookies have to be carried by hand.</summary>
    internal static async Task<HttpClient> SessionAsync(Uri aftory, Guid userId)
    {
        var client = new HttpClient(new CookieJar { InnerHandler = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false } }) { BaseAddress = aftory };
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
