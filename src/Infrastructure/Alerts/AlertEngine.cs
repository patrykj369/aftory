// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Communications;
using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Alerts;

/// <summary>Queues an alert evaluation for the current organisation: after a correlation, a review or a new KEV/EPSS file.</summary>
public sealed class AlertTrigger(JobScheduler jobs, ITenantScope scope, IClock clock)
{
    public async Task QueueAsync(CancellationToken ct)
    {
        if (scope.TenantId is { } tenant)
        {
            await jobs.EnqueueAsync(tenant, AlertEvaluationHandler.JobType, new { }, $"alerts:{clock.UtcNow.UtcTicks}", null, ct);
        }
    }
}

/// <summary>
/// Turns the organisation's open advisory matches into security alerts (PSCP-091, docs/69 §2): one per advisory and
/// product, with the priority the fixed policy gives. Recomputed in full on every run, so a replay or a lost run
/// changes nothing; only a significant change (new, more urgent, newly in KEV, more releases, open again) notifies.
/// </summary>
public sealed class AlertEvaluator(AftoryDbContext db, ITenantScope scope, AlertRouter router, JobScheduler jobs, IClock clock)
{
    public const string ProtectorPurpose = "Aftory.Alerts.Contact.v1";

    private static readonly AdvisoryMatchState[] Open = [AdvisoryMatchState.Matched, AdvisoryMatchState.Confirmed, AdvisoryMatchState.Candidate];

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Alert evaluation used outside a tenant scope.");

