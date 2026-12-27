// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Alerts;
using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Alerts;

public sealed record FlowInput(string? Name, bool? Enabled, IReadOnlyList<string>? Triggers, string? MinPriority, IReadOnlyList<Guid>? ProductIds,
    IReadOnlyList<Guid>? TeamIds, bool? OnlyKev, IReadOnlyList<FlowAction>? Actions);

/// <summary><c>Runs</c>: in the last 30 days.</summary>
public sealed record FlowView(AlertFlow Flow, int Runs, DateTimeOffset? LastRunAt);

public sealed record FlowRunView(FlowRun Run, string VulnerabilityId, string ProductName);

/// <summary>The organisation's flows and what they did (PSCP-150, docs/103).</summary>
public sealed class FlowService(AftoryDbContext db, ITenantScope scope, AuditLog audit, IClock clock)
{
    public const int MaxFlows = 50;
    public const int MaxActions = 5;
    private static readonly TimeSpan Window = TimeSpan.FromDays(30);

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Flows used outside a tenant scope.");

    public async Task<List<FlowView>> ListAsync(CancellationToken ct)
    {
        var since = clock.UtcNow - Window;
        var flows = await db.AlertFlows.AsNoTracking().OrderBy(f => f.Name).ToListAsync(ct);
        var runs = await db.FlowRuns.AsNoTracking().GroupBy(r => r.FlowId)
            .Select(g => new { g.Key, Count = g.Count(r => r.At >= since), Last = g.Max(r => r.At) }).ToDictionaryAsync(g => g.Key, ct);
        return flows.ConvertAll(f => runs.TryGetValue(f.Id, out var r) ? new FlowView(f, r.Count, r.Last) : new FlowView(f, 0, null));
    }

    public async Task<List<FlowRunView>?> RunsAsync(Guid id, CancellationToken ct) => !await db.AlertFlows.AnyAsync(f => f.Id == id, ct)
        ? null
        : [.. (await (from r in db.FlowRuns.AsNoTracking().Where(r => r.FlowId == id).OrderByDescending(r => r.At).Take(50)
                      join a in db.SecurityAlerts.AsNoTracking() on r.AlertId equals a.Id
                      join p in db.Products.AsNoTracking() on a.ProductId equals p.Id
                      select new { r, a.VulnerabilityId, p.Name }).ToListAsync(ct)).OrderByDescending(x => x.r.At).Select(x => new FlowRunView(x.r, x.VulnerabilityId, x.Name))];

    /// <summary>How often a flow like this would have run in the last 30 days, before anybody switches it on.</summary>
    public async Task<AlertResult<int>> PreviewAsync(FlowInput input, CancellationToken ct)
    {
        var flow = new AlertFlow { Name = "" };
        // The name and the actions may still be missing while a person fills in the form.
        if (await ApplyAsync(flow, input with { Name = "x", Actions = [new(FlowActionKind.ProposeNotice)] }, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, 0, error.Field, error.Detail);
        }

        var since = clock.UtcNow - Window;
        var events = await (from e in db.SecurityAlertEvents.AsNoTracking()
                            where e.At >= since && flow.Triggers.Contains(e.Kind)
                            join a in db.SecurityAlerts.AsNoTracking() on e.AlertId equals a.Id
                            select new { e.Kind, e.Priority, e.Reasons, a.ProductId, e.TeamId }).ToListAsync(ct);
        return new(AlertOutcome.Ok, events.Count(e => FlowRules.Matches(flow, e.Kind, e.Priority, e.Reasons.Contains("kev"), e.ProductId, e.TeamId)));
    }

