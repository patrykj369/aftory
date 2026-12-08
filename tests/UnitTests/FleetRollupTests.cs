// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;

namespace Aftory.UnitTests;

/// <summary>Fleet rollup (FR-025–028, PSCP-048, docs/44): adoption keeps the gap in the denominator, backlog is policy only.</summary>
public class FleetRollupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Old = Guid.NewGuid();
    private static readonly Guid New = Guid.NewGuid();
    private static readonly Guid Ended = Guid.NewGuid();

    private static ReleaseLifecyclePolicy Policy(DateTimeOffset? deadline) => new()
    {
        Revision = 3,
        EffectiveFrom = Now.AddDays(-30),
        Channels =
        [
            new("stable", true, [new(Old, Now.AddDays(60)), new(New, null), new(Ended, Now.AddDays(-1))], New, [], deadline),
            new("lts", false, [new(Old, Now.AddDays(60))], Old, [], null),
        ],
    };

    private static FleetNodeInput Verified(Guid release) => new(Guid.NewGuid(), NodeEvidenceState.VerifiedObservation, release, Now.AddHours(5));

    private static FleetNodeInput Gap(NodeEvidenceState state) => new(Guid.NewGuid(), state, null, null);

    private static FleetRollupInput Installation(ReleaseLifecyclePolicy? policy, string? channel, params FleetNodeInput[] nodes)
    {
        var id = Guid.NewGuid();
        return new(id, Product, channel, policy?.Revision, FleetRules.Evaluate(nodes, policy, channel, id, Now));
    }

    [Fact]
    public void Adoption_counts_only_verified_nodes_and_keeps_the_rest_in_the_denominator()
    {
        var policy = Policy(Now.AddDays(7));
        var groups = FleetRollup.Adoption(
        [
            Installation(policy, null, Verified(New), Verified(New)),
            Installation(policy, null, Verified(Old), Gap(NodeEvidenceState.Stale)),
            Installation(policy, null, Gap(NodeEvidenceState.Missing)),
        ]);

        var g = Assert.Single(groups);
        Assert.Equal(("stable", 3, 5, 3), (g.Channel, g.Installations, g.NodesInScope, g.NodesKnown));
        Assert.Equal(New, g.RecommendedReleaseId);
        Assert.Equal(Now.AddDays(7), g.UpdateDeadline);
        Assert.Equal(3, g.LifecyclePolicyRevision);
        Assert.Equal([(New, 2, 1, true), (Old, 1, 1, false)], g.Releases.Select(r => (r.ReleaseId, r.Nodes, r.Installations, r.Recommended)));
        Assert.Equal(SupportState.Supported, g.Releases[1].Support);
        Assert.Equal(Now.AddDays(60), g.Releases[1].SupportUntil);
    }

    [Fact]
    public void Adoption_is_per_channel_and_the_default_channel_is_named()
    {
        var policy = Policy(null);
        var groups = FleetRollup.Adoption([Installation(policy, null, Verified(Old)), Installation(policy, "lts", Verified(Old))]);
        Assert.Equal(["lts", "stable"], groups.Select(g => g.Channel));
        Assert.True(groups[0].Releases[0].Recommended);
        Assert.False(groups[1].Releases[0].Recommended);
    }

    [Fact]
    public void Without_a_policy_releases_are_still_counted_but_their_support_is_unknown()
    {
        var g = Assert.Single(FleetRollup.Adoption([Installation(null, null, Verified(New), Verified(Old))]));
        Assert.Null(g.Channel);
        Assert.Null(g.RecommendedReleaseId);
        Assert.Null(g.LifecyclePolicyRevision);
        Assert.All(g.Releases, r => Assert.Equal(SupportState.Unknown, r.Support));
        Assert.All(g.Releases, r => Assert.False(r.Recommended));
    }

    [Fact]
    public void Backlog_holds_overdue_due_and_end_of_support_but_never_unknown_and_orders_by_urgency()
    {
        var overdue = Installation(Policy(Now.AddDays(-1)), null, Verified(Old)).Result;
        var due = Installation(Policy(Now.AddDays(5)), null, Verified(Old)).Result;
        var noDeadline = Installation(Policy(null), null, Verified(Old)).Result;
        var eol = Installation(Policy(Now.AddDays(5)), null, Verified(Ended)).Result;
        var current = Installation(Policy(null), null, Verified(New)).Result;
        var unknown = Installation(null, null, Gap(NodeEvidenceState.Missing)).Result;

        Assert.Equal((UpdateState.Overdue, UpdateState.UpdateDue, SupportState.Eol), (overdue.Update, due.Update, eol.Support));
        Assert.True(FleetRollup.InBacklog(overdue) && FleetRollup.InBacklog(due) && FleetRollup.InBacklog(eol) && FleetRollup.InBacklog(noDeadline));
        Assert.False(FleetRollup.InBacklog(current));
        Assert.False(FleetRollup.InBacklog(unknown));

        var ordered = new[] { noDeadline, due, eol, overdue }.OrderBy(FleetRollup.Urgency).ToList();
        Assert.Equal([overdue, eol, due, noDeadline], ordered);
        Assert.Equal(Now.AddDays(5), FleetRollup.UpdateDeadline(due));
        Assert.Null(FleetRollup.UpdateDeadline(noDeadline));
        Assert.Null(FleetRollup.UpdateDeadline(current));
    }

    [Fact]
    public void Support_end_and_recommended_release_come_from_verified_nodes_and_policy()
    {
        var r = Installation(Policy(null), null, Verified(Old), Verified(New)).Result;
        Assert.Equal(Now.AddDays(60), FleetRollup.SupportUntil(r));
        Assert.Equal(New, FleetRollup.RecommendedRelease(r));
        var gap = Installation(Policy(null), null, Gap(NodeEvidenceState.Stale)).Result;
        Assert.Null(FleetRollup.SupportUntil(gap));
    }
}