    public async Task<(int Raised, int Revised, int Resolved)> RunAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"alerts:" + Tenant.ToString("N")}, 0))", ct);
        var now = clock.UtcNow;

        var rows = await (from m in db.AdvisoryMatches.AsNoTracking()
                          where Open.Contains(m.State)
                          join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
                          select new { m.AdvisoryId, r.ProductId, m.ReleaseId, m.State }).ToListAsync(ct);
        var groups = rows.GroupBy(r => (r.AdvisoryId, r.ProductId)).ToList();
        var advisoryIds = groups.Select(g => g.Key.AdvisoryId).Distinct().ToList();
        var advisories = await db.Advisories.AsNoTracking().Where(a => advisoryIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var cves = advisories.Values.SelectMany(a => a.Aliases.Append(a.Identifier)).Where(i => i.StartsWith("CVE-", StringComparison.Ordinal)).Distinct().ToList();
        var kev = (await db.KevEntries.AsNoTracking().Where(k => cves.Contains(k.Cve)).Select(k => k.Cve).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var epss = await db.EpssScores.AsNoTracking().Where(e => cves.Contains(e.Cve)).ToDictionaryAsync(e => e.Cve, e => e.Percentile, ct);
        var alerts = await db.SecurityAlerts.ToDictionaryAsync(a => (a.AdvisoryId, a.ProductId), ct);
        var owners = (await db.Teams.AsNoTracking().ToListAsync(ct)).SelectMany(t => t.ProductIds.Select(p => (Product: p, t.Id)))
            .GroupBy(x => x.Product).ToDictionary(g => g.Key, g => (Guid?)g.First().Id);
        var notices = await db.CommunicationSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new CommunicationSettings { TenantId = Tenant };

        int raised = 0, revised = 0, resolved = 0;
        foreach (var g in groups)
        {
            if (!advisories.TryGetValue(g.Key.AdvisoryId, out var advisory))
            {
                continue;
            }

            var ids = advisory.Aliases.Append(advisory.Identifier).Where(i => i.StartsWith("CVE-", StringComparison.Ordinal)).ToList();
            var inKev = ids.Any(kev.Contains);
            var percentile = ids.Select(i => epss.TryGetValue(i, out var p) ? p : (double?)null).Max();
            var (priority, reasons) = AlertPolicy.Evaluate(new AlertFacts(advisory.Severity, advisory.CvssScore, inKev, percentile));
            var releases = g.Select(r => r.ReleaseId).Distinct().Count();
            var matched = g.Count(r => r.State != AdvisoryMatchState.Candidate);
            var candidates = g.Count(r => r.State == AdvisoryMatchState.Candidate);
            alerts.TryGetValue(g.Key, out var alert);
            var change = AlertPolicy.Change(alert, priority, inKev, releases);

            if (alert is null)
            {
                alert = new SecurityAlert
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = Tenant,
                    AdvisoryId = advisory.Id,
                    ProductId = g.Key.ProductId,
                    VulnerabilityId = OsvRecords.FindingIdentity(advisory.Identifier, advisory.Aliases).Id,
                    RaisedAt = now,
                    RevisedAt = now,
                    ClockFrom = now,
                    WaitingSince = now,
                    TeamId = owners.GetValueOrDefault(g.Key.ProductId),
                };
                db.SecurityAlerts.Add(alert);
                alerts[g.Key] = alert;
                raised++;
            }
            else if (change is not null)
            {
                alert.Revision++;
                alert.RevisedAt = now;
                revised++;
                if (change is "reopened" or "priority_raised")
                {
                    alert.ClockFrom = now;
                    alert.WaitingSince = now;
                }

                if (alert.State == AlertState.Resolved)
                {
                    alert.State = AlertState.New;
                    alert.ResolvedAt = null;
                    alert.ResolvedBy = null;
                    alert.ResolvedReason = null;
                    alert.AcknowledgedAt = null;
                    alert.AcknowledgedBy = null;
                }

                // An alert from before the product had a team gets it with the next change; a handed over one stays where it is.
                alert.TeamId ??= owners.GetValueOrDefault(g.Key.ProductId);
            }

            var quietChange = change is null && (alert.Priority != priority || alert.Releases != releases);
            alert.Priority = priority;
            alert.PriorityReasons = reasons;
            alert.Releases = releases;
            alert.Matched = matched;
            alert.Candidates = candidates;
            alert.Kev = inKev;
            alert.EvaluatedAt = now;

            if (change is not null)
            {
                Record(alert, change, now, null, null);
                await router.RouteAsync(alert, change, AlertRouter.Initial, null, ct);
                if (notices.AutoPropose && alert.Priority <= notices.ProposeFrom)
                {
                    // A draft notice to customers (PSCP-092, docs/70): a proposal only, never a send.
                    await jobs.EnqueueAsync(Tenant, Communications.NoticeProposalHandler.JobType,
                        new { productId = alert.ProductId, vulnerabilityId = alert.VulnerabilityId, advisoryId = alert.AdvisoryId, priority = AlertWire.Priority(alert.Priority) },
                        $"notice:{alert.Id:N}:{alert.Revision}", null, ct);
                }
            }
            else if (quietChange)
            {
                Record(alert, "updated", now, null, null);
            }
        }

        var open = groups.Select(g => g.Key).ToHashSet();
        foreach (var alert in alerts.Values.Where(a => a.State != AlertState.Resolved && !open.Contains((a.AdvisoryId, a.ProductId))))
        {
            alert.State = AlertState.Resolved;
            alert.ResolvedAt = now;
            alert.ResolvedReason = "no_open_match";
            alert.Releases = 0;
            alert.Matched = 0;
            alert.Candidates = 0;
            alert.EvaluatedAt = now;
            Record(alert, "resolved", now, null, "no_open_match");
            resolved++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (raised, revised, resolved);
    }

    internal void Record(SecurityAlert alert, string kind, DateTimeOffset at, Guid? actor, string? note) => Record(db, alert, kind, at, actor, note);

    internal static void Record(AftoryDbContext db, SecurityAlert alert, string kind, DateTimeOffset at, Guid? actor, string? note)
    {
        var what = new SecurityAlertEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = alert.TenantId,
            AlertId = alert.Id,
            At = at,
            Kind = kind,
            Revision = alert.Revision,
            Priority = alert.Priority,
            Reasons = alert.PriorityReasons,
            Releases = alert.Releases,
            Actor = actor,
            TeamId = alert.TeamId,
            Note = note,
        };
        db.SecurityAlertEvents.Add(what);
        // An organisation without a flow switched on gets no job; a flow saved later does not look back (docs/103 §2).
        if (FlowRules.Triggers.Contains(kind) && db.AlertFlows.Any(f => f.Enabled))
        {
            // In the same unit of work as the event, so no event is without its flows and no flow without its event.
            db.Jobs.Add(new Job
            {
                Id = Guid.CreateVersion7(),
                TenantId = alert.TenantId,
                Type = FlowRunHandler.JobType,
                Payload = JsonSerializer.Serialize(new { eventId = what.Id }, JsonSerializerOptions.Web),
                IdempotencyKey = $"flow:{what.Id:N}",
                State = JobState.Queued,
                MaxAttempts = 5,
                RunAfter = at,
                CreatedAt = at,
            });
        }
    }
}

