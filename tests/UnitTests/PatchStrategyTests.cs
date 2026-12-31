// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Strategies;
using Aftory.Domain.Upgrades;

namespace Aftory.UnitTests;

/// <summary>
/// Strategies compared on a set worked out by hand (T-PS-01 to T-PS-05, docs/116 §4 to §7): three channels, ten installations
/// of six customers, four strategies.
/// </summary>
public class PatchStrategyTests
{
    private static Guid Id(int n) => new(n, 0, 0, new byte[8]);

    private const string New = "6.x", Lts = "5.x-lts", Old = "4.x";

    // Releases with the problem and the ones that will carry the fix.
    private static readonly Guid R4 = Id(4), R5 = Id(5), R6 = Id(6), F4 = Id(40), F5 = Id(50), F6 = Id(60);

    private static PatchInstallation Site(int id, int customer, bool production, string? branch, Guid? release, bool assessed = true) =>
        new(Id(100 + id), Id(1000 + customer), production, release is null, release is { } r ? [new(r, branch, assessed)] : []);

    private static readonly PatchInstallation[] Base =
    [
        Site(1, 1, true, New, R6), Site(2, 1, false, New, R6), Site(3, 2, true, Lts, R5), Site(4, 2, true, Lts, R5), Site(5, 3, true, Lts, R5),
        Site(6, 4, true, Old, R4), Site(7, 4, false, Old, R4), Site(8, 5, true, Old, R4), Site(9, 6, true, null, Id(3)), Site(10, 6, false, null, null),
    ];

    private static PatchWay Way(UpgradeOutcome o, PathBasis basis = PathBasis.Confirmed) => new(o, o == UpgradeOutcome.NoConfirmedPath ? NoPathReason.NotDescribed : NoPathReason.None, basis,
        o == UpgradeOutcome.InsufficientData ? EnvironmentGap.Missing : EnvironmentGap.None);

    private static Dictionary<(Guid, Guid, Guid), PatchWay> Ways()
    {
        var ways = new Dictionary<(Guid, Guid, Guid), PatchWay>();
        void Add(int site, Guid start, Guid target, UpgradeOutcome outcome, PathBasis basis = PathBasis.Confirmed) => ways[(Id(100 + site), start, target)] = Way(outcome, basis);
        foreach (var s in new[] { 1, 2 })
        {
            Add(s, R6, F6, UpgradeOutcome.Direct);
        }

        Add(3, R5, F6, UpgradeOutcome.ViaIntermediate);
        Add(4, R5, F6, UpgradeOutcome.EnvironmentFirst);
        Add(5, R5, F6, UpgradeOutcome.InsufficientData);
        foreach (var s in new[] { 3, 4, 5 })
        {
            Add(s, R5, F5, UpgradeOutcome.Direct, s == 5 ? PathBasis.Declared : PathBasis.Confirmed);
        }

        Add(6, R4, F6, UpgradeOutcome.EnvironmentFirst);
        Add(7, R4, F6, UpgradeOutcome.ViaIntermediate);
        Add(8, R4, F6, UpgradeOutcome.NoConfirmedPath);
        foreach (var s in new[] { 6, 7, 8 })
        {
            Add(s, R4, F4, UpgradeOutcome.Direct);
        }

        return ways;
    }

    private static BranchPlan Fix(string b) => new(b, BranchAction.FixHere, null, null);

    private static BranchPlan Move(string b, string to = New) => new(b, BranchAction.MoveTo, to, null);

    private static readonly PatchStrategy[] Four =
    [
        new("newest", [Fix(New), Move(Lts), Move(Old)]),
        new("lts", [Fix(New), Fix(Lts), Move(Old)]),
        new("every", [Fix(New), Fix(Lts), Fix(Old)]),
        new("leave", [Fix(New), Fix(Lts), new(Old, BranchAction.NotCovered, null, "Out of support")]),
    ];

    private static Dictionary<EffortKey, EffortRange> Estimates()
    {
        static EffortRange R(decimal from, decimal to) => new(from, to, "team", null);
        var all = new Dictionary<EffortKey, EffortRange>
        {
            [new(EffortItem.RolloutDirect)] = R(2, 4),
            [new(EffortItem.RolloutViaIntermediate)] = R(6, 10),
            [new(EffortItem.RolloutWithEnvironment)] = R(20, 40),
            [new(EffortItem.CustomerService)] = R(1, 3),
        };
        foreach (var (b, dev) in new[] { (New, 40m), (Lts, 30m), (Old, 60m) })
        {
            all[new(EffortItem.Development, b)] = R(dev, dev * 2);
            all[new(EffortItem.Testing, b)] = R(20, 30);
            all[new(EffortItem.Release, b)] = R(5, 5);
            all[new(EffortItem.Maintenance, b)] = R(4, 8);
        }

        return all;
    }

