// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Aftory.Domain.Integrations;

namespace Aftory.Infrastructure.Integrations;

/// <summary>
/// Where Aftory may connect for Jira (docs/61, SSRF like docs/37): only base URLs the operator of the installation lists in
/// <c>Jira:AllowedBaseUrls</c>. Empty by default, so the adapter is off until the operator names a Jira.
/// </summary>
public sealed class JiraOptions
{
    public List<string> AllowedBaseUrls { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 30;
    public long MaxResponseBytes { get; init; } = 5 * 1024 * 1024;
    /// <summary>How often the worker looks for connections due for a status read.</summary>
    public int SchedulerMinutes { get; init; } = 5;
    /// <summary>Linked issues read per synchronisation; the rest wait for the next run, oldest read first.</summary>
    public int MaxIssuesPerSync { get; init; } = 500;

    public bool IsAllowed(string normalised) =>
        AllowedBaseUrls.Select(DependencyTrackOptions.Normalise).Any(a => a is not null && string.Equals(a, normalised, StringComparison.Ordinal));
}

/// <summary>The HTTP stack for Jira. A singleton so tests can put a recorded server behind it.</summary>
public sealed class JiraTransport : IDisposable
{
    public JiraTransport() : this(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
    }

    public JiraTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

/// <summary>A failure talking to Jira, with a stable code for the screen and the history (FR-071).</summary>
public sealed class JiraException(string code, string detail) : Exception(detail)
{
    public string Code { get; } = code;
}

/// <summary>How Aftory signs in: the connection's deployment, base URL and (decrypted) secret.</summary>
public sealed record JiraCredentials(string BaseUrl, JiraDeployment Deployment, string? AccountEmail, string Token);

public sealed record JiraServerInfo(string? Version, string? DeploymentType, string? ServerTitle);

public sealed record JiraUser(string? DisplayName);

public sealed record JiraIssueType(string? Id, string? Name, bool? Subtask);

public sealed record JiraProject(string? Id, string? Key, string? Name, List<JiraIssueType>? IssueTypes);

public sealed record JiraStatusCategoryDto(string? Key);

public sealed record JiraStatus(string? Name, JiraStatusCategoryDto? StatusCategory);

public sealed record JiraNamed(string? Name);

public sealed record JiraIssueFields(string? Summary, JiraStatus? Status, JiraNamed? Resolution, string? Updated);

public sealed record JiraIssue(string? Id, string? Key, JiraIssueFields? Fields);

public sealed record JiraSearch(List<JiraIssue>? Issues);

public sealed record JiraCreated(string? Id, string? Key);

/// <summary>
/// The few calls of the Jira REST API v2 the adapter needs, available in Cloud and in Data Center 8.14+ alike
/// (shapes checked against Atlassian's published OpenAPI document). Reads issues, creates one when a person asks.
/// Never transitions, edits, comments on or deletes an issue.
/// </summary>
public sealed partial class JiraClient(JiraTransport transport, JiraOptions options)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{0,19}-[1-9][0-9]{0,9}$")]
    public static partial Regex IssueKey();

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]{0,19}$")]
    public static partial Regex ProjectKey();

    public Task<JiraServerInfo> ServerInfoAsync(JiraCredentials c, CancellationToken ct) => SendAsync<JiraServerInfo>(c, HttpMethod.Get, "/rest/api/2/serverInfo", null, ct);

    public Task<JiraUser> MyselfAsync(JiraCredentials c, CancellationToken ct) => SendAsync<JiraUser>(c, HttpMethod.Get, "/rest/api/2/myself", null, ct);

    public Task<JiraProject> ProjectAsync(JiraCredentials c, string projectKey, CancellationToken ct) =>
        SendAsync<JiraProject>(c, HttpMethod.Get, $"/rest/api/2/project/{Uri.EscapeDataString(projectKey)}", null, ct);

    public Task<JiraIssue> IssueAsync(JiraCredentials c, string issueKey, CancellationToken ct) =>
        SendAsync<JiraIssue>(c, HttpMethod.Get, $"/rest/api/2/issue/{Uri.EscapeDataString(issueKey)}?fields=summary,status,resolution,updated", null, ct);

