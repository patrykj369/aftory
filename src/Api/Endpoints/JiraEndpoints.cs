// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Integrations;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>The Jira adapter: connection, issues linked to campaign tasks, and their status read back (FR-066, PSCP-063, docs/61).</summary>
internal static class JiraEndpoints
{
    /// <summary>The connection holds a token and decides where the server connects to: administrators only.</summary>
    private static readonly Role[] Administrators = [Role.Administrator];

    /// <summary>The same people who work on campaign tasks link, create and unlink their issues.</summary>
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ConnectBody(string? BaseUrl, string? Deployment, string? AccountEmail, string? Token, string? ProjectKey, string? IssueType,
        int? SyncIntervalMinutes);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record UpdateBody(bool? Enabled, int? SyncIntervalMinutes);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record LinkBody(string? IssueKey);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReasonBody(string? Reason);

    public sealed record ConnectionDto(Guid Id, string BaseUrl, string Deployment, string? AccountEmail, string? AccountName, string TokenHint,
        string ProjectKey, string IssueType, bool Enabled, int SyncIntervalMinutes, string? ServerVersion, DateTimeOffset? LastCheckedAt,
        DateTimeOffset? LastSyncAt, string? LastError, DateTimeOffset? RetryAt, DateTimeOffset UpdatedAt);

    public sealed record StatusDto(ConnectionDto? Connection, IReadOnlyList<string> AllowedBaseUrls);

    public sealed record LinkDto(Guid Id, Guid TaskId, Guid CampaignId, string IssueKey, string BrowseUrl, bool CreatedInJira, DateTimeOffset LinkedAt,
        Guid? LinkedBy, DateTimeOffset? UnlinkedAt, string? UnlinkReason, string? StatusName, string StatusCategory, string? Resolution,
        DateTimeOffset? IssueUpdatedAt, DateTimeOffset? LastSyncAt, string? LastError, string TaskStatus, bool JiraDoneTaskOpen);

    public sealed record LinkListDto(IReadOnlyList<LinkDto> Items);

    public sealed record ObservationDto(Guid Id, DateTimeOffset ObservedAt, string? StatusName, string StatusCategory, string? Resolution,
        DateTimeOffset? IssueUpdatedAt, string? Error);

    public sealed record HistoryDto(LinkDto Link, IReadOnlyList<ObservationDto> Items);

    public sealed record QueuedDto(Guid JobId);