    public async Task<AlertResult<AlertFlow>> CreateAsync(FlowInput input, Guid actor, CancellationToken ct)
    {
        if (await db.AlertFlows.CountAsync(ct) >= MaxFlows)
        {
            return new(AlertOutcome.Invalid, null, "name", $"At most {MaxFlows} flows per organisation.");
        }

        var now = clock.UtcNow;
        var flow = new AlertFlow { Id = Guid.CreateVersion7(), TenantId = Tenant, Name = "", CreatedAt = now, CreatedBy = actor, UpdatedAt = now, UpdatedBy = actor };
        if (await ApplyAsync(flow, input, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, null, error.Field, error.Detail);
        }

        db.AlertFlows.Add(flow);
        audit.Add("alert_flow.created", Tenant, objectType: "alert_flow", objectId: flow.Id.ToString(), details: Summary(flow));
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, flow);
    }

    public async Task<AlertResult<AlertFlow>> UpdateAsync(Guid id, FlowInput input, int? expectedRevision, Guid actor, CancellationToken ct)
    {
        if (await db.AlertFlows.SingleOrDefaultAsync(f => f.Id == id, ct) is not { } flow)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (expectedRevision is { } expected && expected != flow.Revision)
        {
            return new(AlertOutcome.Conflict, flow, null, $"The flow changed meanwhile: revision {flow.Revision} is current.");
        }

        if (await ApplyAsync(flow, input, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, null, error.Field, error.Detail);
        }

        flow.Revision++;
        flow.UpdatedAt = clock.UtcNow;
        flow.UpdatedBy = actor;
        audit.Add("alert_flow.changed", Tenant, objectType: "alert_flow", objectId: id.ToString(), details: Summary(flow));
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, flow);
    }

    public async Task<bool> RemoveAsync(Guid id, CancellationToken ct)
    {
        if (await db.AlertFlows.SingleOrDefaultAsync(f => f.Id == id, ct) is not { } flow)
        {
            return false;
        }

        db.AlertFlows.Remove(flow);
        audit.Add("alert_flow.removed", Tenant, objectType: "alert_flow", objectId: id.ToString(), details: new { flow.Name });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static object Summary(AlertFlow f) => new { f.Name, f.Enabled, f.Triggers, actions = f.Actions.Select(a => a.Kind.ToString()), f.Revision };

    /// <summary>Puts the given fields on the flow, or says which one is wrong. A missing field keeps its value.</summary>
    private async Task<(string Field, string Detail)?> ApplyAsync(AlertFlow flow, FlowInput input, CancellationToken ct)
    {
        flow.Name = input.Name?.Trim() ?? flow.Name;
        if (flow.Name.Length is 0 or > 100)
        {
            return ("name", "1 to 100 characters.");
        }

        flow.Enabled = input.Enabled ?? flow.Enabled;
        flow.OnlyKev = input.OnlyKev ?? flow.OnlyKev;
        flow.Triggers = input.Triggers is { } triggers ? [.. triggers.Distinct()] : flow.Triggers;
        if (flow.Triggers.Length == 0 || flow.Triggers.Except(FlowRules.Triggers).Any())
        {
            return ("triggers", $"At least one of: {string.Join(", ", FlowRules.Triggers)}.");
        }

        if (input.MinPriority is not null)
        {
            if (AlertWire.ParsePriority(input.MinPriority) is not { } priority)
            {
                return ("minPriority", "immediate, high or normal.");
            }

            flow.MinPriority = priority;
        }

        if (input.ProductIds is { } products)
        {
            flow.ProductIds = [.. products.Distinct()];
            if (await db.Products.CountAsync(p => flow.ProductIds.Contains(p.Id), ct) != flow.ProductIds.Length)
            {
                return ("productIds", "Products of this organisation.");
            }
        }

        if (input.TeamIds is { } teams)
        {
            flow.TeamIds = [.. teams.Distinct()];
            if (!await TeamsExistAsync(flow.TeamIds, ct))
            {
                return ("teamIds", "Teams of this organisation.");
            }
        }

        if (input.Actions is { } actions)
        {
            if (actions.Count is 0 or > MaxActions || actions.Count(a => a.Kind == FlowActionKind.HandOver) > 1 || actions.Count(a => a.Kind == FlowActionKind.ProposeNotice) > 1)
            {
                return ("actions", $"1 to {MaxActions} actions, of them at most one handover and one draft notice.");
            }

            foreach (var action in actions)
            {
                if (await WrongAsync(action, ct) is { } wrong)
                {
                    return ("actions", wrong);
                }
            }

            flow.Actions = [.. actions];
        }

        return flow.Actions.Count == 0 ? ("actions", "At least one action.") : null;
    }

    private async Task<string?> WrongAsync(FlowAction action, CancellationToken ct)
    {
        switch (action.Kind)
        {
            case FlowActionKind.Notify:
                if (action.To is not { } to || (to.Roles.Length == 0 && to.UserIds.Length == 0 && to.TeamIds.Length == 0 && !to.ResponsibleTeam))
                {
                    return "notify: roles, people or teams to tell.";
                }

                return to.Roles.Length > 0 && !Roles.TryParse(to.Roles, out _) ? "notify: roles are administrator, security-manager, operator and viewer."
                    : await db.Memberships.CountAsync(m => to.UserIds.Contains(m.UserId) && m.Status == MembershipStatus.Active, ct) != to.UserIds.Length ? "notify: members of this organisation."
                    : !await TeamsExistAsync(to.TeamIds, ct) ? "notify: teams of this organisation." : null;
            case FlowActionKind.HandOver:
                return action.TeamId is { } team && await TeamsExistAsync([team], ct) ? null : "hand_over: a team of this organisation.";
            case FlowActionKind.Webhook:
                return action.WebhookId is { } hook && await db.WebhookEndpoints.AnyAsync(w => w.Id == hook, ct) ? null : "webhook: a webhook of this organisation.";
            default:
                return null;
        }
    }

    private async Task<bool> TeamsExistAsync(Guid[] ids, CancellationToken ct) => await db.Teams.CountAsync(t => ids.Contains(t.Id), ct) == ids.Length;
}