/// <summary>The people behind roles, names and teams at a moment (docs/101 §3): the router and the screen ask the same question.</summary>
public sealed class AlertAudience
{
    private readonly Dictionary<Guid, Role> _members;
    private readonly HashSet<Guid> _active;
    private readonly Dictionary<Guid, Team> _teams;
    private readonly ILookup<Guid, TeamSubstitute> _standIns;

    private readonly ILookup<Guid, Guid> _limits;

    private AlertAudience(Dictionary<Guid, Role> members, Dictionary<Guid, Team> teams, ILookup<Guid, TeamSubstitute> standIns, ILookup<Guid, Guid> limits) =>
        (_members, _active, _teams, _standIns, _limits) = (members, [.. members.Keys], teams, standIns, limits);

    public static async Task<AlertAudience> LoadAsync(AftoryDbContext db, DateTimeOffset now, CancellationToken ct) => new(
        await db.Memberships.AsNoTracking().Where(m => m.Status == MembershipStatus.Active).ToDictionaryAsync(m => m.UserId, m => m.Roles, ct),
        await db.Teams.AsNoTracking().ToDictionaryAsync(t => t.Id, ct),
        (await db.TeamSubstitutes.AsNoTracking().Where(s => s.To > now).ToListAsync(ct)).ToLookup(s => s.TeamId),
        (await db.MemberProducts.AsNoTracking().ToListAsync(ct)).ToLookup(p => p.UserId, p => p.ProductId));

    /// <summary>Whether the person may learn about the product (PSCP-149).</summary>
    public bool Sees(Guid user, Guid product) => _members.TryGetValue(user, out var roles) && ProductLimits.Admits(ProductLimits.Effective(roles, [.. _limits[user]]), product);

    /// <summary>
    /// The people a message about this product is for. When none of them may see the product, those who run the organisation's
    /// security and may see it join them, because a warning that nobody gets is worse than one that reaches a second row.
    /// </summary>
    public IReadOnlyList<Guid> WithDeputies(IReadOnlyList<Guid> people, Guid product) => people.Count == 0 || people.Any(p => Sees(p, product))
        ? people
        : [.. people, .. _members.Where(m => (m.Value & (Role.Administrator | Role.SecurityManager)) != 0 && Sees(m.Key, product)).Select(m => m.Key).Order()];

    public bool IsActive(Guid user) => _active.Contains(user);

    public IReadOnlyList<Guid> Of(Guid team, TeamReach reach, DateTimeOffset at) =>
        _teams.TryGetValue(team, out var t) ? OnCall.People(t, reach, [.. _standIns[team]], _active, at) : [];

    public IReadOnlyList<Guid> People(EscalationStep to, Guid? responsible, DateTimeOffset at)
    {
        var wanted = Roles.TryParse(to.Roles, out var parsed) ? parsed : Role.None;
        var teams = to.TeamIds.Concat(to.ResponsibleTeam && responsible is { } own ? [own] : []).Distinct().SelectMany(t => Of(t, to.Reach, at));
        return [.. _members.Where(m => (m.Value & wanted) != 0 || to.UserIds.Contains(m.Key)).Select(m => m.Key).Concat(teams).Distinct().Order()];
    }
}

/// <summary>
/// Who gets an alert revision on which channel (FR-083/084, docs/69 §3). Every covering rule adds its people and
/// channels; the unique key of a delivery (alert, revision, stage, channel, person or webhook) makes two rules naming the
/// same person one message. A person's opt-out of a channel holds. A channel that cannot deliver says so and hands over
/// to the rule's fallback; nothing is pretended sent.
/// </summary>
public sealed class AlertRouter(AftoryDbContext db, JobScheduler jobs, WebhookNotifier webhooks, AlertSender sender, AlertOptions options, IClock clock)
{
    public const string Initial = "initial";
    private const string Escalation = "escalation";
    private const string Flow = "flow_";

