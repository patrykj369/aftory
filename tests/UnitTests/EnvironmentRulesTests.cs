// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.KnownIssues;

namespace Aftory.UnitTests;

/// <summary>How much a fact about the environment is worth (T-UP-01) and what a condition of a known issue makes of it (T-KI-04).</summary>
public class EnvironmentRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly EnvironmentSettings Settings = new() { SourceDays = 30, DeclaredDays = 365 };
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();

    private static EnvironmentFact Fact(string? value, Guid? source, double daysAgo, double? recordedDaysAgo = null, bool observed = true) => new()
    {
        Id = Guid.CreateVersion7(),
        Value = value,
        Origin = source is null ? FactOrigin.Manual : FactOrigin.Source,
        SourceId = source,
        ObservedAt = observed ? Now.AddDays(-daysAgo) : null,
        RecordedAt = Now.AddDays(-(recordedDaysAgo ?? daysAgo)),
    };

    private static EnvironmentReading Read(IEnumerable<EnvironmentFact> facts, Func<EnvironmentFact, bool>? trusted = null) =>
        EnvironmentRules.Read(facts, VersionComparison.Dotted, Settings, trusted ?? (_ => true), Now);

    [Fact]
    public void Every_class_has_its_own_rule()
    {
        Assert.Equal((FactClass.Unknown, FactReason.Missing), Pair(Read([])));
        Assert.Equal((FactClass.Confirmed, FactReason.None), Pair(Read([Fact("15.4", First, 2)])));
        Assert.Equal((FactClass.Declared, FactReason.None), Pair(Read([Fact("15.4", null, 200)])));
        Assert.Equal((FactClass.Stale, FactReason.Expired), Pair(Read([Fact("15.4", First, 31)])));
        Assert.Equal((FactClass.Stale, FactReason.Expired), Pair(Read([Fact("15.4", null, 366)])));
        Assert.Equal((FactClass.Stale, FactReason.SourceNotTrusted), Pair(Read([Fact("15.4", First, 2)], _ => false)));
        Assert.Equal((FactClass.Conflicting, FactReason.SourcesDisagree), Pair(Read([Fact("15.4", First, 2), Fact("14.9", Second, 3)])));
        static (FactClass, FactReason) Pair(EnvironmentReading r) => (r.Class, r.Reason);
    }

    [Fact]
    public void A_source_comes_before_a_person_and_the_difference_shows()
    {
        var r = Read([Fact("15.4", First, 5), Fact("16.0", null, 1)]);
        Assert.Equal((FactClass.Confirmed, FactReason.DeclaredDiffers, "15.4", "16.0"), (r.Class, r.Reason, r.Fact!.Value, Assert.Single(r.Others).Value));
        // Once the source is not trusted any more, the person's word counts, still only as declared.
        r = Read([Fact("15.4", First, 5), Fact("16.0", null, 1)], _ => false);
        Assert.Equal((FactClass.Declared, "16.0"), (r.Class, r.Fact!.Value));
    }

    [Fact]
    public void Two_sources_that_say_the_same_in_other_words_agree()
    {
        Assert.Equal(FactClass.Confirmed, Read([Fact("15.4", First, 2), Fact("15.4.0", Second, 3)]).Class);
        Assert.Equal(FactClass.Conflicting, Read([Fact(null, First, 2), Fact("15.4", Second, 3)]).Class);
        Assert.Equal(FactClass.Confirmed, Read([Fact("14.0", Second, 40), Fact("15.4", First, 2)]).Class);
    }

    [Fact]
    public void The_newest_word_of_a_source_and_the_last_entry_of_a_person_count_in_any_order()
    {
        var facts = new[] { Fact("15.1", First, 9, 1), Fact("15.4", First, 2, 2), Fact("15.0", First, 20) };
        Assert.All(new[] { facts, [.. facts.Reverse()] }, f => Assert.Equal("15.4", Read(f).Fact!.Value));
        // A correction entered later with an earlier date of observation replaces what was entered before.
        Assert.Equal("14.0", Read([Fact("15.0", null, 1, 5), Fact("14.0", null, 30, 1)]).Fact!.Value);
    }

    [Fact]
    public void Without_a_time_of_observation_the_time_of_recording_counts()
    {
        var r = Read([Fact("15.0", null, 10, observed: false)]);
        Assert.Equal((Now.AddDays(355), null), (r.ValidUntil, r.Fact!.ObservedAt));
    }

    [Theory]
    [InlineData("15.0", "17.0", "15.0", true)]
    [InlineData("15.0", "17.0", "16.9.9", true)]
    [InlineData("15.0", "17.0", "17.0", false)]
    [InlineData("15.0", "17.0", "14.99", false)]
    [InlineData("15.0", null, "15", true)]
    [InlineData(null, "15.4", "2.0", true)]
    [InlineData("15.0", "17.0", "sixteen", null)]
    [InlineData("15.0", "17.0", null, false)]
    public void A_range_includes_its_start_and_leaves_out_its_end(string? from, string? below, string? value, bool? expected) =>
        Assert.Equal(expected, new VersionRange(from, below, null).Holds(VersionComparison.Dotted, value));

    [Fact]
    public void A_list_is_compared_without_an_order()
    {
        var list = new VersionRange(null, null, ["Jammy", "noble"]);
        Assert.True(list.Holds(VersionComparison.Listed, "jammy"));
        Assert.False(list.Holds(VersionComparison.Listed, "focal"));
        // A spelling that cannot be compared with the list may be one of its versions, so nobody is ruled out by it.
        var numbers = new VersionRange(null, null, ["15.4", "15.5"]);
        Assert.Null(numbers.Holds(VersionComparison.Dotted, "15.4-1"));
        Assert.True(numbers.Holds(VersionComparison.Dotted, "15.4"));
        Assert.False(numbers.Holds(VersionComparison.Dotted, "15.6"));
        Assert.NotNull(new VersionRange("1", null, null).Problem(VersionComparison.Listed));
        Assert.Null(list.Problem(VersionComparison.Listed));
    }

    [Fact]
    public void A_range_written_by_mistake_is_refused()
    {
        Assert.NotNull(new VersionRange("17", "15", null).Problem(VersionComparison.Dotted));
        Assert.NotNull(new VersionRange("15", "15", null).Problem(VersionComparison.Dotted));
        Assert.NotNull(new VersionRange(null, null, null).Problem(VersionComparison.Dotted));
        Assert.NotNull(new VersionRange("15", null, ["16"]).Problem(VersionComparison.Dotted));
        Assert.NotNull(new VersionRange("fifteen", null, null).Problem(VersionComparison.Dotted));
        Assert.Null(new VersionRange("15", "17", null).Problem(VersionComparison.Dotted));
    }

    [Theory]
    [InlineData("15", "17", "16", "18", true)]
    [InlineData("15", "16", "16", "18", false)]
    [InlineData("15", null, null, "15", false)]
    [InlineData(null, "17", null, "3", true)]
    public void Two_ranges_share_a_version_or_not(string? f1, string? b1, string? f2, string? b2, bool expected)
    {
        var (a, b) = (new VersionRange(f1, b1, null), new VersionRange(f2, b2, null));
        Assert.Equal(expected, VersionRange.Overlap(VersionComparison.Dotted, a, b));
        Assert.Equal(expected, VersionRange.Overlap(VersionComparison.Dotted, b, a));
        Assert.True(VersionRange.Overlap(VersionComparison.Dotted, new(null, null, ["3", "16"]), new("15", "17", null)));
    }

    private static readonly EnvironmentComponent Component = new() { Id = Guid.NewGuid(), Key = "engine", Name = "Engine", Kind = ComponentKind.Database, Comparison = VersionComparison.Dotted };
    private static readonly ComponentRange Below15 = new(Component.Id, "engine", "Engine", null, "15.4", null);

    private static ConditionFinding Judge(params EnvironmentReading[] readings) => IssueConditions.Judge(Below15, Component, readings);

    [Fact]
    public void Only_confirmed_data_decide_a_condition()
    {
        Assert.Equal((ConditionResult.Met, EnvironmentGap.None), Pair(Judge(Read([Fact("14.0", First, 1)]))));
        Assert.Equal((ConditionResult.NotMet, EnvironmentGap.None), Pair(Judge(Read([Fact("16.0", First, 1)]))));
        Assert.Equal((ConditionResult.NotMet, EnvironmentGap.None), Pair(Judge(Read([Fact(null, First, 1)]))));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.DeclaredOnly), Pair(Judge(Read([Fact("16.0", null, 1)]))));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.Expired), Pair(Judge(Read([Fact("16.0", First, 40)]))));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.SourceNotTrusted), Pair(Judge(Read([Fact("16.0", First, 1)], _ => false))));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.SourcesDisagree), Pair(Judge(Read([Fact("16.0", First, 1), Fact("14.0", Second, 1)]))));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.NotComparable), Pair(Judge(Read([Fact("latest", First, 1)]))));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.Missing), Pair(Judge()));
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.ComponentRemoved), Pair(IssueConditions.Judge(Below15, null, [Read([Fact("16.0", First, 1)])])));
        static (ConditionResult, EnvironmentGap) Pair(ConditionFinding f) => (f.Result, f.Gap);
    }

    [Fact]
    public void One_server_is_enough_to_meet_a_condition_and_every_server_is_needed_to_rule_it_out()
    {
        var (old, current, unknown) = (Read([Fact("14.0", First, 1)]), Read([Fact("16.0", First, 1)]), Read([]));
        Assert.Equal(ConditionResult.Met, Judge(current, old).Result);
        Assert.Equal(ConditionResult.Met, Judge(unknown, old).Result);
        Assert.Equal(ConditionResult.NotMet, Judge(current, current).Result);
        Assert.Equal(ConditionResult.Undecided, Judge(current, unknown).Result);
    }

    [Fact]
    public void A_confirmed_word_about_the_whole_installation_keeps_a_condition_open_when_the_servers_say_otherwise()
    {
        var (old, current) = (Read([Fact("14.0", First, 1)]), Read([Fact("16.0", First, 1)]));
        var against = IssueConditions.Judge(Below15, Component, [current], old);
        Assert.Equal((ConditionResult.Undecided, EnvironmentGap.SourcesDisagree), (against.Result, against.Gap));
        Assert.Equal(["14.0", "16.0"], against.Values);
        Assert.Equal(ConditionResult.NotMet, IssueConditions.Judge(Below15, Component, [current], current).Result);
        // What nobody confirmed, or what grew old, contradicts nothing.
        Assert.Equal(ConditionResult.NotMet, IssueConditions.Judge(Below15, Component, [current], Read([Fact("14.0", null, 1)])).Result);
        Assert.Equal(ConditionResult.NotMet, IssueConditions.Judge(Below15, Component, [current], Read([Fact("14.0", First, 40)])).Result);
    }
}
