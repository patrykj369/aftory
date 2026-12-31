// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Upgrades;

namespace Aftory.UnitTests;

/// <summary>The way of one installation to a release (T-UP-02, T-UP-03, T-UP-05, T-UP-06, T-UP-09, docs/115 §5 to §7).</summary>
public class UpgradePathTests
{
    private static readonly Guid Engine = Id(100);
    private static readonly Guid Os = Id(101);
    private static readonly Guid Other = Id(200);
    private static readonly Dictionary<Guid, EnvironmentComponent> Components = new[]
    {
        new EnvironmentComponent { Id = Engine, Key = "engine", Name = "Engine", Kind = ComponentKind.Database, Comparison = VersionComparison.Dotted },
        new EnvironmentComponent { Id = Os, Key = "os", Name = "OS", Kind = ComponentKind.Os, Comparison = VersionComparison.Listed },
    }.ToDictionary(c => c.Id);

    private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

    private static ComponentRange Range(string? from, string? below = null, Guid? component = null) => new(component ?? Engine, "engine", "Engine", from, below, null);

    private static ReleaseNeed Need(params ComponentRange[] any) => new([.. any], null);

    private static ReleaseRequirements Describes(int release, params ReleaseNeed[] needs) => new(Id(release), true, [.. needs], []);

    private static ReleaseTransition Step(int from, int to, TransitionRule rule = TransitionRule.Allowed) => new(Id(from), Id(to), rule, SchemaMigration.None, Reversibility.Yes, null);

    private static UpgradeFact Fact(string? value, FactClass fact = FactClass.Confirmed, Guid? node = null, Guid? component = null) => new(node, component ?? Engine,
        fact == FactClass.Unknown ? EnvironmentReading.Unknown
            : new(fact, fact == FactClass.Stale ? FactReason.Expired : FactReason.None, new EnvironmentFact { Id = Id(900), Value = value }, [], DateTimeOffset.UnixEpoch));

    private static UpgradePolicy Policy(ReleaseRequirements[] releases, params ReleaseTransition[] transitions) => new() { Releases = [.. releases], Transitions = [.. transitions] };

    private static UpgradeInput Input(int target, UpgradePolicy? policy, int?[] runs, params UpgradeFact[] facts) =>
        new(Id(1), Id(target), new(policy), [.. runs.Select((r, i) => new UpgradeNode(Id(10 + i), null, r is { } n ? Id(n) : null))], Components, facts, []);

    private static UpgradeResult Run(int target, UpgradePolicy? policy, int?[] runs, params UpgradeFact[] facts) => UpgradePaths.Evaluate(Input(target, policy, runs, facts));

    private static IEnumerable<Guid> Way(UpgradeResult r) => r.Paths.Single().Steps.Select(s => s.ToReleaseId);

    [Fact]
    public void Each_of_the_six_answers_has_its_case()
    {
        var policy = Policy([Describes(51), Describes(52, Need(Range("15")))], Step(50, 51), Step(51, 52), Step(50, 52, TransitionRule.Forbidden), Step(48, 52));
        Assert.Equal(UpgradeOutcome.AtTarget, Run(52, policy, [52]).Outcome);
        Assert.Equal(UpgradeOutcome.Direct, Run(52, policy, [51], Fact("15.2")).Outcome);
        var way = Run(52, policy, [50], Fact("15.2"));
        Assert.Equal(UpgradeOutcome.ViaIntermediate, way.Outcome);
        Assert.Equal([Id(51), Id(52)], Way(way));
        Assert.Equal(UpgradeOutcome.EnvironmentFirst, Run(52, policy, [50], Fact("14.9")).Outcome);
        Assert.Equal((UpgradeOutcome.NoConfirmedPath, NoPathReason.NotDescribed), (Run(52, policy, [47], Fact("15.2")).Outcome, Run(52, policy, [47], Fact("15.2")).NoPath));
        Assert.Equal(UpgradeOutcome.InsufficientData, Run(52, policy, [51]).Outcome);
    }

