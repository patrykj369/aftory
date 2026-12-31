// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Findings;
using Aftory.Domain.KnownIssues;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.KnownIssues;

namespace Aftory.UnitTests;

/// <summary>T-KI-02 and T-KI-03 without a database: which assessment counts, and the four groups for every state of the engine.</summary>
public class KnownIssueTests
{
    [Fact]
    public void Only_confirmed_evidence_puts_an_installation_out_of_scope()
    {
        foreach (var state in Enum.GetValues<InstallationState>())
        {
            foreach (var condition in Enum.GetValues<ConditionVerdict>())
            {
                var (group, reason) = KnownIssueScope.Of(state, "node_unknown", condition);
                var decided = state is InstallationState.Fixed or InstallationState.NotAffected or InstallationState.OutOfScope
                    || (state == InstallationState.Affected && condition == ConditionVerdict.NotMet);
                Assert.Equal(decided, group == IssueGroup.OutOfScope);
                Assert.NotEmpty(reason);
                if (state is InstallationState.Partial or InstallationState.Conflict or InstallationState.Unknown or InstallationState.Stale or InstallationState.Pending)
                {
                    Assert.Equal((IssueGroup.InsufficientData, "node_unknown"), (group, reason));
                }
            }
        }
    }

    [Theory]
    [InlineData(ConditionVerdict.None, IssueGroup.InScope)]
    [InlineData(ConditionVerdict.Met, IssueGroup.InScope)]
    [InlineData(ConditionVerdict.Undecided, IssueGroup.PossiblyInScope)]
    [InlineData(ConditionVerdict.TextOnly, IssueGroup.PossiblyInScope)]
    [InlineData(ConditionVerdict.NotMet, IssueGroup.OutOfScope)]
    public void Conditions_only_weaken_a_release_with_the_fault(ConditionVerdict condition, IssueGroup expected) =>
        Assert.Equal(expected, KnownIssueScope.Of(InstallationState.Affected, "node_affected", condition).Group);

    [Fact]
    public void A_customer_stands_where_their_worst_installation_does()
    {
        var customer = Guid.NewGuid();
        var counts = IssueCounts.Of([(customer, IssueGroup.OutOfScope, 2), (customer, IssueGroup.InsufficientData, 1), (Guid.NewGuid(), IssueGroup.InScope, 3)]);
        Assert.Equal([1, 0, 1, 0], KnownIssueScope.Order.Select(g => counts.Customers[g]));
        Assert.Equal([1, 0, 1, 1], KnownIssueScope.Order.Select(g => counts.Installations[g]));
        Assert.Equal([3, 0, 1, 2], KnownIssueScope.Order.Select(g => counts.Nodes[g]));
    }

    [Theory]
    [InlineData(AssessmentStatus.Draft, null, false)]
    [InlineData(AssessmentStatus.Superseded, null, false)]
    [InlineData(AssessmentStatus.ReviewRequired, null, true)]
    [InlineData(AssessmentStatus.Approved, AssessmentOutcome.Fixed, true)]
    public void Only_an_approved_assessment_counts(AssessmentStatus status, AssessmentOutcome? outcome, bool basis)
    {
        var effective = KnownIssueRules.Effective(new KnownIssueAssessment { Reason = "Checked by the lab", Outcome = AssessmentOutcome.Fixed, Status = status, Revision = 3 });
        Assert.Equal(outcome, effective.Outcome);
        Assert.Equal(basis, effective.Basis is { Revision: 3 });
        Assert.Equal(EffectiveAssessment.None, KnownIssueRules.Effective(null));
    }

    [Theory]
    [InlineData("https://jira.example.com/browse/APP-1", true)]
    [InlineData("HTTPS://jira.example.com/browse/APP-1", true)]
    [InlineData("http://jira.example.com/browse/APP-1", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://user@jira.example.com/", false)]
    [InlineData("//jira.example.com/", false)]
    [InlineData("https://jira.example.com/a b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_link_is_a_plain_https_address(string? url, bool allowed) => Assert.Equal(allowed, KnownIssueRules.IsReferenceUrl(url));

    [Theory]
    [InlineData("pkg:nuget/Acme.Import@2.1.0", "pkg:nuget/acme.import", true)]
    [InlineData("pkg:nuget/Acme.Import.Extra@2.1.0", "pkg:nuget/acme.import", false)]
    [InlineData("pkg:npm/%40acme/import@1.0.0?arch=x64", "pkg:npm/%40acme/import@2.0.0", true)]
    [InlineData("pkg:deb/debian/openssl@3.0?arch=amd64", "pkg:deb/debian/openssl", true)]
    [InlineData("pkg:deb/debian/openssl@3.0", "pkg:nuget/openssl", false)]
    [InlineData("openssl", "openssl", false)]
    public void Packages_are_compared_without_their_versions(string a, string b, bool same) => Assert.Equal(same, PackageUrl.SamePackage(a, b));

    [Fact]
    public void A_purl_loses_its_version_and_keeps_an_npm_scope()
    {
        Assert.Equal("pkg:npm/@acme/import", PackageUrl.WithoutVersion("pkg:npm/@acme/import@1.0.0"));
        Assert.Equal("pkg:npm/@acme/import", PackageUrl.WithoutVersion("pkg:npm/@acme/import"));
        Assert.Equal("pkg:nuget/Acme", PackageUrl.WithoutVersion("pkg:nuget/Acme@1?x=1#y"));
    }
}