    public static IEndpointRouteBuilder MapJiraEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/integrations/jira", async (JiraService service, JiraOptions options, CancellationToken ct) =>
                TypedResults.Ok(new StatusDto(await service.ConnectionAsync(ct) is { } c ? ToDto(c) : null,
                    [.. options.AllowedBaseUrls.Select(DependencyTrackOptions.Normalise).OfType<string>()])))
            .WithName("GetJira").WithTags("Integrations").RequireTenant(Writers).WithinProducts();

        app.MapPut("/api/v1/integrations/jira", async (ConnectBody body, MemberContext member, JiraService service, CancellationToken ct) =>
                Answer(await service.ConnectAsync(new JiraConnectInput(body.BaseUrl, body.Deployment, body.AccountEmail, body.Token, body.ProjectKey,
                    body.IssueType, body.SyncIntervalMinutes), member.UserId, ct), ToDto))
            .WithName("ConnectJira").WithTags("Integrations").RequireTenant(Administrators);

        app.MapPatch("/api/v1/integrations/jira", async (UpdateBody body, MemberContext member, JiraService service, CancellationToken ct) =>
                Answer(await service.UpdateAsync(body.Enabled, body.SyncIntervalMinutes, member.UserId, ct), ToDto))
            .WithName("UpdateJira").WithTags("Integrations").RequireTenant(Administrators);

        app.MapPost("/api/v1/integrations/jira/sync", async (JiraService service, CancellationToken ct) =>
            {
                var result = await service.RequestSyncAsync(ct);
                return result.Outcome == IntegrationOutcome.Ok
                    ? TypedResults.Accepted((string?)null, new QueuedDto(result.Value!.Id))
                    : Answer(result, _ => (object)null!);
            })
            .WithName("SyncJira").WithTags("Integrations").RequireTenant(Writers);

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/jira-links", async (Guid campaignId, AftoryDbContext db, JiraService service, CancellationToken ct) =>
                await db.Campaigns.AnyAsync(c => c.Id == campaignId, ct)
                    ? TypedResults.Ok(new LinkListDto([.. (await service.LinksAsync(campaignId, ct)).Select(ToDto)]))
                    : Problems.NotFound())
            .WithName("ListJiraLinks").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/campaign-tasks/{taskId:guid}/jira-link", async (Guid taskId, LinkBody body, MemberContext member, JiraService service,
                CancellationToken ct) =>
                Answer(await service.LinkExistingAsync(taskId, body.IssueKey, member.UserId, ct), ToDto))
            .WithName("LinkJiraIssue").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/campaign-tasks/{taskId:guid}/jira-issue", async (Guid taskId, MemberContext member, JiraService service, CancellationToken ct) =>
                Answer(await service.CreateIssueAsync(taskId, member.UserId, ct), ToDto))
            .WithName("CreateJiraIssue").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/jira-links/{linkId:guid}/unlink", async (Guid linkId, ReasonBody body, MemberContext member, JiraService service,
                CancellationToken ct) =>
                Answer(await service.UnlinkAsync(linkId, body.Reason, member.UserId, ct), ToDto))
            .WithName("UnlinkJiraIssue").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/jira-links/{linkId:guid}/history", async (Guid linkId, JiraService service, CancellationToken ct) =>
                await service.LinkAsync(linkId, ct) is { } link
                    ? TypedResults.Ok(new HistoryDto(ToDto(link), [.. (await service.HistoryAsync(linkId, ct)).Select(ToDto)]))
                    : Problems.NotFound())
            .WithName("GetJiraLinkHistory").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static IResult Answer<T, TDto>(IntegrationResult<T> result, Func<T, TDto> map) => result.Outcome switch
    {
        IntegrationOutcome.Ok => TypedResults.Ok(map(result.Value!)),
        IntegrationOutcome.NotFound => Problems.NotFound(),
        IntegrationOutcome.Invalid => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [result.Field ?? "body"] = [result.Detail ?? "Invalid."] }),
        IntegrationOutcome.Conflict => Problems.Conflict(result.Detail ?? "Conflict."),
        // Jira did not answer as expected: the gateway status, with the stable code for the screen.
        _ => TypedResults.Problem(statusCode: 502, title: "Jira unavailable", detail: result.Detail,
            extensions: new Dictionary<string, object?> { ["code"] = result.Code }),
    };

    private static ConnectionDto ToDto(JiraConnection c) => new(c.Id, c.BaseUrl, SnakeEnumPublic.ToWire(c.Deployment), c.AccountEmail, c.AccountName,
        c.TokenHint, c.ProjectKey, c.IssueType, c.Enabled, c.SyncIntervalMinutes, c.ServerVersion, c.LastCheckedAt, c.LastSyncAt, c.LastError, c.RetryAt,
        c.UpdatedAt);

    private static LinkDto ToDto(JiraLinkView v)
    {
        var l = v.Link;
        return new LinkDto(l.Id, l.TaskId, l.CampaignId, l.IssueKey, v.BrowseUrl, l.CreatedInJira, l.LinkedAt, l.LinkedBy, l.UnlinkedAt, l.UnlinkReason,
            l.StatusName, SnakeEnumPublic.ToWire(l.StatusCategory), l.Resolution, l.IssueUpdatedAt, l.LastSyncAt, l.LastError,
            SnakeEnumPublic.ToWire(v.TaskStatus), v.JiraDoneTaskOpen);
    }

    private static ObservationDto ToDto(JiraIssueObservation o) => new(o.Id, o.ObservedAt, o.StatusName, SnakeEnumPublic.ToWire(o.StatusCategory),
        o.Resolution, o.IssueUpdatedAt, o.Error);
}
