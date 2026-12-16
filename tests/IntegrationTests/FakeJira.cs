// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Aftory.IntegrationTests;

/// <summary>
/// A Jira that answers the REST API v2 calls the adapter makes, in the shapes of Atlassian's published OpenAPI document
/// (serverInfo, myself, project, issue, search/jql for Cloud and search for Data Center, create issue). Each token is one
/// site, so tests running side by side do not see each other's issues. Every request is recorded with its credentials,
/// so a test can prove which sign-in was used and that a refused URL was never contacted.
/// </summary>
internal sealed partial class FakeJira : HttpMessageHandler
{
    public const string BaseUrl = "https://jira.lab.test";

    public static readonly FakeJira Instance = new();

    private readonly ConcurrentDictionary<string, Site> _sites = new();

    public ConcurrentQueue<(HttpMethod Method, Uri Url, string? Authorization)> Requests { get; } = new();

    /// <summary>A fresh token (and site) with project SEC offering Task, Bug and Sub-task.</summary>
    public (string Token, Site Site) NewSite(bool cloud)
    {
        var token = $"jira_{Guid.NewGuid():N}";
        var site = new Site(cloud);
        _sites[token] = site;
        return (token, site);
    }

    internal sealed class Site(bool cloud)
    {
        private int _next = 41;

        public bool Cloud { get; } = cloud;

        /// <summary>When set, every request is answered with this status code.</summary>
        public HttpStatusCode? Status { get; set; }

        public ConcurrentDictionary<string, JsonObject> Issues { get; } = new();

        public int Created;

        /// <summary>An issue as someone created it in Jira by hand.</summary>
        public JsonObject Add(string key, string status, string category, string? resolution = null)
        {
            var id = (10000 + Interlocked.Increment(ref _next)).ToString(CultureInfo.InvariantCulture);
            var issue = Issue(id, key, "Patch the gateway", [], status, category, resolution);
            Issues[id] = issue;
            return issue;
        }

        public JsonObject Create(string summary, IEnumerable<string> labels)
        {
            var n = Interlocked.Increment(ref _next);
            var id = (10000 + n).ToString(CultureInfo.InvariantCulture);
            var issue = Issue(id, $"SEC-{n}", summary, labels, "To Do", "new", null);
            Issues[id] = issue;
            Interlocked.Increment(ref Created);
            return issue;
        }

        /// <summary>Moves the issue in its workflow, the way a person in Jira would.</summary>
        public void Move(string key, string status, string category, string? resolution = null)
        {
            var issue = Issues.Values.Single(i => (string?)i["key"] == key);
            var fields = issue["fields"]!.AsObject();
            fields["status"] = StatusOf(status, category);
            fields["resolution"] = resolution is null ? null : new JsonObject { ["name"] = resolution };
            fields["updated"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture) + "+0000";
        }

        private static JsonObject StatusOf(string name, string category) => new()
        {
            ["name"] = name,
            ["statusCategory"] = new JsonObject { ["key"] = category, ["name"] = category == "done" ? "Done" : category == "new" ? "To Do" : "In Progress" },
        };

        private static JsonObject Issue(string id, string key, string summary, IEnumerable<string> labels, string status, string category, string? resolution) => new()
        {
            ["id"] = id,
            ["key"] = key,
            ["self"] = $"{BaseUrl}/rest/api/2/issue/{id}",
            ["fields"] = new JsonObject
            {
                ["summary"] = summary,
                ["labels"] = new JsonArray([.. labels.Select(l => (JsonNode)l)]),
                ["status"] = StatusOf(status, category),
                ["resolution"] = resolution is null ? null : new JsonObject { ["name"] = resolution },
                ["updated"] = "2026-12-16T10:00:00.000+0100",
            },
        };
    }

    [GeneratedRegex("labels = \"([^\"]+)\"")]
    private static partial Regex LabelInJql();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var auth = request.Headers.Authorization;
        Requests.Enqueue((request.Method, request.RequestUri!, auth?.ToString()));
        var token = auth?.Scheme switch
        {
            "Bearer" => auth.Parameter,
            "Basic" => Encoding.UTF8.GetString(Convert.FromBase64String(auth.Parameter ?? "")).Split(':', 2) is [_, var t] ? t : null,
            _ => null,
        };
        if (token is null || !_sites.TryGetValue(token, out var site))
        {
            return Json(HttpStatusCode.Unauthorized, new JsonObject { ["errorMessages"] = new JsonArray("You are not authenticated.") });
        }

