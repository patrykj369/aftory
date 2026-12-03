// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Integrations;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>The Dependency-Track adapter: connection, project mappings and synchronisation (FR-071, PSCP-040).</summary>
internal static class DependencyTrackEndpoints
{
    /// <summary>The connection holds a secret and decides where the server connects to: administrators only.</summary>
    private static readonly Role[] Administrators = [Role.Administrator];

    private static readonly Role[] Readers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    /// <summary>Which project feeds which release decides what findings a release gets: a security decision.</summary>
    private static readonly Role[] Deciders = [Role.Administrator, Role.SecurityManager];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ConnectBody(string? BaseUrl, string? ApiKey, int? SyncIntervalMinutes);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record UpdateBody(bool? Enabled, int? SyncIntervalMinutes);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record MappingBody(Guid? ProjectUuid, Guid? ReleaseId);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReasonBody(string? Reason);

    public sealed record ConnectionDto(Guid Id, string BaseUrl, string ApiKeyHint, bool Enabled, int SyncIntervalMinutes, string? ServerVersion,
        DateTimeOffset? LastCheckedAt, string? LastCheckError, DateTimeOffset UpdatedAt);

    public sealed record StatusDto(ConnectionDto? Connection, IReadOnlyList<string> AllowedBaseUrls);

    public sealed record SyncDto(Guid Id, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, string Outcome, string? Error, string? Detail, int Findings,
        int Suppressed, int Skipped, Guid? FindingImportId, string? ServerVersion, DateTimeOffset? AnalysedAt);

    public sealed record MappingDto(Guid Id, Guid ProjectUuid, string ProjectName, string? ProjectVersion, Guid ReleaseId, string ReleaseExternalId,
        string ReleaseVersionLabel, Guid ProductId, string ProductName, string Status, DateTimeOffset ProposedAt, Guid? ProposedBy, DateTimeOffset? ApprovedAt,
        Guid? ApprovedBy, DateTimeOffset? RetiredAt, string? RetireReason, DateTimeOffset? LastSyncAt, DateTimeOffset? LastSuccessAt, string? LastError,
        SyncDto? LastSync);

    public sealed record MappingListDto(IReadOnlyList<MappingDto> Items);

    public sealed record ProjectDto(Guid Uuid, string Name, string? Version, DateTimeOffset? LastBomImport, DateTimeOffset? LastVulnerabilityAnalysis,
        Guid? MappingId, string? MappingStatus, Guid? ReleaseId);

    public sealed record ProjectPageDto(IReadOnlyList<ProjectDto> Items, int Total, int Page);

    public sealed record SyncListDto(IReadOnlyList<SyncDto> Items);

    public sealed record QueuedDto(Guid JobId);

