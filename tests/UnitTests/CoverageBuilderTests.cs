// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;
using Aftory.Domain.Planning;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Planning;

namespace Aftory.UnitTests;

/// <summary>Gap coverage by the action catalogue with constraints (FR-051, T-PL-02 catalogue part).</summary>
public class CoverageBuilderTests
{
    private static readonly Guid Vulnerability = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid North = Guid.NewGuid();
    private static readonly Guid South = Guid.NewGuid();
    private static readonly Guid InstallationA = Guid.NewGuid();
    private static readonly Guid InstallationB = Guid.NewGuid();
    private static readonly Guid InstallationC = Guid.NewGuid();

    private static GapSite Site(Guid installation, string externalId, Guid customer, string reason, string resolution, Guid? node = null,
        InstallationEnvironment environment = InstallationEnvironment.Production)
    {
        var nodeId = node ?? Guid.NewGuid();
        return new GapSite(new Gap(InstallationAggregator.GapId(Vulnerability, installation, nodeId, reason), installation, nodeId, reason, resolution, null),
            installation, externalId, customer, Product, environment, "n");
    }

    private static CatalogAction Action(string name, ActionCostMode mode, int minutes, params string[] resolutions) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        OwnerRef = "ops",
        Type = ActionType.MonitoringRead,
        CostMode = mode,
        ExpectedMinutes = minutes,
        Resolutions = [.. resolutions],
        Revision = 1,
    };

    private static readonly GapSite[] Gaps =
    [
        Site(InstallationA, "a", North, GapReasons.RuntimeObservationMissing, GapResolutions.MeasureRuntime),
        Site(InstallationA, "a", North, GapReasons.ObservationStale, GapResolutions.MeasureRuntime),
        Site(InstallationB, "b", South, GapReasons.RuntimeObservationMissing, GapResolutions.MeasureRuntime),
        Site(InstallationC, "c", South, GapReasons.TopologyUnconfirmed, GapResolutions.ConfirmTopology, Guid.Empty),
    ];

    [Fact]
    public void T_PL_01_a_bulk_action_covers_many_gaps_at_one_cost_and_a_per_installation_action_once_per_installation()
    {
        var bulk = Action("Monitoring export", ActionCostMode.Once, 30, GapResolutions.MeasureRuntime);
        var visit = Action("Remote session", ActionCostMode.PerInstallation, 20, GapResolutions.MeasureRuntime);

        var result = CoverageBuilder.Build(Gaps, [bulk, visit], [], new HashSet<Guid>());

        var once = Assert.Single(result.Candidates, c => c.ActionId == bulk.Id);
        Assert.Equal((null, 30, 3), (once.InstallationId, once.Minutes, once.GapIds.Count));
        Assert.Equal(new[] { (InstallationA, 2), (InstallationB, 1) },
            result.Candidates.Where(c => c.ActionId == visit.Id).Select(c => (c.InstallationId!.Value, c.GapIds.Count)));
        // Overlapping actions list the same gap twice as candidates, but the gap itself exists once.
        Assert.Equal(4, result.Gaps.Count);
        Assert.Equal(2, result.CoveredBy(Gaps[0].Gap.Id).Count());
        // A gap no action resolves stays visible as uncovered.
        Assert.Equal(new[] { Gaps[3].Gap.Id }, result.Uncovered);
    }

    [Fact]
    public void T_PL_02_a_contact_ban_excludes_contact_actions_for_that_customer_only_and_says_why()
    {
        var report = Action("Customer report", ActionCostMode.PerInstallation, 45, GapResolutions.MeasureRuntime);
        report.RequiresCustomerContact = true;
        var ban = new PlanningConstraint { Id = Guid.NewGuid(), Kind = ConstraintKind.NoCustomerContact, CustomerId = South, Reason = "Contract" };

        var result = CoverageBuilder.Build(Gaps, [report], [ban], new HashSet<Guid>());

        Assert.Equal(InstallationA, Assert.Single(result.Candidates).InstallationId);
        var excluded = Assert.Single(result.Exclusions);
        Assert.Equal((InstallationB, ExclusionReasons.CustomerContactForbidden), (excluded.InstallationId!.Value, excluded.Reason));
        Assert.Contains(Gaps[2].Gap.Id, result.Uncovered);
    }

    [Fact]
    public void A_contact_ban_does_not_touch_actions_without_contact()
    {
        var read = Action("Monitoring export", ActionCostMode.Once, 30, GapResolutions.MeasureRuntime);
        var ban = new PlanningConstraint { Id = Guid.NewGuid(), Kind = ConstraintKind.NoCustomerContact, CustomerId = South, Reason = "Contract" };

        var result = CoverageBuilder.Build(Gaps, [read], [ban], new HashSet<Guid>());

        Assert.Equal(3, Assert.Single(result.Candidates).GapIds.Count);
        Assert.Empty(result.Exclusions);
    }

    [Fact]
    public void An_action_unavailable_for_one_installation_still_covers_the_others()
    {
        var bulk = Action("Monitoring export", ActionCostMode.Once, 30, GapResolutions.MeasureRuntime);
        var unavailable = new PlanningConstraint
        {
            Id = Guid.NewGuid(),
            Kind = ConstraintKind.ActionUnavailable,
            InstallationId = InstallationA,
            ActionId = bulk.Id,
            Reason = "No monitoring",
        };

        var result = CoverageBuilder.Build(Gaps, [bulk], [unavailable], new HashSet<Guid>());

        Assert.Equal(new[] { Gaps[2].Gap.Id }, Assert.Single(result.Candidates).GapIds);
        Assert.Equal((InstallationA, ExclusionReasons.ActionUnavailableHere, 2),
            result.Exclusions.Select(e => (e.InstallationId!.Value, e.Reason, e.GapIds.Count)).Single());
    }

    [Fact]
    public void Inactive_actions_and_actions_on_an_inactive_source_are_excluded_with_their_gaps()
    {
        var off = Action("Old export", ActionCostMode.Once, 10, GapResolutions.MeasureRuntime);
        off.Active = false;
        var sourced = Action("Collector read", ActionCostMode.Once, 5, GapResolutions.MeasureRuntime);
        sourced.SourceId = Guid.NewGuid();

        var result = CoverageBuilder.Build(Gaps, [off, sourced], [], new HashSet<Guid>());

        Assert.Empty(result.Candidates);
        Assert.Equal(new[] { ExclusionReasons.SourceNotActive, ExclusionReasons.ActionInactive }, result.Exclusions.Select(e => e.Reason));
        Assert.All(result.Exclusions, e => Assert.Equal(3, e.GapIds.Count));
        Assert.Equal(4, result.Uncovered.Count);

        var withSource = CoverageBuilder.Build(Gaps, [sourced], [], new HashSet<Guid> { sourced.SourceId.Value });
        Assert.Single(withSource.Candidates);
    }

    [Fact]
    public void The_target_selector_narrows_by_customer_and_environment()
    {
        var gaps = Gaps.Append(Site(InstallationC, "c", South, GapReasons.ObservationStale, GapResolutions.MeasureRuntime,
            environment: InstallationEnvironment.Test)).ToArray();
        var north = Action("North VPN", ActionCostMode.PerInstallation, 15, GapResolutions.MeasureRuntime);
        north.CustomerId = North;
        var production = Action("Prod dashboard", ActionCostMode.Once, 10, GapResolutions.MeasureRuntime);
        production.Environment = InstallationEnvironment.Production;

        var result = CoverageBuilder.Build(gaps, [north, production], [], new HashSet<Guid>());

        Assert.Equal(InstallationA, result.Candidates.Single(c => c.ActionId == north.Id).InstallationId);
        Assert.Equal(3, result.Candidates.Single(c => c.ActionId == production.Id).GapIds.Count);
        Assert.Contains(gaps[^1].Gap.Id, result.Uncovered);
    }

    [Fact]
    public void The_same_inputs_give_the_same_candidates_in_any_order()
    {
        var a = Action("A", ActionCostMode.PerInstallation, 10, GapResolutions.MeasureRuntime, GapResolutions.ConfirmTopology);
        var b = Action("B", ActionCostMode.Once, 0, GapResolutions.MeasureRuntime);

        var first = CoverageBuilder.Build(Gaps, [a, b], [], new HashSet<Guid>());
        var second = CoverageBuilder.Build([.. Gaps.Reverse()], [b, a], [], new HashSet<Guid>());

        Assert.Equal(first.Candidates.Select(c => (c.Id, string.Join(",", c.GapIds))), second.Candidates.Select(c => (c.Id, string.Join(",", c.GapIds))));
        Assert.Empty(first.Uncovered);
    }

    [Theory]
    [InlineData(ActionType.CustomerReport, new[] { GapResolutions.MeasureRuntime, GapResolutions.ConfirmTopology })]
    [InlineData(ActionType.AssessmentReview, new[] { GapResolutions.ApproveAssessment, GapResolutions.ReviseAssessment })]
    [InlineData(ActionType.IdentityVerification, new[] { GapResolutions.RegisterOrIdentifyRelease })]
    public void Each_type_suggests_the_resolutions_it_usually_provides(ActionType type, string[] expected)
    {
        Assert.Equal(expected, CoverageBuilder.SuggestedResolutions(type));
    }
}
