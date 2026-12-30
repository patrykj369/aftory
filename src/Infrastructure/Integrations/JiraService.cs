// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.Integrations;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Integrations;

public sealed record JiraConnectInput(string? BaseUrl, string? Deployment, string? AccountEmail, string? Token, string? ProjectKey, string? IssueType,
    int? SyncIntervalMinutes);

public sealed record JiraLinkView(JiraLink Link, string BrowseUrl, CampaignTaskStatus TaskStatus)
{
    /// <summary>Jira calls the work done while the task in Aftory is still open: worth a look, never closed by itself.</summary>
    public bool JiraDoneTaskOpen => Link.StatusCategory == JiraStatusCategory.Done && !CampaignTask.IsFinal(TaskStatus);
}

/// <summary>
/// The Jira adapter (FR-066, PSCP-063, docs/61). A campaign task can be linked to an existing Jira issue or have one
/// created on a person's request; Aftory then reads the issue's status back on a schedule. That status is shown next to
/// the task and kept in a history, and changes nothing else: a closed ticket does not close a task, a campaign, a
/// finding or a vulnerability (FR-066), because only evidence decides what is fixed.
/// </summary>
public sealed class JiraService(AftoryDbContext db, JiraClient client, JiraOptions options, WebhookOptions links, IDataProtectionProvider protection,
    JobScheduler jobs, AuditLog audit, IClock clock)
{
    public const string JobType = "jira.sync";

    private const string Purpose = "Aftory.Jira.Token.v1";

    /// <summary>Failures of the server or the token: a run stops at the first one, because every other issue would fail the same way.</summary>
    private static readonly string[] ConnectionFailures = ["timeout", "unreachable", "redirected", "unauthorized", "server_error", "rate_limited",
        "unexpected_response", "too_large", "token_unreadable"];

    private Guid Tenant => db.CurrentTenantId;

    private IDataProtector Protector => protection.CreateProtector(Purpose);

    public Task<JiraConnection?> ConnectionAsync(CancellationToken ct) => db.JiraConnections.AsNoTracking().SingleOrDefaultAsync(ct);

    /// <summary>Sets or replaces the Jira, the account and the project. Jira must accept the token and show the project before anything is stored.</summary>
    public async Task<IntegrationResult<JiraConnection>> ConnectAsync(JiraConnectInput input, Guid? actor, CancellationToken ct)
    {
        var url = DependencyTrackOptions.Normalise(input.BaseUrl);
        if (url is null)
        {
            return new(IntegrationOutcome.Invalid, null, "baseUrl", "An absolute http(s) URL without credentials, query or fragment.");
        }

        if (!options.IsAllowed(url))
        {
            return new(IntegrationOutcome.Invalid, null, "baseUrl", "This Jira is not on the list this Aftory installation may connect to (Jira:AllowedBaseUrls).");
        }

        JiraDeployment deployment;
        switch (input.Deployment)
        {
            case "cloud":
                deployment = JiraDeployment.Cloud;
                break;
            case "data_center":
                deployment = JiraDeployment.DataCenter;
                break;
            default:
                return new(IntegrationOutcome.Invalid, null, "deployment", "cloud or data_center.");
        }

        var email = input.AccountEmail?.Trim();
        if (deployment == JiraDeployment.Cloud && (email is null || email.Length is < 3 or > 254 || !email.Contains('@', StringComparison.Ordinal)))
        {
            return new(IntegrationOutcome.Invalid, null, "accountEmail", "Jira Cloud signs in with the e-mail of the Atlassian account the API token belongs to.");
        }

        if (deployment == JiraDeployment.DataCenter && !string.IsNullOrEmpty(email))
        {
            return new(IntegrationOutcome.Invalid, null, "accountEmail", "Jira Data Center signs in with a personal access token alone; leave the e-mail empty.");
        }

        var token = input.Token?.Trim() ?? "";
        if (token.Length is < 8 or > 500)
        {
            return new(IntegrationOutcome.Invalid, null, "token", "An API token (Cloud) or personal access token (Data Center), 8–500 characters.");
        }

        var projectKey = input.ProjectKey?.Trim() ?? "";
        if (!JiraClient.ProjectKey().IsMatch(projectKey))
        {
            return new(IntegrationOutcome.Invalid, null, "projectKey", "A Jira project key, for example SEC.");
        }

        var issueType = string.IsNullOrWhiteSpace(input.IssueType) ? "Task" : input.IssueType.Trim();
        if (issueType.Length > 100)
        {
            return new(IntegrationOutcome.Invalid, null, "issueType", "At most 100 characters.");
        }

        if (input.SyncIntervalMinutes is < 15 or > 1440)
        {
            return new(IntegrationOutcome.Invalid, null, "syncIntervalMinutes", "Between 15 minutes and 24 hours.");
        }

        var credentials = new JiraCredentials(url, deployment, deployment == JiraDeployment.Cloud ? email : null, token);
        JiraServerInfo info;
        JiraUser me;
        try
        {
            info = await client.ServerInfoAsync(credentials, ct);
            // serverInfo answers without signing in on many sites; myself proves the token, the project its permission.
            me = await client.MyselfAsync(credentials, ct);
            var project = await client.ProjectAsync(credentials, projectKey, ct);
            var types = project.IssueTypes ?? [];
            if (!types.Any(t => t.Subtask != true && string.Equals(t.Name, issueType, StringComparison.OrdinalIgnoreCase)))
            {
                var offered = string.Join(", ", types.Where(t => t.Subtask != true && t.Name is not null).Select(t => t.Name).Take(10));
                return new(IntegrationOutcome.Invalid, null, "issueType", $"Project {projectKey} has no issue type \"{issueType}\". It offers: {offered}.");
            }

            issueType = types.First(t => string.Equals(t.Name, issueType, StringComparison.OrdinalIgnoreCase)).Name!;
        }
        catch (JiraException ex)
        {
            audit.Add("jira.connect_failed", Tenant, AuditOutcome.Failed, "jira_connection", null, new { baseUrl = url, ex.Code });
            await db.SaveChangesAsync(ct);
            return new(IntegrationOutcome.Unavailable, null, Detail: ex.Message, Code: ex.Code);
        }

        var now = clock.UtcNow;
        var connection = await db.JiraConnections.SingleOrDefaultAsync(ct);
        if (connection is null)
        {
            connection = new JiraConnection
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                BaseUrl = url,
                TokenProtected = Protector.Protect(token),
                TokenHint = token[^4..],
                ProjectKey = projectKey,
                IssueType = issueType,
                CreatedAt = now,
                CreatedBy = actor,
            };
            db.JiraConnections.Add(connection);
        }
        else
        {
            connection.BaseUrl = url;
            connection.TokenProtected = Protector.Protect(token);
            connection.TokenHint = token[^4..];
            connection.ProjectKey = projectKey;
            connection.IssueType = issueType;
        }

        connection.Deployment = deployment;
        connection.AccountEmail = credentials.AccountEmail;
        connection.Enabled = true;
        connection.SyncIntervalMinutes = input.SyncIntervalMinutes ?? connection.SyncIntervalMinutes;
        connection.ServerVersion = Cut(info.Version, 50);
        connection.AccountName = Cut(me.DisplayName, 200);
        connection.LastCheckedAt = now;
        connection.LastError = null;
        connection.ConsecutiveFailures = 0;
        connection.RetryAt = null;
        connection.UpdatedAt = now;
        connection.UpdatedBy = actor;
        audit.Add("jira.connected", Tenant, objectType: "jira_connection", objectId: connection.Id.ToString(),
            details: new { baseUrl = url, deployment = input.Deployment, projectKey, issueType, info.Version, tokenHint = connection.TokenHint });
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, connection);
    }

    public async Task<IntegrationResult<JiraConnection>> UpdateAsync(bool? enabled, int? intervalMinutes, Guid? actor, CancellationToken ct)
    {
        var connection = await db.JiraConnections.SingleOrDefaultAsync(ct);
        if (connection is null)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        if (intervalMinutes is < 15 or > 1440)
        {
            return new(IntegrationOutcome.Invalid, null, "syncIntervalMinutes", "Between 15 minutes and 24 hours.");
        }

        connection.Enabled = enabled ?? connection.Enabled;
        connection.SyncIntervalMinutes = intervalMinutes ?? connection.SyncIntervalMinutes;
        connection.UpdatedAt = clock.UtcNow;
        connection.UpdatedBy = actor;
        audit.Add("jira.updated", Tenant, objectType: "jira_connection", objectId: connection.Id.ToString(),
            details: new { connection.Enabled, connection.SyncIntervalMinutes });
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, connection);
    }

    public async Task<IReadOnlyList<JiraLinkView>> LinksAsync(Guid campaignId, CancellationToken ct)
    {
        var connection = await ConnectionAsync(ct);
        var rows = await db.JiraLinks.AsNoTracking().Where(l => l.CampaignId == campaignId && l.UnlinkedAt == null)
            .Join(db.CampaignTasks.AsNoTracking(), l => l.TaskId, t => t.Id, (l, t) => new { Link = l, t.Status })
            .OrderBy(x => x.Link.LinkedAt).ToListAsync(ct);
        return [.. rows.Select(r => View(r.Link, r.Status, connection))];
    }

    public async Task<JiraLinkView?> LinkAsync(Guid linkId, CancellationToken ct)
    {
        var row = await db.JiraLinks.AsNoTracking().Where(l => l.Id == linkId)
            .Join(db.CampaignTasks.AsNoTracking(), l => l.TaskId, t => t.Id, (l, t) => new { Link = l, t.Status }).SingleOrDefaultAsync(ct);
        return row is null ? null : View(row.Link, row.Status, await ConnectionAsync(ct));
    }

    public async Task<IReadOnlyList<JiraIssueObservation>> HistoryAsync(Guid linkId, CancellationToken ct) =>
        await db.JiraIssueObservations.AsNoTracking().Where(o => o.LinkId == linkId).OrderByDescending(o => o.ObservedAt).Take(200).ToListAsync(ct);

    /// <summary>Links an existing issue: Jira must show it to the token's account. Its status is read right away.</summary>
    public async Task<IntegrationResult<JiraLinkView>> LinkExistingAsync(Guid taskId, string? issueKey, Guid? actor, CancellationToken ct)
    {
        var key = issueKey?.Trim().ToUpperInvariant() ?? "";
        if (!JiraClient.IssueKey().IsMatch(key))
        {
            return new(IntegrationOutcome.Invalid, null, "issueKey", "A Jira issue key, for example SEC-42.");
        }

        var (task, connection, refusal) = await PrepareAsync(taskId, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        JiraIssue issue;
        try
        {
            issue = await client.IssueAsync(Credentials(connection!), key, ct);
        }
        catch (JiraException ex)
        {
            return new(IntegrationOutcome.Unavailable, null, Detail: ex.Message, Code: ex.Code);
        }

        return await StoreAsync(task!, connection!, issue, createdInJira: false, actor, "jira.issue_linked", ct);
    }

    /// <summary>
    /// Creates an issue in the connection's project for the task. The issue carries a label with the task id, so a retry
    /// after a lost answer finds the issue it made instead of making a second one.
    /// </summary>
    public async Task<IntegrationResult<JiraLinkView>> CreateIssueAsync(Guid taskId, Guid? actor, CancellationToken ct)
    {
        var (task, connection, refusal) = await PrepareAsync(taskId, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        var campaign = await db.Campaigns.AsNoTracking().SingleAsync(c => c.Id == task!.CampaignId, ct);
        var subject = (await db.SubjectNamesAsync([campaign], ct))[campaign.Subject];
        var product = await db.Products.AsNoTracking().Where(p => p.Id == campaign.ProductId).Select(p => p.Name).SingleAsync(ct);
        var installation = task!.InstallationId is { } installationId
            ? await db.Installations.AsNoTracking().Where(i => i.Id == installationId).Select(i => i.ExternalId).SingleAsync(ct)
            : null;
        var label = Label(task.Id);
        var credentials = Credentials(connection!);
        JiraIssue issue;
        try
        {
            var earlier = await client.ByLabelAsync(credentials, connection!.ProjectKey, label, ct);
            if (earlier.FirstOrDefault() is { } found)
            {
                issue = found;
            }
            else
            {
                var created = await client.CreateAsync(credentials, connection.ProjectKey, connection.IssueType,
                    Cut($"{subject.Identifier}: {task.Title}", 255)!, Description(task, subject, product, installation), ["aftory", label], ct);
                if (created.Id is null || created.Key is null)
                {
                    throw new JiraException("unexpected_response", "Jira created the issue but did not say which.");
                }

                // The status of a fresh issue; if Jira does not answer, the next synchronisation reads it.
                try
                {
                    issue = await client.IssueAsync(credentials, created.Id, ct);
                }
                catch (JiraException)
                {
                    issue = new JiraIssue(created.Id, created.Key, null);
                }
            }
        }
        catch (JiraException ex)
        {
            audit.Add("jira.issue_create_failed", Tenant, AuditOutcome.Failed, "campaign_task", task.Id.ToString(), new { ex.Code });
            await db.SaveChangesAsync(ct);
            return new(IntegrationOutcome.Unavailable, null, Detail: ex.Message, Code: ex.Code);
        }

        return await StoreAsync(task, connection, issue, createdInJira: true, actor, "jira.issue_created", ct);
    }

    public async Task<IntegrationResult<JiraLinkView>> UnlinkAsync(Guid linkId, string? reason, Guid? actor, CancellationToken ct)
    {
        var link = await db.JiraLinks.SingleOrDefaultAsync(l => l.Id == linkId, ct);
        if (link is null)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        var text = reason?.Trim() ?? "";
        if (text.Length is < 1 or > 500)
        {
            return new(IntegrationOutcome.Invalid, null, "reason", "Why the issue no longer tracks this task, 1–500 characters.");
        }

        if (!link.Active)
        {
            return new(IntegrationOutcome.Conflict, null, Detail: "The issue is already unlinked.");
        }

        link.UnlinkedAt = clock.UtcNow;
        link.UnlinkedBy = actor;
        link.UnlinkReason = text;
        audit.Add("jira.issue_unlinked", Tenant, objectType: "jira_link", objectId: link.Id.ToString(), details: new { link.TaskId, link.IssueKey, reason = text });
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, (await LinkAsync(link.Id, ct))!);
    }

    public async Task<IntegrationResult<Job>> RequestSyncAsync(CancellationToken ct)
    {
        if (await ConnectionAsync(ct) is not { } connection)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        if (!connection.Enabled)
        {
            return new(IntegrationOutcome.Conflict, null, Detail: "The Jira connection is paused.");
        }

        // Repeated clicks before the run starts are one run; a click after a finished run is a new one.
        var job = await EnqueueAsync(connection.Id, Key(connection.Id, connection.LastSyncAt), ct);
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, job);
    }

    internal Task<Job> EnqueueAsync(Guid connectionId, string key, CancellationToken ct) =>
        jobs.EnqueueAsync(Tenant, JobType, new { connectionId }, key, ct: ct);

    internal static string Key(Guid connectionId, DateTimeOffset? lastSyncAt) =>
        $"jira:{connectionId:N}:after:{lastSyncAt?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "never"}";

    /// <summary>
    /// Reads the status of every live link, least recently read first. A change of status, resolution or error is added
    /// to the history. Nothing outside the links changes.
    /// </summary>
    public async Task<(int Read, string? Error)> SyncAsync(Guid connectionId, CancellationToken ct)
    {
        var connection = await db.JiraConnections.SingleOrDefaultAsync(c => c.Id == connectionId, ct);
        if (connection is null || !connection.Enabled)
        {
            return (0, null);
        }

        var links = await db.JiraLinks.Where(l => l.ConnectionId == connectionId && l.UnlinkedAt == null)
            .OrderBy(l => l.LastSyncAt.HasValue).ThenBy(l => l.LastSyncAt).Take(options.MaxIssuesPerSync).ToListAsync(ct);
        var read = 0;
        string? failure = null;
        JiraCredentials? credentials = null;
        try
        {
            credentials = Credentials(connection);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            failure = "token_unreadable";
        }

        foreach (var link in credentials is null ? [] : links)
        {
            try
            {
                var issue = await client.IssueAsync(credentials!, link.IssueId, ct);
                Observe(link, issue, null);
                read++;
            }
            catch (JiraException ex) when (!ConnectionFailures.Contains(ex.Code))
            {
                // This issue only: deleted, moved out of the account's sight, or a permission taken away.
                Observe(link, null, ex.Code);
            }
            catch (JiraException ex)
            {
                failure = ex.Code;
                break;
            }
        }

        var now = clock.UtcNow;
        connection.LastSyncAt = now;
        if (failure is null)
        {
            connection.LastError = null;
            connection.ConsecutiveFailures = 0;
            connection.RetryAt = null;
        }
        else
        {
            connection.LastError = failure;
            connection.ConsecutiveFailures++;
            connection.RetryAt = SyncFailures.IsTemporary(failure) || failure == "rate_limited"
                ? now + SyncFailures.RetryDelay(connection.ConsecutiveFailures, connection.SyncIntervalMinutes)
                : null;
        }

        audit.Add(failure is null ? "jira.synced" : "jira.sync_failed", Tenant, failure is null ? AuditOutcome.Succeeded : AuditOutcome.Failed, "jira_connection",
            connection.Id.ToString(), new { read, links = links.Count, error = failure });
        await db.SaveChangesAsync(ct);
        return (read, failure);
    }

    private async Task<(CampaignTask? Task, JiraConnection? Connection, IntegrationResult<JiraLinkView>? Refusal)> PrepareAsync(Guid taskId, CancellationToken ct)
    {
        var task = await db.CampaignTasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == taskId, ct);
        if (task is null)
        {
            return (null, null, new(IntegrationOutcome.NotFound, null));
        }

        var connection = await ConnectionAsync(ct);
        if (connection is null || !connection.Enabled)
        {
            return (null, null, new(IntegrationOutcome.Conflict, null, Detail: "Jira is not connected or the connection is paused (Integrations → Jira)."));
        }

        if (await db.JiraLinks.AnyAsync(l => l.TaskId == taskId && l.UnlinkedAt == null, ct))
        {
            return (null, null, new(IntegrationOutcome.Conflict, null, Detail: "The task is already linked to a Jira issue; unlink it first."));
        }

        return (task, connection, null);
    }

    private async Task<IntegrationResult<JiraLinkView>> StoreAsync(CampaignTask task, JiraConnection connection, JiraIssue issue, bool createdInJira,
        Guid? actor, string auditAction, CancellationToken ct)
    {
        if (issue.Id is not { Length: > 0 and <= 32 } issueId || issue.Key is not { } issueKey || !JiraClient.IssueKey().IsMatch(issueKey))
        {
            return new(IntegrationOutcome.Unavailable, null, Detail: "Jira's answer did not name the issue.", Code: "unexpected_response");
        }

        if (await db.JiraLinks.AnyAsync(l => l.IssueId == issueId && l.UnlinkedAt == null, ct))
        {
            return new(IntegrationOutcome.Conflict, null, Detail: $"{issueKey} already tracks another task; one issue tracks one task.");
        }

        var link = new JiraLink
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ConnectionId = connection.Id,
            CampaignId = task.CampaignId,
            TaskId = task.Id,
            IssueKey = issueKey,
            IssueId = issueId,
            CreatedInJira = createdInJira,
            LinkedAt = clock.UtcNow,
            LinkedBy = actor,
        };
        db.JiraLinks.Add(link);
        Observe(link, issue.Fields is null ? null : issue, null);
        audit.Add(auditAction, Tenant, objectType: "jira_link", objectId: link.Id.ToString(), details: new { link.TaskId, issueKey });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two people linked at once: the unique live-link indexes kept one.
            return new(IntegrationOutcome.Conflict, null, Detail: "The task or the issue was linked meanwhile.");
        }

        return new(IntegrationOutcome.Ok, View(link, task.Status, connection));
    }

    /// <summary>Takes what Jira said into the link; a change (or an error) also goes into the history.</summary>
    private void Observe(JiraLink link, JiraIssue? issue, string? error)
    {
        var now = clock.UtcNow;
        var status = issue?.Fields?.Status;
        var name = error is null ? Cut(status?.Name, 100) : link.StatusName;
        var category = error is null ? JiraClient.Category(status?.StatusCategory?.Key) : link.StatusCategory;
        var resolution = error is null ? Cut(issue?.Fields?.Resolution?.Name, 100) : link.Resolution;
        var updated = error is null ? JiraClient.Time(issue?.Fields?.Updated) : link.IssueUpdatedAt;
        var changed = link.LastSyncAt is null || name != link.StatusName || category != link.StatusCategory || resolution != link.Resolution
            || error != link.LastError;
        if (error is null && issue?.Key is { } key && JiraClient.IssueKey().IsMatch(key))
        {
            // An issue moved to another project keeps its id and gets a new key.
            link.IssueKey = key;
        }

        if (issue is not null || error is not null)
        {
            link.StatusName = name;
            link.StatusCategory = category;
            link.Resolution = resolution;
            link.IssueUpdatedAt = updated;
            link.LastSyncAt = now;
            link.LastError = error;
        }

        if (changed && (issue is not null || error is not null))
        {
            db.JiraIssueObservations.Add(new JiraIssueObservation
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                LinkId = link.Id,
                ObservedAt = now,
                StatusName = name,
                StatusCategory = category,
                Resolution = resolution,
                IssueUpdatedAt = updated,
                Error = error,
            });
        }
    }

    private JiraCredentials Credentials(JiraConnection c) => new(c.BaseUrl, c.Deployment, c.AccountEmail, Protector.Unprotect(c.TokenProtected));

    private static JiraLinkView View(JiraLink link, CampaignTaskStatus taskStatus, JiraConnection? connection) =>
        new(link, $"{Browsable(connection?.BaseUrl)}/browse/{Uri.EscapeDataString(link.IssueKey)}", taskStatus);

    /// <summary>The stored base URL carries its port; a link for people leaves out the default one.</summary>
    internal static string Browsable(string? baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath.TrimEnd('/')}" : baseUrl ?? "";

    public static string Label(Guid taskId) => $"aftory-task-{taskId:N}";

    /// <summary>What the person in Jira needs to start the work, and the way back; plain text (REST v2), no customer contacts.</summary>
    private string Description(CampaignTask task, CampaignSubject subject, string product, string? installation)
    {
        var lines = new List<string>
        {
            $"Created from an Aftory campaign task ({task.Type.ToString().ToLowerInvariant()}).",
            "",
            subject.Kind == SubjectKind.Vulnerability ? $"Vulnerability: {subject.Identifier}" : $"Known issue: {subject.Identifier}, {subject.Title}",
            $"Product: {product}",
        };
        if (installation is not null)
        {
            lines.Add($"Installation: {installation}");
        }

        if (task.DueAt is { } due)
        {
            lines.Add($"Due in Aftory: {due.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (links.Link($"/campaigns/{task.CampaignId}") is { } url)
        {
            lines.Add($"In Aftory: {url}");
        }

        lines.Add("");
        lines.Add("Closing this issue does not close the task or mark anything as fixed in Aftory: only evidence from the installations does.");
        return string.Join("\n", lines);
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}

public sealed class JiraSyncHandler(JiraService service) : IJobHandler
{
    private sealed record Payload(Guid ConnectionId);

    public string Type => JiraService.JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var payload = System.Text.Json.JsonSerializer.Deserialize<Payload>(job.Payload, System.Text.Json.JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Empty payload.");
        await service.SyncAsync(payload.ConnectionId, ct);
    }
}

/// <summary>Queues a status read for every enabled connection whose interval passed (or whose retry is due), organisation by organisation.</summary>
public sealed class JiraScheduler(IServiceScopeFactory scopes, IClock clock)
{
    public async Task<int> EnqueueDueAsync(CancellationToken ct)
    {
        List<(Guid Tenant, Guid Connection, string Key)> due;
        var now = clock.UtcNow;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var rows = await db.JiraConnections.IgnoreQueryFilters().Where(c => c.Enabled)
                .Where(c => db.JiraLinks.IgnoreQueryFilters().Any(l => l.ConnectionId == c.Id && l.UnlinkedAt == null))
                .Select(c => new { c.TenantId, c.Id, c.LastSyncAt, c.RetryAt, c.SyncIntervalMinutes }).ToListAsync(ct);
            due = [.. rows.Where(r => r.LastSyncAt is null || r.LastSyncAt.Value.AddMinutes(r.SyncIntervalMinutes) <= now || r.RetryAt <= now)
                .Select(r => (r.TenantId, r.Id, JiraService.Key(r.Id, r.LastSyncAt)))];
        }

        foreach (var group in due.GroupBy(d => d.Tenant))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(group.Key);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "scheduler:jira", null);
            var service = scope.ServiceProvider.GetRequiredService<JiraService>();
            foreach (var (_, connection, key) in group)
            {
                await service.EnqueueAsync(connection, key, ct);
            }

            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().SaveChangesAsync(ct);
        }

        return due.Count;
    }
}
