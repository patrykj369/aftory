// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Products;

namespace Aftory.Domain.InstalledBase;

/// <summary>One installation's evaluation, with what the rollup groups it by.</summary>
public sealed record FleetRollupInput(Guid InstallationId, Guid ProductId, string? Channel, int? LifecyclePolicyRevision, FleetResult Result);

/// <summary>How many nodes and installations verifiably run one release, and what the lifecycle policy says about it.</summary>
public sealed record AdoptionRelease(Guid ReleaseId, int Nodes, int Installations, SupportState Support, DateTimeOffset? SupportUntil, bool Recommended);

/// <summary>
/// Release adoption of one product channel. <see cref="NodesInScope"/> is the denominator: nodes without current verified
/// evidence stay in it as <c>NodesInScope - NodesKnown</c>, so adoption never looks complete because of a gap.
/// </summary>
public sealed record AdoptionGroup(
    Guid ProductId,
    string? Channel,
    int Installations,
    int NodesInScope,
    int NodesKnown,
    Guid? RecommendedReleaseId,
    DateTimeOffset? UpdateDeadline,
    int? LifecyclePolicyRevision,
    IReadOnlyList<AdoptionRelease> Releases);

/// <summary>
/// Fleet-wide views over installation evaluations (FR-025–028, PSCP-048, docs/44): release adoption per product channel and
/// the update backlog. Pure: everything comes from <see cref="FleetRules"/> results, nothing from version text or findings.
/// </summary>
public static class FleetRollup
{
    /// <summary>Adoption per product and channel. Only nodes with current verified evidence count for a release.</summary>
    public static IReadOnlyList<AdoptionGroup> Adoption(IEnumerable<FleetRollupInput> installations) =>
        [.. installations
            .GroupBy(i => (i.ProductId, Channel: ChannelOf(i)))
            .Select(g =>
            {
                var nodes = g.SelectMany(i => i.Result.Nodes.Select(n => (Installation: i.InstallationId, Node: n))).ToList();
                var known = nodes.Where(x => x.Node.Freshness == Freshness.Fresh && x.Node.ReleaseId is not null).ToList();
                var recommended = nodes.Select(x => x.Node.Lifecycle.RecommendedReleaseId).FirstOrDefault(r => r is not null);
                var releases = known.GroupBy(x => x.Node.ReleaseId!.Value).Select(r =>
                    {
                        var verdict = r.First().Node.Lifecycle;
                        return new AdoptionRelease(r.Key, r.Count(), r.Select(x => x.Installation).Distinct().Count(), verdict.Support,
                            verdict.SupportUntil, r.Key == recommended);
                    })
                    .OrderByDescending(r => r.Nodes).ThenBy(r => r.ReleaseId).ToList();
                return new AdoptionGroup(g.Key.ProductId, g.Key.Channel, g.Count(), g.Sum(i => i.Result.NodesInScope), known.Count, recommended,
                    nodes.Select(x => x.Node.Lifecycle.UpdateDeadline).FirstOrDefault(d => d is not null), g.Max(i => i.LifecyclePolicyRevision),
                    releases);
            })
            .OrderBy(g => g.ProductId).ThenBy(g => g.Channel, StringComparer.Ordinal)];

    /// <summary>
    /// Whether the installation belongs on the update backlog: overdue, due, or on a release past its end of support.
    /// Unknown is not backlog; it is a gap and is counted as one.
    /// </summary>
    public static bool InBacklog(FleetResult result) =>
        result.Update is UpdateState.Overdue or UpdateState.UpdateDue || result.Support == SupportState.Eol;

    /// <summary>
    /// Order of work: overdue first, then end of support, then due by deadline (none last). Outside the backlog an unknown
    /// state comes before the ones that are in order, because nobody knows whether that installation has to move.
    /// </summary>
    public static (int Rank, DateTimeOffset Deadline) Urgency(FleetResult result) =>
        (result switch
        {
            { Update: UpdateState.Overdue } => 0,
            { Support: SupportState.Eol } => 1,
            { Update: UpdateState.UpdateDue } => 2,
            { Update: UpdateState.Unknown } or { Freshness: not Freshness.Fresh } => 3,
            _ => 4,
        }, UpdateDeadline(result) ?? DateTimeOffset.MaxValue);

    /// <summary>The earliest deadline among nodes that still have to move, if any.</summary>
    public static DateTimeOffset? UpdateDeadline(FleetResult result) =>
        result.Nodes.Where(n => n.Lifecycle.Update is UpdateState.UpdateDue or UpdateState.Overdue)
            .Select(n => n.Lifecycle.UpdateDeadline).Where(d => d is not null).Min();

    /// <summary>The earliest announced end of support among releases the nodes verifiably run.</summary>
    public static DateTimeOffset? SupportUntil(FleetResult result) =>
        result.Nodes.Where(n => n.Freshness == Freshness.Fresh).Select(n => n.Lifecycle.SupportUntil).Where(d => d is not null).Min();

    /// <summary>The release the installation's channel recommends, if the policy names one.</summary>
    public static Guid? RecommendedRelease(FleetResult result) =>
        result.Nodes.Select(n => n.Lifecycle.RecommendedReleaseId).FirstOrDefault(r => r is not null);

    private static string? ChannelOf(FleetRollupInput installation) =>
        installation.Result.Nodes.Select(n => n.Lifecycle.Channel).FirstOrDefault(c => c is not null) ?? installation.Channel;
}