    public static IEndpointRouteBuilder MapDependencyTrackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/integrations/dependency-track", async (DependencyTrackService service, DependencyTrackOptions options, CancellationToken ct) =>
                TypedResults.Ok(new StatusDto(await service.ConnectionAsync(ct) is { } c ? ToDto(c) : null,
                    [.. options.AllowedBaseUrls.Select(DependencyTrackOptions.Normalise).OfType<string>()])))
            .WithName("GetDependencyTrack").WithTags("Integrations").RequireTenant(Readers);

        app.MapPut("/api/v1/integrations/dependency-track", async (ConnectBody body, MemberContext member, DependencyTrackService service,
                CancellationToken ct) =>
                Answer(await service.ConnectAsync(body.BaseUrl, body.ApiKey, body.SyncIntervalMinutes, member.UserId, ct), ToDto))
            .WithName("ConnectDependencyTrack").WithTags("Integrations").RequireTenant(Administrators);

        app.MapPatch("/api/v1/integrations/dependency-track", async (UpdateBody body, MemberContext member, DependencyTrackService service,
                CancellationToken ct) =>
                Answer(await service.UpdateAsync(body.Enabled, body.SyncIntervalMinutes, member.UserId, ct), ToDto))
            .WithName("UpdateDependencyTrack").WithTags("Integrations").RequireTenant(Administrators);

        app.MapGet("/api/v1/integrations/dependency-track/projects", async (int? page, DependencyTrackService service, CancellationToken ct) =>
            {
                var p = Math.Clamp(page ?? 1, 1, 10_000);
                return Answer(await service.ProjectsAsync(p, ct), v => new ProjectPageDto([.. v.Items.Select(ToDto)], v.Total, p));
            })
            .WithName("ListDependencyTrackProjects").WithTags("Integrations").RequireTenant(Readers);

        app.MapGet("/api/v1/integrations/dependency-track/mappings", async (DependencyTrackService service, CancellationToken ct) =>
                TypedResults.Ok(new MappingListDto([.. (await service.MappingsAsync(ct)).Select(ToDto)])))
            .WithName("ListDependencyTrackMappings").WithTags("Integrations").RequireTenant(Readers);

        app.MapPost("/api/v1/integrations/dependency-track/mappings", async (MappingBody body, MemberContext member, DependencyTrackService service,
                CancellationToken ct) =>
            {
                if (body.ProjectUuid is not { } project || body.ReleaseId is not { } release)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                    {
                        [body.ProjectUuid is null ? "projectUuid" : "releaseId"] = ["Required."],
                    });
                }

                var result = await service.ProposeAsync(project, release, member.UserId, ct);
                return result.Outcome == IntegrationOutcome.Ok
                    ? TypedResults.Created($"/api/v1/dependency-track-mappings/{result.Value!.Id}", ToDto((await service.MappingAsync(result.Value.Id, ct))!))
                    : Answer(result, _ => (object)null!);
            })
            .WithName("ProposeDependencyTrackMapping").WithTags("Integrations").RequireTenant(Readers);

        app.MapPost("/api/v1/dependency-track-mappings/{mappingId:guid}/approve", async (Guid mappingId, MemberContext member, DependencyTrackService service,
                CancellationToken ct) => await MappingAnswer(await service.ApproveAsync(mappingId, member.UserId, ct), service, ct))
            .WithName("ApproveDependencyTrackMapping").WithTags("Integrations").RequireTenant(Deciders);

        app.MapPost("/api/v1/dependency-track-mappings/{mappingId:guid}/retire", async (Guid mappingId, ReasonBody body, MemberContext member,
                DependencyTrackService service, CancellationToken ct) => await MappingAnswer(await service.RetireAsync(mappingId, body.Reason, member.UserId, ct), service, ct))
            .WithName("RetireDependencyTrackMapping").WithTags("Integrations").RequireTenant(Deciders);

        app.MapPost("/api/v1/dependency-track-mappings/{mappingId:guid}/sync", async (Guid mappingId, DependencyTrackService service, CancellationToken ct) =>
            {
                var result = await service.RequestSyncAsync(mappingId, ct);
                return result.Outcome == IntegrationOutcome.Ok
                    ? TypedResults.Accepted($"/api/v1/jobs/{result.Value!.Id}", new QueuedDto(result.Value.Id))
                    : Answer(result, _ => (object)null!);
            })
            .WithName("SyncDependencyTrackMapping").WithTags("Integrations").RequireTenant(Readers);

        app.MapGet("/api/v1/dependency-track-mappings/{mappingId:guid}/syncs", async (Guid mappingId, DependencyTrackService service, CancellationToken ct) =>
                await service.MappingAsync(mappingId, ct) is null
                    ? Problems.NotFound()
                    : TypedResults.Ok(new SyncListDto([.. (await service.SyncsAsync(mappingId, ct)).Select(ToDto)])))
            .WithName("ListDependencyTrackSyncs").WithTags("Integrations").RequireTenant(Readers);

        return app;
    }

    private static async Task<IResult> MappingAnswer(IntegrationResult<DependencyTrackMapping> result, DependencyTrackService service, CancellationToken ct) =>
        result.Outcome == IntegrationOutcome.Ok
            ? TypedResults.Ok(ToDto((await service.MappingAsync(result.Value!.Id, ct))!))
            : Answer(result, _ => (object)null!);

    private static IResult Answer<T, TDto>(IntegrationResult<T> result, Func<T, TDto> map) => result.Outcome switch
    {
        IntegrationOutcome.Ok => TypedResults.Ok(map(result.Value!)),
        IntegrationOutcome.NotFound => Problems.NotFound(),
        IntegrationOutcome.Invalid => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [result.Field ?? "body"] = [result.Detail ?? "Invalid."] }),
        IntegrationOutcome.Conflict => Problems.Conflict(result.Detail ?? "Conflict."),
        // Dependency-Track did not answer as expected: the gateway status, with the stable code for the screen.
        _ => TypedResults.Problem(statusCode: 502, title: "Dependency-Track unavailable", detail: result.Detail,
            extensions: new Dictionary<string, object?> { ["code"] = result.Code }),
    };

    private static ConnectionDto ToDto(DependencyTrackConnection c) => new(c.Id, c.BaseUrl, c.ApiKeyHint, c.Enabled, c.SyncIntervalMinutes, c.ServerVersion,
        c.LastCheckedAt, c.LastCheckError, c.UpdatedAt);

    private static SyncDto ToDto(DependencyTrackSync s) => new(s.Id, s.StartedAt, s.FinishedAt, SnakeEnumPublic.ToWire(s.Outcome), s.Error, s.Detail,
        s.Findings, s.Suppressed, s.Skipped, s.FindingImportId, s.ServerVersion, s.AnalysedAt);

    private static MappingDto ToDto(MappingView v)
    {
        var m = v.Mapping;
        return new MappingDto(m.Id, m.ProjectUuid, m.ProjectName, m.ProjectVersion, m.ReleaseId, v.ReleaseExternalId, v.ReleaseVersionLabel, v.ProductId,
            v.ProductName, SnakeEnumPublic.ToWire(m.Status), m.ProposedAt, m.ProposedBy, m.ApprovedAt, m.ApprovedBy, m.RetiredAt, m.RetireReason, m.LastSyncAt,
            m.LastSuccessAt, m.LastError, v.LastSync is { } s ? ToDto(s) : null);
    }

    private static ProjectDto ToDto(ProjectView v) => new(v.Project.Uuid, v.Project.Name, v.Project.Version, Ms(v.Project.LastBomImport),
        Ms(v.Project.LastVulnerabilityAnalysis), v.Mapping?.Id, v.Mapping is { } m ? SnakeEnumPublic.ToWire(m.Status) : null, v.Mapping?.ReleaseId);

    private static DateTimeOffset? Ms(long? ms) => ms is { } v ? DateTimeOffset.FromUnixTimeMilliseconds(v) : null;
}