    private static readonly Dictionary<EffortTeam, decimal> Hours = new() { [EffortTeam.Development] = 45, [EffortTeam.Testing] = 20, [EffortTeam.Rollout] = 40, [EffortTeam.Service] = 10 };

    private static PatchInput Input(PatchStrategy[]? strategies = null) => new(
        [new(New, true, true, FixPossibility.Possible, F6, true, null), new(Lts, false, true, FixPossibility.Possible, F5, true, 12), new(Old, false, false, FixPossibility.Possible, F4, true, 6)],
        Base, Ways(), strategies ?? Four, Estimates(), Hours, new DateOnly(2027, 1, 4), null, 50);

    private static StrategyResult Of(PatchResult r, string key) => r.Strategies.Single(s => s.Key == key);

    [Fact]
    public void Coverage_of_the_four_strategies_is_what_the_table_worked_out_by_hand_says()
    {
        var r = PatchStrategies.Compare(Input());
        int[] Groups(string key) => [.. new[] { CoverageGroup.CoveredInBranch, CoverageGroup.CoveredByMove, CoverageGroup.NeedsEnvironment, CoverageGroup.Undecided, CoverageGroup.NotCovered }
            .Select(g => Of(r, key).Installations.Count(i => i.Group == g))];
        Assert.Equal([2, 2, 2, 2, 2], Groups("newest"));
        Assert.Equal([5, 1, 1, 1, 2], Groups("lts"));
        Assert.Equal([8, 0, 0, 1, 1], Groups("every"));
        Assert.Equal([5, 0, 0, 1, 4], Groups("leave"));
        Assert.All(r.Strategies, s => Assert.Equal(Base.Length, s.Installations.Count));
        Assert.Equal((4, 2, 1), (Of(r, "newest").Covered, Of(r, "newest").CoveredProduction, Of(r, "newest").CoveredCustomers));
        Assert.Equal((8, 6, 5), (Of(r, "every").Covered, Of(r, "every").CoveredProduction, Of(r, "every").CoveredCustomers));
        Assert.Equal((0, 1), (Of(r, "newest").CoveredDeclared, Of(r, "every").CoveredDeclared));
        // Each one without the fix has its reason.
        Assert.Equal([CoverageReason.EnvironmentFirst, CoverageReason.DataMissing, CoverageReason.EnvironmentFirst, CoverageReason.PathNotDescribed, CoverageReason.NoBranch, CoverageReason.ReleaseUnknown],
            Of(r, "newest").Installations.Where(i => i.Reason != CoverageReason.None).Select(i => i.Reason));
        Assert.Equal(3, Of(r, "leave").Installations.Count(i => i.Reason == CoverageReason.BranchNotCovered));
    }

    [Fact]
    public void Effort_and_time_are_the_sums_worked_out_by_hand()
    {
        var r = PatchStrategies.Compare(Input());
        var newest = Of(r, "newest");
        // 40+20+5 to 80+30+5; two direct, two through a release in between, two with the environment; three customers.
        Assert.Equal((65m, 115m), (newest.Engineering.From, newest.Engineering.To));
        Assert.Equal((0m, 0m), (newest.Maintenance.From, newest.Maintenance.To));
        Assert.Equal((2 * 2m + 2 * 6m + 2 * 20m, 2 * 4m + 2 * 10m + 2 * 40m), (newest.Rollout.From, newest.Rollout.To));
        Assert.Equal((3m, 9m), (newest.Service.From, newest.Service.To));
        Assert.Equal((65m + 56 + 3, 115m + 108 + 9), (newest.Total.From, newest.Total.To));
        // Development 45/45 to 85/45, tests 20/20 to 30/20, then the longer of 56/40 to 108/40 and 3/10 to 9/10.
        Assert.Equal((3.4m, 6.1m), (newest.Time.WeeksFrom, newest.Time.WeeksTo));
        // Two more channels: 12 and 6 months of maintenance.
        Assert.Equal((12 * 4m + 6 * 4, 12 * 8m + 6 * 8), (Of(r, "every").Maintenance.From, Of(r, "every").Maintenance.To));
        Assert.Equal(3, Of(r, "every").FixedBranches);
    }

