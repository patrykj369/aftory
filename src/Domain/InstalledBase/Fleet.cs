// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;

namespace Aftory.Domain.InstalledBase;

/// <summary>How current the knowledge about an installation is (FR-026). Independent of any vulnerability.</summary>
public enum Freshness
{
    /// <summary>Every node in scope has a current verified observation.</summary>
    Fresh = 1,
    /// <summary>The newest observation of some node is older than the evidence policy allows.</summary>
    Stale,
    /// <summary>Observations of some node disagree.</summary>
    Conflict,
    /// <summary>Some node has an observation that does not identify a release, needs review or was invalidated by a change.</summary>
    Unverified,
    /// <summary>Some node in scope has no usable observation at all, or no node is in scope.</summary>
    Missing,
}

/// <summary>Whether the nodes of an installation run what they should together (FR-028).</summary>
public enum Consistency
{
    /// <summary>Every node in scope verifiably runs the same release.</summary>
    Consistent = 1,
    /// <summary>Nodes run different releases, all within an explicit rollout of the lifecycle policy (recommended, allowed, or due before a deadline).</summary>
    Rollout,
    /// <summary>Nodes run different releases outside the policy: an unexpected difference.</summary>
    Divergent,
    /// <summary>The known nodes agree, but some node in scope is not known: never counted as consistent.</summary>
    Incomplete,
}

/// <summary>Reason codes of a fleet evaluation, in wire spelling (docs/43).</summary>
public static class FleetReasons
{
    public const string AllNodesFresh = "all_nodes_fresh";
    public const string NoNodesInScope = "no_nodes_in_scope";
    public const string NodeStale = "node_stale";
    public const string NodeMissing = "node_missing";
    public const string NodeConflict = "node_conflict";
    public const string NodeUnverified = "node_unverified";
    public const string SingleRelease = "single_release";
    public const string NodesUnknown = "nodes_unknown";
    public const string RolloutWithinPolicy = "rollout_within_policy";
    public const string MixedWithoutPolicy = "mixed_without_policy";
    public const string MixedOutsidePolicy = "mixed_outside_policy";
    public const string RolloutDeadlinePassed = "rollout_deadline_passed";
    public const string RolloutWithoutDeadline = "rollout_without_deadline";
    public const string NoNodeOnRecommended = "no_node_on_recommended";

    /// <summary>Whether the reason names an evidence gap (no current verified observation) rather than a release mix.</summary>
    public static bool IsGap(string reason) => reason is NoNodesInScope or NodeStale or NodeMissing or NodeConflict or NodeUnverified;
}

/// <summary>What the evidence says about one node in scope, as the fleet rules need it.</summary>
public sealed record FleetNodeInput(Guid NodeId, NodeEvidenceState Evidence, Guid? ReleaseId, DateTimeOffset? ValidUntil);

/// <summary>One node of the result: its freshness and, when verified, the lifecycle verdict of its release.</summary>
public sealed record FleetNode(Guid NodeId, Freshness Freshness, Guid? ReleaseId, LifecycleVerdict Lifecycle);

/// <summary>
/// The fleet evaluation of one installation at one time: freshness, consistency, lifecycle summary and the reasons, with
/// how many nodes it rests on and until when it holds. No vulnerability field: these states are orthogonal to assessments.
/// </summary>
public sealed record FleetResult(
    Freshness Freshness,
    Consistency Consistency,
    SupportState Support,
    UpdateState Update,
    IReadOnlyList<string> Reasons,
    int NodesInScope,
    int NodesFresh,
    IReadOnlyDictionary<Guid, int> Releases,
    DateTimeOffset? ValidUntil,
    IReadOnlyList<FleetNode> Nodes);

/// <summary>
/// Pure fleet rules (FR-026/028, T-FLEET-02/03, docs/43). A missing, stale or unverified node is never read as current or
/// consistent; a known problem on one node is never hidden behind an unknown elsewhere; a mix of releases is a rollout only
/// when the lifecycle policy explicitly covers every release in it.
/// </summary>
public static class FleetRules
{
    public const string Algorithm = "fleet-v1";

    public static Freshness FreshnessOf(NodeEvidenceState state) => state switch
    {
        NodeEvidenceState.VerifiedObservation => Freshness.Fresh,
        NodeEvidenceState.Stale => Freshness.Stale,
        NodeEvidenceState.Conflict => Freshness.Conflict,
        NodeEvidenceState.Missing or NodeEvidenceState.Decommissioned => Freshness.Missing,
        _ => Freshness.Unverified,
    };

