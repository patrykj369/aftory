// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.KnownIssues;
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

/// <summary>An installation in <see cref="ExposureStates"/>: whose it is and which releases its servers are known to run.</summary>
public sealed record ExposedInstallation(Guid Id, Guid CustomerId, IReadOnlyList<Guid> Releases);

/// <summary>
/// Only the states, for many vulnerabilities at once (PSCP-172): <c>States[v][i]</c> is the state of vulnerability
/// <c>v</c> on <c>Installations[i]</c>, the same that <see cref="Exposure.EvaluateAsync(Guid, IReadOnlyCollection{Guid}, CancellationToken)"/> gives.
/// </summary>
public sealed record ExposureStates(IReadOnlyList<ExposedInstallation> Installations, IReadOnlyDictionary<Guid, InstallationState[]> States);

/// <summary>
/// The state of one vulnerability for installations and their nodes (FR-033) with every gap (FR-050), computed at read
/// time from the node engine (PSCP-023), the approved assessments and the confirmed topology. Nothing here is stored:
/// the result is derived (ADR-005), so a lapsed observation, scope or assessment shows at once.
/// </summary>
public sealed class Exposure(AftoryDbContext db, NodeEvaluator evaluator, InstalledBaseRegistry registry, EvidencePolicies policies,
    JoinedVulnerabilities joined, KnownIssueAssessments issues, IClock clock)
{
    /// <summary>
    /// The state of one vulnerability or one known issue. For an issue "affected" means that a release with the fault runs
    /// there, and "fixed" that a release with the fix does; every rule of evidence is the same (ADR-047).
    /// </summary>
    public async Task<IReadOnlyList<InstallationExposure>> EvaluateAsync(Subject subject, IReadOnlyCollection<Guid> installationIds, CancellationToken ct) =>
        (await EvaluateAsync(subject.Kind, [subject.Id], installationIds, ct))[subject.Id];

    /// <summary>The same for several subjects of one kind; the evidence of the nodes is read once.</summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<InstallationExposure>>> EvaluateAsync(SubjectKind kind, IReadOnlyCollection<Guid> subjectIds,
        IReadOnlyCollection<Guid> installationIds, CancellationToken ct) => EvaluateAsync(subjectIds, installationIds, Decisions(kind, subjectIds, ct), ct);

    /// <summary>What counts for the releases of one subject right now: the approved decisions, joined identifiers included.</summary>
    public async Task<IReadOnlyDictionary<Guid, EffectiveAssessment>> DecidedAsync(Subject subject, IReadOnlyCollection<Guid> releaseIds, CancellationToken ct) =>
        (await Decisions(subject.Kind, [subject.Id], ct)(releaseIds)).Where(d => d.Key.VulnerabilityId == subject.Id).ToDictionary(d => d.Key.ReleaseId, d => d.Value);

    /// <summary>What people decided about releases, from the register the subjects belong to.</summary>
    private Func<IReadOnlyCollection<Guid>, Task<IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment>>> Decisions(SubjectKind kind,
        IReadOnlyCollection<Guid> ids, CancellationToken ct) => kind == SubjectKind.KnownIssue
            ? releases => issues.EffectiveAsync(ids, releases, ct)
            : releases => joined.AssessmentsAsync(ids, releases, ct);

    public async Task<IReadOnlyList<InstallationExposure>> EvaluateAsync(Guid vulnerabilityId, IReadOnlyCollection<Guid> installationIds,
        CancellationToken ct) => (await EvaluateAsync([vulnerabilityId], installationIds, ct))[vulnerabilityId];

    /// <summary>The same evaluation for several vulnerabilities; the evidence of the nodes is read once (PSCP-097).</summary>
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<InstallationExposure>>> EvaluateAsync(IReadOnlyCollection<Guid> vulnerabilityIds,
        IReadOnlyCollection<Guid> installationIds, CancellationToken ct) =>
        EvaluateAsync(SubjectKind.Vulnerability, vulnerabilityIds, installationIds, ct);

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
        if (await FactsAsync(installationIds, assessments, ct) is not { } facts)
        {
            return vulnerabilityIds.ToDictionary(v => v, _ => (IReadOnlyList<InstallationExposure>)[]);
        }

        IReadOnlyList<InstallationExposure> Evaluate(Guid vulnerabilityId) => [.. facts.Views.OrderBy(v => v.Installation.ExternalId, StringComparer.Ordinal).Select(view =>
            facts.Evaluate(vulnerabilityId, view))];

        return vulnerabilityIds.Distinct().ToDictionary(v => v, Evaluate);
    }

    /// <summary>
    /// The states alone, for lists and totals over everything that is known. A state follows from the servers' evidence, the
    /// server list and what counts for the releases that run there, so vulnerabilities with the same decisions for those
    /// releases share one evaluation of an installation; the time does not grow with every vulnerability.
    /// </summary>
    public Task<ExposureStates> StatesAsync(IReadOnlyCollection<Guid> vulnerabilityIds, IReadOnlyCollection<Guid> installationIds, CancellationToken ct) =>
        StatesAsync(SubjectKind.Vulnerability, vulnerabilityIds, installationIds, ct);

    /// <summary>The same for many vulnerabilities or many known issues.</summary>
    public async Task<ExposureStates> StatesAsync(SubjectKind kind, IReadOnlyCollection<Guid> vulnerabilityIds, IReadOnlyCollection<Guid> installationIds,
        CancellationToken ct)
    {
        var vulnerabilities = vulnerabilityIds.Distinct().ToList();
        if (await FactsAsync(installationIds, Decisions(kind, vulnerabilities, ct), ct) is not { } facts)
        {
            return new([], vulnerabilities.ToDictionary(v => v, _ => Array.Empty<InstallationState>()));
        }

        var installations = facts.Views.Select(v => new ExposedInstallation(v.Installation.Id, v.Installation.CustomerId, facts.Releases(v))).ToList();
        var states = vulnerabilities.ToDictionary(v => v, _ => new InstallationState[installations.Count]);
        foreach (var same in Enumerable.Range(0, installations.Count).GroupBy(i => string.Join('|', installations[i].Releases)))
        {
            var releases = installations[same.First()].Releases;
            var decisions = vulnerabilities.GroupBy(v => string.Join('|', releases.Select(r =>
                facts.Counting.GetValueOrDefault((v, r)) is { } e ? $"{e.Outcome}:{e.Disagree}" : "-"))).Select(g => g.ToList()).ToList();
            foreach (var i in same)
            {
                foreach (var alike in decisions)
                {
                    var state = facts.Evaluate(alike[0], facts.Views[i]).Result.State;
                    foreach (var vulnerability in alike)
                    {
                        states[vulnerability][i] = state;
                    }
                }
            }
        }

        return new(installations, states);
    }

    /// <summary>What an evaluation reads once for all its vulnerabilities; null when no installation is visible.</summary>
    private async Task<Facts?> FactsAsync(IReadOnlyCollection<Guid> installationIds,
        Func<IReadOnlyCollection<Guid>, Task<IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment>>> assessments, CancellationToken ct)
    {
        var views = await registry.FindInstallationsAsync(installationIds, ct);
        if (views.Count == 0)
        {
            return null;
        }

        var policy = await policies.CurrentAsync(ct);
        var ids = views.Select(v => v.Installation.Id).ToList();
        var nodes = await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId))
            .Select(n => new { n.Id, n.InstallationId, n.ExternalId }).ToListAsync(ct);
        var evidence = await evaluator.CurrentAsync([.. nodes.Select(n => n.Id)], ct);
        var evaluatedAt = evidence.Values.Select(e => e.EvaluatedAt).DefaultIfEmpty(clock.UtcNow).First();
        var counting = await assessments([.. evidence.Values.Select(e => e.Result.ReleaseId).OfType<Guid>().Distinct()]);
        return new(views, nodes.Where(n => evidence.ContainsKey(n.Id)).ToLookup(n => n.InstallationId, n => new NodeFacts(n.Id, n.ExternalId, evidence[n.Id])),
            counting, policy.Revision, evaluatedAt);
    }

    private sealed record NodeFacts(Guid Id, string ExternalId, NodeEvidence Evidence);

    private sealed record Facts(IReadOnlyList<InstallationView> Views, ILookup<Guid, NodeFacts> Nodes,
        IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment> Counting, int PolicyRevision, DateTimeOffset EvaluatedAt)
    {
        public IReadOnlyList<Guid> Releases(InstallationView view) =>
            [.. Nodes[view.Installation.Id].Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().Order()];

        public InstallationExposure Evaluate(Guid vulnerabilityId, InstallationView view)
        {
            var own = Nodes[view.Installation.Id].Select(n =>
            {
                var e = n.Evidence;
                var effective = e.Result.ReleaseId is { } release ? Counting.GetValueOrDefault((vulnerabilityId, release)) : null;
                var (state, reason) = NodeEngine.Operational(e.Result, effective);
                // Only an assessment that decided the state is shown as its basis.
                var basis = state is OperationalState.Fixed or OperationalState.NotAffected or OperationalState.Affected
                    || reason == "assessment_unknown" ? effective?.Basis : null;
                return new NodeExposure(n.Id, n.ExternalId, e, new NodeVerdict(n.Id, e.Result, state, reason, basis?.Id), basis);
            }).OrderBy(n => n.ExternalId, StringComparer.Ordinal).ToList();

            var result = InstallationAggregator.Aggregate(vulnerabilityId, view.Installation.Id, !view.Installation.InScope, view.Topology,
                view.LatestTopology?.ValidUntil, [.. own.Select(n => n.Verdict)]);
            return new InstallationExposure(view, result, own, PolicyRevision, own.Count > 0 ? own[0].Evidence.EvaluatedAt : EvaluatedAt);
        }
    }

    /// <summary>Installations that still count (not decommissioned), optionally of one product or customer, in external id order.</summary>
    public Task<List<Guid>> InstallationsInScopeAsync(Guid? productId, Guid? customerId, int limit, CancellationToken ct) =>
        db.Installations.AsNoTracking()
            .Where(i => i.Status != UnitStatus.Decommissioned && (productId == null || i.ProductId == productId)
                && (customerId == null || i.CustomerId == customerId))
            .OrderBy(i => i.ExternalId).ThenBy(i => i.Id).Select(i => i.Id).Take(limit).ToListAsync(ct);
}
