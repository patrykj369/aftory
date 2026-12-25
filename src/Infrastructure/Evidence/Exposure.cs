// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

/// <summary>One node of an installation with its evidence, its vulnerability state and the assessment that decided it.</summary>
public sealed record NodeExposure(Guid NodeId, string ExternalId, NodeEvidence Evidence, NodeVerdict Verdict, Assessment? Assessment);

public sealed record InstallationExposure(
    InstallationView Installation,
    InstallationResult Result,
    IReadOnlyList<NodeExposure> Nodes,
    int PolicyRevision,
    DateTimeOffset EvaluatedAt);

/// <summary>
/// The state of one vulnerability for installations and their nodes (FR-033) with every gap (FR-050), computed at read
/// time from the node engine (PSCP-023), the approved assessments and the confirmed topology. Nothing here is stored:
/// the result is derived (ADR-005), so a lapsed observation, scope or assessment shows at once.
/// </summary>
public sealed class Exposure(AftoryDbContext db, NodeEvaluator evaluator, InstalledBaseRegistry registry, EvidencePolicies policies,
    JoinedVulnerabilities joined, IClock clock)
{
    public async Task<IReadOnlyList<InstallationExposure>> EvaluateAsync(Guid vulnerabilityId, IReadOnlyCollection<Guid> installationIds,
        CancellationToken ct) => (await EvaluateAsync([vulnerabilityId], installationIds, ct))[vulnerabilityId];

    /// <summary>The same evaluation for several vulnerabilities; the evidence of the nodes is read once (PSCP-097).</summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<InstallationExposure>>> EvaluateAsync(IReadOnlyCollection<Guid> vulnerabilityIds,
        IReadOnlyCollection<Guid> installationIds, CancellationToken ct) =>
        EvaluateAsync(vulnerabilityIds, installationIds, releases => joined.AssessmentsAsync(vulnerabilityIds, releases, ct), ct);

    /// <summary>
    /// The same evaluation for a vulnerability that does not exist (a drill, PSCP-145): the evidence is real, only what is
    /// said about each release is supposed. Nothing is stored.
    /// </summary>
    public async Task<IReadOnlyList<InstallationExposure>> EvaluateSupposedAsync(Guid supposedId, IReadOnlyDictionary<Guid, EffectiveAssessment> supposed,
        IReadOnlyCollection<Guid> installationIds, CancellationToken ct) =>
        (await EvaluateAsync([supposedId], installationIds, _ => Task.FromResult<IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment>>(
            supposed.ToDictionary(p => (supposedId, p.Key), p => p.Value)), ct))[supposedId];

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<InstallationExposure>>> EvaluateAsync(IReadOnlyCollection<Guid> vulnerabilityIds,
        IReadOnlyCollection<Guid> installationIds,
        Func<IReadOnlyCollection<Guid>, Task<IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment>>> assessments, CancellationToken ct)
    {
        var views = await registry.FindInstallationsAsync(installationIds, ct);
        if (views.Count == 0)
        {
            return vulnerabilityIds.ToDictionary(v => v, _ => (IReadOnlyList<InstallationExposure>)[]);
        }

        var policy = await policies.CurrentAsync(ct);
        var ids = views.Select(v => v.Installation.Id).ToList();
        var nodes = await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId))
            .Select(n => new { n.Id, n.InstallationId, n.ExternalId }).ToListAsync(ct);
        var evidence = await evaluator.CurrentAsync([.. nodes.Select(n => n.Id)], ct);
        var evaluatedAt = evidence.Values.Select(e => e.EvaluatedAt).DefaultIfEmpty(clock.UtcNow).First();
        var releaseIds = evidence.Values.Select(e => e.Result.ReleaseId).OfType<Guid>().Distinct().ToList();
        var counting = await assessments(releaseIds);
        var byInstallation = nodes.ToLookup(n => n.InstallationId);

        IReadOnlyList<InstallationExposure> Evaluate(Guid vulnerabilityId) => [.. views.OrderBy(v => v.Installation.ExternalId, StringComparer.Ordinal).Select(view =>
        {
            var own = byInstallation[view.Installation.Id].Where(n => evidence.ContainsKey(n.Id)).Select(n =>
            {
                var e = evidence[n.Id];
                var effective = e.Result.ReleaseId is { } release ? counting.GetValueOrDefault((vulnerabilityId, release)) : null;
                var (state, reason) = NodeEngine.Operational(e.Result, effective);
                // Only an assessment that decided the state is shown as its basis.
                var basis = state is OperationalState.Fixed or OperationalState.NotAffected or OperationalState.Affected
                    || reason == "assessment_unknown" ? effective?.Basis : null;
                return new NodeExposure(n.Id, n.ExternalId, e, new NodeVerdict(n.Id, e.Result, state, reason, basis?.Id), basis);
            }).OrderBy(n => n.ExternalId, StringComparer.Ordinal).ToList();

            var result = InstallationAggregator.Aggregate(vulnerabilityId, view.Installation.Id, !view.Installation.InScope, view.Topology,
                view.LatestTopology?.ValidUntil, [.. own.Select(n => n.Verdict)]);
            return new InstallationExposure(view, result, own, policy.Revision, own.Count > 0 ? own[0].Evidence.EvaluatedAt : evaluatedAt);
        })];

        return vulnerabilityIds.Distinct().ToDictionary(v => v, Evaluate);
    }

    /// <summary>Installations that still count (not decommissioned), optionally of one product or customer, in external id order.</summary>
    public Task<List<Guid>> InstallationsInScopeAsync(Guid? productId, Guid? customerId, int limit, CancellationToken ct) =>
        db.Installations.AsNoTracking()
            .Where(i => i.Status != UnitStatus.Decommissioned && (productId == null || i.ProductId == productId)
                && (customerId == null || i.CustomerId == customerId))
            .OrderBy(i => i.ExternalId).ThenBy(i => i.Id).Select(i => i.Id).Take(limit).ToListAsync(ct);
}
