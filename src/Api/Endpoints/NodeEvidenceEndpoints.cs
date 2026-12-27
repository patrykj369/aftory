// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>What is running on a node and how sure Aftory is, computed at read time (FR-044–046, PSCP-023).</summary>
internal static class NodeEvidenceEndpoints
{
    public sealed record ReleaseRef(Guid Id, string ExternalId, string VersionLabel);

    public sealed record NodeEvidenceDto(Guid NodeId, Guid InstallationId, string State, ReleaseRef? Release, DateTimeOffset? ValidUntil,
        IReadOnlyList<string> Reasons, IReadOnlyList<Guid> InputObservationIds, string Algorithm, int PolicyRevision, DateTimeOffset EvaluatedAt);

    public sealed record RecordedEvaluationDto(Guid Id, string State, Guid? ReleaseId, DateTimeOffset? ValidUntil, IReadOnlyList<string> Reasons,
        IReadOnlyList<Guid> InputObservationIds, string Algorithm, int PolicyRevision, string Trigger, DateTimeOffset EvaluatedAt);

    public sealed record AssessmentRef(Guid Id, int Revision, string Outcome);

    public sealed record VulnerabilityStateDto(string VulnerabilityId, string State, string Reason, AssessmentRef? Assessment);

    public sealed record NodeEvidenceDetailDto(NodeEvidenceDto Current, VulnerabilityStateDto? Vulnerability, IReadOnlyList<RecordedEvaluationDto> History);

    public static IEndpointRouteBuilder MapNodeEvidenceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/nodes/{nodeId:guid}/evidence-state", async (Guid nodeId, string? vulnerabilityId, NodeEvaluator evaluator, JoinedVulnerabilities joined, AftoryDbContext db,
                CancellationToken ct) =>
            {
                var current = await evaluator.CurrentAsync([nodeId], ct);
                if (!current.TryGetValue(nodeId, out var evidence))
                {
                    return Problems.NotFound();
                }

                var releases = await ReleasesAsync(db, [evidence], ct);
                VulnerabilityStateDto? vulnerability = null;
                if (vulnerabilityId is not null)
                {
                    var v = await db.Vulnerabilities.AsNoTracking().SingleOrDefaultAsync(x => x.Identifier == vulnerabilityId, ct);
                    if (v is null)
                    {
                        return Problems.Validation("vulnerabilityId", "Not a vulnerability known to this organisation.");
                    }

                    var effective = evidence.Result.ReleaseId is { } release
                        ? (await joined.AssessmentsAsync(v.Id, [release], ct)).GetValueOrDefault(release)
                        : null;
                    var assessment = effective?.Outcome is null ? null : effective.Basis;
                    var (state, reason) = NodeEngine.Operational(evidence.Result, effective);
                    vulnerability = new VulnerabilityStateDto(v.Identifier, SnakeEnumPublic.ToWire(state), reason,
                        assessment is null ? null : new AssessmentRef(assessment.Id, assessment.Revision, SnakeEnumPublic.ToWire(assessment.Outcome)));
                }

                var history = await evaluator.HistoryAsync(nodeId, 20, ct);
                return TypedResults.Ok(new NodeEvidenceDetailDto(ToDto(evidence, releases), vulnerability, [.. history.Select(h => new RecordedEvaluationDto(
                    h.Id, SnakeEnumPublic.ToWire(h.State), h.ReleaseId, h.ValidUntil, h.Reasons, h.InputObservationIds, h.Algorithm, h.PolicyRevision,
                    h.Trigger, h.EvaluatedAt))]));
            })
            .WithName("GetNodeEvidenceState").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/node-evidence", async (Guid installationId, NodeEvaluator evaluator, AftoryDbContext db,
                CancellationToken ct) =>
            {
                if (!await db.Installations.AnyAsync(i => i.Id == installationId, ct))
                {
                    return Problems.NotFound();
                }

                var nodes = await db.Nodes.Where(n => n.InstallationId == installationId).Select(n => n.Id).ToListAsync(ct);
                var current = await evaluator.CurrentAsync(nodes, ct);
                var releases = await ReleasesAsync(db, current.Values, ct);
                return TypedResults.Ok(new { items = current.Values.Select(e => ToDto(e, releases)).ToList() });
            })
            .WithName("ListInstallationNodeEvidence").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static Task<Dictionary<Guid, ReleaseRef>> ReleasesAsync(AftoryDbContext db, IEnumerable<NodeEvidence> evidence, CancellationToken ct)
    {
        var ids = evidence.Where(e => e.Result.ReleaseId is not null).Select(e => e.Result.ReleaseId!.Value).Distinct().ToList();
        return db.Releases.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new ReleaseRef(r.Id, r.ExternalId, r.VersionLabel))
            .ToDictionaryAsync(r => r.Id, ct);
    }

    private static NodeEvidenceDto ToDto(NodeEvidence e, Dictionary<Guid, ReleaseRef> releases) =>
        new(e.NodeId, e.InstallationId, SnakeEnumPublic.ToWire(e.Result.State),
            e.Result.ReleaseId is { } r ? releases.GetValueOrDefault(r) : null, e.Result.ValidUntil, e.Result.Reasons, e.Result.Inputs,
            NodeEngine.Algorithm, e.PolicyRevision, e.EvaluatedAt);
}