    [Fact]
    public void A_way_only_through_a_forbidden_step_is_named_so()
    {
        var policy = Policy([Describes(52)], Step(50, 52, TransitionRule.Forbidden));
        Assert.Equal((UpgradeOutcome.NoConfirmedPath, NoPathReason.Forbidden), (Run(52, policy, [50]).Outcome, Run(52, policy, [50]).NoPath));
        Assert.Empty(Run(52, policy, [50]).Paths.Single().Steps);
        Assert.Equal(NoPathReason.NotDescribed, Run(52, null, [50]).NoPath);
    }

    [Theory]
    [InlineData(FactClass.Unknown)]
    [InlineData(FactClass.Stale)]
    [InlineData(FactClass.Conflicting)]
    public void Data_that_cannot_be_trusted_never_give_a_free_way(FactClass fact)
    {
        var policy = Policy([Describes(52, Need(Range("15")))], Step(51, 52));
        var r = Run(52, policy, [51], Fact("15.2", fact));
        Assert.Equal((UpgradeOutcome.InsufficientData, NeedStatus.Undecided), (r.Outcome, r.Paths.Single().Steps.Single().Needs.Single().Status));
        Assert.NotEqual(EnvironmentGap.None, r.Paths.Single().Steps.Single().Needs.Single().Gap);
    }

    [Fact]
    public void An_empty_list_of_needs_counts_only_when_a_person_said_it_is_complete()
    {
        var open = Policy([new(Id(52), false, [], [])], Step(51, 52));
        var r = Run(52, open, [51]);
        Assert.Equal((UpgradeOutcome.InsufficientData, EnvironmentGap.RequirementsIncomplete), (r.Outcome, r.Paths.Single().Steps.Single().Needs.Single().Gap));
        Assert.Equal(UpgradeOutcome.InsufficientData, Run(52, Policy([], Step(51, 52)), [51]).Outcome);
        Assert.Equal(UpgradeOutcome.Direct, Run(52, Policy([Describes(52)], Step(51, 52)), [51]).Outcome);
    }

    [Fact]
    public void A_servers_own_fact_comes_first_and_every_server_has_to_suit()
    {
        var policy = Policy([Describes(52, Need(Range("15")))], Step(51, 52));
        Assert.Equal(UpgradeOutcome.EnvironmentFirst, Run(52, policy, [51, 51], Fact("15.2"), Fact("14.1", node: Id(11))).Outcome);
        Assert.Equal(UpgradeOutcome.Direct, Run(52, policy, [51, 51], Fact("14.1"), Fact("15.2", node: Id(10)), Fact("15.3", node: Id(11))).Outcome);
        Assert.Equal(UpgradeOutcome.InsufficientData, Run(52, policy, [51, 51], Fact("15.2", node: Id(10))).Outcome);
    }

    [Fact]
    public void A_need_for_a_role_asks_only_those_servers()
    {
        var policy = Policy([Describes(52, new ReleaseNeed([Range("15")], "db"))], Step(51, 52));
        UpgradeInput With(string? a, string? b) => Input(52, policy, [], Fact("14.0", node: Id(10)), Fact("15.0", node: Id(11))) with { Nodes = [new(Id(10), a, Id(51)), new(Id(11), b, Id(51))] };
        Assert.Equal(UpgradeOutcome.Direct, UpgradePaths.Evaluate(With("app", "DB")).Outcome);
        Assert.Equal(UpgradeOutcome.Direct, UpgradePaths.Evaluate(With("app", "app")).Outcome);
        var open = UpgradePaths.Evaluate(With(null, "db"));
        Assert.Equal((UpgradeOutcome.InsufficientData, EnvironmentGap.RoleUnknown), (open.Outcome, open.Paths.Single().Steps.Single().Needs.Single().Gap));
    }

    [Fact]
    public void One_of_the_alternatives_is_enough_and_an_absent_component_is_a_fact()
    {
        var policy = Policy([Describes(52, Need(Range("15"), Range("8", component: Os) with { From = null, Versions = ["deb12"] }))], Step(51, 52));
        Assert.Equal(UpgradeOutcome.Direct, Run(52, policy, [51], Fact("14"), Fact("deb12", component: Os)).Outcome);
        Assert.Equal(UpgradeOutcome.InsufficientData, Run(52, policy, [51], Fact("14")).Outcome);
        Assert.Equal(UpgradeOutcome.EnvironmentFirst, Run(52, policy, [51], Fact("14"), Fact(null, component: Os)).Outcome);
    }

