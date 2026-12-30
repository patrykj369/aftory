// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Security alerts (PSCP-091, docs/69): the alert queue, routing rules, a person's channels in the organisation and their
/// own confirmed addresses. Every member sees the queue; Administrator, Security Manager and Operator acknowledge and take
/// alerts; Administrator and Security Manager resolve; only the Administrator changes routing.
/// </summary>
internal static class AlertEndpoints
{
    private static readonly Role[] Administrators = [Role.Administrator];
    private static readonly Role[] Responders = [Role.Administrator, Role.SecurityManager, Role.Operator];
    private static readonly Role[] Managers = [Role.Administrator, Role.SecurityManager];

    public sealed record AdvisoryRefDto(Guid Id, string Identifier, IReadOnlyList<string> Aliases, string? Summary, string Severity, double? CvssScore, string? Url,
        DateTimeOffset? WithdrawnAt);

    public sealed record AlertDto(Guid Id, string VulnerabilityId, string Priority, IReadOnlyList<string> PriorityReasons, string State, int Revision, int Releases,
        int Matched, int Candidates, bool Kev, DateTimeOffset RaisedAt, DateTimeOffset RevisedAt, DateTimeOffset EvaluatedAt, Guid? OwnerId, string? OwnerName, Guid? TeamId, string? TeamName,
        DateTimeOffset? AcknowledgedAt, DateTimeOffset? ResolvedAt, string? ResolvedReason, Guid ProductId, string ProductName, AdvisoryRefDto Advisory,
        IReadOnlyList<DeadlineDto> Deadlines, AlertCustomersDto? Customers);

    /// <summary>Customers of the product by what is known about the vulnerability at them; null when it was not counted (PSCP-172).</summary>
    public sealed record AlertCustomersDto(int Affected, int Undecided, int Total);

    public sealed record DeadlineDto(string Step, DateTimeOffset DueAt, string State);

    public sealed record AlertPage(IReadOnlyList<AlertDto> Items, int Total);

    public sealed record AlertEventDto(DateTimeOffset At, string Kind, int Revision, string Priority, IReadOnlyList<string> Reasons, int Releases, Guid? Actor,
        Guid? TeamId, string? TeamName, int? Step, string? Deadline, string? Note);

    public sealed record AlertDeliveryDto(Guid Id, int Revision, string Stage, string Channel, Guid? UserId, string? Recipient, Guid? WebhookEndpointId,
        string? WebhookName, string Status, int Attempts, DateTimeOffset CreatedAt, DateTimeOffset? NotBefore, DateTimeOffset? SentAt, string? LastError,
        Guid? FallbackFor);

    public sealed record AlertScopeDto(Guid MatchId, Guid ReleaseId, string ReleaseExternalId, string ComponentName, string? ComponentVersion, string State,
        string Assessment, string Outcome);

    public sealed record PackageFixesDto(string Ecosystem, string Package, IReadOnlyList<string> Introduced, IReadOnlyList<string> Fixed,
        IReadOnlyList<string> LastAffected, int ListedVersions);

    public sealed record RelatedAdvisoryDto(string Identifier, string Severity, double? CvssScore, DateTimeOffset? WithdrawnAt, IReadOnlyList<PackageFixesDto> Packages);

    public sealed record ConflictDto(string Code, string? Advisory, string? Package);

    public sealed record AssessmentCountsDto(int Affected, int Fixed, int NotAffected, int Unknown, int ReviewRequired, int NotAssessed);

    /// <summary>What the sources and the organisation's records say about the alert, by rules (PSCP-096, docs/74 §2). The same with AI off.</summary>
    public sealed record AlertFactsDto(IReadOnlyList<PackageFixesDto> Packages, bool FixInSource, IReadOnlyList<RelatedAdvisoryDto> Related,
        IReadOnlyList<ConflictDto> Conflicts, AssessmentCountsDto Assessments, IReadOnlyList<string> Gaps);

