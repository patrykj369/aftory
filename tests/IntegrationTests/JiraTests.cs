// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// The Jira adapter (FR-066, PSCP-063, docs/61) against <see cref="FakeJira"/>: connection checks, creating and linking
/// issues for campaign tasks, reading statuses back on a schedule, and the rule that a closed ticket closes nothing.
/// </summary>
public sealed class JiraTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record CampaignRef(Guid Id, string Status);
    private sealed record Detail(CampaignRef Campaign);
    private sealed record AssessmentDto(Guid Id, int Revision);
    private sealed record TaskDto(Guid Id, string Status);
    private sealed record Connection(Guid Id, string BaseUrl, string Deployment, string? AccountEmail, string? AccountName, string TokenHint, string ProjectKey,
        string IssueType, bool Enabled, string? ServerVersion, string? LastError, DateTimeOffset? LastSyncAt);
    private sealed record Status(Connection? Connection, string[] AllowedBaseUrls);
    private sealed record Link(Guid Id, Guid TaskId, string IssueKey, string BrowseUrl, bool CreatedInJira, string? StatusName, string StatusCategory,
        string? Resolution, string? LastError, string TaskStatus, bool JiraDoneTaskOpen, DateTimeOffset? UnlinkedAt);
    private sealed record LinkList(Link[] Items);
    private sealed record Observation(string? StatusName, string StatusCategory, string? Resolution, string? Error);
    private sealed record History(Link Link, Observation[] Items);
    private sealed record Problem(string? Detail, string? Code, Dictionary<string, string[]>? Errors);

    private sealed record Lab(HttpClient Admin, HttpClient Operator, HttpClient Viewer, Guid Campaign, Guid Task, Guid Installation);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private async Task<Lab> LabAsync()
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var operatorUser = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, operatorUser, Role.Operator);
        var viewerUser = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewerUser, Role.Viewer);
        var security = await factory.SessionAsync(sm);

        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var release = await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created);
        using (var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release.Id}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "Lab assessment of b101: affected.", evidenceRefs = new[] { "SEC-1" } }),
        })
        {
            put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
            var draft = await Expect<AssessmentDto>(await security.SendAsync(put));
            using var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
            approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Revision}\""));
            await Expect<AssessmentDto>(await security.SendAsync(approve));
        }

        var campaign = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = product.Id, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created)).Campaign.Id;
        var task = await Expect<TaskDto>(await admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/tasks"),
            new { type = "update", title = "Install b102", installationId = installation.Id, ownerRef = "field-team" }), HttpStatusCode.Created);
        return new Lab(admin, await factory.SessionAsync(operatorUser), await factory.SessionAsync(viewerUser), campaign, task.Id, installation.Id);
    }

    private static Task<HttpResponseMessage> ConnectAsync(Lab lab, string token, bool cloud, string issueType = "Task", string? baseUrl = null) =>
        lab.Admin.PutAsJsonAsync(U("/api/v1/integrations/jira"), new
        {
            baseUrl = baseUrl ?? FakeJira.BaseUrl,
            deployment = cloud ? "cloud" : "data_center",
            accountEmail = cloud ? "aftory-bot@vendor.test" : null,
            token,
            projectKey = "SEC",
            issueType,
        });

    private static async Task<Guid> TaskAsync(Lab lab, string title) =>
        (await Expect<TaskDto>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{lab.Campaign}/tasks"), new { type = "contact", title }),
            HttpStatusCode.Created)).Id;

    private async Task SyncAsync(Lab lab)
    {
        await Expect<JsonObject>(await lab.Operator.PostAsync(U("/api/v1/integrations/jira/sync"), null), HttpStatusCode.Accepted);
        await DrainAsync();
    }

    [Fact]
    public async Task A_connection_is_stored_only_after_Jira_accepts_the_token_and_shows_the_project_and_the_token_never_comes_back()
    {
        var lab = await LabAsync();
        var (token, _) = FakeJira.Instance.NewSite(cloud: true);
        var before = FakeJira.Instance.Requests.Count;

        var foreign = await Expect<Problem>(await ConnectAsync(lab, token, cloud: true, baseUrl: "http://169.254.169.254"), HttpStatusCode.BadRequest);
        Assert.Contains("baseUrl", foreign.Errors!.Keys);
        Assert.Equal(before, FakeJira.Instance.Requests.Count);
        var noEmail = await Expect<Problem>(await lab.Admin.PutAsJsonAsync(U("/api/v1/integrations/jira"),
            new { baseUrl = FakeJira.BaseUrl, deployment = "cloud", token, projectKey = "SEC" }), HttpStatusCode.BadRequest);
        Assert.Contains("accountEmail", noEmail.Errors!.Keys);
        var subtask = await Expect<Problem>(await ConnectAsync(lab, token, cloud: true, issueType: "Sub-task"), HttpStatusCode.BadRequest);
        Assert.Contains("Task, Bug", subtask.Errors!["issueType"][0], StringComparison.Ordinal);
        var wrongToken = await Expect<Problem>(await ConnectAsync(lab, "jira_not_a_real_token", cloud: true), HttpStatusCode.BadGateway);
        Assert.Equal("unauthorized", wrongToken.Code);
        // A Data Center token sent as Cloud credentials is refused, as Jira would.
        var (dcToken, _) = FakeJira.Instance.NewSite(cloud: false);
        Assert.Equal("unauthorized", (await Expect<Problem>(await ConnectAsync(lab, dcToken, cloud: true), HttpStatusCode.BadGateway)).Code);
        Assert.Null((await Expect<Status>(await lab.Admin.GetAsync(U("/api/v1/integrations/jira")))).Connection);

        var connected = await Expect<Connection>(await ConnectAsync(lab, token, cloud: true, issueType: "task"));
        Assert.Equal(("cloud", "SEC", "Task", token[^4..], "Aftory integration"),
            (connected.Deployment, connected.ProjectKey, connected.IssueType, connected.TokenHint, connected.AccountName));
        var shown = await lab.Operator.GetStringAsync(U("/api/v1/integrations/jira"));
        Assert.DoesNotContain(token, shown, StringComparison.Ordinal);
        Assert.Contains(FakeJira.BaseUrl, shown, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.GetAsync(U("/api/v1/integrations/jira"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ConnectAsync(lab with { Admin = lab.Operator }, token, cloud: true)).StatusCode);

        // Switching to Data Center: a personal access token as Bearer, no e-mail.
        var dc = await Expect<Connection>(await ConnectAsync(lab, dcToken, cloud: false));
        Assert.Equal(("data_center", null, "10.3.1"), (dc.Deployment, dc.AccountEmail, dc.ServerVersion));
        Assert.Contains(FakeJira.Instance.Requests, r => r.Authorization == $"Bearer {dcToken}");
    }

    [Fact]
    public async Task An_issue_created_for_a_task_is_made_once_and_a_closed_ticket_closes_nothing_in_Aftory()
    {
        var lab = await LabAsync();
        var (token, site) = FakeJira.Instance.NewSite(cloud: true);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Operator.PostAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-issue"), null)).StatusCode);
        await Expect<Connection>(await ConnectAsync(lab, token, cloud: true));

        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-issue"), null)).StatusCode);
        var link = await Expect<Link>(await lab.Operator.PostAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-issue"), null));
        Assert.True(link.CreatedInJira);
        Assert.Equal(("To Do", "to_do", "open", false), (link.StatusName, link.StatusCategory, link.TaskStatus, link.JiraDoneTaskOpen));
        Assert.Equal($"{FakeJira.BaseUrl}/browse/{link.IssueKey}", link.BrowseUrl);
        var issue = site.Issues.Values.Single();
        Assert.Equal($"{Ghsa}: Install b102", (string?)issue["fields"]!["summary"]);
        Assert.Contains(JiraService.Label(lab.Task), issue["fields"]!["labels"]!.AsArray().Select(l => (string?)l));
        var description = (string?)issue["fields"]!["description"] ?? "";
        Assert.Contains("Installation: lab-a-prod", description, StringComparison.Ordinal);
        Assert.Contains("does not close the task", description, StringComparison.Ordinal);
        Assert.DoesNotContain("Customer A", description, StringComparison.Ordinal);

        // A second click finds the link; after unlinking, a new request finds the issue it made by its label.
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Operator.PostAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-issue"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Operator.PostAsJsonAsync(U($"/api/v1/jira-links/{link.Id}/unlink"), new { reason = "" })).StatusCode);
        var unlinked = await Expect<Link>(await lab.Operator.PostAsJsonAsync(U($"/api/v1/jira-links/{link.Id}/unlink"), new { reason = "Linked by mistake." }));
        Assert.NotNull(unlinked.UnlinkedAt);
        var again = await Expect<Link>(await lab.Operator.PostAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-issue"), null));
        Assert.Equal((link.IssueKey, 1), (again.IssueKey, site.Created));

        // Done in Jira: shown next to the task, and nothing else moves.
        site.Move(again.IssueKey, "Done", "done", "Done");
        await SyncAsync(lab);
        var listed = (await Expect<LinkList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{lab.Campaign}/jira-links")))).Items.Single();
        Assert.Equal(("Done", "done", "Done", "open", true), (listed.StatusName, listed.StatusCategory, listed.Resolution, listed.TaskStatus, listed.JiraDoneTaskOpen));
        var campaign = await Expect<Detail>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{lab.Campaign}")));
        Assert.Equal("open", campaign.Campaign.Status);
        var history = await Expect<History>(await lab.Viewer.GetAsync(U($"/api/v1/jira-links/{again.Id}/history")));
        Assert.Equal(["done", "to_do"], history.Items.Select(o => o.StatusCategory));

        // Reading again without a change adds nothing to the history.
        await SyncAsync(lab);
        Assert.Equal(2, (await Expect<History>(await lab.Viewer.GetAsync(U($"/api/v1/jira-links/{again.Id}/history")))).Items.Length);
    }

    [Fact]
    public async Task An_existing_issue_is_linked_once_a_deleted_one_is_reported_and_a_refused_token_stops_the_run_without_changing_links()
    {
        var lab = await LabAsync();
        var (token, site) = FakeJira.Instance.NewSite(cloud: false);
        await Expect<Connection>(await ConnectAsync(lab, token, cloud: false));
        site.Add("OPS-7", "In Review", "indeterminate");
        site.Add("OPS-8", "Open", "new");

        var bad = await Expect<Problem>(await lab.Operator.PostAsJsonAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-link"), new { issueKey = "not a key" }),
            HttpStatusCode.BadRequest);
        Assert.Contains("issueKey", bad.Errors!.Keys);
        Assert.Equal("not_found", (await Expect<Problem>(await lab.Operator.PostAsJsonAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-link"),
            new { issueKey = "OPS-99" }), HttpStatusCode.BadGateway)).Code);
        var linked = await Expect<Link>(await lab.Operator.PostAsJsonAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-link"), new { issueKey = "ops-7" }));
        Assert.Equal(("OPS-7", false, "In Review", "in_progress"), (linked.IssueKey, linked.CreatedInJira, linked.StatusName, linked.StatusCategory));

        // One issue tracks one task.
        var second = await TaskAsync(lab, "Call the customer");
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Operator.PostAsJsonAsync(U($"/api/v1/campaign-tasks/{second}/jira-link"), new { issueKey = "OPS-7" })).StatusCode);
        var other = await Expect<Link>(await lab.Operator.PostAsJsonAsync(U($"/api/v1/campaign-tasks/{second}/jira-link"), new { issueKey = "OPS-8" }));

        // The issue is deleted in Jira: that link says so, the other is still read.
        site.Issues.TryRemove(site.Issues.Values.Single(i => (string?)i["key"] == "OPS-7")["id"]!.GetValue<string>(), out _);
        site.Move("OPS-8", "In Progress", "indeterminate");
        await SyncAsync(lab);
        var links = (await Expect<LinkList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{lab.Campaign}/jira-links")))).Items;
        Assert.Equal(("not_found", "In Review"), (links.Single(l => l.Id == linked.Id).LastError, links.Single(l => l.Id == linked.Id).StatusName));
        Assert.Equal(("In Progress", null), (links.Single(l => l.Id == other.Id).StatusName, links.Single(l => l.Id == other.Id).LastError));

        // The token is revoked in Jira: the run stops, the connection says why, links keep what was last seen.
        site.Status = HttpStatusCode.Unauthorized;
        site.Move("OPS-8", "Done", "done");
        await SyncAsync(lab);
        var connection = (await Expect<Status>(await lab.Admin.GetAsync(U("/api/v1/integrations/jira")))).Connection!;
        Assert.Equal("unauthorized", connection.LastError);
        Assert.Equal("In Progress", (await Expect<LinkList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{lab.Campaign}/jira-links"))))
            .Items.Single(l => l.Id == other.Id).StatusName);

        // Paused: nothing is read and nothing new is linked.
        await Expect<Connection>(await lab.Admin.PatchAsJsonAsync(U("/api/v1/integrations/jira"), new { enabled = false }));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Operator.PostAsync(U("/api/v1/integrations/jira/sync"), null)).StatusCode);
        var third = await TaskAsync(lab, "Verify");
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Operator.PostAsJsonAsync(U($"/api/v1/campaign-tasks/{third}/jira-link"), new { issueKey = "OPS-8" })).StatusCode);
    }

    [Fact]
    public async Task The_scheduler_reads_due_connections_only_and_history_cannot_be_rewritten()
    {
        var lab = await LabAsync();
        var (token, site) = FakeJira.Instance.NewSite(cloud: true);
        await Expect<Connection>(await ConnectAsync(lab, token, cloud: true));
        var link = await Expect<Link>(await lab.Operator.PostAsync(U($"/api/v1/campaign-tasks/{lab.Task}/jira-issue"), null));
        site.Move(link.IssueKey, "In Progress", "indeterminate");

        var scheduler = factory.Services.GetRequiredService<JiraScheduler>();
        Assert.True(await scheduler.EnqueueDueAsync(CancellationToken.None) >= 1);
        await DrainAsync();
        Assert.Equal("In Progress", (await Expect<LinkList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{lab.Campaign}/jira-links")))).Items.Single().StatusName);
        var read = FakeJira.Instance.Requests.Count(r => r.Url.AbsolutePath.EndsWith("/rest/api/2/issue/" + site.Issues.Keys.Single(), StringComparison.Ordinal));

        // Just read: not due again within the interval.
        await scheduler.EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        Assert.Equal(read, FakeJira.Instance.Requests.Count(r => r.Url.AbsolutePath.EndsWith("/rest/api/2/issue/" + site.Issues.Keys.Single(), StringComparison.Ordinal)));

        var refused = await Record.ExceptionAsync(() => factory.ExecuteAsOwnerAsync("UPDATE aftory.jira_issue_observations SET status_name = 'Done'"));
        Assert.NotNull(refused);
        Assert.NotNull(await Record.ExceptionAsync(() => factory.ExecuteAsOwnerAsync($"DELETE FROM aftory.jira_links WHERE id = '{link.Id}'")));
    }
}