    [Fact]
    public void What_a_person_said_is_enough_for_a_path_and_marks_it()
    {
        var policy = Policy([Describes(52, Need(Range("15")))], Step(51, 52));
        Assert.Equal((UpgradeOutcome.Direct, PathBasis.Declared), (Run(52, policy, [51], Fact("15.2", FactClass.Declared)).Outcome, Run(52, policy, [51], Fact("15.2", FactClass.Declared)).Basis));
        Assert.Equal(PathBasis.Confirmed, Run(52, policy, [51], Fact("15.2")).Basis);
    }

    [Fact]
    public void A_longer_way_without_changes_comes_before_a_shorter_one_with_them()
    {
        var policy = Policy([Describes(52), Describes(53), Describes(60, Need(Range("15"))), Describes(61)], Step(51, 60), Step(60, 70), Step(51, 52), Step(52, 53), Step(53, 70));
        policy = Policy([.. policy.Releases, Describes(70)], [.. policy.Transitions]);
        Assert.Equal([Id(52), Id(53), Id(70)], Way(Run(70, policy, [51], Fact("14"))));
        Assert.Equal([Id(60), Id(70)], Way(Run(70, policy, [51], Fact("15"))));
    }

    [Fact]
    public void Circles_end_and_equal_ways_are_chosen_the_same_every_time()
    {
        var steps = new[] { Step(50, 51), Step(51, 50), Step(50, 49), Step(49, 50), Step(51, 60), Step(49, 60) };
        var policy = Policy([Describes(49), Describes(50), Describes(51), Describes(60)], steps);
        Assert.Equal([Id(49), Id(60)], Way(Run(60, policy, [50])));
        Assert.Equal([Id(49), Id(60)], Way(Run(60, Policy([.. policy.Releases], [.. steps.Reverse()]), [50])));
        Assert.Equal(NoPathReason.NotDescribed, Run(99, policy, [50]).NoPath);
    }

    [Fact]
    public void The_order_of_records_changes_neither_the_answer_nor_the_checksum()
    {
        var needs = new[] { Need(Range("15")), Need(Range("8", component: Os) with { From = null, Versions = ["deb12", "deb13"] }) };
        var policy = Policy([Describes(51, needs), Describes(52, needs)], Step(50, 51), Step(51, 52));
        var one = Input(52, policy, [50, 51], Fact("15.2"), Fact("deb12", component: Os), Fact("14", node: Id(11)));
        var two = one with
        {
            Rules = new(Policy([Describes(52, [.. needs.Reverse()]), Describes(51, needs)], Step(51, 52), Step(50, 51))),
            Nodes = [.. one.Nodes.Reverse()],
            Facts = [.. one.Facts.Reverse()],
        };
        var (a, b) = (UpgradePaths.Evaluate(one), UpgradePaths.Evaluate(two));
        Assert.Equal(a.InputSha256, b.InputSha256);
        Assert.Equal(a.Outcome, b.Outcome);
        Assert.Equal(a.Paths.Select(p => string.Join(",", p.Steps.Select(s => s.ToReleaseId))), b.Paths.Select(p => string.Join(",", p.Steps.Select(s => s.ToReleaseId))));
        Assert.NotEqual(a.InputSha256, UpgradePaths.Evaluate(one with { Facts = [Fact("15.3"), .. one.Facts.Skip(1)] }).InputSha256);
        Assert.NotEqual(a.InputSha256, UpgradePaths.Evaluate(one with { Rules = new(Policy([Describes(51, needs), Describes(52, needs)], Step(50, 51), Step(51, 52), Step(50, 52))) }).InputSha256);
        // A fact that no rule asks about changes nothing.
        Assert.Equal(a.InputSha256, UpgradePaths.Evaluate(one with { Facts = [.. one.Facts, Fact("1", component: Id(555))] }).InputSha256);
    }

