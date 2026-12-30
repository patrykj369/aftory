// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Alerts;

public enum AlertOutcome
{
    Ok = 1,
    NotFound = 2,
    Invalid = 3,
    Conflict = 4,
    Unavailable = 5,
}

public sealed record AlertResult<T>(AlertOutcome Outcome, T? Value, string? Field = null, string? Detail = null);

public sealed record AlertRuleInput(string? Name, bool? Enabled, IReadOnlyList<Guid>? ProductIds, string? MinPriority, IReadOnlyList<string>? Roles,
    IReadOnlyList<Guid>? UserIds, IReadOnlyList<string>? Channels, string? Fallback, IReadOnlyList<Guid>? TeamIds, bool? ResponsibleTeam,
    string? Reach, IReadOnlyList<EscalationStepInput>? Escalation, string? QuietFrom, string? QuietTo, string? TimeZone);

public sealed record EscalationStepInput(int? AfterMinutes, IReadOnlyList<string>? Roles, IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? TeamIds,
    bool? ResponsibleTeam, string? Reach);

public sealed record AlertView(SecurityAlert Alert, Advisory Advisory, string ProductName, string? OwnerName, string? TeamName,
    IReadOnlyList<AlertDeadline> Deadlines, CustomerStanding? Customers);

public sealed record AlertScopeRow(Guid ReleaseId, string ReleaseExternalId, string ComponentName, string? ComponentVersion, AdvisoryMatchState State, Guid MatchId)
{
    /// <summary>The assessment that counts for the release; none when nobody decided or approved one.</summary>
    public EffectiveAssessment Assessment { get; init; } = EffectiveAssessment.None;

    /// <summary>A newer revision waits for approval.</summary>
    public bool DraftWaiting { get; init; }
}

public sealed record AlertDeliveryView(AlertDelivery Delivery, string? Recipient, string? WebhookName, WebhookDeliveryStatus? WebhookStatus, string? WebhookError);

/// <summary>A step of an escalation that has not come yet: when, and whom it reaches as things stand now.</summary>
public sealed record UpcomingStep(string Rule, int Step, DateTimeOffset At, IReadOnlyList<string> People);

public sealed record AlertDetail(AlertView View, IReadOnlyList<SecurityAlertEvent> Events, IReadOnlyList<AlertDeliveryView> Deliveries, IReadOnlyList<AlertScopeRow> Scope,
    AdvisoryBrief Facts, IReadOnlyList<UpcomingStep> Upcoming, IReadOnlyDictionary<Guid, string> Teams);

public sealed record ChannelStatus(string Channel, bool Available, int Sent, int Failed, int Unavailable, int Waiting);

public sealed record AlertingStatus(IReadOnlyList<ChannelStatus> Channels, int Rules, int EnabledRules, int WebhookEndpoints, IReadOnlyDictionary<string, int> Open);

public sealed record ContactView(string Channel, string Hint, DateTimeOffset? VerifiedAt, bool CodePending, bool Available);