    /// <summary>The name of an escalation step, counted from 0.</summary>
    public static string StepStage(int step) => step == 0 ? Escalation : $"{Escalation}_{step + 1}";

    public static bool IsEscalation(string stage) => stage.StartsWith(Escalation, StringComparison.Ordinal);

    /// <summary>The name of a message about a deadline: "near_assess", "missed_close".</summary>
    public static string DeadlineStage(DeadlineStep step, bool missed) => (missed ? "missed_" : "near_") + SnakeEnumPublic.ToWire(step);

    /// <summary>The name of a message that a flow sends because of this event; the end of the identifier is its random part.</summary>
    public static string FlowStage(Guid eventId) => $"{Flow}{eventId.ToString("N")[^12..]}";

    /// <summary>What a message about a deadline says, as an event kind; null for other messages.</summary>
    public static string? DeadlineKind(string stage) => stage.StartsWith("near_", StringComparison.Ordinal) ? "deadline_near"
        : stage.StartsWith("missed_", StringComparison.Ordinal) ? "deadline_missed" : null;

    /// <summary>Whether acknowledging the alert makes a message of this stage pointless.</summary>
    public static bool EndsWithAcknowledgement(string stage) =>
        (DeadlineKind(stage) is null && !stage.StartsWith(Flow, StringComparison.Ordinal)) || stage.EndsWith("_acknowledge", StringComparison.Ordinal);

    /// <summary>
    /// Tells people about a revision. <paramref name="only"/> and <paramref name="step"/>: one step of that rule's escalation.
    /// <paramref name="chosen"/>: these people and nobody else hear about it now, in the application and on the channels of the
    /// covering rules: the person on call in the team it was handed over to, or whoever answers for a deadline.
    /// </summary>
    public async Task RouteAsync(SecurityAlert alert, string change, string stage, AlertRule? only, CancellationToken ct, EscalationStep? step = null, IReadOnlyList<Guid>? chosen = null)
    {
        var now = clock.UtcNow;
        var rules = only is null
            ? (await db.AlertRules.AsNoTracking().ToListAsync(ct)).Where(r => AlertPolicy.Covers(r, alert.ProductId, alert.Priority)).ToList()
            : [only];
        if (rules.Count == 0 && chosen is null)
        {
            return;
        }

        var preferences = await db.AlertPreferences.AsNoTracking().ToDictionaryAsync(p => p.UserId, p => p.Channels, ct);
        var existing = (await db.AlertDeliveries.AsNoTracking().Where(d => d.AlertId == alert.Id && d.Revision == alert.Revision && d.Stage == stage)
            .Select(d => new { d.Channel, d.UserId, d.WebhookEndpointId }).ToListAsync(ct)).Select(d => (d.Channel, d.UserId, d.WebhookEndpointId)).ToHashSet();
        var queued = db.ChangeTracker.Entries<AlertDelivery>().Select(e => e.Entity)
            .Where(d => d.AlertId == alert.Id && d.Revision == alert.Revision && d.Stage == stage).Select(d => (d.Channel, d.UserId, d.WebhookEndpointId));
        existing.UnionWith(queued);

        var audience = await AlertAudience.LoadAsync(db, now, ct);
        chosen = chosen is null ? null : audience.WithDeputies(chosen, alert.ProductId);
        foreach (var user in chosen ?? [])
        {
            // Whatever the rules say, these people see it in the application.
            await AddAsync(alert, stage, AlertChannel.InApp, user, null, null, existing, audience, now, ct);
        }

        var webhookRules = new List<AlertRule>();
        foreach (var rule in rules)
        {
            var to = step ?? new EscalationStep(0, rule.Roles, rule.UserIds, rule.TeamIds, rule.ResponsibleTeam, rule.Reach);
            var people = chosen ?? audience.WithDeputies(audience.People(to, alert.TeamId, now), alert.ProductId);
            foreach (var channel in rule.Channels.Select(AlertWire.ParseChannel).OfType<AlertChannel>().Distinct())
            {
                if (channel == AlertChannel.Webhook)
                {
                    webhookRules.Add(rule);
                    continue;
                }

                foreach (var user in people)
                {
                    if (channel != AlertChannel.InApp && preferences.TryGetValue(user, out var allowed) && !allowed.Contains(AlertWire.Channel(channel)))
                    {
                        continue;
                    }

                    await AddAsync(alert, stage, channel, user, rule, null, existing, audience, now, ct);
                }
            }
        }

        if (webhookRules.Count > 0)
        {
            var topic = WebhookWire.Topic(WebhookTopic.Vulnerabilities);
            var endpoints = await db.WebhookEndpoints.AsNoTracking().Where(e => e.Enabled && e.Topics.Contains(topic)).ToListAsync(ct);
            foreach (var endpoint in endpoints.Where(e => existing.Add((AlertChannel.Webhook, null, e.Id))))
            {
                var evt = new WebhookEvent("vulnerability.alert", now, new Dictionary<string, object?>
                {
                    ["alertId"] = alert.Id,
                    ["priority"] = AlertWire.Priority(alert.Priority),
                    ["change"] = change,
                    ["stage"] = stage,
                    ["revision"] = alert.Revision,
                    ["releases"] = alert.Releases,
                }, $"/security-alerts/{alert.Id}");
                var sent = await webhooks.QueueToAsync(endpoint, evt, ct);
                db.AlertDeliveries.Add(new AlertDelivery
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = alert.TenantId,
                    AlertId = alert.Id,
                    Revision = alert.Revision,
                    Stage = stage,
                    Channel = AlertChannel.Webhook,
                    WebhookEndpointId = endpoint.Id,
                    WebhookDeliveryId = sent.Id,
                    RuleId = webhookRules[0].Id,
                    Status = AlertDeliveryStatus.Queued,
                    CreatedAt = now,
                });
            }
        }