    [Fact]
    public void Servers_on_different_releases_have_their_own_ways_and_the_worst_one_counts()
    {
        var policy = Policy([Describes(51), Describes(52)], Step(50, 51), Step(51, 52));
        var r = Run(52, policy, [52, 50]);
        Assert.Equal((UpgradeOutcome.ViaIntermediate, 2), (r.Outcome, r.Paths.Count));
        Assert.Equal(UpgradeOutcome.NoConfirmedPath, Run(52, policy, [51, 40]).Outcome);
        r = Run(52, policy, [52, null]);
        Assert.True(r.StartUnknown);
        Assert.Equal(UpgradeOutcome.InsufficientData, r.Outcome);
        Assert.Equal(UpgradeOutcome.InsufficientData, Run(52, policy, []).Outcome);
    }

    [Theory]
    [InlineData("13", "17", WorkTiming.Before, "15", "17")]
    [InlineData("13", "15", WorkTiming.Together, "15", null)]
    [InlineData("13", null, WorkTiming.Before, "15", null)]
    public void The_change_comes_before_when_a_version_suits_both_releases(string from, string? below, WorkTiming timing, string wantedFrom, string? wantedBelow)
    {
        var policy = Policy([Describes(51, Need(Range(from, below))), Describes(52, Need(Range("15")))], Step(51, 52));
        var option = Run(52, policy, [51], Fact("14")).Paths.Single().Steps.Single().Work.Single().Options.Single();
        Assert.Equal((timing, wantedFrom, wantedBelow), (option.Timing, option.Range.From, option.Range.Below));
        Assert.Equal(["14"], option.Values);
    }

    [Fact]
    public void Without_a_description_of_the_present_release_a_person_has_to_check()
    {
        var r = Run(52, Policy([Describes(52, Need(Range("15")))], Step(51, 52)), [51], Fact("14"));
        Assert.Equal(WorkTiming.Check, r.Paths.Single().Steps.Single().Work.Single().Options.Single().Timing);
    }

    [Fact]
    public void Work_that_two_steps_need_stands_only_at_the_first()
    {
        var policy = Policy([Describes(51, Need(Range("15"))), Describes(52, Need(Range("15")))], Step(50, 51), Step(51, 52));
        Assert.Equal([1, 0], Run(52, policy, [50], Fact("14")).Paths.Single().Steps.Select(s => s.Work.Count));
    }

    [Fact]
    public void A_need_for_another_product_reads_what_is_confirmed_in_the_linked_installation()
    {
        var policy = Policy([new(Id(52), true, [], [new(Other, [Id(300), Id(301)])])], Step(51, 52));
        (UpgradeOutcome, EnvironmentGap) With(IReadOnlySet<Guid>? hidden, params UpgradeDependency[] uses)
        {
            var r = UpgradePaths.Evaluate(Input(52, policy, [51]) with { Dependencies = uses, HiddenProducts = hidden ?? new HashSet<Guid>() });
            return (r.Outcome, r.Paths.Single().Steps.Single().Needs.Single().Gap);
        }

        Assert.Equal((UpgradeOutcome.InsufficientData, EnvironmentGap.NotLinked), With(null));
        Assert.Equal((UpgradeOutcome.InsufficientData, EnvironmentGap.DependencyUnconfirmed), With(null, new UpgradeDependency(Other, Id(2), null)));
        Assert.Equal((UpgradeOutcome.EnvironmentFirst, EnvironmentGap.None), With(null, new UpgradeDependency(Other, Id(2), [Id(299)])));
        Assert.Equal((UpgradeOutcome.Direct, EnvironmentGap.None), With(null, new UpgradeDependency(Other, Id(2), [Id(300)])));
        Assert.Equal((UpgradeOutcome.InsufficientData, EnvironmentGap.OutsideAccess), With(new HashSet<Guid> { Other }, new UpgradeDependency(Other, Id(2), [Id(300)])));
    }

    [Fact]
    public void Installations_that_wait_for_each_other_are_found()
    {
        Assert.Equal([Id(1), Id(2), Id(3)], InstallationLinks.InCycle([(Id(1), Id(2)), (Id(2), Id(3)), (Id(3), Id(1)), (Id(4), Id(1)), (Id(5), Id(6))]).Order());
        Assert.Empty(InstallationLinks.InCycle([(Id(1), Id(2)), (Id(1), Id(3)), (Id(2), Id(3))]));
    }