        // Cloud signs in with an e-mail and an API token, Data Center with a personal access token: the wrong one is refused.
        if (site.Cloud != (auth!.Scheme == "Basic"))
        {
            return Json(HttpStatusCode.Unauthorized, new JsonObject { ["errorMessages"] = new JsonArray("You are not authenticated.") });
        }

        if (site.Status is { } status)
        {
            return Json(status, new JsonObject { ["errorMessages"] = new JsonArray("Site trouble.") });
        }

        var path = request.RequestUri!.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        switch (request.Method.Method, path)
        {
            case ("GET", "/rest/api/2/serverInfo"):
                return Json(HttpStatusCode.OK, new JsonObject
                {
                    ["baseUrl"] = BaseUrl,
                    ["version"] = site.Cloud ? "1001.0.0-SNAPSHOT" : "10.3.1",
                    ["deploymentType"] = site.Cloud ? "Cloud" : "Server",
                    ["serverTitle"] = "Lab Jira",
                });
            case ("GET", "/rest/api/2/myself"):
                return Json(HttpStatusCode.OK, new JsonObject { ["displayName"] = "Aftory integration", ["active"] = true });
            case ("GET", "/rest/api/2/project/SEC"):
                return Json(HttpStatusCode.OK, new JsonObject
                {
                    ["id"] = "10001",
                    ["key"] = "SEC",
                    ["name"] = "Security",
                    ["issueTypes"] = new JsonArray(
                        new JsonObject { ["id"] = "10002", ["name"] = "Task", ["subtask"] = false },
                        new JsonObject { ["id"] = "10004", ["name"] = "Bug", ["subtask"] = false },
                        new JsonObject { ["id"] = "10003", ["name"] = "Sub-task", ["subtask"] = true }),
                });
            case ("GET", "/rest/api/2/search/jql") when site.Cloud:
            case ("GET", "/rest/api/2/search") when !site.Cloud:
                var label = LabelInJql().Match(query["jql"] ?? "").Groups[1].Value;
                var found = site.Issues.Values.Where(i => i["fields"]!["labels"]!.AsArray().Any(l => (string?)l == label)).Select(i => i.DeepClone());
                return Json(HttpStatusCode.OK, new JsonObject { ["issues"] = new JsonArray([.. found]), ["isLast"] = true });
            case ("POST", "/rest/api/2/issue"):
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["fields"]!;
                if ((string?)body["project"]?["key"] != "SEC" || (string?)body["issuetype"]?["name"] is not ("Task" or "Bug"))
                {
                    return Json(HttpStatusCode.BadRequest, new JsonObject { ["errors"] = new JsonObject { ["issuetype"] = "Specify a valid issue type" } });
                }

                var created = site.Create((string)body["summary"]!, body["labels"]!.AsArray().Select(l => (string)l!));
                created["fields"]!["description"] = (string?)body["description"];
                return Json(HttpStatusCode.Created, new JsonObject
                {
                    ["id"] = created["id"]!.DeepClone(),
                    ["key"] = created["key"]!.DeepClone(),
                    ["self"] = created["self"]!.DeepClone()
                });
            default:
                if (request.Method == HttpMethod.Get && path.StartsWith("/rest/api/2/issue/", StringComparison.Ordinal))
                {
                    var idOrKey = Uri.UnescapeDataString(path["/rest/api/2/issue/".Length..]);
                    var issue = site.Issues.Values.FirstOrDefault(i => (string?)i["id"] == idOrKey || (string?)i["key"] == idOrKey);
                    return issue is null
                        ? Json(HttpStatusCode.NotFound, new JsonObject { ["errorMessages"] = new JsonArray("Issue does not exist or you do not have permission to see it.") })
                        : Json(HttpStatusCode.OK, issue.DeepClone());
                }

                return Json(HttpStatusCode.NotFound, new JsonObject { ["errorMessages"] = new JsonArray("No project could be found.") });
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