    [Fact]
    public void Any_missing_estimate_takes_the_recommendation_away_and_is_named()
    {
        // Without a missing number the newest channel wins here: the others cover no more.
        var small = Input([Four[0], new("both", [Fix(New), Fix(Lts), Move(Old)])]) with { Installations = Base[..2] };
        Assert.Equal((StrategyVerdict.Recommended, "newest"), (PatchStrategies.Compare(small).Verdict, PatchStrategies.Compare(small).Recommended));
        Assert.Equal(["both"], PatchStrategies.Compare(small).Dominated);
        var used = new[]
        {
            new EffortKey(EffortItem.Development, New), new(EffortItem.Testing, New), new(EffortItem.Release, New), new(EffortItem.Development, Lts), new(EffortItem.Testing, Lts),
            new(EffortItem.Release, Lts), new(EffortItem.Maintenance, Lts), new(EffortItem.RolloutDirect), new(EffortItem.CustomerService),
        };
        Assert.All(used, key =>
        {
            var without = small.Estimates.Where(e => e.Key != key).ToDictionary();
            var r = PatchStrategies.Compare(small with { Estimates = without });
            Assert.Equal((StrategyVerdict.NotEnoughData, null), (r.Verdict, r.Recommended));
            Assert.Contains(MissingReason.EstimateMissing, r.Missing);
            Assert.Contains(r.Strategies, s => s.Total.Missing.Contains(key));
        });
        Assert.All(Enum.GetValues<EffortTeam>(), team => Assert.Contains(MissingReason.CapacityMissing, PatchStrategies.Compare(small with { WeeklyHours = Hours.Where(h => h.Key != team).ToDictionary() }).Missing));
        Assert.Contains(MissingReason.EstimateMissing, PatchStrategies.Compare(small with { Branches = [small.Branches[0], small.Branches[1] with { MaintenanceMonths = null }, small.Branches[2]] }).Missing);
        // Work that takes no time needs nobody, so no capacity is missing for it.
        var idle = small with
        {
            Estimates = small.Estimates.ToDictionary(e => e.Key, e => e.Key.Item == EffortItem.CustomerService ? new EffortRange(0, 0, "team", null) : e.Value),
            WeeklyHours = Hours.Where(h => h.Key != EffortTeam.Service).ToDictionary(),
        };
        Assert.DoesNotContain(MissingReason.CapacityMissing, PatchStrategies.Compare(idle).Missing);
        // Zero is a number somebody entered.
        Assert.Equal(StrategyVerdict.Recommended, PatchStrategies.Compare(small with { Estimates = small.Estimates.ToDictionary(e => e.Key, _ => new EffortRange(0, 0, "team", null)) }).Verdict);
    }

    [Fact]
    public void A_strategy_wins_only_when_it_is_worse_in_nothing()
    {
        var r = PatchStrategies.Compare(Input());
        Assert.Equal((StrategyVerdict.TradeOff, null), (r.Verdict, r.Recommended));
        AspectAnswer Answer(string a, string b, StrategyAspect aspect) => r.Comparisons.Single(c => c.Key == a && c.Other == b && c.Aspect == aspect).Answer;
        Assert.Equal(AspectAnswer.Better, Answer("every", "newest", StrategyAspect.Coverage));
        Assert.Equal(AspectAnswer.Worse, Answer("newest", "every", StrategyAspect.Coverage));
        Assert.Equal(AspectAnswer.Worse, Answer("every", "newest", StrategyAspect.Branches));
        // The same estimates stand on both sides: only the backport to 5.x and what it saves in the field differ.
        Assert.Equal(AspectAnswer.Same, Answer("lts", "leave", StrategyAspect.Branches));
        Assert.Equal(AspectAnswer.Better, Answer("leave", "lts", StrategyAspect.Effort));
        Assert.Equal(AspectAnswer.Worse, Answer("lts", "leave", StrategyAspect.Effort));
        Assert.Equal(AspectAnswer.Better, Answer("lts", "leave", StrategyAspect.Coverage));
    }