    /// <summary>
    /// Issues of the project carrying the label, newest first. Cloud has /search/jql (the old /search is being removed
    /// there); Data Center has /search.
    /// </summary>
    public async Task<List<JiraIssue>> ByLabelAsync(JiraCredentials c, string projectKey, string label, CancellationToken ct)
    {
        var jql = Uri.EscapeDataString($"project = \"{projectKey}\" AND labels = \"{label}\" ORDER BY created DESC");
        var path = c.Deployment == JiraDeployment.Cloud ? "/rest/api/2/search/jql" : "/rest/api/2/search";
        var found = await SendAsync<JiraSearch>(c, HttpMethod.Get, $"{path}?jql={jql}&maxResults=5&fields=summary,status,resolution,updated", null, ct);
        return found.Issues ?? [];
    }

    public Task<JiraCreated> CreateAsync(JiraCredentials c, string projectKey, string issueType, string summary, string description,
        IReadOnlyList<string> labels, CancellationToken ct) =>
        SendAsync<JiraCreated>(c, HttpMethod.Post, "/rest/api/2/issue", new
        {
            fields = new
            {
                project = new { key = projectKey },
                issuetype = new { name = issueType },
                summary,
                description,
                labels,
            },
        }, ct);

    /// <summary>Jira writes times as 2026-12-16T10:00:00.000+0100; .NET wants a colon in the offset.</summary>
    public static DateTimeOffset? Time(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var text = Offset().Replace(value, "$1:$2");
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToUniversalTime() : null;
    }

    [GeneratedRegex(@"([+-][0-9]{2})([0-9]{2})$")]
    private static partial Regex Offset();

    public static JiraStatusCategory Category(string? key) => key switch
    {
        "new" => JiraStatusCategory.ToDo,
        "indeterminate" => JiraStatusCategory.InProgress,
        "done" => JiraStatusCategory.Done,
        _ => JiraStatusCategory.Unknown,
    };

    private async Task<T> SendAsync<T>(JiraCredentials c, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var client = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
        using var request = new HttpRequestMessage(method, c.BaseUrl + path);
        request.Headers.Authorization = c.Deployment == JiraDeployment.Cloud
            ? new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{c.AccountEmail}:{c.Token}")))
            : new AuthenticationHeaderValue("Bearer", c.Token);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            // Jira refuses cross-site style writes without it on some setups; harmless elsewhere.
            request.Headers.Add("X-Atlassian-Token", "no-check");
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new JiraException("timeout", $"No answer within {options.TimeoutSeconds} s.");
        }
        catch (HttpRequestException ex)
        {
            throw new JiraException("unreachable", Short(ex.Message));
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                throw new JiraException("redirected", "Jira answered with a redirect, which is not followed. Check the base URL.");
            }

            var payload = await ReadLimitedAsync(response, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => new JiraException("unauthorized", "Jira did not accept the token."),
                    HttpStatusCode.Forbidden => new JiraException("forbidden", "The account behind the token may not do this in Jira."),
                    HttpStatusCode.NotFound => new JiraException("not_found", "Jira does not know this project or issue, or the account cannot see it."),
                    HttpStatusCode.TooManyRequests => new JiraException("rate_limited", "Jira asked to slow down."),
                    HttpStatusCode.BadRequest => new JiraException("rejected", Short(Messages(payload) ?? "Jira refused the request.")),
                    _ => new JiraException("server_error", $"HTTP {status.ToString(CultureInfo.InvariantCulture)}."),
                };
            }

            try
            {
                return JsonSerializer.Deserialize<T>(payload, Json) ?? throw new JsonException("empty");
            }
            catch (JsonException)
            {
                throw new JiraException("unexpected_response", "The answer is not the JSON the Jira REST API v2 returns.");
            }
        }
    }

    /// <summary>Jira's own explanation of a 400 (errorMessages and field errors), without echoing anything else.</summary>
    private static string? Messages(byte[] payload)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var parts = new List<string>();
            if (doc.RootElement.TryGetProperty("errorMessages", out var messages) && messages.ValueKind == JsonValueKind.Array)
            {
                parts.AddRange(messages.EnumerateArray().Where(m => m.ValueKind == JsonValueKind.String).Select(m => m.GetString()!));
            }

            if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
            {
                parts.AddRange(errors.EnumerateObject().Where(e => e.Value.ValueKind == JsonValueKind.String).Select(e => $"{e.Name}: {e.Value.GetString()}"));
            }

            return parts.Count > 0 ? string.Join(" ", parts) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > options.MaxResponseBytes)
        {
            throw new JiraException("too_large", $"The answer is larger than {options.MaxResponseBytes} bytes.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > options.MaxResponseBytes)
            {
                throw new JiraException("too_large", $"The answer is larger than {options.MaxResponseBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string Short(string s) => s.Length <= 300 ? s : s[..300];
}