        if (stage == Initial)
        {
            foreach (var (rule, index) in rules.SelectMany(r => r.Escalation.Select((_, i) => (r, i))))
            {
                var job = await jobs.EnqueueAsync(alert.TenantId, AlertEscalationHandler.JobType,
                    new { alertId = alert.Id, revision = alert.Revision, ruleId = rule.Id, step = index },
                    $"escalate:{alert.Id:N}:{alert.Revision}:{rule.Id:N}:{index}", 3, ct);
                job.RunAfter = now.AddMinutes(rule.Escalation[index].AfterMinutes);
            }
        }
    }

    /// <summary>One delivery for one person, or none when that person already has this one. Email and SMS go to the queue.</summary>
    internal async Task<AlertDelivery?> AddAsync(SecurityAlert alert, string stage, AlertChannel channel, Guid user, AlertRule? rule, Guid? fallbackFor,
        HashSet<(AlertChannel, Guid?, Guid?)> existing, AlertAudience audience, DateTimeOffset now, CancellationToken ct)
    {
        if (!existing.Add((channel, user, null)))
        {
            return null;
        }

        var delivery = new AlertDelivery
        {
            Id = Guid.CreateVersion7(),
            TenantId = alert.TenantId,
            AlertId = alert.Id,
            Revision = alert.Revision,
            Stage = stage,
            Channel = channel,
            UserId = user,
            RuleId = rule?.Id,
            FallbackFor = fallbackFor,
            Status = AlertDeliveryStatus.Queued,
            CreatedAt = now,
        };
        db.AlertDeliveries.Add(delivery);
        if (!audience.Sees(user, alert.ProductId))
        {
            Withhold(delivery);
            return delivery;
        }

        if (channel == AlertChannel.InApp)
        {
            delivery.Status = AlertDeliveryStatus.Sent;
            delivery.SentAt = now;
            return delivery;
        }

        var unavailable = !await sender.AvailableAsync(channel, ct)
            ? $"The {AlertWire.Channel(channel)} channel is not set up on this installation."
            : !await db.AlertContacts.AnyAsync(c => c.UserId == user && c.Channel == channel && c.VerifiedAt != null, ct)
                ? "No confirmed address for this channel."
                : null;
        if (unavailable is not null)
        {
            delivery.Status = AlertDeliveryStatus.Unavailable;
            delivery.LastError = unavailable;
            await FallbackAsync(alert, delivery, rule, existing, audience, now, ct);
            return delivery;
        }

        var quiet = alert.Priority == AlertPriority.Immediate || rule is null ? null : AlertPolicy.QuietUntil(rule, now);
        var job = await jobs.EnqueueAsync(alert.TenantId, AlertDeliveryHandler.JobType, new { deliveryId = delivery.Id }, $"alert:{delivery.Id:N}", options.MaxAttempts, ct);
        if (quiet is { } until)
        {
            delivery.Status = AlertDeliveryStatus.Deferred;
            delivery.NotBefore = until;
            job.RunAfter = until;
        }

        return delivery;
    }

    /// <summary>Nothing is sent and nothing falls back to another channel: the person may not know about the product at all.</summary>
    internal static void Withhold(AlertDelivery delivery)
    {
        delivery.Status = AlertDeliveryStatus.OutsideProducts;
        delivery.LastError = "Not sent: this person's access is limited to other products.";
    }

    /// <summary>The rule's fallback for a person whose email or SMS could not go out.</summary>
    internal async Task FallbackAsync(SecurityAlert alert, AlertDelivery failed, AlertRule? rule, HashSet<(AlertChannel, Guid?, Guid?)>? existing,
        AlertAudience audience, DateTimeOffset now, CancellationToken ct)
    {
        if (rule?.Fallback is not { } name || AlertWire.ParseChannel(name) is not { } channel || channel == failed.Channel || failed.UserId is not { } user
            || channel is AlertChannel.Webhook or AlertChannel.Sms)
        {
            return;
        }

        existing ??= (await db.AlertDeliveries.AsNoTracking().Where(d => d.AlertId == alert.Id && d.Revision == alert.Revision && d.Stage == failed.Stage)
            .Select(d => new { d.Channel, d.UserId, d.WebhookEndpointId }).ToListAsync(ct)).Select(d => (d.Channel, d.UserId, d.WebhookEndpointId)).ToHashSet();
        await AddAsync(alert, failed.Stage, channel, user, rule, failed.Id, existing, audience, now, ct);
    }
}

