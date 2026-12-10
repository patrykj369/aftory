// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-065: reads start from the recorded evaluation. Whatever <see cref="NodeEngine.Project"/> answers must be exactly
/// what the engine computes over the same observations at the later time; where it cannot know, it answers null and the
/// read computes. Checked over many generated histories and reading times, including every expiry boundary.
/// </summary>
public class NodeEngineProjectionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly EvidencePolicy Policy = EvidencePolicies.Default(Guid.NewGuid()); // 24 h, 300 s, 60 min

    [Fact]
    public void A_projected_result_is_always_the_one_the_engine_computes_later()
    {
        var random = new Random(65);
        var releases = new[] { Guid.NewGuid(), Guid.NewGuid(), (Guid?)null };
        var qualities = new[] { EvidenceQuality.VerifiedObservation, EvidenceQuality.ReviewRequired, EvidenceQuality.Unverified };
        var checkedCount = 0;
        var projected = 0;
        var states = new HashSet<NodeEvidenceState>();
        for (var scenario = 0; scenario < 3000; scenario++)
        {
            var observations = new List<EngineObservation>();
            for (var i = random.Next(0, 6); i > 0; i--)
            {
                var ago = TimeSpan.FromMinutes(random.Next(0, 60 * 30));
                var started = ago + TimeSpan.FromMinutes(random.Next(-30, 120));
                observations.Add(new(Guid.NewGuid(), EvidenceKinds.Runtime, T0 - ago, T0 - ago + TimeSpan.FromSeconds(random.Next(0, 30)), T0 - started,
                    releases[random.Next(releases.Length)], qualities[random.Next(qualities.Length)], null, random.Next(8) > 0));
            }

            if (random.Next(4) == 0)
            {
                var ago = TimeSpan.FromMinutes(random.Next(0, 60 * 30));
                observations.Add(new(Guid.NewGuid(), EvidenceKinds.Change, T0 - ago, T0 - ago, null, null, EvidenceQuality.NotEvidence, "deployment", true));
            }

            var recorded = NodeEngine.Evaluate(observations, Policy, false, T0);
            states.Add(recorded.State);
            var times = new List<DateTimeOffset> { T0, T0.AddMinutes(1), T0.AddHours(random.Next(1, 48)) };
            if (recorded.ValidUntil is { } until)
            {
                times.AddRange([until.AddTicks(-1), until, until.AddTicks(1)]);
            }

            times.AddRange(observations.Select(o => o.ObservedAt + TimeSpan.FromHours(Policy.RuntimeValidityHours)));
            foreach (var later in times.Where(t => t >= T0))
            {
                checkedCount++;
                if (NodeEngine.Project(recorded, later) is not { } answer)
                {
                    continue;
                }

                projected++;
                var computed = NodeEngine.Evaluate(observations, Policy, false, later);
                Assert.Equal((computed.State, computed.ReleaseId, computed.ValidUntil), (answer.State, answer.ReleaseId, answer.ValidUntil));
                Assert.Equal(computed.Reasons, answer.Reasons);
                Assert.Equal(computed.Inputs, answer.Inputs);
            }
        }

        // The generator reaches every state the engine has (except decommissioned, which needs no history), and most reads
        // are answered from the record.
        Assert.Superset(new HashSet<NodeEvidenceState> { NodeEvidenceState.Missing, NodeEvidenceState.VerifiedObservation, NodeEvidenceState.ReviewRequired,
            NodeEvidenceState.Unverified, NodeEvidenceState.Stale, NodeEvidenceState.Conflict, NodeEvidenceState.Invalidated }, states);
        Assert.True(projected > checkedCount * 0.8, $"{projected} of {checkedCount} reads answered from the record");
    }

    [Fact]
    public void A_conflict_and_an_expired_unrecognised_observation_are_left_to_the_engine()
    {
        var conflict = new NodeEngineResult(NodeEvidenceState.Conflict, null, T0.AddHours(1), [NodeEvaluationReasons.ContradictingObservations], [Guid.NewGuid(), Guid.NewGuid()]);
        var unverified = new NodeEngineResult(NodeEvidenceState.Unverified, null, T0.AddHours(1), [NodeEvaluationReasons.ReleaseNotRecognised], [Guid.NewGuid()]);

        Assert.Null(NodeEngine.Project(conflict, T0));
        Assert.Null(NodeEngine.Project(unverified, T0.AddHours(2)));
        Assert.Same(unverified, NodeEngine.Project(unverified, T0));
    }
}