/// <summary>
/// Rules, alerts, a person's channels and confirmed addresses (PSCP-091, docs/69). The organisation's administrator owns
/// the routing; Administrator, Security Manager and Operator acknowledge and take alerts; a person manages only their own
/// addresses and channels.
/// </summary>
public sealed partial class AlertService(AftoryDbContext db, ITenantScope scope, AlertOptions options, AlertSender sender, AuditLog audit,
    AlertDeadlineService deadlines, AlertHandOver handOver, VulnerabilityStandings standings, IDataProtectionProvider protection, IClock clock)
{
    public const int MaxRules = 50;
    public const int MaxSteps = 5;

    /// <summary>Open alerts read to find the most urgent ones; the endpoint gives at most as many.</summary>
    private const int MaxOrdered = 500;
    private const int MaxCodeAttempts = 5;
    private const int CodeIntervalSeconds = 60;
    private static readonly string[] PersonChannels = ["in_app", "email", "sms"];

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Alerts used outside a tenant scope.");

    // ---- rules -------------------------------------------------------------------------------------------------------

    public Task<List<AlertRule>> RulesAsync(CancellationToken ct) => db.AlertRules.AsNoTracking().OrderBy(r => r.Name).ThenBy(r => r.Id).ToListAsync(ct);

    public async Task<AlertResult<AlertRule>> CreateRuleAsync(AlertRuleInput input, Guid actor, CancellationToken ct)
    {
        if (await db.AlertRules.CountAsync(ct) >= MaxRules)
        {
            return new(AlertOutcome.Invalid, null, "name", $"At most {MaxRules} rules per organisation.");
        }

        var now = clock.UtcNow;
        var rule = new AlertRule { Id = Guid.CreateVersion7(), TenantId = Tenant, Name = "", CreatedAt = now, CreatedBy = actor, UpdatedAt = now, UpdatedBy = actor };
        if (await ApplyAsync(rule, input, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, null, error.Field, error.Detail);
        }

        db.AlertRules.Add(rule);
        audit.Add("alert_rule.created", Tenant, objectType: "alert_rule", objectId: rule.Id.ToString(), details: Summary(rule));
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, rule);
    }

    public async Task<AlertResult<AlertRule>> UpdateRuleAsync(Guid id, AlertRuleInput input, int? expectedRevision, Guid actor, CancellationToken ct)
    {
        var rule = await db.AlertRules.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (expectedRevision is { } expected && expected != rule.Revision)
        {
            return new(AlertOutcome.Conflict, rule, null, $"The rule changed meanwhile: revision {rule.Revision} is current.");
        }

        if (await ApplyAsync(rule, input, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, null, error.Field, error.Detail);
        }

        rule.Revision++;
        rule.UpdatedAt = clock.UtcNow;
        rule.UpdatedBy = actor;
        audit.Add("alert_rule.changed", Tenant, objectType: "alert_rule", objectId: rule.Id.ToString(), details: Summary(rule));
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, rule);
    }

    public async Task<bool> RemoveRuleAsync(Guid id, CancellationToken ct)
    {
        var rule = await db.AlertRules.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (rule is null)
        {
            return false;
        }

        db.AlertRules.Remove(rule);
        audit.Add("alert_rule.removed", Tenant, objectType: "alert_rule", objectId: rule.Id.ToString(), details: new { rule.Name });
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static object Summary(AlertRule r) => new
    {
        r.Name,
        r.Enabled,
        products = r.ProductIds.Length,
        minPriority = AlertWire.Priority(r.MinPriority),
        r.Roles,
        users = r.UserIds.Length,
        r.Channels,
        r.Fallback,
        teams = r.TeamIds.Length,
        r.ResponsibleTeam,
        escalation = r.Escalation.Select(s => s.AfterMinutes).ToArray(),
        r.QuietFrom,
        r.QuietTo,
        r.TimeZone,
        r.Revision,
    };

    /// <summary>Applies the given fields to the rule; a missing field keeps its value (on create: the default).</summary>
    private async Task<(string Field, string Detail)?> ApplyAsync(AlertRule rule, AlertRuleInput input, CancellationToken ct)
    {
        if (input.Name is not null || rule.Name.Length == 0)
        {
            var name = input.Name?.Trim() ?? "";
            if (name.Length is 0 or > 100)
            {
                return ("name", "1 to 100 characters.");
            }

            rule.Name = name;
        }

        rule.Enabled = input.Enabled ?? rule.Enabled;
        if (input.ProductIds is { } products)
        {
            var ids = products.Distinct().ToArray();
            if (ids.Length > 200 || await db.Products.CountAsync(p => ids.Contains(p.Id), ct) != ids.Length)
            {
                return ("productIds", "Products of this organisation (none: all products).");
            }

            rule.ProductIds = ids;
        }

        if (input.MinPriority is not null)
        {
            if (AlertWire.ParsePriority(input.MinPriority) is not { } priority)
            {
                return ("minPriority", "immediate, high or normal.");
            }

            rule.MinPriority = priority;
        }

        if (input.Roles is { } roles)
        {
            if (roles.Count > 0 && !Roles.TryParse(roles, out _))
            {
                return ("roles", "Role names: administrator, security-manager, operator, viewer.");
            }

            rule.Roles = [.. roles.Distinct()];
        }

        if (input.UserIds is { } users)
        {
            if (await MembersAsync(users, ct) is not { } valid)
            {
                return ("userIds", "Members of this organisation.");
            }

            rule.UserIds = valid;
        }

        if (input.Channels is { } channels)
        {
            if (channels.Count == 0 || channels.Any(c => AlertWire.ParseChannel(c) is null))
            {
                return ("channels", "At least one of in_app, webhook, email, sms.");
            }

            rule.Channels = [.. channels.Distinct()];
        }

        if (rule.Channels.Length == 0)
        {
            return ("channels", "At least one of in_app, webhook, email, sms.");
        }

        if (input.TeamIds is { } teamIds)
        {
            if (await TeamsAsync(teamIds, ct) is not { } valid)
            {
                return ("teamIds", "Teams of this organisation.");
            }

            rule.TeamIds = valid;
        }

        rule.ResponsibleTeam = input.ResponsibleTeam ?? rule.ResponsibleTeam;
        if (input.Reach is not null)
        {
            if (!TryReach(input.Reach, TeamReach.OnCall, out var reach))
            {
                return ("reach", ReachHelp);
            }

            rule.Reach = reach;
        }

        if (rule.Roles.Length == 0 && rule.UserIds.Length == 0 && rule.TeamIds.Length == 0 && !rule.ResponsibleTeam && !rule.Channels.SequenceEqual(["webhook"]))
        {
            return ("roles", "Name the people: a team, roles or members (a webhook-only rule needs none).");
        }

        if (input.Fallback is not null)
        {
            if (input.Fallback.Length > 0 && input.Fallback is not ("in_app" or "email"))
            {
                return ("fallback", "in_app, email or empty (no fallback).");
            }

            rule.Fallback = input.Fallback.Length == 0 ? null : input.Fallback;
        }

        if (input.Escalation is { } steps)
        {
            if (steps.Count > MaxSteps)
            {
                return ("escalation", $"At most {MaxSteps} steps.");
            }

            var parsed = new List<EscalationStep>();
            foreach (var (step, i) in steps.Select((s, i) => (s, i)))
            {
                var field = $"escalation[{i}]";
                if (step.AfterMinutes is not (>= 5 and <= 10_080) || (parsed.Count > 0 && step.AfterMinutes <= parsed[^1].AfterMinutes))
                {
                    return ($"{field}.afterMinutes", "5 to 10080 minutes after the alert, each step later than the one before.");
                }

                if (step.Roles is { Count: > 0 } && !Roles.TryParse(step.Roles, out _))
                {
                    return ($"{field}.roles", "Role names: administrator, security-manager, operator, viewer.");
                }

                if (await MembersAsync(step.UserIds ?? [], ct) is not { } people)
                {
                    return ($"{field}.userIds", "Members of this organisation.");
                }

                if (await TeamsAsync(step.TeamIds ?? [], ct) is not { } teams)
                {
                    return ($"{field}.teamIds", "Teams of this organisation.");
                }

                if (!TryReach(step.Reach, TeamReach.Lead, out var reach))
                {
                    return ($"{field}.reach", ReachHelp);
                }

                if (step.Roles is not { Count: > 0 } && people.Length == 0 && teams.Length == 0 && step.ResponsibleTeam != true)
                {
                    return (field, "Name who gets the escalation: a team, roles or members.");
                }

                parsed.Add(new(step.AfterMinutes!.Value, [.. (step.Roles ?? []).Distinct()], people, teams, step.ResponsibleTeam == true, reach));
            }

            rule.Escalation = parsed;
        }

        if (input.QuietFrom is not null || input.QuietTo is not null)
        {
            var from = input.QuietFrom ?? rule.QuietFrom ?? "";
            var to = input.QuietTo ?? rule.QuietTo ?? "";
            if (from.Length == 0 && to.Length == 0)
            {
                rule.QuietFrom = rule.QuietTo = null;
            }
            else if (!AlertPolicy.TryTime(from, out _) || !AlertPolicy.TryTime(to, out _) || from == to)
            {
                return ("quietFrom", "Both times as HH:mm (for example 22:00 and 07:00), different, or both empty.");
            }
            else
            {
                rule.QuietFrom = from;
                rule.QuietTo = to;
            }
        }

        if (input.TimeZone is not null)
        {
            if (AlertPolicy.Zone(input.TimeZone) is null)
            {
                return ("timeZone", "An IANA time zone, for example Europe/Warsaw or UTC.");
            }

            rule.TimeZone = input.TimeZone;
        }

        return null;
    }

    private async Task<Guid[]?> MembersAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var distinct = ids.Distinct().ToArray();
        var found = await db.Memberships.CountAsync(m => distinct.Contains(m.UserId) && m.Status == MembershipStatus.Active, ct);
        return distinct.Length <= 100 && found == distinct.Length ? distinct : null;
    }

    private const string ReachHelp = "on_call, lead or everyone.";

    private static bool TryReach(string? value, TeamReach whenMissing, out TeamReach reach)
    {
        reach = Enum.GetValues<TeamReach>().FirstOrDefault(r => SnakeEnumPublic.ToWire(r) == value);
        if (value is null)
        {
            reach = whenMissing;
        }

        return reach != default;
    }

    private async Task<Guid[]?> TeamsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var distinct = ids.Distinct().ToArray();
        return await db.Teams.CountAsync(t => distinct.Contains(t.Id), ct) == distinct.Length ? distinct : null;
    }

    // ---- alerts ------------------------------------------------------------------------------------------------------

    public async Task<(List<AlertView> Items, int Total)> AlertsAsync(AlertState[] states, AlertPriority? priority, Guid? productId, Guid? teamId, int take,
        CancellationToken ct)
    {
        var q = db.SecurityAlerts.AsNoTracking().Where(a => states.Contains(a.State));
        if (priority is { } p)
        {
            q = q.Where(a => a.Priority == p);
        }

        if (productId is { } product)
        {
            q = q.Where(a => a.ProductId == product);
        }

        if (teamId is { } team)
        {
            q = q.Where(a => a.TeamId == team);
        }

        var total = await q.CountAsync(ct);
        // What matters most in the list depends on deadlines and customers, which no column holds: the open ones are read
        // together and ordered here. The column holds words, whose alphabet would put "high" before "immediate".
        var alerts = await q.OrderBy(a => a.State == AlertState.Resolved)
            .ThenBy(a => a.Priority == AlertPriority.Immediate ? 0 : a.Priority == AlertPriority.High ? 1 : 2)
            .ThenByDescending(a => a.RevisedAt).ThenBy(a => a.Id).Take(Math.Max(take, MaxOrdered)).ToListAsync(ct);
        return ([.. MostUrgentFirst(await ViewsAsync(alerts, ct)).Take(take)], total);
    }

    /// <summary>
    /// Open before closed; an alert with no customer left to help after the others; then by priority; within one priority
    /// what is late, then the nearest deadline, then the newest change (PSCP-172, docs/113).
    /// </summary>
    internal static IEnumerable<AlertView> MostUrgentFirst(IEnumerable<AlertView> views) => views
        .OrderBy(v => v.Alert.State == AlertState.Resolved)
        .ThenBy(v => v.Customers?.NobodyLeft ?? false)
        .ThenBy(v => v.Alert.Priority == AlertPriority.Immediate ? 0 : v.Alert.Priority == AlertPriority.High ? 1 : 2)
        .ThenBy(v => v.Deadlines.All(d => d.State != DeadlineState.Missed))
        .ThenBy(v => v.Deadlines.Where(d => d.State != DeadlineState.Done).Select(d => (DateTimeOffset?)d.DueAt).Min() ?? DateTimeOffset.MaxValue)
        .ThenByDescending(v => v.Alert.RevisedAt).ThenBy(v => v.Alert.Id);

    public async Task<AlertDetail?> AlertAsync(Guid id, CancellationToken ct)
    {
        var alert = await db.SecurityAlerts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null)
        {
            return null;
        }

        var view = (await ViewsAsync([alert], ct, always: true))[0];
        var events = await db.SecurityAlertEvents.AsNoTracking().Where(e => e.AlertId == id).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);
        var deliveries = await db.AlertDeliveries.AsNoTracking().Where(d => d.AlertId == id).OrderByDescending(d => d.Revision).ThenBy(d => d.CreatedAt).ThenBy(d => d.Id)
            .Take(500).ToListAsync(ct);
        var userIds = deliveries.Select(d => d.UserId).OfType<Guid>().Concat(events.Select(e => e.Actor).OfType<Guid>()).Distinct().ToList();
        var names = await NamesAsync(userIds, ct);
        var webhookIds = deliveries.Select(d => d.WebhookDeliveryId).OfType<Guid>().ToList();
        var webhookDeliveries = await db.WebhookDeliveries.AsNoTracking().Where(w => webhookIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);
        var endpoints = await db.WebhookEndpoints.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var scopeRows = await (from m in db.AdvisoryMatches.AsNoTracking()
                               where m.AdvisoryId == alert.AdvisoryId
                                     && (m.State == AdvisoryMatchState.Matched || m.State == AdvisoryMatchState.Confirmed || m.State == AdvisoryMatchState.Candidate)
                               join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
                               where r.ProductId == alert.ProductId
                               orderby r.ExternalId, m.ComponentName
                               select new AlertScopeRow(r.Id, r.ExternalId, m.ComponentName, m.ComponentVersion, m.State, m.Id)).Take(500).ToListAsync(ct);
        var joined = new JoinedVulnerabilities(db);
        scopeRows = await AssessedAsync(scopeRows, alert.VulnerabilityId, joined, ct);
        var (facts, _) = await new AlertFactsReader(db, joined).ReadAsync(alert, view.Advisory, ct);
        return new(view, events, [.. deliveries.Select(d =>
        {
            var w = d.WebhookDeliveryId is { } wid && webhookDeliveries.TryGetValue(wid, out var x) ? x : null;
            return new AlertDeliveryView(d, d.UserId is { } u ? names.GetValueOrDefault(u) : null,
                d.WebhookEndpointId is { } e ? endpoints.GetValueOrDefault(e) : null, w?.Status, w?.LastError);
        })], scopeRows, facts, await UpcomingAsync(alert, ct), await db.Teams.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct));
    }

    /// <summary>What will happen while nobody acknowledges; nothing once somebody did.</summary>
    private async Task<List<UpcomingStep>> UpcomingAsync(SecurityAlert alert, CancellationToken ct)
    {
        var now = clock.UtcNow;
        if (alert.State != AlertState.New)
        {
            return [];
        }

        var steps = (await db.AlertRules.AsNoTracking().ToListAsync(ct)).Where(r => AlertPolicy.Covers(r, alert.ProductId, alert.Priority))
            .SelectMany(r => r.Escalation.Select((s, i) => (Rule: r.Name, Index: i, Step: s, At: alert.RevisedAt.AddMinutes(s.AfterMinutes)))).Where(s => s.At > now)
            .OrderBy(s => s.At).ThenBy(s => s.Rule, StringComparer.Ordinal).ToList();
        if (steps.Count == 0)
        {
            return [];
        }

        var audience = await AlertAudience.LoadAsync(db, now, ct);
        var people = steps.ConvertAll(s => audience.WithDeputies(audience.People(s.Step, alert.TeamId, s.At), alert.ProductId).Where(p => audience.Sees(p, alert.ProductId)).ToList());
        var names = await NamesAsync([.. people.SelectMany(p => p).Distinct()], ct);
        return [.. steps.Select((s, i) => new UpcomingStep(s.Rule, s.Index + 1, s.At, [.. people[i].Select(p => names.GetValueOrDefault(p) ?? "—")]))];
    }

    /// <summary>Adds to each release what a person has decided about the alert's vulnerability, by the rule that counts everywhere.</summary>
    private async Task<List<AlertScopeRow>> AssessedAsync(List<AlertScopeRow> rows, string identifier, JoinedVulnerabilities joined, CancellationToken ct)
    {
        var known = await db.Vulnerabilities.AsNoTracking().Where(v => v.Identifier == identifier).Select(v => (Guid?)v.Id).SingleOrDefaultAsync(ct);
        if (known is not { } id || rows.Count == 0)
        {
            return rows;
        }

        var releases = rows.Select(r => r.ReleaseId).Distinct().ToList();
        var assessments = await joined.AssessmentsAsync([id], releases, ct);
        var members = (await joined.GroupAsync(id, ct)).Ids;
        var drafts = await db.Assessments.AsNoTracking()
            .Where(a => members.Contains(a.VulnerabilityId) && releases.Contains(a.ReleaseId) && a.Status == AssessmentStatus.Draft)
            .Select(a => a.ReleaseId).Distinct().ToListAsync(ct);
        return [.. rows.Select(r => r with
        {
            Assessment = assessments.GetValueOrDefault((id, r.ReleaseId)) ?? EffectiveAssessment.None,
            DraftWaiting = drafts.Contains(r.ReleaseId),
        })];
    }

    private async Task<List<AlertView>> ViewsAsync(List<SecurityAlert> alerts, CancellationToken ct, bool always = false)
    {
        var advisoryIds = alerts.Select(a => a.AdvisoryId).Distinct().ToList();
        var productIds = alerts.Select(a => a.ProductId).Distinct().ToList();
        var advisories = await db.Advisories.AsNoTracking().Where(a => advisoryIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var names = await NamesAsync([.. alerts.Select(a => a.OwnerId).OfType<Guid>().Distinct()], ct);
        var teams = await db.Teams.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var due = await deadlines.OfAsync(alerts, ct);
        // A closed alert in a list asks nothing of anybody, so its customers are counted only on its own page.
        var customers = await standings.CustomersAsync(
            [.. alerts.Where(a => always || a.State != AlertState.Resolved).Select(a => (a.VulnerabilityId, a.ProductId))], ct);
        return [.. alerts.Select(a => new AlertView(a, advisories[a.AdvisoryId], products.GetValueOrDefault(a.ProductId) ?? "",
            a.OwnerId is { } o ? names.GetValueOrDefault(o) : null, a.TeamId is { } t ? teams.GetValueOrDefault(t) : null,
            due.GetValueOrDefault(a.Id) ?? [], customers.GetValueOrDefault((a.VulnerabilityId, a.ProductId))))];
    }

    /// <summary>Display names of members of this organisation only; someone who left keeps no name here.</summary>
    private async Task<Dictionary<Guid, string>> NamesAsync(List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var members = await db.Memberships.AsNoTracking().Where(m => ids.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(ct);
        return await db.Users.AsNoTracking().Where(u => members.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? "—", ct);
    }

    public async Task<AlertResult<SecurityAlert>> AcknowledgeAsync(Guid id, Guid actor, bool takeOwnership, CancellationToken ct)
    {
        var alert = await db.SecurityAlerts.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (alert.State == AlertState.Resolved)
        {
            return new(AlertOutcome.Conflict, alert, null, "The alert is resolved.");
        }

        var now = clock.UtcNow;
        if (alert.State == AlertState.New)
        {
            alert.State = AlertState.Acknowledged;
            alert.AcknowledgedAt = now;
            alert.AcknowledgedBy = actor;
            AlertEvaluator.Record(db, alert, "acknowledged", now, actor, null);
            audit.Add("security_alert.acknowledged", Tenant, objectType: "security_alert", objectId: id.ToString(), details: new { alert.Revision });
        }

        if (takeOwnership && alert.OwnerId != actor)
        {
            alert.OwnerId = actor;
            AlertEvaluator.Record(db, alert, "owner", now, actor, null);
            audit.Add("security_alert.owner_set", Tenant, objectType: "security_alert", objectId: id.ToString(), details: new { owner = actor });
        }

        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, alert);
    }

    /// <summary>
    /// Gives the alert to another team, with the reason (PSCP-147, docs/101 §4). It is new again: the team's person on call
    /// hears about it, nobody owns it and the escalations start from the beginning. The history keeps who, when and why.
    /// </summary>
    public async Task<AlertResult<SecurityAlert>> HandOverAsync(Guid id, Guid? teamId, string? note, Guid actor, CancellationToken ct)
    {
        var text = note?.Trim() ?? "";
        if (text.Length is 0 or > 500)
        {
            return new(AlertOutcome.Invalid, null, "note", "The reason, 1 to 500 characters.");
        }

        if (teamId is not { } team || !await db.Teams.AnyAsync(t => t.Id == team, ct))
        {
            return new(AlertOutcome.Invalid, null, "teamId", "A team of this organisation.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // The evaluation takes the same lock, so a revision it raises meanwhile is not lost.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"alerts:" + Tenant.ToString("N")}, 0))", ct);
        var alert = await db.SecurityAlerts.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (alert.State == AlertState.Resolved || alert.TeamId == team)
        {
            return new(AlertOutcome.Conflict, alert, null, alert.TeamId == team ? "This team has the alert already." : "The alert is resolved.");
        }

        await handOver.ApplyAsync(alert, team, actor, text, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(AlertOutcome.Ok, alert);
    }

    public async Task<AlertResult<SecurityAlert>> ResolveAsync(Guid id, string? note, Guid actor, CancellationToken ct)
    {
        var text = note?.Trim() ?? "";
        if (text.Length is 0 or > 500)
        {
            return new(AlertOutcome.Invalid, null, "note", "The reason, 1 to 500 characters.");
        }

        var alert = await db.SecurityAlerts.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (alert.State == AlertState.Resolved)
        {
            return new(AlertOutcome.Conflict, alert, null, "The alert is already resolved.");
        }

        var now = clock.UtcNow;
        alert.State = AlertState.Resolved;
        alert.ResolvedAt = now;
        alert.ResolvedBy = actor;
        alert.ResolvedReason = "by_person";
        alert.AcknowledgedAt ??= now;
        alert.AcknowledgedBy ??= actor;
        AlertEvaluator.Record(db, alert, "resolved", now, actor, text);
        audit.Add("security_alert.resolved", Tenant, objectType: "security_alert", objectId: id.ToString(), details: new { alert.Revision });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, alert);
    }

    public async Task<AlertingStatus> StatusAsync(CancellationToken ct)
    {
        var since = clock.UtcNow.AddDays(-7);
        var counts = await db.AlertDeliveries.AsNoTracking().Where(d => d.CreatedAt >= since && d.Channel != AlertChannel.Webhook)
            .GroupBy(d => new { d.Channel, d.Status }).Select(g => new { g.Key.Channel, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        var hookIds = await db.AlertDeliveries.AsNoTracking().Where(d => d.CreatedAt >= since && d.WebhookDeliveryId != null).Select(d => d.WebhookDeliveryId!.Value).ToListAsync(ct);
        var hooks = await db.WebhookDeliveries.AsNoTracking().Where(w => hookIds.Contains(w.Id)).GroupBy(w => w.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        int C(AlertChannel c, params AlertDeliveryStatus[] s) => counts.Where(x => x.Channel == c && s.Contains(x.Status)).Sum(x => x.Count);
        var topic = WebhookWire.Topic(WebhookTopic.Vulnerabilities);
        var endpoints = await db.WebhookEndpoints.CountAsync(e => e.Enabled && e.Topics.Contains(topic), ct);
        var channels = new List<ChannelStatus>();
        foreach (var c in new[] { AlertChannel.InApp, AlertChannel.Email, AlertChannel.Sms })
        {
            channels.Add(new(AlertWire.Channel(c), await sender.AvailableAsync(c, ct), C(c, AlertDeliveryStatus.Sent), C(c, AlertDeliveryStatus.Failed), C(c, AlertDeliveryStatus.Unavailable),
                C(c, AlertDeliveryStatus.Queued, AlertDeliveryStatus.Retrying, AlertDeliveryStatus.Deferred)));
        }

        int H(params WebhookDeliveryStatus[] s) => hooks.Where(x => s.Contains(x.Key)).Sum(x => x.Count);
        channels.Insert(1, new("webhook", endpoints > 0, H(WebhookDeliveryStatus.Delivered), H(WebhookDeliveryStatus.Failed), H(WebhookDeliveryStatus.Skipped),
            H(WebhookDeliveryStatus.Queued, WebhookDeliveryStatus.Retrying)));
        var rules = await db.AlertRules.AsNoTracking().Select(r => r.Enabled).ToListAsync(ct);
        var open = await db.SecurityAlerts.AsNoTracking().Where(a => a.State != AlertState.Resolved).GroupBy(a => a.Priority)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        return new(channels, rules.Count, rules.Count(e => e), endpoints,
            Enum.GetValues<AlertPriority>().ToDictionary(AlertWire.Priority, p => open.Where(o => o.Key == p).Sum(o => o.Count)));
    }

    // ---- a person's channels in this organisation ---------------------------------------------------------------------

    public async Task<string[]> PreferencesAsync(Guid user, CancellationToken ct) =>
        await db.AlertPreferences.AsNoTracking().Where(p => p.UserId == user).Select(p => p.Channels).SingleOrDefaultAsync(ct) ?? PersonChannels;

    public async Task<AlertResult<string[]>> SetPreferencesAsync(Guid user, IReadOnlyList<string>? channels, CancellationToken ct)
    {
        if (channels is null || channels.Any(c => !PersonChannels.Contains(c)))
        {
            return new(AlertOutcome.Invalid, null, "channels", "Any of in_app, email, sms (in-app always shows alerts).");
        }

        var value = PersonChannels.Where(c => c == "in_app" || channels.Contains(c)).ToArray();
        var row = await db.AlertPreferences.SingleOrDefaultAsync(p => p.UserId == user, ct);
        if (row is null)
        {
            db.AlertPreferences.Add(new AlertPreference { TenantId = Tenant, UserId = user, Channels = value, UpdatedAt = clock.UtcNow });
        }
        else
        {
            row.Channels = value;
            row.UpdatedAt = clock.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, value);
    }

    // ---- a person's own addresses (not organisation data) --------------------------------------------------------------

    public async Task<List<ContactView>> ContactsAsync(Guid user, CancellationToken ct)
    {
        var rows = await db.AlertContacts.AsNoTracking().Where(c => c.UserId == user).ToListAsync(ct);
        var now = clock.UtcNow;
        var views = new List<ContactView>();
        foreach (var ch in new[] { AlertChannel.Email, AlertChannel.Sms })
        {
            var row = rows.SingleOrDefault(r => r.Channel == ch);
            views.Add(new(AlertWire.Channel(ch), row?.Hint ?? "", row?.VerifiedAt, row?.CodeHash is not null && row.CodeExpiresAt > now, await sender.AvailableAsync(ch, ct, user)));
        }

        return views;
    }

    /// <summary>Stores a new address (unconfirmed until its code comes back) and sends the code to it.</summary>
    public async Task<AlertResult<ContactView>> SetContactAsync(Guid user, string channelName, string? address, CancellationToken ct)
    {
        var parsed = AlertWire.ParseChannel(channelName);
        if (parsed is not (AlertChannel.Email or AlertChannel.Sms))
        {
            return new(AlertOutcome.NotFound, null);
        }

        var channel = parsed.Value;
        var text = address?.Trim() ?? "";
        if (channel == AlertChannel.Sms)
        {
            // People write numbers with spaces, dashes and brackets; the gateway gets E.164.
            text = PhoneNoise().Replace(text, "");
        }

        if (channel == AlertChannel.Email ? !EmailPattern().IsMatch(text) || text.Length > 254 : !PhonePattern().IsMatch(text))
        {
            return new(AlertOutcome.Invalid, null, "address", channel == AlertChannel.Email ? "An email address." : "A phone number in international form, for example +48600100200.");
        }

        if (!await sender.AvailableAsync(channel, ct, user))
        {
            return new(AlertOutcome.Unavailable, null, null, $"The {channelName} channel is not set up on this installation.");
        }

        var row = await db.AlertContacts.SingleOrDefaultAsync(c => c.UserId == user && c.Channel == channel, ct);
        if (row?.CodeHash is not null && row.UpdatedAt > clock.UtcNow.AddSeconds(-CodeIntervalSeconds))
        {
            // One code a minute per person and channel: nobody turns Aftory into a way to flood a phone or a mailbox.
            return new(AlertOutcome.Conflict, null, null, $"A code was sent less than {CodeIntervalSeconds} s ago. Wait a moment before asking for another.");
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        if (row is null)
        {
            row = new AlertContact { UserId = user, Channel = channel, AddressProtected = "", Hint = "" };
            db.AlertContacts.Add(row);
        }

        row.AddressProtected = Protector.Protect(text);
        row.Hint = Hint(channel, text);
        row.VerifiedAt = null;
        row.CodeHash = CodeHash(user, channel, code);
        row.CodeExpiresAt = clock.UtcNow.AddMinutes(options.CodeMinutes);
        row.CodeAttempts = 0;
        row.UpdatedAt = clock.UtcNow;
        try
        {
            await sender.SendAsync(channel, text, AlertMessage.ForCode(options.Language, code, options.CodeMinutes), ct, user);
        }
        catch (AlertSendException ex)
        {
            return new(AlertOutcome.Unavailable, null, null, $"The code could not be sent: {ex.Message}");
        }

        audit.Add("alert_contact.code_sent", null, objectType: "user", objectId: user.ToString(), details: new { channel = channelName });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, (await ContactsAsync(user, ct)).Single(c => c.Channel == channelName));
    }

    public async Task<AlertResult<ContactView>> ConfirmContactAsync(Guid user, string channelName, string? code, CancellationToken ct)
    {
        if (AlertWire.ParseChannel(channelName) is not { } channel
            || await db.AlertContacts.SingleOrDefaultAsync(c => c.UserId == user && c.Channel == channel, ct) is not { } row)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (row.CodeHash is null || row.CodeExpiresAt <= clock.UtcNow || row.CodeAttempts >= MaxCodeAttempts)
        {
            return new(AlertOutcome.Conflict, null, null, "No valid code is waiting: request a new one.");
        }

        row.CodeAttempts++;
        var given = CodeHash(user, channel, code?.Trim() ?? "");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(row.CodeHash)))
        {
            await db.SaveChangesAsync(ct);
            return new(AlertOutcome.Invalid, null, "code", "The code does not match.");
        }

        row.VerifiedAt = clock.UtcNow;
        row.CodeHash = null;
        row.CodeExpiresAt = null;
        audit.Add("alert_contact.confirmed", null, objectType: "user", objectId: user.ToString(), details: new { channel = channelName });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, (await ContactsAsync(user, ct)).Single(c => c.Channel == channelName));
    }

    public async Task<bool> RemoveContactAsync(Guid user, string channelName, CancellationToken ct)
    {
        if (AlertWire.ParseChannel(channelName) is not { } channel)
        {
            return false;
        }

        var removed = await db.AlertContacts.Where(c => c.UserId == user && c.Channel == channel).ExecuteDeleteAsync(ct);
        if (removed > 0)
        {
            audit.Add("alert_contact.removed", null, objectType: "user", objectId: user.ToString(), details: new { channel = channelName });
            await db.SaveChangesAsync(ct);
        }

        return removed > 0;
    }

    /// <summary>A test message to the person's own confirmed address: the gateway works end to end.</summary>
    public async Task<AlertResult<bool>> TestContactAsync(Guid user, string channelName, CancellationToken ct)
    {
        if (AlertWire.ParseChannel(channelName) is not { } channel
            || await db.AlertContacts.AsNoTracking().SingleOrDefaultAsync(c => c.UserId == user && c.Channel == channel && c.VerifiedAt != null, ct) is not { } row)
        {
            return new(AlertOutcome.NotFound, false);
        }

        try
        {
            await sender.SendAsync(channel, Protector.Unprotect(row.AddressProtected), AlertMessage.ForTest(options.Language), ct, user);
        }
        catch (AlertSendException ex)
        {
            return new(AlertOutcome.Unavailable, false, null, ex.Message);
        }

        audit.Add("alert_contact.tested", null, objectType: "user", objectId: user.ToString(), details: new { channel = channelName });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, true);
    }

    private IDataProtector Protector => protection.CreateProtector(AlertEvaluator.ProtectorPurpose);

    private static string CodeHash(Guid user, AlertChannel channel, string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{user:N}:{(int)channel}:{code}")));

    internal static string Hint(AlertChannel channel, string address)
    {
        if (channel == AlertChannel.Sms)
        {
            return address.Length <= 4 ? "…" : "…" + address[^3..];
        }

        var at = address.IndexOf('@', StringComparison.Ordinal);
        return at <= 0 ? "…" : address[0] + "…" + address[at..];
    }

    [GeneratedRegex(@"^[^@\s<>""]+@[^@\s<>""]+\.[^@\s<>""]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^\+[1-9][0-9]{6,14}$")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"[\s\-().]")]
    private static partial Regex PhoneNoise();
}