/// <summary>Job <c>alerts.evaluate</c>: the organisation's alerts from its open matches.</summary>
public sealed class AlertEvaluationHandler(AlertEvaluator evaluator) : IJobHandler
{
    public const string JobType = "alerts.evaluate";

    public string Type => JobType;

    public Task HandleAsync(Job job, CancellationToken ct) => evaluator.RunAsync(ct);
}

/// <summary>
/// Job <c>alerts.escalate</c>, due when the time of one step of the rule has passed without acknowledgement. Nothing happens when the
/// alert was acknowledged or resolved, or has a newer revision (that one has its own escalation).
/// </summary>
public sealed class AlertEscalationHandler(AftoryDbContext db, AlertRouter router, IClock clock) : IJobHandler
{
    public const string JobType = "alerts.escalate";

    public string Type => JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(job.Payload).RootElement;
        var alertId = payload.GetProperty("alertId").GetGuid();
        var revision = payload.GetProperty("revision").GetInt32();
        var ruleId = payload.GetProperty("ruleId").GetGuid();
        // Jobs queued before an escalation could have several steps name none.
        var index = payload.TryGetProperty("step", out var given) ? given.GetInt32() : 0;
        var alert = await db.SecurityAlerts.SingleOrDefaultAsync(a => a.Id == alertId, ct);
        var rule = await db.AlertRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == ruleId, ct);
        if (alert is null || rule is null || !rule.Enabled || index >= rule.Escalation.Count || alert.State != AlertState.New || alert.Revision != revision)
        {
            return;
        }

        var mark = $"{rule.Id}:{index}";
        if (await db.SecurityAlertEvents.AnyAsync(e => e.AlertId == alertId && e.Revision == revision && e.Kind == "escalated" && e.Note == mark, ct))
        {
            return;
        }

        AlertEvaluator.Record(db, alert, "escalated", clock.UtcNow, null, mark);
        await router.RouteAsync(alert, "escalated", AlertRouter.StepStage(index), rule, ct, rule.Escalation[index]);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Job <c>alert.deliver</c>: one email or SMS. Retries ride on the job's backoff; a refusal that will not change, a
