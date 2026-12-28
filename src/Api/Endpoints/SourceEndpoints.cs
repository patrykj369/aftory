// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>Evidence sources, their scope, node identities and credentials, and the evidence policy (FR-040, PSCP-020).</summary>
internal static class SourceEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SourceBody(string? Name, string? Type, string? Description, IReadOnlyList<string>? AllowedKinds, bool? ApplyInstalledBase = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ScopeBody(IReadOnlyList<Guid>? InstallationIds, IReadOnlyList<Guid>? NodeIds);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReasonBody(string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CredentialBody(int? ExpiresInDays);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NodeIdentityBody(string? ExternalRef, Guid? NodeId);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PolicyBody(int? RuntimeValidityHours, int? FutureToleranceSeconds, int? ConflictWindowMinutes, IReadOnlyList<string>? RuntimeMethods,
        string? Note, bool? SignedOfflineReports = null);

    public sealed record SourceDto(Guid Id, string Name, string Type, string? Description, string Status, IReadOnlyList<string> AllowedKinds,
        DateTimeOffset CreatedAt, DateTimeOffset StatusChangedAt, string? StatusReason, DateTimeOffset? LastSeenAt, int TrustRevision,
        int ScopeEntries, int UsableCredentials, int NodeIdentities, bool ApplyInstalledBase);

    public sealed record ScopeEntryDto(Guid InstallationId, string InstallationExternalId, Guid? NodeId, string? NodeExternalId);

    public sealed record NodeIdentityDto(Guid Id, string ExternalRef, Guid NodeId, string NodeExternalId, Guid InstallationId, string InstallationExternalId,
        DateTimeOffset CreatedAt);

    public sealed record CredentialDto(Guid Id, string Prefix, DateTimeOffset CreatedAt, DateTimeOffset? ExpiresAt, DateTimeOffset? RevokedAt,
        DateTimeOffset? LastUsedAt, string State);

    public sealed record SourceDetailDto(SourceDto Source, IReadOnlyList<ScopeEntryDto> Scope, IReadOnlyList<NodeIdentityDto> NodeIdentities,
        IReadOnlyList<CredentialDto> Credentials);

    public sealed record IssuedCredentialDto(CredentialDto Credential, string Token);

    public sealed record PolicyDto(int Revision, int RuntimeValidityHours, int FutureToleranceSeconds, int ConflictWindowMinutes,
        IReadOnlyList<string> RuntimeMethods, string? Note, DateTimeOffset? CreatedAt, bool IsDefault, bool SignedOfflineReports);

    public sealed record PolicyView(PolicyDto Current, IReadOnlyList<PolicyDto> History);

    public sealed record IntegrationSelfDto(Guid SourceId, string Name, string Status, IReadOnlyList<string> AllowedKinds, int TrustRevision,
        string CredentialPrefix, DateTimeOffset? CredentialExpiresAt, bool AcceptsObservations);

    public sealed record IntegrationObservationDto(string EventId, DateTimeOffset ReceivedAt, string Validation, IReadOnlyList<string> ValidationReasons,
        DryRunRecognition? Recognition);

    public sealed record IntegrationLatestDto(IntegrationObservationDto? Observation);

    private static readonly Role[] Readers = [Role.Administrator, Role.SecurityManager];

    public static IEndpointRouteBuilder MapSourceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/sources", async (SourceRegistry registry, CancellationToken ct) =>
                TypedResults.Ok(new { items = (await registry.ListAsync(ct)).Select(s => ToDto(s.Source, s.ScopeEntries, s.UsableCredentials, s.NodeIdentities)) }))
            .WithName("ListSources").WithTags("Evidence sources").RequireTenant(Readers);

        app.MapPost("/api/v1/sources", async (SourceBody body, MemberContext member, SourceRegistry registry, IClock time, CancellationToken ct) =>
            {
                if (Input(body) is not { } input)
                {
                    return BadType();
                }

                var result = await registry.CreateAsync(input, member.UserId, ct);
                return result.Ok
                    ? TypedResults.Created($"/api/v1/sources/{result.Value!.Id}", await DetailAsync(registry, result.Value.Id, time, ct))
                    : Failure(result);
            })
            .WithName("CreateSource").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapGet("/api/v1/sources/{sourceId:guid}", async (Guid sourceId, SourceRegistry registry, IClock time, CancellationToken ct) =>
                await DetailAsync(registry, sourceId, time, ct) is { } detail ? TypedResults.Ok(detail) : Problems.NotFound())
            .WithName("GetSource").WithTags("Evidence sources").RequireTenant(Readers);

        app.MapPut("/api/v1/sources/{sourceId:guid}", async (Guid sourceId, SourceBody body, MemberContext member, SourceRegistry registry, IClock time,
                CancellationToken ct) =>
            {
                if (Input(body) is not { } input)
                {
                    return BadType();
                }

                return await Respond(registry, sourceId, await registry.UpdateAsync(sourceId, input, member.UserId, ct), time, ct);
            })
            .WithName("UpdateSource").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPut("/api/v1/sources/{sourceId:guid}/scope", async (Guid sourceId, ScopeBody body, MemberContext member, SourceRegistry registry, IClock time,
                CancellationToken ct) =>
                await Respond(registry, sourceId,
                    await registry.SetScopeAsync(sourceId, body.InstallationIds ?? [], body.NodeIds ?? [], member.UserId, ct), time, ct))
            .WithName("SetSourceScope").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/sources/{sourceId:guid}/activate", async (Guid sourceId, MemberContext member, SourceRegistry registry, IClock time,
                CancellationToken ct) =>
                await Respond(registry, sourceId, await registry.ActivateAsync(sourceId, member.UserId, ct), time, ct))
            .WithName("ActivateSource").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/sources/{sourceId:guid}/suspend", async (Guid sourceId, ReasonBody body, MemberContext member, SourceRegistry registry, IClock time,
                CancellationToken ct) =>
                await Respond(registry, sourceId, await registry.SuspendAsync(sourceId, body.Reason ?? "", member.UserId, ct), time, ct))
            .WithName("SuspendSource").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/sources/{sourceId:guid}/revoke", async (Guid sourceId, ReasonBody body, MemberContext member, SourceRegistry registry, IClock time,
                CancellationToken ct) =>
                await Respond(registry, sourceId, await registry.RevokeAsync(sourceId, body.Reason ?? "", member.UserId, ct), time, ct))
            .WithName("RevokeSource").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/sources/{sourceId:guid}/credentials", async (Guid sourceId, CredentialBody? body, MemberContext member, SourceRegistry registry,
                IClock time, CancellationToken ct) =>
            {
                var result = await registry.IssueCredentialAsync(sourceId, body?.ExpiresInDays, member.UserId, ct);
                return result.Ok
                    ? TypedResults.Created($"/api/v1/sources/{sourceId}",
                        new IssuedCredentialDto(ToDto(result.Value!.Credential, time.UtcNow), result.Value.Token))
                    : Failure(result);
            })
            .WithName("IssueSourceCredential").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/sources/{sourceId:guid}/credentials/{credentialId:guid}/revoke", async (Guid sourceId, Guid credentialId, MemberContext member,
                SourceRegistry registry, IClock time, CancellationToken ct) =>
            {
                var result = await registry.RevokeCredentialAsync(sourceId, credentialId, member.UserId, ct);
                return result.Ok ? TypedResults.Ok(ToDto(result.Value!, time.UtcNow)) : Failure(result);
            })
            .WithName("RevokeSourceCredential").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/sources/{sourceId:guid}/node-identities", async (Guid sourceId, NodeIdentityBody body, MemberContext member, SourceRegistry registry,
                IClock time, CancellationToken ct) =>
            {
                if (body.NodeId is not { } nodeId)
                {
                    return Problems.Validation("nodeId", "Required.");
                }

                var result = await registry.AddNodeIdentityAsync(sourceId, body.ExternalRef ?? "", nodeId, member.UserId, ct);
                return result.Ok
                    ? TypedResults.Created($"/api/v1/sources/{sourceId}", await DetailAsync(registry, sourceId, time, ct))
                    : Failure(result);
            })
            .WithName("AddSourceNodeIdentity").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapDelete("/api/v1/sources/{sourceId:guid}/node-identities/{mappingId:guid}", async (Guid sourceId, Guid mappingId, MemberContext member,
                SourceRegistry registry, CancellationToken ct) =>
            {
                var result = await registry.RemoveNodeIdentityAsync(sourceId, mappingId, member.UserId, ct);
                return result.Ok ? TypedResults.NoContent() : Failure(result);
            })
            .WithName("RemoveSourceNodeIdentity").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        // FR-074: what each integration last did, computed on the server (docs/40).
        app.MapGet("/api/v1/integrations/status", async (IntegrationHealth health, CancellationToken ct) => TypedResults.Ok(await health.GetAsync(ct)))
            .WithName("GetIntegrationStatus").WithTags("Evidence sources").RequireTenant(Readers);

        app.MapGet("/api/v1/sources/{sourceId:guid}/health", async (Guid sourceId, IntegrationHealth health, CancellationToken ct) =>
                await health.SourceAsync(sourceId, ct) is { } h ? Results.Ok(h) : Problems.NotFound())
            .WithName("GetSourceHealth").WithTags("Evidence sources").RequireTenant(Readers);

        app.MapGet("/api/v1/evidence-policy", async (HttpResponse response, MemberContext member, EvidencePolicies policies, CancellationToken ct) =>
            {
                // The rules hold for every product; the notes are free text and may name products outside the member's limit (docs/104 §5).
                PolicyDto Shown(PolicyDto policy) => member.Products is null ? policy : policy with { Note = null };
                var current = await policies.CurrentAsync(ct);
                response.Headers.ETag = Tag(current.Revision);
                return TypedResults.Ok(new PolicyView(Shown(ToDto(current)), (await policies.HistoryAsync(ct)).Select(p => Shown(ToDto(p))).ToList()));
            })
            .WithName("GetEvidencePolicy").WithTags("Evidence sources").RequireTenant(Readers).WithinProducts();

        app.MapPut("/api/v1/evidence-policy", async (PolicyBody body, HttpRequest request, HttpResponse response, MemberContext member,
                EvidencePolicies policies, CancellationToken ct) =>
            {
                if (IfMatch(request) is not { } expected)
                {
                    return TypedResults.Problem(statusCode: 428, title: "Precondition required",
                        detail: "Send If-Match with the policy revision you are changing (\"0\" for the defaults).");
                }

                var result = await policies.ReviseAsync(expected, new EvidencePolicyInput(body.RuntimeValidityHours ?? 0, body.FutureToleranceSeconds ?? -1,
                    body.ConflictWindowMinutes ?? 0, body.RuntimeMethods ?? [], body.Note, body.SignedOfflineReports ?? false), member.UserId, ct);
                response.Headers.ETag = Tag(result.CurrentRevision);
                return result.Outcome switch
                {
                    SourceOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value })),
                    SourceOutcome.Conflict => TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                        detail: $"The policy changed meanwhile; the current revision is {result.CurrentRevision}."),
                    _ => (IResult)TypedResults.Ok(ToDto(result.Policy!)),
                };
            })
            .WithName("ReviseEvidencePolicy").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        // For an integration to check its credential and what it is allowed to send.
        app.MapGet("/api/v1/integration/source", (SourceContext context) =>
            {
                var source = context.Source!;
                var credential = context.Credential!;
                return TypedResults.Ok(new IntegrationSelfDto(source.Id, source.Name, SnakeEnumPublic.ToWire(source.Status), source.AllowedKinds,
                    source.TrustRevision, credential.Prefix, credential.ExpiresAt, source.Status == SourceStatus.Active && source.AllowedKinds.Count > 0));
            })
            .WithName("GetIntegrationSource").WithTags("Evidence").RequireSource();

        // What became of the newest event this source sent, for aftory-connect to tell the person at the keyboard (PSCP-165, docs/107).
        app.MapGet("/api/v1/integration/observations/latest", async (SourceContext context, EventIngest ingest, CancellationToken ct) =>
            {
                var view = (await ingest.RecentAsync(context.Source!.Id, null, 1, ct)).FirstOrDefault();
                return TypedResults.Ok(new IntegrationLatestDto(view is null ? null : new(view.Observation.EventId, view.Observation.ReceivedAt,
                    SnakeEnumPublic.ToWire(view.Observation.Validation), view.Observation.ValidationReasons,
                    view.Recognition is not { } r ? null : new(SnakeEnumPublic.ToWire(r.Status), view.ReleaseExternalId, SnakeEnumPublic.ToWire(r.Quality), r.Reasons))));
            })
            .WithName("GetIntegrationLatestObservation").WithTags("Evidence").RequireSource();

        return app;
    }

    private static SourceInput? Input(SourceBody body)
    {
        foreach (var type in Enum.GetValues<SourceType>())
        {
            if (SnakeEnumPublic.ToWire(type) == body.Type)
            {
                return new SourceInput(body.Name ?? "", type, body.Description, body.AllowedKinds ?? [], body.ApplyInstalledBase ?? false);
            }
        }

        return null;
    }

    private static IResult BadType() => Problems.Validation("type", "One of collector, pipeline, monitoring, other.");

    private static async Task<IResult> Respond(SourceRegistry registry, Guid sourceId, SourceResult<Source> result, IClock time, CancellationToken ct) =>
        result.Ok ? TypedResults.Ok(await DetailAsync(registry, sourceId, time, ct)) : Failure(result);

    private static IResult Failure<T>(SourceResult<T> result) => result.Outcome switch
    {
        SourceOutcome.NotFound => Problems.NotFound(),
        SourceOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value })),
        _ => Problems.Conflict(result.Problem ?? "Conflict."),
    };

    private static async Task<SourceDetailDto?> DetailAsync(SourceRegistry registry, Guid sourceId, IClock time, CancellationToken ct)
    {
        if (await registry.FindAsync(sourceId, ct) is not { } d)
        {
            return null;
        }

        var now = time.UtcNow;
        return new SourceDetailDto(
            ToDto(d.Source, d.Scope.Count, d.Credentials.Count(c => c.IsUsable(now)), d.NodeIdentities.Count),
            d.Scope.Select(e => new ScopeEntryDto(e.InstallationId, e.InstallationExternalId, e.NodeId, e.NodeExternalId)).ToList(),
            d.NodeIdentities.Select(m => new NodeIdentityDto(m.Identity.Id, m.Identity.ExternalRef, m.Identity.NodeId, m.NodeExternalId, m.InstallationId,
                m.InstallationExternalId, m.Identity.CreatedAt)).ToList(),
            d.Credentials.Select(c => ToDto(c, now)).ToList());
    }

    private static SourceDto ToDto(Source s, int scope, int credentials, int identities) =>
        new(s.Id, s.Name, SnakeEnumPublic.ToWire(s.Type), s.Description, SnakeEnumPublic.ToWire(s.Status), s.AllowedKinds, s.CreatedAt, s.StatusChangedAt,
            s.StatusReason, s.LastSeenAt, s.TrustRevision, scope, credentials, identities, s.ApplyInstalledBase);

    private static CredentialDto ToDto(SourceCredential c, DateTimeOffset now) =>
        new(c.Id, c.Prefix, c.CreatedAt, c.ExpiresAt, c.RevokedAt, c.LastUsedAt,
            c.RevokedAt is not null ? "revoked" : c.ExpiresAt is { } e && e <= now ? "expired" : "active");

    private static PolicyDto ToDto(EvidencePolicy p) =>
        new(p.Revision, p.RuntimeValidityHours, p.FutureToleranceSeconds, p.ConflictWindowMinutes, p.RuntimeMethods, p.Note,
            p.Revision == 0 ? null : p.CreatedAt, p.Revision == 0, p.SignedOfflineReports);

    private static string Tag(int revision) => $"\"{revision.ToString(CultureInfo.InvariantCulture)}\"";

    private static int? IfMatch(HttpRequest request)
    {
        var value = request.Headers.IfMatch.ToString().Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return int.TryParse(value.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
