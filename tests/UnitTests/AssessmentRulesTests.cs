// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;

namespace Aftory.UnitTests;

/// <summary>Which assessment counts when identifiers were joined as one vulnerability (FR-030, FR-032, ADR-038).</summary>
public class AssessmentRulesTests
{
    private static readonly Guid Cve = Guid.Parse("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid Ghsa = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Other = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly DateTimeOffset Joined = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<Guid, DateTimeOffset> Alone = [];
    private static readonly Dictionary<Guid, DateTimeOffset> Pair = new() { [Ghsa] = Joined };

    // Approved this many hours after the identifiers were joined.
    private static Assessment Decision(Guid vulnerability, AssessmentOutcome outcome, int hours, AssessmentStatus status = AssessmentStatus.Approved, int revision = 1) => new()
    {
        Id = Guid.NewGuid(),
        VulnerabilityId = vulnerability,
        Outcome = outcome,
        Reason = "Checked.",
        Revision = revision,
        Status = status,
        ApprovedAt = status is AssessmentStatus.Draft ? null : Joined.AddHours(hours),
    };

    [Fact]
    public void A_record_nobody_joined_counts_by_its_latest_approved_revision()
    {
        var approved = Decision(Cve, AssessmentOutcome.Fixed, -1, revision: 2);
        Assert.Equal((AssessmentOutcome.Fixed, approved),
            Two(AssessmentRules.Effective([Decision(Cve, AssessmentOutcome.Affected, -2, AssessmentStatus.Superseded), approved,
                Decision(Cve, AssessmentOutcome.Affected, 0, AssessmentStatus.Draft, 3)], Cve, Alone)));

        Assert.Equal(EffectiveAssessment.None, AssessmentRules.Effective([], Cve, Alone));
        Assert.Equal(EffectiveAssessment.None, AssessmentRules.Effective([Decision(Cve, AssessmentOutcome.Fixed, 0, AssessmentStatus.Draft)], Cve, Alone));

        var review = AssessmentRules.Effective([Decision(Cve, AssessmentOutcome.Fixed, -1, AssessmentStatus.ReviewRequired)], Cve, Alone);
        Assert.Equal((null, true, false, false), (review.Outcome, review.ReviewRequired, review.Decided, review.Disagree));
    }

    [Theory]
    [InlineData(AssessmentOutcome.Affected)]
    [InlineData(AssessmentOutcome.Fixed)]
    [InlineData(AssessmentOutcome.NotAffected)]
    [InlineData(AssessmentOutcome.Unknown)]
    public void One_decision_under_either_identifier_counts_for_both(AssessmentOutcome outcome)
    {
        foreach (var id in new[] { Cve, Ghsa })
        {
            var decision = Decision(id, outcome, -1);
            Assert.Equal((outcome, decision), Two(AssessmentRules.Effective([decision], Cve, Pair)));
        }
    }

    [Fact]
    public void Equal_decisions_agree_and_the_primary_identifier_is_the_basis()
    {
        var own = Decision(Cve, AssessmentOutcome.Fixed, -5);
        Assert.Equal((AssessmentOutcome.Fixed, own), Two(AssessmentRules.Effective([Decision(Ghsa, AssessmentOutcome.Fixed, -1), own], Cve, Pair)));
    }

    [Theory]
    [InlineData(AssessmentOutcome.Affected, AssessmentOutcome.Fixed)]
    [InlineData(AssessmentOutcome.Fixed, AssessmentOutcome.Affected)]
    [InlineData(AssessmentOutcome.Fixed, AssessmentOutcome.NotAffected)]
    [InlineData(AssessmentOutcome.Unknown, AssessmentOutcome.Fixed)]
    public void Different_decisions_from_before_are_unknown_until_someone_decides_again(AssessmentOutcome cve, AssessmentOutcome ghsa)
    {
        var before = AssessmentRules.Effective([Decision(Cve, cve, -1), Decision(Ghsa, ghsa, -2)], Cve, Pair);
        Assert.Equal((AssessmentOutcome.Unknown, null, true, false), (before.Outcome, before.Basis, before.Disagree, before.Decided));

        // Approved at the very moment of the confirmation is not "after" it.
        Assert.True(AssessmentRules.Effective([Decision(Cve, cve, 0), Decision(Ghsa, ghsa, -2)], Cve, Pair).Disagree);

        var again = Decision(Cve, cve, 1, revision: 2);
        Assert.Equal((cve, again), Two(AssessmentRules.Effective([again, Decision(Ghsa, ghsa, -2)], Cve, Pair)));
    }

    [Fact]
    public void An_identifier_joined_after_the_decision_is_not_settled_by_it()
    {
        var joined = new Dictionary<Guid, DateTimeOffset> { [Ghsa] = Joined, [Other] = Joined.AddHours(5) };
        var decided = Decision(Cve, AssessmentOutcome.Fixed, 1);

        Assert.Equal(AssessmentOutcome.Fixed, AssessmentRules.Effective([decided, Decision(Ghsa, AssessmentOutcome.Affected, -1)], Cve, joined).Outcome);
        Assert.True(AssessmentRules.Effective([decided, Decision(Other, AssessmentOutcome.Affected, -1)], Cve, joined).Disagree);
    }

    [Theory]
    [InlineData(AssessmentOutcome.Affected, AssessmentOutcome.Affected)]
    [InlineData(AssessmentOutcome.Fixed, null)]
    [InlineData(AssessmentOutcome.NotAffected, null)]
    [InlineData(AssessmentOutcome.Unknown, null)]
    public void A_decision_waiting_for_review_blocks_a_closing_outcome_but_never_hides_affected(AssessmentOutcome approved, AssessmentOutcome? expected)
    {
        var result = AssessmentRules.Effective([Decision(Cve, approved, -1), Decision(Ghsa, AssessmentOutcome.Fixed, -1, AssessmentStatus.ReviewRequired)], Cve, Pair);
        Assert.Equal((expected, expected is null), (result.Outcome, result.ReviewRequired));
    }

    [Fact]
    public void A_new_decision_sent_back_to_review_does_not_bring_an_old_one_back()
    {
        var result = AssessmentRules.Effective([Decision(Cve, AssessmentOutcome.Affected, 1, AssessmentStatus.ReviewRequired), Decision(Ghsa, AssessmentOutcome.Fixed, -1)], Cve, Pair);
        Assert.Equal((null, true), (result.Outcome, result.ReviewRequired));
    }

    private static (AssessmentOutcome?, Assessment?) Two(EffectiveAssessment e)
    {
        Assert.False(e.Disagree);
        return (e.Outcome, e.Basis);
    }
}
