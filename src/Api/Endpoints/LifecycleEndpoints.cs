// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Products;

namespace Aftory.Api.Endpoints;

/// <summary>Release lifecycle: support and end of support, channels, recommended release, deadlines, revisions (FR-025/027, PSCP-046, docs/42).</summary>
internal static class LifecycleEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReleaseBody(Guid? ReleaseId, DateTimeOffset? SupportUntil);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ChannelBody(string? Name, bool? IsDefault, List<ReleaseBody>? Releases, Guid? RecommendedReleaseId, List<Guid>? AllowedReleaseIds,
        DateTimeOffset? UpdateDeadline);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ExceptionBody(Guid? InstallationId, Guid? ReleaseId, DateTimeOffset? Until, string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PolicyBody(DateTimeOffset? EffectiveFrom, List<ChannelBody>? Channels, List<ExceptionBody>? Exceptions, string? Note);

    public sealed record ReleaseDto(Guid ReleaseId, DateTimeOffset? SupportUntil);

    public sealed record ChannelDto(string Name, bool IsDefault, IReadOnlyList<ReleaseDto> Releases, Guid? RecommendedReleaseId,
        IReadOnlyList<Guid> AllowedReleaseIds, DateTimeOffset? UpdateDeadline);

    public sealed record ExceptionDto(Guid InstallationId, Guid ReleaseId, DateTimeOffset Until, string Reason);

    public sealed record PolicyDto(Guid Id, Guid ProductId, int Revision, DateTimeOffset EffectiveFrom, bool InEffect, IReadOnlyList<ChannelDto> Channels,
        IReadOnlyList<ExceptionDto> Exceptions, string? Note, DateTimeOffset CreatedAt, Guid? ApprovedBy);

    public sealed record PolicyView(PolicyDto? InEffect, int LatestRevision, IReadOnlyList<PolicyDto> Revisions, DateTimeOffset EvaluatedAt);

    public sealed record VerdictDto(string? Channel, string SupportState, string UpdateState, IReadOnlyList<string> Reasons, int? PolicyRevision,
        DateTimeOffset? SupportUntil, Guid? RecommendedReleaseId, DateTimeOffset? UpdateDeadline, DateTimeOffset? ExceptionUntil);

    public sealed record ReleaseRefDto(Guid Id, string ReleaseExternalId, string VersionLabel);

    public sealed record ReleaseRowDto(ReleaseRefDto Release, IReadOnlyList<VerdictDto> Channels);

    public sealed record ProductLifecycleDto(Guid ProductId, int? PolicyRevision, IReadOnlyList<string> Channels, IReadOnlyList<ReleaseRowDto> Releases,
        DateTimeOffset EvaluatedAt);

    public sealed record NodeLifecycleDto(Guid NodeId, string NodeExternalId, string EvidenceState, ReleaseRefDto? Release, VerdictDto Verdict);

    public sealed record InstallationLifecycleDto(Guid InstallationId, Guid ProductId, string? Channel, string SupportState, string UpdateState,
        int? PolicyRevision, IReadOnlyList<NodeLifecycleDto> Nodes, DateTimeOffset EvaluatedAt);

    // Saving a revision approves it, so only the roles that may approve policies write (docs/42 "Decyzje").
    private static readonly Role[] Approvers = [Role.Administrator, Role.SecurityManager];

    public static IEndpointRouteBuilder MapLifecycleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/products/{productId:guid}/lifecycle-policy", async (Guid productId, DateTimeOffset? at, HttpResponse response,
                ReleaseLifecycle lifecycle, IClock clock, CancellationToken ct) =>
            {
                var when = at ?? clock.UtcNow;
                if (await lifecycle.HistoryAsync(productId, when, ct) is not { } history)
                {
                    return Problems.NotFound();
                }

                response.Headers.ETag = Tag(history.LatestRevision);
                return TypedResults.Ok(View(history, when));
            })
            .WithName("GetLifecyclePolicy").WithTags("Release lifecycle").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/products/{productId:guid}/lifecycle-policy", async (Guid productId, PolicyBody body, HttpRequest request, HttpResponse response,
                MemberContext member, ReleaseLifecycle lifecycle, IClock clock, CancellationToken ct) =>
            {
                if (IfMatch(request) is not { } expected)
                {
                    return TypedResults.Problem(statusCode: 428, title: "Precondition required",
                        detail: "Send If-Match with the latest policy revision you are changing (\"0\" when the product has none).");
                }

                var input = new LifecyclePolicyInput(body.EffectiveFrom,
                    body.Channels?.Select(c => c is null ? null! : new LifecycleChannelInput(c.Name, c.IsDefault,
                        c.Releases?.Select(r => r is null ? null! : new LifecycleReleaseInput(r.ReleaseId, r.SupportUntil)).ToList(),
                        c.RecommendedReleaseId, c.AllowedReleaseIds, c.UpdateDeadline)).ToList(),
                    body.Exceptions?.Select(e => e is null ? null! : new LifecycleExceptionInput(e.InstallationId, e.ReleaseId, e.Until, e.Reason)).ToList(),
                    body.Note);
                var result = await lifecycle.ReviseAsync(productId, expected, input, member.UserId, ct);
                if (result.Outcome == LifecycleOutcome.NotFound)
                {
                    return Problems.NotFound();
                }

                response.Headers.ETag = Tag(result.LatestRevision);
                return result.Outcome switch
                {
                    LifecycleOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value })),
                    LifecycleOutcome.Conflict => TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                        detail: $"The policy changed meanwhile; the latest revision is {result.LatestRevision.ToString(CultureInfo.InvariantCulture)}."),
                    _ => (IResult)TypedResults.Ok(ToDto(result.Policy!, clock.UtcNow, null)),
                };
            })
            .WithName("ReviseLifecyclePolicy").WithTags("Release lifecycle").RequireTenant(Approvers).WithinProducts();

        app.MapGet("/api/v1/products/{productId:guid}/lifecycle", async (Guid productId, DateTimeOffset? at, ReleaseLifecycle lifecycle, IClock clock,
                CancellationToken ct) =>
            {
                if (await lifecycle.ProductAsync(productId, at ?? clock.UtcNow, ct) is not { } view)
                {
                    return Problems.NotFound();
                }

                return TypedResults.Ok(new ProductLifecycleDto(productId, view.Policy.InEffect?.Revision, view.Channels,
                    view.Releases.Select(r => new ReleaseRowDto(Ref(r.Release), r.Channels.Select(ToDto).ToList())).ToList(), view.EvaluatedAt));
            })
            .WithName("GetProductLifecycle").WithTags("Release lifecycle").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/lifecycle", async (Guid installationId, DateTimeOffset? at, ReleaseLifecycle lifecycle,
                IClock clock, CancellationToken ct) =>
            {
                if (await lifecycle.InstallationAsync(installationId, at ?? clock.UtcNow, ct) is not { } view)
                {
                    return Problems.NotFound();
                }

                return TypedResults.Ok(new InstallationLifecycleDto(view.InstallationId, view.ProductId, view.Channel, SnakeEnumPublic.ToWire(view.Support),
                    SnakeEnumPublic.ToWire(view.Update), view.PolicyRevision,
                    view.Nodes.Select(n => new NodeLifecycleDto(n.NodeId, n.NodeExternalId, SnakeEnumPublic.ToWire(n.Evidence),
                        n.Release is null ? null : Ref(n.Release), ToDto(n.Verdict))).ToList(), view.EvaluatedAt));
            })
            .WithName("GetInstallationLifecycle").WithTags("Release lifecycle").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static PolicyView View(LifecyclePolicyHistory history, DateTimeOffset at) =>
        new(history.InEffect is { } p ? ToDto(p, at, history.InEffect) : null, history.LatestRevision,
            history.Revisions.Select(r => ToDto(r, at, history.InEffect)).ToList(), at);

    private static PolicyDto ToDto(ReleaseLifecyclePolicy p, DateTimeOffset at, ReleaseLifecyclePolicy? inEffect) =>
        new(p.Id, p.ProductId, p.Revision, p.EffectiveFrom, inEffect is null ? p.EffectiveFrom <= at : inEffect.Id == p.Id,
            p.Channels.Select(c => new ChannelDto(c.Name, c.IsDefault, c.Releases.Select(r => new ReleaseDto(r.ReleaseId, r.SupportUntil)).ToList(),
                c.RecommendedReleaseId, c.AllowedReleaseIds, c.UpdateDeadline)).ToList(),
            p.Exceptions.Select(e => new ExceptionDto(e.InstallationId, e.ReleaseId, e.Until, e.Reason)).ToList(), p.Note, p.CreatedAt, p.CreatedBy);

    private static VerdictDto ToDto(LifecycleVerdict v) =>
        new(v.Channel, SnakeEnumPublic.ToWire(v.Support), SnakeEnumPublic.ToWire(v.Update), v.Reasons, v.PolicyRevision, v.SupportUntil,
            v.RecommendedReleaseId, v.UpdateDeadline, v.ExceptionUntil);

    private static ReleaseRefDto Ref(LifecycleReleaseRef r) => new(r.Id, r.ExternalId, r.VersionLabel);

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
