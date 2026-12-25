// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Alerts;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// "When this happens to an alert, do that" (PSCP-150, docs/103). The administrator keeps the flows, because they act on
/// their own; the Security Manager sees them and what they did.
/// </summary>
internal static class FlowEndpoints
{
    private static readonly Role[] Administrators = [Role.Administrator];
    private static readonly Role[] Managers = [Role.Administrator, Role.SecurityManager];

    /// <summary>One action. Only the fields of its kind count: notify takes people, hand_over a team, webhook a webhook.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record FlowActionDto(string? Kind, IReadOnlyList<string>? Roles, IReadOnlyList<Guid>? UserIds, IReadOnlyList<Guid>? TeamIds, bool? ResponsibleTeam,
        string? Reach, Guid? TeamId, Guid? WebhookId);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record FlowBody(string? Name, bool? Enabled, IReadOnlyList<string>? Triggers, string? MinPriority, IReadOnlyList<Guid>? ProductIds,
        IReadOnlyList<Guid>? TeamIds, bool? OnlyKev, IReadOnlyList<FlowActionDto>? Actions, int? Revision);

    public sealed record FlowDto(Guid Id, string Name, bool Enabled, IReadOnlyList<string> Triggers, string MinPriority, IReadOnlyList<Guid> ProductIds,
        IReadOnlyList<Guid> TeamIds, bool OnlyKev, IReadOnlyList<FlowActionDto> Actions, int Revision, DateTimeOffset UpdatedAt, int RunsIn30Days, DateTimeOffset? LastRunAt);

    public sealed record FlowListDto(IReadOnlyList<FlowDto> Items, IReadOnlyList<string> Triggers, int MaxFlows);

    public sealed record FlowPreviewDto(int EventsIn30Days);

    public sealed record FlowResultDto(string Kind, string Outcome, int People, string? Reason);

    public sealed record FlowRunDto(Guid Id, DateTimeOffset At, string Trigger, Guid AlertId, string VulnerabilityId, string ProductName, IReadOnlyList<FlowResultDto> Results);

    public sealed record FlowRunListDto(IReadOnlyList<FlowRunDto> Items);

    public static IEndpointRouteBuilder MapFlowEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/alert-flows", async (FlowService flows, CancellationToken ct) =>
                TypedResults.Ok(new FlowListDto([.. (await flows.ListAsync(ct)).Select(ToDto)], FlowRules.Triggers, FlowService.MaxFlows)))
            .WithName("ListAlertFlows").WithTags("Security alerts").RequireTenant(Managers);

        app.MapPost("/api/v1/alert-flows", async (FlowBody body, MemberContext member, FlowService flows, CancellationToken ct) =>
            {
                if (Input(body) is not { } input)
                {
                    return Unknown();
                }

                var result = await flows.CreateAsync(input, member.UserId, ct);
                return result.Outcome == AlertOutcome.Ok
                    ? TypedResults.Created($"/api/v1/alert-flows/{result.Value!.Id}", ToDto(new FlowView(result.Value, 0, null)))
                    : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("CreateAlertFlow").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapPost("/api/v1/alert-flows/preview", async (FlowBody body, FlowService flows, CancellationToken ct) =>
            {
                if (Input(body) is not { } input)
                {
                    return Unknown();
                }

                var result = await flows.PreviewAsync(input, ct);
                return result.Outcome == AlertOutcome.Ok ? TypedResults.Ok(new FlowPreviewDto(result.Value)) : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("PreviewAlertFlow").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapPut("/api/v1/alert-flows/{flowId:guid}", async (Guid flowId, FlowBody body, MemberContext member, FlowService flows, CancellationToken ct) =>
            {
                if (Input(body) is not { } input)
                {
                    return Unknown();
                }

                var result = await flows.UpdateAsync(flowId, input, body.Revision, member.UserId, ct);
                return result.Outcome == AlertOutcome.Ok
                    ? TypedResults.Ok(ToDto((await flows.ListAsync(ct)).Single(f => f.Flow.Id == flowId)))
                    : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("UpdateAlertFlow").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapDelete("/api/v1/alert-flows/{flowId:guid}", async (Guid flowId, FlowService flows, CancellationToken ct) =>
                await flows.RemoveAsync(flowId, ct) ? TypedResults.NoContent() : Problems.NotFound())
            .WithName("RemoveAlertFlow").WithTags("Security alerts").RequireTenant(Administrators);

        app.MapGet("/api/v1/alert-flows/{flowId:guid}/runs", async (Guid flowId, FlowService flows, CancellationToken ct) =>
                await flows.RunsAsync(flowId, ct) is { } runs
                    ? TypedResults.Ok(new FlowRunListDto([.. runs.Select(r => new FlowRunDto(r.Run.Id, r.Run.At, r.Run.Trigger, r.Run.AlertId, r.VulnerabilityId, r.ProductName,
                        [.. r.Run.Results.Select(x => new FlowResultDto(SnakeEnumPublic.ToWire(x.Kind), SnakeEnumPublic.ToWire(x.Outcome), x.People, x.Reason))]))]))
                    : Problems.NotFound())
            .WithName("ListAlertFlowRuns").WithTags("Security alerts").RequireTenant(Managers);

        return app;
    }

    private static IResult Unknown() => Problems.Validation("actions", "kind: notify, hand_over, webhook or propose_notice; reach: on_call, lead or everyone.");

    private static IResult Refused(AlertOutcome outcome, string? field, string? detail) => outcome switch
    {
        AlertOutcome.NotFound => Problems.NotFound(),
        AlertOutcome.Invalid => Problems.Validation(field ?? "body", detail ?? "Invalid."),
        _ => Problems.Conflict(detail ?? "Conflict."),
    };

    /// <summary>Null when an action or its reach is a word Aftory does not know.</summary>
    private static FlowInput? Input(FlowBody b)
    {
        List<FlowAction>? actions = null;
        if (b.Actions is not null)
        {
            actions = [];
            foreach (var a in b.Actions)
            {
                var kind = Enum.GetValues<FlowActionKind>().FirstOrDefault(k => SnakeEnumPublic.ToWire(k) == a.Kind);
                var reach = a.Reach is null ? TeamReach.OnCall : Enum.GetValues<TeamReach>().FirstOrDefault(r => SnakeEnumPublic.ToWire(r) == a.Reach);
                if (kind == default || reach == default)
                {
                    return null;
                }

                actions.Add(kind switch
                {
                    FlowActionKind.Notify => new(kind, new EscalationStep(0, [.. (a.Roles ?? []).Distinct()], [.. (a.UserIds ?? []).Distinct()], [.. (a.TeamIds ?? []).Distinct()],
                        a.ResponsibleTeam ?? false, reach)),
                    FlowActionKind.HandOver => new(kind, TeamId: a.TeamId),
                    FlowActionKind.Webhook => new(kind, WebhookId: a.WebhookId),
                    _ => new(kind),
                });
            }
        }

        return new(b.Name, b.Enabled, b.Triggers, b.MinPriority, b.ProductIds, b.TeamIds, b.OnlyKev, actions);
    }

    private static FlowDto ToDto(FlowView v)
    {
        var f = v.Flow;
        return new(f.Id, f.Name, f.Enabled, f.Triggers, AlertWire.Priority(f.MinPriority), f.ProductIds, f.TeamIds, f.OnlyKev,
            [.. f.Actions.Select(a => new FlowActionDto(SnakeEnumPublic.ToWire(a.Kind), a.To?.Roles, a.To?.UserIds, a.To?.TeamIds, a.To?.ResponsibleTeam,
                a.To is { } to ? SnakeEnumPublic.ToWire(to.Reach) : null, a.TeamId, a.WebhookId))], f.Revision, f.UpdatedAt, v.Runs, v.LastRunAt);
    }
}