    [Fact]
    public void Without_a_confirmed_list_of_servers_the_start_is_open_and_the_checksum_says_so()
    {
        var policy = Policy([Describes(52)], Step(51, 52));
        var (sure, open) = (Input(52, policy, [51]), Input(52, policy, [51]) with { ServersConfirmed = false });
        var r = UpgradePaths.Evaluate(open);
        Assert.Equal((UpgradeOutcome.InsufficientData, true, UpgradeOutcome.Direct), (r.Outcome, r.StartUnknown, r.Paths.Single().Outcome));
        Assert.Equal(UpgradeOutcome.InsufficientData, UpgradePaths.Evaluate(Input(52, policy, [52]) with { ServersConfirmed = false }).Outcome);
        Assert.NotEqual(UpgradePaths.Evaluate(sure).InputSha256, r.InputSha256);
    }

    [Fact]
    public void The_role_of_the_present_needs_is_read_whatever_its_letters()
    {
        var policy = Policy([Describes(51, new ReleaseNeed([Range("12", "16")], "DB")), Describes(52, new ReleaseNeed([Range("15")], "db"))], Step(51, 52));
        var input = Input(52, policy, [], Fact("14.0")) with { Nodes = [new(Id(10), "db", Id(51))] };
        var option = UpgradePaths.Evaluate(input).Paths.Single().Steps.Single().Work.Single().Options.Single();
        Assert.Equal((WorkTiming.Before, "15", "16"), (option.Timing, option.Range.From, option.Range.Below));
    }

    [Fact]
    public void An_alternative_the_present_release_does_not_name_is_checked_first()
    {
        var other = Id(102);
        var components = new Dictionary<Guid, EnvironmentComponent>(Components) { [other] = new() { Id = other, Key = "second", Name = "Second", Kind = ComponentKind.Database, Comparison = VersionComparison.Dotted } };
        WorkTiming[] Timings(params ComponentRange[] present)
        {
            var policy = Policy([Describes(51, Need(present)), Describes(52, Need(Range("15"), Range("2019", component: other)))], Step(51, 52));
            var input = Input(52, policy, [51], Fact("14"), Fact(null, component: other)) with { Components = components };
            return [.. UpgradePaths.Evaluate(input).Paths.Single().Steps.Single().Work.Single().Options.Select(o => o.Timing)];
        }

        // Release 51 runs on the engine alone: a newer engine suits it, the other product may stop it.
        Assert.Equal([WorkTiming.Before, WorkTiming.Check], Timings(Range("13")));
        // Nothing the present release needs is replaced.
        Assert.Equal([WorkTiming.Before, WorkTiming.Before], Timings(Range("12", component: Os)));
    }

    [Fact]
    public void The_servers_that_hold_the_step_up_are_named_unless_all_of_them_do()
    {
        var policy = Policy([Describes(52, Need(Range("15")))], Step(51, 52));
        NeedFinding With(params UpgradeFact[] facts) => UpgradePaths.Evaluate(Input(52, policy, [51, 51, 51], facts)).Paths.Single().Steps.Single().Needs.Single();
        var open = With(Fact("15.1", node: Id(10)), Fact("16", node: Id(11)));
        Assert.Equal((NeedStatus.Undecided, Id(12)), (open.Status, Assert.Single(open.Nodes)));
        var unmet = With(Fact("15.1", node: Id(10)), Fact("14", node: Id(11)), Fact("16", node: Id(12)));
        Assert.Equal((NeedStatus.Unmet, Id(11)), (unmet.Status, Assert.Single(unmet.Nodes)));
        Assert.Empty(With(Fact("14")).Nodes);
        Assert.Empty(With(Fact("15")).Nodes);
    }

    [Fact]
    public void A_link_to_a_product_no_release_needs_changes_nothing()
    {
        var input = Input(52, Policy([new(Id(52), true, [], [new(Other, [Id(300)])])], Step(51, 52)), [51]);
        string With(params UpgradeDependency[] uses) => UpgradePaths.Evaluate(input with { Dependencies = uses }).InputSha256;
        Assert.Equal(With(), With(new UpgradeDependency(Id(201), Id(3), [Id(400)])));
        Assert.NotEqual(With(), With(new UpgradeDependency(Other, Id(3), [Id(300)])));
    }
}