/// missing address or the last attempt fail the delivery and start the rule's fallback. A message no longer needed
/// (alert acknowledged or resolved while it waited) is cancelled, not sent.
/// </summary>
public sealed class AlertDeliveryHandler(AftoryDbContext db, AlertSender sender, AlertRouter router, AlertOptions options, WebhookOptions links,
    IDataProtectionProvider protection, IClock clock) : IJobHandler
{
    public const string JobType = "alert.deliver";

    public string Type => JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var deliveryId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("deliveryId").GetGuid();
        if (await db.AlertDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId, ct) is not { } delivery
            || delivery.Status is not (AlertDeliveryStatus.Queued or AlertDeliveryStatus.Retrying or AlertDeliveryStatus.Deferred) || delivery.UserId is not { } user)
        {
            return;
        }

        var alert = await db.SecurityAlerts.AsNoTracking().SingleAsync(a => a.Id == delivery.AlertId, ct);
        var rule = delivery.RuleId is { } ruleId ? await db.AlertRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == ruleId, ct) : null;
        var now = clock.UtcNow;
        if (alert.Revision != delivery.Revision || alert.State == AlertState.Resolved
            || (alert.State == AlertState.Acknowledged && AlertRouter.EndsWithAcknowledgement(delivery.Stage)
                && (delivery.Status == AlertDeliveryStatus.Deferred || delivery.Stage != AlertRouter.Initial)))
        {
            delivery.Status = AlertDeliveryStatus.Cancelled;
            delivery.LastError = "No longer needed: the alert was acknowledged, resolved or revised before this was sent.";
            await db.SaveChangesAsync(ct);
            return;
        }

        // Asked again here, because the message may have waited for hours and the limit may be new.
        var audience = await AlertAudience.LoadAsync(db, now, ct);
        if (audience.IsActive(user) && !audience.Sees(user, alert.ProductId))
        {
            AlertRouter.Withhold(delivery);
            await db.SaveChangesAsync(ct);
            return;
        }

        var contact = await db.AlertContacts.AsNoTracking().SingleOrDefaultAsync(c => c.UserId == user && c.Channel == delivery.Channel && c.VerifiedAt != null, ct);
        var member = audience.IsActive(user);
        if (contact is null || !member || !await sender.AvailableAsync(delivery.Channel, ct))
        {
            delivery.Status = AlertDeliveryStatus.Unavailable;
            delivery.LastError = !member ? "The person is no longer a member." : contact is null ? "No confirmed address for this channel." : "The channel is not set up on this installation.";
            await router.FallbackAsync(alert, delivery, rule, null, audience, now, ct);
            await db.SaveChangesAsync(ct);
            return;
        }

        var address = protection.CreateProtector(AlertEvaluator.ProtectorPurpose).Unprotect(contact.AddressProtected);
        var message = AlertMessage.ForAlert(options.Language, alert.Priority, AlertRouter.DeadlineKind(delivery.Stage) ?? Change(alert), alert.Releases, links.Link($"/security-alerts/{alert.Id}"),
            AlertRouter.IsEscalation(delivery.Stage));
        delivery.Attempts++;
        try
        {
            await sender.SendAsync(delivery.Channel, address, message, ct);
            delivery.Status = AlertDeliveryStatus.Sent;
            delivery.SentAt = clock.UtcNow;
            delivery.LastError = null;
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (AlertSendException ex)
        {
            delivery.LastError = ex.Message;
            if (ex.Retry && job.Attempts < job.MaxAttempts)
            {
                delivery.Status = AlertDeliveryStatus.Retrying;
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }

            delivery.Status = AlertDeliveryStatus.Failed;
            await router.FallbackAsync(alert, delivery, rule, null, audience, now, ct);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private string Change(SecurityAlert alert) =>
        db.SecurityAlertEvents.AsNoTracking().Where(e => e.AlertId == alert.Id && e.Revision == alert.Revision && e.Kind != "updated" && e.Kind != "escalated"
                && e.Kind != "deadline_near" && e.Kind != "deadline_missed")
            .OrderBy(e => e.At).Select(e => e.Kind).FirstOrDefault() ?? "raised";
}