    /// <param name="nodes">Nodes in scope only (decommissioned nodes are out of scope and not passed).</param>
    /// <param name="policy">The lifecycle policy revision in effect at <paramref name="at"/>, or null.</param>
    /// <param name="channel">The installation's channel; null is the policy's default channel.</param>
    /// <param name="installationId">For lifecycle exceptions of this installation.</param>
    /// <param name="at">The time of the evaluation.</param>
    public static FleetResult Evaluate(IReadOnlyList<FleetNodeInput> nodes, ReleaseLifecyclePolicy? policy, string? channel, Guid installationId,
        DateTimeOffset at)
    {
        var results = nodes.OrderBy(n => n.NodeId).Select(n =>
        {
            var freshness = FreshnessOf(n.Evidence);
            var release = freshness == Freshness.Fresh ? n.ReleaseId : null;
            return new FleetNode(n.NodeId, freshness, release, LifecycleRules.Evaluate(policy, channel, release, installationId, at));
        }).ToList();
        var reasons = new List<string>();

        if (results.Count == 0)
        {
            reasons.Add(FleetReasons.NoNodesInScope);
            return new(Freshness.Missing, Consistency.Incomplete, SupportState.Unknown, UpdateState.Unknown, reasons, 0, 0,
                new Dictionary<Guid, int>(), null, results);
        }

        // Freshness: the worst node decides; each kind of gap is named once.
        var freshness = results.Select(r => r.Freshness).Max();
        foreach (var (kind, reason) in new[]
        {
            (Freshness.Missing, FleetReasons.NodeMissing), (Freshness.Unverified, FleetReasons.NodeUnverified),
            (Freshness.Conflict, FleetReasons.NodeConflict), (Freshness.Stale, FleetReasons.NodeStale),
        })
        {
            if (results.Any(r => r.Freshness == kind))
            {
                reasons.Add(reason);
            }
        }

        if (freshness == Freshness.Fresh)
        {
            reasons.Add(FleetReasons.AllNodesFresh);
        }

        var known = results.Where(r => r.ReleaseId is not null).ToList();
        var releases = known.GroupBy(r => r.ReleaseId!.Value).ToDictionary(g => g.Key, g => g.Count());
        var unknownNodes = results.Count - known.Count;

        // Consistency: an unexpected difference among the known nodes is reported even when other nodes are unknown.
        Consistency consistency;
        if (releases.Count > 1)
        {
            var (allowed, why) = Rollout(known, policy);
            reasons.AddRange(why);
            consistency = !allowed ? Consistency.Divergent : unknownNodes > 0 ? Consistency.Incomplete : Consistency.Rollout;
        }
        else
        {
            consistency = unknownNodes > 0 || releases.Count == 0 ? Consistency.Incomplete : Consistency.Consistent;
            if (consistency == Consistency.Consistent)
            {
                reasons.Add(FleetReasons.SingleRelease);
            }
        }

        if (unknownNodes > 0)
        {
            reasons.Add(FleetReasons.NodesUnknown);
        }

        var support = results.Select(r => r.Lifecycle.Support).Aggregate(LifecycleRules.Worse);
        var update = results.Select(r => r.Lifecycle.Update).Aggregate(LifecycleRules.Worse);

        // Holds until the first node's verified observation expires; a gap holds until new evidence arrives.
        DateTimeOffset? validUntil = nodes.Where(n => n.Evidence == NodeEvidenceState.VerifiedObservation && n.ValidUntil is not null)
            .Select(n => n.ValidUntil!.Value).DefaultIfEmpty().Min() is var min && min != default ? min : null;
        return new(freshness, consistency, support, update, reasons, results.Count, results.Count(r => r.Freshness == Freshness.Fresh), releases,
            validUntil, results);
    }

    /// <summary>
    /// A mix of releases is an expected rollout only when a policy is in effect and every node is on the recommended release,
    /// an allowed release, under an active exception, or due to update before a deadline that has not passed, with at least
    /// one node already on the recommended release.
    /// </summary>
    private static (bool Allowed, List<string> Reasons) Rollout(IReadOnlyList<FleetNode> known, ReleaseLifecyclePolicy? policy)
    {
        if (policy is null)
        {
            return (false, [FleetReasons.MixedWithoutPolicy]);
        }

        var verdicts = known.Select(k => k.Lifecycle).ToList();
        if (verdicts.Any(v => v.Update == UpdateState.Overdue))
        {
            return (false, [FleetReasons.RolloutDeadlinePassed]);
        }

        if (verdicts.Any(v => v.Update == UpdateState.UpdateDue && v.Reasons.Contains(LifecycleReasons.NoDeadline)))
        {
            return (false, [FleetReasons.RolloutWithoutDeadline]);
        }

        if (verdicts.Any(v => v.Update is UpdateState.Unknown))
        {
            return (false, [FleetReasons.MixedOutsidePolicy]);
        }

        if (!verdicts.Any(v => v.Update == UpdateState.Current))
        {
            return (false, [FleetReasons.NoNodeOnRecommended]);
        }

        return (true, [FleetReasons.RolloutWithinPolicy]);
    }

    /// <summary>The worse of two consistency states, for summaries: divergent first, then incomplete.</summary>
    public static int Rank(Consistency c) => c switch
    {
        Consistency.Divergent => 4,
        Consistency.Incomplete => 3,
        Consistency.Rollout => 2,
        _ => 1,
    };
}

/// <summary>How a node moved from one verified release to another (FR-028). Order comes from the registry, never version text.</summary>
public enum ReleaseChangeKind
{
    /// <summary>To a release registered after the previous one.</summary>
    Update = 1,
    /// <summary>Back to a release registered before the previous one.</summary>
    Rollback,
}

/// <summary>
/// A recorded fleet evaluation of one installation (docs/05 §8 FleetEvaluation). Append-only; written only when the result
/// changes, by an event or the periodic sweep. Reads never trust it alone: the current state is computed again at read time.
/// </summary>
public sealed class FleetEvaluation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid InstallationId { get; init; }
    public required string Algorithm { get; init; }
    public int EvidencePolicyRevision { get; init; }
    public int? LifecyclePolicyRevision { get; init; }
    public Freshness Freshness { get; init; }
    public Consistency Consistency { get; init; }
    public SupportState Support { get; init; }
    public UpdateState Update { get; init; }
    public List<string> Reasons { get; init; } = [];
    public int NodesInScope { get; init; }
    public int NodesFresh { get; init; }
    /// <summary>Release id → number of nodes verifiably on it, as JSON.</summary>
    public required string Releases { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public required string Trigger { get; init; }
    public DateTimeOffset EvaluatedAt { get; init; }
}
