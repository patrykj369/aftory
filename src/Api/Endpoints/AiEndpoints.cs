// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Ai;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// The AI gateway (PSCP-093, docs/71). Every route needs a signed-in person (API tokens are refused) and Administrator,
/// Security Manager or Operator; a Viewer has no AI. Only the Administrator changes the settings. Each feature names the
/// roles that may ask; a task and its answer are visible to their requester only.
/// </summary>
internal static class AiEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];
    private static readonly Role[] Administrators = [Role.Administrator];

    public sealed record ProviderDto(string Kind, string Type, string? Model, string Support, string Location, bool Synthetic);

    public sealed record ProviderProblemDto(string Name, string Problem);

    public sealed record FeatureDto(string Key, int Version, IReadOnlyList<string> Roles, string DataClass, bool Enabled, string? UnavailableReason);

    public sealed record StatusDto(bool InstanceEnabled, string Mode, string? Provider, IReadOnlyList<string> EnabledFeatures, int Revision,
        DateTimeOffset? UpdatedAt, IReadOnlyList<ProviderDto> Providers, IReadOnlyList<FeatureDto> Features, DateTimeOffset? CircuitOpenUntil, int Queued,
        int Running, IReadOnlyDictionary<string, int> Last7Days, int? InputTokens7Days, int? OutputTokens7Days, IReadOnlyList<ProviderProblemDto> ProviderProblems);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SettingsBody(string? Mode, string? Provider, string[]? Features, int? Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TaskBody(string? Feature, JsonElement? Refs, string? Language);

    public sealed record SourceDto(string Id, string Kind, string? Url);

    public sealed record TaskDto(Guid Id, string Feature, int FeatureVersion, JsonObject Refs, string State, string? Reason, string Provider, string? Model,
        string Language, int Attempts, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? DataAsOf,
        DateTimeOffset ExpiresAt, int? InputTokens, int? OutputTokens);

    public sealed record TaskDetailDto(TaskDto Task, JsonObject? Result, bool Stale, string? Withheld, IReadOnlyList<SourceDto> Sources,
        IReadOnlyList<string> Truncated, bool GeneratedByAi);

    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/ai/status", async (AiGatewayService ai, CancellationToken ct) => TypedResults.Ok(ToDto(await ai.StatusAsync(ct))))
            .WithName("GetAiStatus").WithTags("AI").RequireTenant(Writers).WithMetadata(new SessionRequiredMetadata());

        app.MapPut("/api/v1/ai/settings", async (SettingsBody body, MemberContext member, AiGatewayService ai, CancellationToken ct) =>
            {
                var result = await ai.SetSettingsAsync(new AiSettingsInput(body.Mode, body.Provider, body.Features, body.Revision), member.UserId, ct);
                return result.Outcome == AiOutcome.Ok ? TypedResults.Ok(ToDto(await ai.StatusAsync(ct))) : Answer(result);
            })
            .WithName("SetAiSettings").WithTags("AI").RequireTenant(Administrators).WithMetadata(new SessionRequiredMetadata());

        app.MapPost("/api/v1/ai/tasks", async (TaskBody body, MemberContext member, AiGatewayService ai, CancellationToken ct) =>
            {
                var result = await ai.RequestAsync(body.Feature, body.Refs, body.Language, member.UserId, member.Roles, ct);
                return result.Outcome == AiOutcome.Ok
                    ? TypedResults.Accepted($"/api/v1/ai/tasks/{result.Value!.Id}", ToDto(result.Value))
                    : Answer(result);
            })
            .WithName("RequestAiTask").WithTags("AI").RequireTenant(Writers).WithMetadata(new SessionRequiredMetadata());

        app.MapGet("/api/v1/ai/tasks", async (MemberContext member, AiGatewayService ai, CancellationToken ct) =>
                TypedResults.Ok(new { items = (await ai.ListAsync(member.UserId, ct)).Select(ToDto).ToList() }))
            .WithName("ListAiTasks").WithTags("AI").RequireTenant(Writers).WithMetadata(new SessionRequiredMetadata());

        app.MapGet("/api/v1/ai/tasks/{taskId:guid}", async (Guid taskId, MemberContext member, AiGatewayService ai, CancellationToken ct) =>
                await ai.GetAsync(taskId, member.UserId, member.Roles, ct) is { } view
                    ? TypedResults.Ok(new TaskDetailDto(ToDto(view.Task), view.Result, view.Stale, view.Withheld,
                        [.. view.Sources.Select(s => new SourceDto(s.Id, s.Kind, s.Url))], view.Truncated,
                        ai.Providers.FirstOrDefault(p => p.Kind == view.Task.Provider)?.Synthetic != true))
                    : Problems.NotFound())
            .WithName("GetAiTask").WithTags("AI").RequireTenant(Writers).WithMetadata(new SessionRequiredMetadata());

        app.MapPost("/api/v1/ai/tasks/{taskId:guid}/cancel", async (Guid taskId, MemberContext member, AiGatewayService ai, CancellationToken ct) =>
            {
                var result = await ai.CancelAsync(taskId, member.UserId, ct);
                return result.Outcome == AiOutcome.Ok ? TypedResults.Ok(ToDto(result.Value!)) : Answer(result);
            })
            .WithName("CancelAiTask").WithTags("AI").RequireTenant(Writers).WithMetadata(new SessionRequiredMetadata());

        return app;
    }

    private static IResult Answer<T>(AiResult<T> result) => result.Outcome switch
    {
        AiOutcome.NotFound => Problems.NotFound(),
        AiOutcome.Invalid when result.Code == "invalid" => Problems.Validation(result.Field ?? "body", result.Detail ?? "Invalid."),
        AiOutcome.Invalid => Coded(400, "Bad request", result),
        AiOutcome.Forbidden => Coded(403, "Forbidden", result),
        AiOutcome.TooMany => Coded(429, "Too many requests", result),
        AiOutcome.Unavailable => Coded(409, "AI not available", result),
        _ => Coded(409, "Conflict", result),
    };

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult Coded<T>(int status, string title, AiResult<T> result) =>
        TypedResults.Problem(statusCode: status, title: title, detail: result.Detail, extensions: new Dictionary<string, object?> { ["code"] = result.Code });

    private static string Wire(AiProviderLocation location) => location == AiProviderLocation.Local ? "local" : "external";

    private static StatusDto ToDto(AiStatus s) => new(s.InstanceEnabled, AiGatewayService.Wire(s.Settings.Mode), s.Settings.Provider, s.Settings.Features,
        s.Settings.Revision, s.Settings.Revision == 0 ? null : s.Settings.UpdatedAt,
        [.. s.Providers.Select(p => new ProviderDto(p.Kind, p.Type, p.Model, p.Support, Wire(p.Location), p.Synthetic))],
        [.. s.Features.Select(f => new FeatureDto(f.Key, f.Version, Roles.Names(f.Roles), SnakeEnumPublic.ToWire(f.DataClass), f.Enabled, f.UnavailableReason))],
        s.CircuitOpenUntil, s.Queued, s.Running, s.Last7Days, s.InputTokens7Days, s.OutputTokens7Days,
        [.. s.ProviderProblems.Select(p => new ProviderProblemDto(p.Name, p.Problem))]);

    private static TaskDto ToDto(AiTask t) => new(t.Id, t.Feature, t.FeatureVersion, AiRegistration.Refs(t), SnakeEnumPublic.ToWire(t.State), t.Reason,
        t.Provider, t.Model, t.Language, t.Attempts, t.CreatedAt, t.StartedAt, t.FinishedAt, t.DataAsOf, t.ExpiresAt, t.InputTokens, t.OutputTokens);
}
