// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// Replays the answers of the real Dependency-Track 4.14.1 recorded in the lab (lab/dtrack.sh findings,
/// lab/fixtures/dtrack). Each API key is one scenario, so tests running side by side do not disturb each other.
/// Every request is recorded, so a test can prove that a refused URL was never contacted.
/// </summary>
internal sealed class FakeDependencyTrack : HttpMessageHandler
{
    public const string BaseUrl = "http://dtrack.lab.test:8080";

    /// <summary>
    /// The real lab server (lab/dtrack.sh), when AFTORY_LAB_DTRACK_URL names it: requests to it are passed through
    /// unchanged, so <see cref="DependencyTrackTests"/> can also run one synchronisation against the vendor's own API.
    /// </summary>
    public static readonly string? LiveBaseUrl = Environment.GetEnvironmentVariable("AFTORY_LAB_DTRACK_URL")?.TrimEnd('/');

    private readonly Lazy<HttpMessageInvoker> _live = new(() => new HttpMessageInvoker(new SocketsHttpHandler { AllowAutoRedirect = false }));

    public static readonly FakeDependencyTrack Instance = new();

    private readonly ConcurrentDictionary<string, Scenario> _scenarios = new();

    public ConcurrentQueue<(Uri Url, string? Key)> Requests { get; } = new();

    /// <summary>A fresh API key with the recorded answers; change the scenario to make the server misbehave.</summary>
    public (string Key, Scenario Scenario) NewKey()
    {
        var key = $"odt_{Guid.NewGuid():N}";
        var scenario = new Scenario();
        _scenarios[key] = scenario;
        return (key, scenario);
    }

    internal sealed class Scenario
    {
        /// <summary>When set, every request is answered with this status code.</summary>
        public HttpStatusCode? Status { get; set; }

        /// <summary>When false, projects show no vulnerability analysis yet.</summary>
        public bool Analysed { get; set; } = true;

        /// <summary>Replaces the recorded findings of a project (by build id) with this JSON array.</summary>
        public ConcurrentDictionary<string, JsonArray> Findings { get; } = new();

        /// <summary>Moves the analysis time forward, as a re-analysis by Dependency-Track would.</summary>
        public long AnalysisShiftMs { get; set; }
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "dtrack", name));

    private static JsonArray Projects() => JsonNode.Parse(Fixture("projects.json"))!.AsArray();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        LiveBaseUrl is not null && request.RequestUri!.GetLeftPart(UriPartial.Authority).Equals(new Uri(LiveBaseUrl).GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase)
            ? _live.Value.SendAsync(request, cancellationToken)
            : Task.FromResult(Answer(request));

    protected override void Dispose(bool disposing)
    {
        if (disposing && _live.IsValueCreated)
        {
            _live.Value.Dispose();
        }

        base.Dispose(disposing);
    }

    private HttpResponseMessage Answer(HttpRequestMessage request)
    {
        var url = request.RequestUri!;
        var key = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.FirstOrDefault() : null;
        Requests.Enqueue((url, key));
        if (!url.GetLeftPart(UriPartial.Authority).Equals(BaseUrl, StringComparison.Ordinal))
        {
            throw new HttpRequestException("Name or service not known");
        }

        var path = url.AbsolutePath;
        if (path == "/api/version")
        {
            return Ok(Fixture("version.json"));
        }

        if (key is null || !_scenarios.TryGetValue(key, out var scenario))
        {
            return Status(HttpStatusCode.Unauthorized);
        }

        if (scenario.Status is { } status)
        {
            return Status(status);
        }

        var projects = Projects();
        foreach (var p in projects)
        {
            if (!scenario.Analysed)
            {
                p!.AsObject().Remove("lastVulnerabilityAnalysis");
            }
            else
            {
                p!["lastVulnerabilityAnalysis"] = p["lastVulnerabilityAnalysis"]!.GetValue<long>() + scenario.AnalysisShiftMs;
            }
        }

        if (path == "/api/v1/project")
        {
            var response = Ok(projects.ToJsonString());
            response.Headers.Add("X-Total-Count", projects.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return response;
        }

        const string Project = "/api/v1/project/";
        const string Findings = "/api/v1/finding/project/";
        var uuid = path.StartsWith(Project, StringComparison.Ordinal) ? path[Project.Length..]
            : path.StartsWith(Findings, StringComparison.Ordinal) ? path[Findings.Length..] : null;
        var project = projects.FirstOrDefault(p => (string?)p!["uuid"] == uuid);
        if (project is null)
        {
            return Status(HttpStatusCode.NotFound);
        }

        if (path.StartsWith(Project, StringComparison.Ordinal))
        {
            return Ok(project.ToJsonString());
        }

        var build = (string)project["version"]!;
        return Ok(scenario.Findings.TryGetValue(build, out var replaced) ? replaced.ToJsonString() : Fixture($"{build}.findings.json"));
    }

    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status)
    {
        Content = new StringContent("", Encoding.UTF8, "text/plain"),
    };
}