    public sealed record AlertDetailDto(AlertDto Alert, IReadOnlyList<AlertEventDto> Events, IReadOnlyList<AlertDeliveryDto> Deliveries,
        IReadOnlyList<AlertScopeDto> Scope, AlertFactsDto Facts, IReadOnlyList<VulnerabilityListEndpoints.LinkedVulnerabilityDto> Linked,
        IReadOnlyList<UpcomingStepDto> Upcoming);

    public sealed record UpcomingStepDto(string Rule, int Step, DateTimeOffset At, IReadOnlyList<string> People);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AcknowledgeBody(bool? TakeOwnership);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ResolveBody(string? Note);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RuleBody(string? Name, bool? Enabled, Guid[]? ProductIds, string? MinPriority, string[]? Roles, Guid[]? UserIds, string[]? Channels,
        string? Fallback, Guid[]? TeamIds, bool? ResponsibleTeam, string? Reach, EscalationStepBody[]? Escalation, string? QuietFrom, string? QuietTo, string? TimeZone,
        int? Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record EscalationStepBody(int? AfterMinutes, string[]? Roles, Guid[]? UserIds, Guid[]? TeamIds, bool? ResponsibleTeam, string? Reach);

    public sealed record EscalationStepDto(int AfterMinutes, IReadOnlyList<string> Roles, IReadOnlyList<Guid> UserIds, IReadOnlyList<Guid> TeamIds,
        bool ResponsibleTeam, string Reach);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record HandOverBody(Guid? TeamId, string? Note);

    public sealed record RuleDto(Guid Id, string Name, bool Enabled, IReadOnlyList<Guid> ProductIds, string MinPriority, IReadOnlyList<string> Roles,
        IReadOnlyList<Guid> UserIds, IReadOnlyList<string> Channels, string? Fallback, IReadOnlyList<Guid> TeamIds,
        bool ResponsibleTeam, string Reach, IReadOnlyList<EscalationStepDto> Escalation, string? QuietFrom, string? QuietTo, string TimeZone, int Revision, DateTimeOffset UpdatedAt);

    public sealed record RuleListDto(IReadOnlyList<RuleDto> Items, int MaxRules);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ResponseTargetDto(string? Priority, int? AcknowledgeHours, int? AssessHours, int? CloseHours);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ResponseTargetsBody(IReadOnlyList<ResponseTargetDto>? Items, int? Revision);

    public sealed record ResponseTargetsDto(IReadOnlyList<ResponseTargetDto> Items, int Revision, DateTimeOffset? UpdatedAt);

    public sealed record ChannelDto(string Channel, bool Available, int Sent, int Failed, int Unavailable, int Waiting);

    public sealed record StatusDto(IReadOnlyList<ChannelDto> Channels, int Rules, int EnabledRules, int WebhookEndpoints, IReadOnlyDictionary<string, int> Open);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PreferencesBody(string[]? Channels);

    public sealed record PreferencesDto(IReadOnlyList<string> Channels);

    public sealed record ContactDto(string Channel, string Hint, DateTimeOffset? VerifiedAt, bool CodePending, bool Available);

    public sealed record ContactListDto(IReadOnlyList<ContactDto> Items);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ContactBody(string? Address);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CodeBody(string? Code);

    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/security-alerts", async (string? state, string? priority, Guid? productId, Guid? teamId, int? limit, AlertService alerts, CancellationToken ct) =>
            {
                var states = new List<AlertState>();
                foreach (var part in (state ?? "new,acknowledged").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!Enum.GetValues<AlertState>().Any(s => SnakeEnumPublic.ToWire(s) == part))
                    {
                        return Problems.Validation("state", "Any of new, acknowledged, resolved, separated by commas.");
                    }

                    states.Add(Enum.GetValues<AlertState>().Single(s => SnakeEnumPublic.ToWire(s) == part));
                }

                AlertPriority? p = null;
                if (priority is not null)
                {
                    if (AlertWire.ParsePriority(priority) is not { } parsed)
                    {
                        return Problems.Validation("priority", "immediate, high or normal.");
                    }

                    p = parsed;
                }

                var take = limit ?? 100;
                if (take is < 1 or > 500)
                {
                    return Problems.Validation("limit", "Between 1 and 500.");
                }

                var (items, total) = await alerts.AlertsAsync([.. states], p, productId, teamId, take, ct);
                return TypedResults.Ok(new AlertPage([.. items.Select(ToDto)], total));
            })
            .WithName("ListSecurityAlerts").WithTags("Security alerts").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/security-alerts/{alertId:guid}", async (Guid alertId, AlertService alerts, VulnerabilityLinks links, CancellationToken ct) =>
                await alerts.AlertAsync(alertId, ct) is { } d
                    ? TypedResults.Ok(new AlertDetailDto(ToDto(d.View),
                        [.. d.Events.Select(e => new AlertEventDto(e.At, e.Kind, e.Revision, AlertWire.Priority(e.Priority), e.Reasons, e.Releases, e.Actor,
                            e.TeamId, e.TeamId is { } team ? d.Teams.GetValueOrDefault(team) : null, StepOf(e), IsDeadline(e) ? e.Note : null, e.Kind == "escalated" || IsDeadline(e) ? null : e.Note))],
                        [.. d.Deliveries.Select(ToDto)],
                        [.. d.Scope.Select(s => new AlertScopeDto(s.MatchId, s.ReleaseId, s.ReleaseExternalId, s.ComponentName, s.ComponentVersion,
                            SnakeEnumPublic.ToWire(s.State), AssessmentEndpoints.StateOf(s.DraftWaiting, s.Assessment),
                            SnakeEnumPublic.ToWire(s.Assessment.Outcome ?? AssessmentOutcome.Unknown)))], ToDto(d.Facts),
                        VulnerabilityListEndpoints.ToDto(await links.ForAsync(d.View.Alert.VulnerabilityId,
                            [.. d.Scope.Select(s => s.ReleaseId).Distinct()], ct)),
                        [.. d.Upcoming.Select(u => new UpcomingStepDto(u.Rule, u.Step, u.At, u.People))]))
                    : Problems.NotFound())
            .WithName("GetSecurityAlert").WithTags("Security alerts").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/security-alerts/{alertId:guid}/acknowledge", async (Guid alertId, AcknowledgeBody? body, MemberContext member, AlertService alerts,
                CancellationToken ct) => await Answer(await alerts.AcknowledgeAsync(alertId, member.UserId, body?.TakeOwnership ?? false, ct), _ => Detail(alerts, alertId, ct)))
            .WithName("AcknowledgeSecurityAlert").WithTags("Security alerts").RequireTenant(Responders).WithinProducts();

        app.MapPost("/api/v1/security-alerts/{alertId:guid}/hand-over", async (Guid alertId, HandOverBody body, MemberContext member, AlertService alerts,
                CancellationToken ct) => await Answer(await alerts.HandOverAsync(alertId, body.TeamId, body.Note, member.UserId, ct), _ => Detail(alerts, alertId, ct)))
            .WithName("HandOverSecurityAlert").WithTags("Security alerts").RequireTenant(Responders).WithinProducts();

        app.MapPost("/api/v1/security-alerts/{alertId:guid}/resolve", async (Guid alertId, ResolveBody body, MemberContext member, AlertService alerts,
                CancellationToken ct) => await Answer(await alerts.ResolveAsync(alertId, body.Note, member.UserId, ct), _ => Detail(alerts, alertId, ct)))
            .WithName("ResolveSecurityAlert").WithTags("Security alerts").RequireTenant(Managers).WithinProducts();

        app.MapGet("/api/v1/alerting", async (AlertService alerts, CancellationToken ct) =>
            {
                var s = await alerts.StatusAsync(ct);
                return TypedResults.Ok(new StatusDto([.. s.Channels.Select(c => new ChannelDto(c.Channel, c.Available, c.Sent, c.Failed, c.Unavailable, c.Waiting))],
                    s.Rules, s.EnabledRules, s.WebhookEndpoints, s.Open));
            })
            .WithName("GetAlertingStatus").WithTags("Security alerts").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/alerting/preferences", async (MemberContext member, AlertService alerts, CancellationToken ct) =>
                TypedResults.Ok(new PreferencesDto(await alerts.PreferencesAsync(member.UserId, ct))))
            .WithName("GetAlertPreferences").WithTags("Security alerts").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/alerting/preferences", async (PreferencesBody body, MemberContext member, AlertService alerts, CancellationToken ct) =>
                await Answer(await alerts.SetPreferencesAsync(member.UserId, body.Channels, ct), v => Task.FromResult<object>(new PreferencesDto(v))))
            .WithName("SetAlertPreferences").WithTags("Security alerts").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/response-targets", async (AlertDeadlineService deadlines, CancellationToken ct) => TypedResults.Ok(ToDto(await deadlines.TargetsAsync(ct))))
            .WithName("GetResponseTargets").WithTags("Security alerts").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/response-targets", async (ResponseTargetsBody body, MemberContext member, AlertDeadlineService deadlines, CancellationToken ct) =>
            {
                var targets = new List<ResponseTarget>();
                foreach (var t in body.Items ?? [])
                {
                    if (AlertWire.ParsePriority(t.Priority) is not { } priority)
                    {
                        return Problems.Validation("items", "priority: immediate, high or normal.");
                    }

                    targets.Add(new(priority, t.AcknowledgeHours, t.AssessHours, t.CloseHours));
                }

                return await Answer(await deadlines.SetTargetsAsync(body.Items is null ? null : targets, body.Revision, member.UserId, ct), t => Task.FromResult<object>(ToDto(t)));
            })
            .WithName("SetResponseTargets").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapGet("/api/v1/alert-rules", async (AlertService alerts, CancellationToken ct) =>
                TypedResults.Ok(new RuleListDto([.. (await alerts.RulesAsync(ct)).Select(ToDto)], AlertService.MaxRules)))
            .WithName("ListAlertRules").WithTags("Security alerts").RequireTenant(Managers);

        app.MapPost("/api/v1/alert-rules", async (RuleBody body, MemberContext member, AlertService alerts, CancellationToken ct) =>
            {
                var result = await alerts.CreateRuleAsync(Input(body), member.UserId, ct);
                return result.Outcome == AlertOutcome.Ok
                    ? TypedResults.Created($"/api/v1/alert-rules/{result.Value!.Id}", ToDto(result.Value))
                    : await Answer(result, _ => Task.FromResult<object>(null!));
            })
            .WithName("CreateAlertRule").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapPut("/api/v1/alert-rules/{ruleId:guid}", async (Guid ruleId, RuleBody body, MemberContext member, AlertService alerts, CancellationToken ct) =>
                await Answer(await alerts.UpdateRuleAsync(ruleId, Input(body), body.Revision, member.UserId, ct), r => Task.FromResult<object>(ToDto(r))))
            .WithName("UpdateAlertRule").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapDelete("/api/v1/alert-rules/{ruleId:guid}", async (Guid ruleId, AlertService alerts, CancellationToken ct) =>
                await alerts.RemoveRuleAsync(ruleId, ct) ? TypedResults.NoContent() : Problems.NotFound())
            .WithName("RemoveAlertRule").WithTags("Security alerts").RequireTenant(Administrators);

        // A person's own addresses: belong to the signed-in person, not to an organisation, and are never shown in full again.
        app.MapGet("/api/v1/me/alert-contacts", async (HttpContext http, AlertService alerts, CancellationToken ct) =>
                TypedResults.Ok(new ContactListDto([.. (await alerts.ContactsAsync(http.User.UserId()!.Value, ct)).Select(ToDto)])))
            .WithName("ListMyAlertContacts").WithTags("Security alerts").RequireAuthorization();

        app.MapPut("/api/v1/me/alert-contacts/{channel}", async (string channel, ContactBody body, HttpContext http, AlertService alerts, CancellationToken ct) =>
                await Answer(await alerts.SetContactAsync(http.User.UserId()!.Value, channel, body.Address, ct), c => Task.FromResult<object>(ToDto(c))))
            .WithName("SetMyAlertContact").WithTags("Security alerts").RequireAuthorization();

        app.MapPost("/api/v1/me/alert-contacts/{channel}/confirm", async (string channel, CodeBody body, HttpContext http, AlertService alerts,
                CancellationToken ct) => await Answer(await alerts.ConfirmContactAsync(http.User.UserId()!.Value, channel, body.Code, ct), c => Task.FromResult<object>(ToDto(c))))
            .WithName("ConfirmMyAlertContact").WithTags("Security alerts").RequireAuthorization();

        app.MapPost("/api/v1/me/alert-contacts/{channel}/test", async (string channel, HttpContext http, AlertService alerts, CancellationToken ct) =>
            {
                var result = await alerts.TestContactAsync(http.User.UserId()!.Value, channel, ct);
                return result.Outcome == AlertOutcome.Ok ? TypedResults.NoContent() : await Answer(result, _ => Task.FromResult<object>(null!));
            })
            .WithName("TestMyAlertContact").WithTags("Security alerts").RequireAuthorization();

        app.MapDelete("/api/v1/me/alert-contacts/{channel}", async (string channel, HttpContext http, AlertService alerts, CancellationToken ct) =>
                await alerts.RemoveContactAsync(http.User.UserId()!.Value, channel, ct) ? TypedResults.NoContent() : Problems.NotFound())
            .WithName("RemoveMyAlertContact").WithTags("Security alerts").RequireAuthorization();

        return app;
    }

    private static async Task<object> Detail(AlertService alerts, Guid id, CancellationToken ct) => ToDto((await alerts.AlertAsync(id, ct))!.View);

    private static async Task<IResult> Answer<T>(AlertResult<T> result, Func<T, Task<object>> map) => result.Outcome switch
    {
        AlertOutcome.Ok => TypedResults.Ok(await map(result.Value!)),
        AlertOutcome.NotFound => Problems.NotFound(),
        AlertOutcome.Invalid => Problems.Validation(result.Field ?? "body", result.Detail ?? "Invalid."),
        _ => Problems.Conflict(result.Detail ?? "Conflict."),
    };

    private static bool IsDeadline(SecurityAlertEvent e) => e.Kind is "deadline_near" or "deadline_missed";

    /// <summary>Which step of the escalation, counted from 1; the note of the event holds the rule and the step.</summary>
    private static int? StepOf(SecurityAlertEvent e) =>
        e.Kind != "escalated" ? null : e.Note?.Split(':') is [_, var index] && int.TryParse(index, System.Globalization.CultureInfo.InvariantCulture, out var step) ? step + 1 : 1;

    private static AlertRuleInput Input(RuleBody b) => new(b.Name, b.Enabled, b.ProductIds, b.MinPriority, b.Roles, b.UserIds, b.Channels, b.Fallback,
        b.TeamIds, b.ResponsibleTeam, b.Reach,
        b.Escalation is null ? null : [.. b.Escalation.Select(s => new EscalationStepInput(s.AfterMinutes, s.Roles, s.UserIds, s.TeamIds, s.ResponsibleTeam, s.Reach))],
        b.QuietFrom, b.QuietTo, b.TimeZone);

    private static ResponseTargetsDto ToDto(ResponseTargets? t) => new(
        [.. (t?.Targets ?? []).Select(x => new ResponseTargetDto(AlertWire.Priority(x.Priority), x.AcknowledgeHours, x.AssessHours, x.CloseHours))], t?.Revision ?? 0, t?.UpdatedAt);

    private static AlertDto ToDto(AlertView v)
    {
        var a = v.Alert;
        var adv = v.Advisory;
        return new AlertDto(a.Id, a.VulnerabilityId, AlertWire.Priority(a.Priority), a.PriorityReasons, SnakeEnumPublic.ToWire(a.State), a.Revision, a.Releases,
            a.Matched, a.Candidates, a.Kev, a.RaisedAt, a.RevisedAt, a.EvaluatedAt, a.OwnerId, v.OwnerName, a.TeamId, v.TeamName, a.AcknowledgedAt, a.ResolvedAt, a.ResolvedReason,
            a.ProductId, v.ProductName, new AdvisoryRefDto(adv.Id, adv.Identifier, adv.Aliases, adv.Summary, SnakeEnumPublic.ToWire(adv.Severity), adv.CvssScore,
                adv.Url, adv.WithdrawnAt),
            [.. v.Deadlines.Select(d => new DeadlineDto(SnakeEnumPublic.ToWire(d.Step), d.DueAt, SnakeEnumPublic.ToWire(d.State)))],
            v.Customers is { } c ? new AlertCustomersDto(c.Affected, c.Undecided, c.Total) : null);
    }

    private static PackageFixesDto ToDto(PackageFixes p) => new(p.Ecosystem, p.Package, p.Introduced, p.Fixed, p.LastAffected, p.ListedVersions);

    private static AlertFactsDto ToDto(AdvisoryBrief f) => new([.. f.Packages.Select(ToDto)], f.FixInSource,
        [.. f.Related.Select(r => new RelatedAdvisoryDto(r.Identifier, SnakeEnumPublic.ToWire(r.Severity), r.CvssScore, r.WithdrawnAt, [.. r.Packages.Select(ToDto)]))],
        [.. f.Conflicts.Select(c => new ConflictDto(c.Code, c.Advisory, c.Package))],
        new AssessmentCountsDto(f.Assessments.Affected, f.Assessments.Fixed, f.Assessments.NotAffected, f.Assessments.Unknown, f.Assessments.ReviewRequired,
            f.Assessments.NotAssessed), f.Gaps);

    private static AlertDeliveryDto ToDto(AlertDeliveryView v)
    {
        var d = v.Delivery;
        // A webhook's own state comes from its delivery log (docs/55 §3).
        var status = v.WebhookStatus is { } w
            ? w switch
            {
                Domain.Notifications.WebhookDeliveryStatus.Delivered => "sent",
                Domain.Notifications.WebhookDeliveryStatus.Failed => "failed",
                Domain.Notifications.WebhookDeliveryStatus.Skipped => "unavailable",
                Domain.Notifications.WebhookDeliveryStatus.Retrying => "retrying",
                _ => "queued",
            }
            : SnakeEnumPublic.ToWire(d.Status);
        return new AlertDeliveryDto(d.Id, d.Revision, d.Stage, AlertWire.Channel(d.Channel), d.UserId, v.Recipient, d.WebhookEndpointId, v.WebhookName, status,
            d.Attempts, d.CreatedAt, d.NotBefore, d.SentAt, v.WebhookError ?? d.LastError, d.FallbackFor);
    }

    private static RuleDto ToDto(AlertRule r) => new(r.Id, r.Name, r.Enabled, r.ProductIds, AlertWire.Priority(r.MinPriority), r.Roles, r.UserIds, r.Channels,
        r.Fallback, r.TeamIds, r.ResponsibleTeam, SnakeEnumPublic.ToWire(r.Reach),
        [.. r.Escalation.Select(s => new EscalationStepDto(s.AfterMinutes, s.Roles, s.UserIds, s.TeamIds, s.ResponsibleTeam, SnakeEnumPublic.ToWire(s.Reach)))],
        r.QuietFrom, r.QuietTo, r.TimeZone, r.Revision, r.UpdatedAt);

    private static ContactDto ToDto(ContactView c) => new(c.Channel, c.Hint, c.VerifiedAt, c.CodePending, c.Available);
}
