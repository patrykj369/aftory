// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>Communication, exceptions, closing and reopening of campaigns (FR-062–064, PSCP-034).</summary>
internal static class CampaignClosureEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    /// <summary>Closing a campaign and accepting a risk are security decisions (FR-063): Security Manager or administrator.</summary>
    private static readonly Role[] Deciders = [Role.Administrator, Role.SecurityManager];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CommunicationRequest(Guid? InstallationId, string? Channel, string? RecipientRef, string? OccurredAt, string? Outcome);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ExceptionRequest(Guid? InstallationId, string? Reason, string? ExpiresAt);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReasonRequest(string? Reason);

    public sealed record CommunicationDto(Guid Id, Guid CampaignId, Guid InstallationId, string Channel, string? RecipientRef, DateTimeOffset OccurredAt,
        string Outcome, DateTimeOffset RecordedAt, Guid? RecordedBy);

    public sealed record CommunicationListDto(IReadOnlyList<CommunicationDto> Items);

    public sealed record StatusEventDto(Guid Id, string Status, string PreviousStatus, string Reason, IReadOnlyList<string> Causes, int ScopeRevision,
        int PolicyRevision, Guid? ActorId, DateTimeOffset OccurredAt, IReadOnlyList<CampaignEndpoints.ClosureUnitDto> Units);

    public sealed record StatusHistoryDto(IReadOnlyList<StatusEventDto> Items);

    private sealed record SnapshotUnits(List<ClosureUnit> Units);

    public static IEndpointRouteBuilder MapCampaignClosureEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/campaigns/{campaignId:guid}/communications", async (Guid campaignId, CampaignClosure closure, CampaignService campaigns,
                CancellationToken ct) =>
            await campaigns.FindAsync(campaignId, ct) is null
                ? Problems.NotFound()
                : TypedResults.Ok(new CommunicationListDto([.. (await closure.CommunicationsAsync(campaignId, ct)).Select(ToDto)])))
            .WithName("ListCommunications").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/communications", async (Guid campaignId, CommunicationRequest input, MemberContext member,
                CampaignClosure closure, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                if (input.InstallationId is null)
                {
                    errors["installationId"] = ["Required."];
                }

                var channel = CampaignEndpoints.Enum<CommunicationChannel>(input.Channel, "channel", errors);
                var occurred = CampaignEndpoints.Time(input.OccurredAt, "occurredAt", errors);
                if (occurred is null)
                {
                    errors.TryAdd("occurredAt", ["Required: when it happened."]);
                }

                var outcome = input.Outcome?.Trim() ?? "";
                if (outcome.Length is < 1 or > 2000)
                {
                    errors["outcome"] = ["What was agreed or said, 1–2000 characters."];
                }

                if (input.RecipientRef is { Length: > 200 })
                {
                    errors["recipientRef"] = ["At most 200 characters."];
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await closure.RecordCommunicationAsync(campaignId,
                    new CommunicationInput(input.InstallationId!.Value, channel!.Value, input.RecipientRef, occurred!.Value, outcome), member.UserId, ct);
                return result.Outcome switch
                {
                    ClosureOutcome.Ok => TypedResults.Created($"/api/v1/campaigns/{campaignId}/communications", ToDto(result.Value!)),
                    ClosureOutcome.NotFound => Problems.NotFound(),
                    _ => Problems.Validation(result.Field!, result.Detail!),
                };
            })
            .WithName("RecordCommunication").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/exceptions", async (Guid campaignId, ExceptionRequest input, MemberContext member,
                CampaignClosure closure, Domain.Time.IClock clock, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                if (input.InstallationId is null)
                {
                    errors["installationId"] = ["Required."];
                }

                var expires = CampaignEndpoints.Time(input.ExpiresAt, "expiresAt", errors);
                if (expires is null)
                {
                    errors.TryAdd("expiresAt", ["Required: an exception always ends."]);
                }

                if (input.Reason is null or { Length: > 2000 })
                {
                    errors["reason"] = ["Required, at most 2000 characters."];
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await closure.GrantExceptionAsync(campaignId, new ExceptionInput(input.InstallationId!.Value, input.Reason!, expires!.Value),
                    member.UserId, ct);
                return result.Outcome switch
                {
                    ClosureOutcome.Ok => TypedResults.Created($"/api/v1/campaigns/{campaignId}", CampaignEndpoints.ToDto(result.Value!, clock.UtcNow)),
                    ClosureOutcome.NotFound => Problems.NotFound(),
                    ClosureOutcome.Conflict => Problems.Conflict(result.Detail!),
                    _ => Problems.Validation(result.Field!, result.Detail!),
                };
            })
            .WithName("GrantException").WithTags("Campaigns").RequireTenant(Deciders).WithinProducts();

        app.MapPost("/api/v1/campaign-exceptions/{exceptionId:guid}/revoke", async (Guid exceptionId, ReasonRequest input, MemberContext member,
                CampaignClosure closure, Domain.Time.IClock clock, CancellationToken ct) =>
            {
                var result = await closure.RevokeExceptionAsync(exceptionId, input.Reason ?? "", member.UserId, ct);
                return result.Outcome switch
                {
                    ClosureOutcome.Ok => TypedResults.Ok(CampaignEndpoints.ToDto(result.Value!, clock.UtcNow)),
                    ClosureOutcome.NotFound => Problems.NotFound(),
                    ClosureOutcome.Conflict => Problems.Conflict(result.Detail!),
                    _ => Problems.Validation(result.Field!, result.Detail!),
                };
            })
            .WithName("RevokeException").WithTags("Campaigns").RequireTenant(Deciders).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/close", async (Guid campaignId, ReasonRequest input, MemberContext member, CampaignClosure closure,
                CampaignDetails details, CancellationToken ct) =>
            {
                var result = await closure.CloseAsync(campaignId, input.Reason ?? "", member.UserId, ct);
                return result.Outcome switch
                {
                    ClosureOutcome.Ok => TypedResults.Ok(await details.DetailAsync(campaignId, ct)),
                    ClosureOutcome.NotFound => Problems.NotFound(),
                    ClosureOutcome.Conflict => Problems.Conflict(result.Detail!),
                    ClosureOutcome.Blocked => TypedResults.Problem(statusCode: 422, title: "Closure conditions not met", detail: result.Detail,
                        extensions: new Dictionary<string, object?>
                        {
                            ["blocking"] = result.Check!.Units.Where(u => u.Verdict == ClosureVerdicts.Blocking).Select(CampaignEndpoints.ToDto).ToList(),
                            ["newInstallationIds"] = result.Check.NewInstallationIds,
                        }),
                    _ => Problems.Validation(result.Field!, result.Detail!),
                };
            })
            .WithName("CloseCampaign").WithTags("Campaigns").RequireTenant(Deciders).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/reopen", async (Guid campaignId, ReasonRequest input, MemberContext member, CampaignClosure closure,
                CampaignDetails details, CancellationToken ct) =>
            {
                var result = await closure.ReopenAsync(campaignId, input.Reason ?? "", member.UserId, ct);
                return result.Outcome switch
                {
                    ClosureOutcome.Ok => TypedResults.Ok(await details.DetailAsync(campaignId, ct)),
                    ClosureOutcome.NotFound => Problems.NotFound(),
                    ClosureOutcome.Conflict => Problems.Conflict(result.Detail!),
                    _ => Problems.Validation(result.Field!, result.Detail!),
                };
            })
            .WithName("ReopenCampaign").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/status-history", async (Guid campaignId, CampaignClosure closure, CampaignService campaigns,
                CancellationToken ct) =>
            await campaigns.FindAsync(campaignId, ct) is null
                ? Problems.NotFound()
                : TypedResults.Ok(new StatusHistoryDto([.. (await closure.HistoryAsync(campaignId, ct)).Select(ToDto)])))
            .WithName("GetCampaignStatusHistory").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static CommunicationDto ToDto(CampaignCommunication c) =>
        new(c.Id, c.CampaignId, c.InstallationId, SnakeEnumPublic.ToWire(c.Channel), c.RecipientRef, c.OccurredAt, c.Outcome, c.RecordedAt, c.RecordedBy);

    private static StatusEventDto ToDto(CampaignStatusEvent e)
    {
        var units = System.Text.Json.JsonSerializer.Deserialize<SnapshotUnits>(e.Snapshot, System.Text.Json.JsonSerializerOptions.Web)?.Units ?? [];
        return new(e.Id, SnakeEnumPublic.ToWire(e.Status), SnakeEnumPublic.ToWire(e.PreviousStatus), e.Reason, e.Causes, e.ScopeRevision, e.PolicyRevision,
            e.ActorId, e.OccurredAt, [.. units.Select(CampaignEndpoints.ToDto)]);
    }
}