/// <summary>
/// Job <c>flows.run</c>: every enabled flow that waits for one event of an alert. The run and what its actions did are one
/// transaction, and the event makes the run unique, so a retry or a second worker repeats nothing.
/// </summary>
public sealed class FlowRunHandler(AftoryDbContext db, AlertRouter router, AlertHandOver handOver, WebhookNotifier webhooks, JobScheduler jobs, IClock clock) : IJobHandler
{
    public const string JobType = "flows.run";

    public string Type => JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var flows = await db.AlertFlows.AsNoTracking().Where(f => f.Enabled).OrderBy(f => f.CreatedAt).ToListAsync(ct);
        if (flows.Count == 0)
        {
            return;
        }

        var eventId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("eventId").GetGuid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"alerts:" + job.TenantId.ToString("N")}, 0))", ct);
        var what = await db.SecurityAlertEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Id == eventId, ct);
        if (what is null)
        {
            return;
        }

        var alert = await db.SecurityAlerts.SingleAsync(a => a.Id == what.AlertId, ct);
        var ran = await db.FlowRuns.AsNoTracking().Where(r => r.EventId == eventId).Select(r => r.FlowId).ToListAsync(ct);
        // A flow switched on or changed after the event waits for the next one.
        foreach (var flow in flows.Where(f => !ran.Contains(f.Id) && f.UpdatedAt <= what.At
                     && FlowRules.Matches(f, what.Kind, what.Priority, alert.Kev, alert.ProductId, what.TeamId)))
        {
            var results = new List<FlowResult>();
            foreach (var action in flow.Actions)
            {
                results.Add(await DoAsync(flow, action, alert, what, ct));
            }

            db.FlowRuns.Add(new FlowRun
            {
                Id = Guid.CreateVersion7(),
                TenantId = alert.TenantId,
                FlowId = flow.Id,
                FlowName = flow.Name,
                EventId = what.Id,
                AlertId = alert.Id,
                Trigger = what.Kind,
                At = clock.UtcNow,
                Results = results,
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<FlowResult> DoAsync(AlertFlow flow, FlowAction action, SecurityAlert alert, SecurityAlertEvent what, CancellationToken ct)
    {
        var now = clock.UtcNow;
        FlowResult Skipped(string reason) => new(action.Kind, FlowOutcome.Skipped, Reason: reason);
        switch (action.Kind)
        {
            case FlowActionKind.Notify:
                var audience = await AlertAudience.LoadAsync(db, now, ct);
                var people = audience.WithDeputies(audience.People(action.To!, alert.TeamId, now), alert.ProductId);
                if (people.Count == 0)
                {
                    return Skipped("nobody");
                }

                await router.RouteAsync(alert, what.Kind, AlertRouter.FlowStage(what.Id), null, ct, chosen: people);
                return new(action.Kind, FlowOutcome.Done, people.Count(p => audience.Sees(p, alert.ProductId)));

            case FlowActionKind.HandOver:
                if (alert.State == AlertState.Resolved || alert.TeamId == action.TeamId)
                {
                    return Skipped(alert.State == AlertState.Resolved ? "resolved" : "same_team");
                }

                if (!await db.Teams.AnyAsync(t => t.Id == action.TeamId, ct))
                {
                    return Skipped("team_gone");
                }

                return new(action.Kind, FlowOutcome.Done, await handOver.ApplyAsync(alert, action.TeamId!.Value, null, flow.Name, ct));

            case FlowActionKind.Webhook:
                if (await db.WebhookEndpoints.AsNoTracking().SingleOrDefaultAsync(w => w.Id == action.WebhookId && w.Enabled, ct) is not { } endpoint)
                {
                    return Skipped("webhook_off");
                }

                await webhooks.QueueToAsync(endpoint, new WebhookEvent("vulnerability.alert", now, new Dictionary<string, object?>
                {
                    ["alertId"] = alert.Id,
                    ["priority"] = AlertWire.Priority(alert.Priority),
                    ["change"] = what.Kind,
                    ["stage"] = "flow",
                    ["revision"] = alert.Revision,
                    ["releases"] = alert.Releases,
                }, $"/security-alerts/{alert.Id}"), ct);
                return new(action.Kind, FlowOutcome.Done);

            default:
                await jobs.EnqueueAsync(alert.TenantId, NoticeProposalHandler.JobType,
                    new { productId = alert.ProductId, vulnerabilityId = alert.VulnerabilityId, advisoryId = alert.AdvisoryId, priority = AlertWire.Priority(alert.Priority) },
                    $"notice:{alert.Id:N}:{alert.Revision}", null, ct);
                return new(action.Kind, FlowOutcome.Done);
        }
    }
}

/// <summary>Gives an alert to another team: one way, whether a person or a flow does it (docs/101 §4).</summary>
public sealed class AlertHandOver(AftoryDbContext db, AlertRouter router, AuditLog audit, IClock clock)
{
    /// <summary>In the caller's transaction, under the organisation's alert lock. <paramref name="actor"/> null: a flow, and the note is its name.</summary>
    /// <returns>How many people of the team heard about it.</returns>
    public async Task<int> ApplyAsync(SecurityAlert alert, Guid team, Guid? actor, string note, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var from = alert.TeamId;
        alert.TeamId = team;
        alert.OwnerId = null;
        alert.State = AlertState.New;
        alert.AcknowledgedAt = null;
        alert.AcknowledgedBy = null;
        alert.Revision++;
        alert.RevisedAt = now;
        alert.WaitingSince = now;
        AlertEvaluator.Record(db, alert, "handed_over", now, actor, note);
        audit.Add("security_alert.handed_over", alert.TenantId, objectType: "security_alert", objectId: alert.Id.ToString(),
            details: new { from, to = team, alert.Revision, flow = actor is null ? note : null });
        var audience = await AlertAudience.LoadAsync(db, now, ct);
        var people = audience.WithDeputies(audience.Of(team, TeamReach.OnCall, now), alert.ProductId);
        await router.RouteAsync(alert, "handed_over", AlertRouter.Initial, null, ct, chosen: people);
        return people.Count(p => audience.Sees(p, alert.ProductId));
    }
}