    [Fact]
    public void Overlapping_ranges_decide_nothing_but_common_estimates_cancel_out()
    {
        // The two totals overlap by far, yet the only difference is one more backport.
        var input = Input([Four[0], new("both", [Fix(New), Fix(Lts), Move(Old)])]) with { Installations = Base[..2] };
        input = input with { Estimates = input.Estimates.ToDictionary(e => e.Key, e => e.Key == new EffortKey(EffortItem.Development, New) ? new EffortRange(10, 300, "team", null) : e.Value) };
        var r = PatchStrategies.Compare(input);
        Assert.True(Of(r, "newest").Total.To > Of(r, "both").Total.From);
        Assert.Equal(AspectAnswer.Better, r.Comparisons.Single(c => c.Key == "newest" && c.Aspect == StrategyAspect.Effort).Answer);
        // Moving 5.x or fixing it there: which is cheaper depends on the numbers inside the ranges.
        var open = Input([Four[0], Four[1]]);
        Assert.Equal(AspectAnswer.Depends, PatchStrategies.Compare(open with { Estimates = open.Estimates.ToDictionary(e => e.Key, e => e.Key.Item == EffortItem.RolloutWithEnvironment ? new EffortRange(10, 900, "team", null) : e.Value) })
            .Comparisons.Single(c => c.Key == "newest" && c.Aspect == StrategyAspect.Effort).Answer);
    }

    [Theory]
    [InlineData(20, DeadlineVerdict.Misses)]
    [InlineData(30, DeadlineVerdict.Uncertain)]
    [InlineData(43, DeadlineVerdict.Meets)]
    public void A_deadline_inside_the_range_is_uncertain(int days, DeadlineVerdict expected)
    {
        var input = Input() with { Deadline = new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero).AddDays(days) };
        Assert.Equal(expected, Of(PatchStrategies.Compare(input), "newest").Time.Deadline);
    }

    [Fact]
    public void Too_many_open_installations_and_an_unknown_possibility_of_a_fix_stop_the_recommendation()
    {
        Assert.Contains(MissingReason.TooManyUndecided, PatchStrategies.Compare(Input() with { UndecidedLimitPercent = 19 }).Missing);
        Assert.DoesNotContain(MissingReason.TooManyUndecided, PatchStrategies.Compare(Input() with { UndecidedLimitPercent = 20 }).Missing);
        var unknown = Input() with { Branches = [.. Input().Branches.Select(b => b.Name == Lts ? b with { Fix = FixPossibility.Unknown } : b)] };
        Assert.Contains(MissingReason.FixPossibilityUnknown, PatchStrategies.Compare(unknown).Missing);
        // A fix that is out already needs no such word, and costs nothing more to make.
        var released = PatchStrategies.Compare(unknown with { Branches = [.. unknown.Branches.Select(b => b.Name == Lts ? b with { Planned = false } : b)] });
        Assert.DoesNotContain(MissingReason.FixPossibilityUnknown, released.Missing);
        Assert.Equal(65m, Of(released, "lts").Engineering.From);
        Assert.Contains(MissingReason.OneStrategy, PatchStrategies.Compare(Input([Four[0]])).Missing);
        Assert.Contains(MissingReason.NothingInScope, PatchStrategies.Compare(Input() with { Installations = [] }).Missing);
    }

    [Fact]
    public void An_installation_stands_where_its_worst_server_does()
    {
        PatchInstallation site = new(Id(101), Id(1001), true, false, [new(R6, New, true), new(R5, Lts, true)]);
        var ways = Ways();
        ways[(Id(101), R5, F6)] = Way(UpgradeOutcome.EnvironmentFirst);
        ways[(Id(101), R5, F5)] = Way(UpgradeOutcome.Direct);
        var r = PatchStrategies.Compare(Input() with { Installations = [site], Ways = ways });
        Assert.Equal(CoverageGroup.NeedsEnvironment, Of(r, "newest").Installations.Single().Group);
        Assert.Equal(CoverageGroup.CoveredInBranch, Of(r, "lts").Installations.Single().Group);
        Assert.Equal(CoverageReason.ReleaseNotAssessed, Of(PatchStrategies.Compare(Input() with { Installations = [Site(1, 1, true, New, R6, assessed: false)] }), "newest").Installations.Single().Reason);
    }

    [Fact]
    public void The_order_of_records_changes_nothing()
    {
        var input = Input();
        var turned = input with { Installations = [.. input.Installations.Reverse()], Branches = [.. input.Branches.Reverse()], Ways = input.Ways.Reverse().ToDictionary(), Estimates = input.Estimates.Reverse().ToDictionary() };
        string Text(PatchResult r) => System.Text.Json.JsonSerializer.Serialize(r);
        Assert.Equal(Text(PatchStrategies.Compare(input)), Text(PatchStrategies.Compare(turned)));
    }
}
