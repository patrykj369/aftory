// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Identity;
using Aftory.Domain.Upgrades;

namespace Aftory.Domain.Strategies;

/// <summary>What a strategy does with one branch, which is a channel of the release lifecycle (ADR-049, docs/116 §4).</summary>
public enum BranchAction
{
    /// <summary>The fix is released in this branch.</summary>
    FixHere = 1,
    /// <summary>Its customers go to another branch that gets the fix.</summary>
    MoveTo,
    /// <summary>A person decided that it gets none, and said why.</summary>
    NotCovered,
}

/// <summary>Whether the fix can be made in a branch, as a person said.</summary>
public enum FixPossibility
{
    Unknown = 1,
    Possible,
    NotPossible,
}

/// <summary>Where an installation ends up under a strategy, the worst first (docs/116 §6).</summary>
public enum CoverageGroup
{
    NotCovered = 1,
    Undecided,
    NeedsEnvironment,
    CoveredByMove,
    CoveredInBranch,
}

public enum CoverageReason
{
    None = 1,
    /// <summary>What runs on some server is not confirmed.</summary>
    ReleaseUnknown,
    /// <summary>Nobody decided whether the running release has the problem.</summary>
    ReleaseNotAssessed,
    /// <summary>No channel of the lifecycle policy lists the running release.</summary>
    NoBranch,
    BranchNotCovered,
    /// <summary>The producer described no way to the release with the fix.</summary>
    PathNotDescribed,
    PathForbidden,
    /// <summary>The way is there, but data about the installation or the requirements are missing.</summary>
    DataMissing,
    EnvironmentFirst,
}

/// <summary>Hours as a range a person gave, with where they come from. Nothing entered is null, never zero.</summary>
public sealed record EffortRange(decimal From, decimal To, string Source, DateOnly? Date);

/// <summary>The teams whose capacity decides how long a strategy takes.</summary>
public enum EffortTeam
{
    Development = 1,
    Testing,
    Rollout,
    Service,
}

public enum EffortItem
{
    Development = 1,
    Testing,
    /// <summary>Building and publishing the release; the work of the developers.</summary>
    Release,
    /// <summary>Per month, for every fixed branch except the newest one.</summary>
    Maintenance,
    RolloutDirect,
    RolloutViaIntermediate,
    RolloutWithEnvironment,
    CustomerService,
}

/// <summary>One estimate; <c>Branch</c> only for the items counted per branch.</summary>
public readonly record struct EffortKey(EffortItem Item, string? Branch = null);

/// <param name="Name">The channel.</param>
/// <param name="Newest">The branch the product goes on in; maintenance is counted for the others.</param>
/// <param name="Supported">Some release of the branch is still supported.</param>
/// <param name="Fix">Whether the fix can be made there.</param>
/// <param name="FixTarget">The release that carries the fix, registered or planned; null when neither is known.</param>
/// <param name="Planned">The fix is not released yet, so it still has to be made.</param>
/// <param name="MaintenanceMonths">For how long an additional branch is kept.</param>
public sealed record PatchBranch(string Name, bool Newest, bool Supported, FixPossibility Fix, Guid? FixTarget, bool Planned, int? MaintenanceMonths);

/// <summary>A release that runs on some server and still has the problem, or that nobody assessed.</summary>
public sealed record PatchStart(Guid ReleaseId, string? Branch, bool Assessed);

public sealed record PatchInstallation(Guid Id, Guid CustomerId, bool Production, bool ReleaseUnknown, IReadOnlyList<PatchStart> Starts);

/// <summary>What the upgrade engine says about the way of one installation from one release to one target.</summary>
public sealed record PatchWay(UpgradeOutcome Outcome, NoPathReason NoPath, PathBasis Basis, EnvironmentGap Gap);

public sealed record BranchPlan(string Branch, BranchAction Action, string? MoveTo, string? Reason);

public sealed record PatchStrategy(string Key, IReadOnlyList<BranchPlan> Branches);

/// <summary>Everything a comparison depends on. The order of the lists does not matter, except that of the strategies.</summary>
public sealed record PatchInput(IReadOnlyList<PatchBranch> Branches, IReadOnlyList<PatchInstallation> Installations, IReadOnlyDictionary<(Guid Installation, Guid Start, Guid Target), PatchWay> Ways,
    IReadOnlyList<PatchStrategy> Strategies, IReadOnlyDictionary<EffortKey, EffortRange> Estimates, IReadOnlyDictionary<EffortTeam, decimal> WeeklyHours, DateOnly StartsOn, DateTimeOffset? Deadline,
    int UndecidedLimitPercent);

public sealed record Coverage(Guid InstallationId, CoverageGroup Group, CoverageReason Reason, EnvironmentGap Gap, bool Declared, bool ViaIntermediate, string? Branch, string? FixBranch, Guid? TargetReleaseId);

/// <summary>A sum of ranges. While an estimate is missing it reads "at least", and nothing is compared with it.</summary>
public sealed record EffortSum(decimal From, decimal To, IReadOnlyList<EffortKey> Missing);

public enum DeadlineVerdict
{
    /// <summary>No deadline, or the time is not known.</summary>
    None = 1,
    Meets,
    Misses,
    /// <summary>The deadline lies inside the range.</summary>
    Uncertain,
}

/// <summary>Weeks from the start, or what is missing to say it.</summary>
public sealed record StrategyTime(decimal? WeeksFrom, decimal? WeeksTo, IReadOnlyList<EffortTeam> MissingCapacity, DeadlineVerdict Deadline);

public sealed record StrategyResult(string Key, IReadOnlyList<Coverage> Installations, int Covered, int CoveredProduction, int CoveredCustomers, int CoveredDeclared, EffortSum Engineering,
    EffortSum Maintenance, EffortSum Rollout, EffortSum Service, EffortSum Total, StrategyTime Time, int FixedBranches);

public enum StrategyVerdict
{
    Recommended = 1,
    TradeOff,
    NotEnoughData,
}

public enum MissingReason
{
    /// <summary>An estimate that some strategy needs is not entered.</summary>
    EstimateMissing = 1,
    CapacityMissing,
    /// <summary>Nobody said whether the fix can be made in a branch some strategy fixes.</summary>
    FixPossibilityUnknown,
    /// <summary>Too many installations cannot be decided.</summary>
    TooManyUndecided,
    /// <summary>There is nothing to compare with.</summary>
    OneStrategy,
    NothingInScope,
}

/// <summary>What two strategies are compared by (docs/116 §7).</summary>
public enum StrategyAspect
{
    Coverage = 1,
    ProductionCoverage,
    Effort,
    Time,
    Branches,
}

public enum AspectAnswer
{
    Better = 1,
    Same,
    Worse,
    /// <summary>It depends on where in the ranges the estimates turn out to be.</summary>
    Depends,
    Unknown,
}

public sealed record AspectComparison(string Key, string Other, StrategyAspect Aspect, AspectAnswer Answer);

public sealed record PatchResult(IReadOnlyList<StrategyResult> Strategies, StrategyVerdict Verdict, string? Recommended, IReadOnlyList<string> Dominated, IReadOnlyList<MissingReason> Missing,
    IReadOnlyList<AspectComparison> Comparisons);

/// <summary>
/// Compares a few named strategies (FR-122 to FR-128, PSCP-189, PSCP-190, docs/116). A pure function: no weights, no solver,
/// no default numbers. A strategy is recommended only when it is not worse than any other in any respect.
/// </summary>
public static class PatchStrategies
{
    public const string Algorithm = "patch-strategy-v1";
    public const int MinStrategies = 2;
    public const int MaxStrategies = 8;
    public const int DefaultUndecidedLimitPercent = 20;

    public static PatchResult Compare(PatchInput input)
    {
        var installations = input.Installations.OrderBy(i => i.Id).ToList();
        var branches = input.Branches.ToDictionary(b => b.Name, StringComparer.Ordinal);
        var measured = input.Strategies.Select(s => Measure(input, s, installations, branches)).ToList();
        var results = measured.Select(m => m.Result).ToList();

        var missing = new List<MissingReason>();
        void Need(bool when, MissingReason reason)
        {
            if (when)
            {
                missing.Add(reason);
            }
        }

        Need(installations.Count == 0, MissingReason.NothingInScope);
        Need(results.Count < MinStrategies, MissingReason.OneStrategy);
        Need(input.Strategies.SelectMany(s => s.Branches).Any(b => b.Action == BranchAction.FixHere && branches[b.Branch].Fix == FixPossibility.Unknown && branches[b.Branch].Planned), MissingReason.FixPossibilityUnknown);
        Need(results.Any(r => r.Total.Missing.Count > 0), MissingReason.EstimateMissing);
        Need(results.Any(r => r.Time.MissingCapacity.Count > 0), MissingReason.CapacityMissing);
        Need(installations.Count > 0 && results.Any(r => r.Installations.Count(i => i.Group == CoverageGroup.Undecided) * 100 > input.UndecidedLimitPercent * installations.Count), MissingReason.TooManyUndecided);

        var comparisons = (from a in measured from b in measured where a.Result.Key != b.Result.Key from c in Aspects(input, a, b) select c).ToList();
        bool Beats(string a, string b)
        {
            var pair = comparisons.Where(c => c.Key == a && c.Other == b).ToList();
            return pair.All(c => c.Answer is AspectAnswer.Better or AspectAnswer.Same) && pair.Any(c => c.Answer == AspectAnswer.Better);
        }

        var dominated = results.Where(r => results.Any(o => o.Key != r.Key && Beats(o.Key, r.Key))).Select(r => r.Key).ToList();
        var winner = missing.Count > 0 ? null : results.FirstOrDefault(r => results.All(o => o.Key == r.Key || Beats(r.Key, o.Key)))?.Key;
        return new(results, missing.Count > 0 ? StrategyVerdict.NotEnoughData : winner is null ? StrategyVerdict.TradeOff : StrategyVerdict.Recommended, winner, dominated, missing, comparisons);
    }

    // ---- where installations end up ----------------------------------------------------------------------------------

    /// <summary>How many times each estimate counts. The same estimates stand on both sides of a comparison, so common ones cancel out.</summary>
    private sealed record Measured(StrategyResult Result, IReadOnlyDictionary<EffortKey, int> Counts);

    private static Measured Measure(PatchInput input, PatchStrategy strategy, List<PatchInstallation> installations, Dictionary<string, PatchBranch> branches)
    {
        var plans = strategy.Branches.ToDictionary(b => b.Branch, StringComparer.Ordinal);
        var rows = installations.Select(i => Cover(input, i, plans, branches)).ToList();
        var byId = installations.ToDictionary(i => i.Id);
        static bool Covered(Coverage c) => c.Group is CoverageGroup.CoveredInBranch or CoverageGroup.CoveredByMove;

        var counts = new Dictionary<EffortKey, int>();
        void Count(EffortKey key, int times)
        {
            if (times > 0)
            {
                counts[key] = counts.GetValueOrDefault(key) + times;
            }
        }

        var fixes = strategy.Branches.Where(b => b.Action == BranchAction.FixHere).Select(b => branches[b.Branch]).ToList();
        foreach (var b in fixes.Where(b => b.Planned))
        {
            Count(new(EffortItem.Development, b.Name), 1);
            Count(new(EffortItem.Testing, b.Name), 1);
            Count(new(EffortItem.Release, b.Name), 1);
        }

        foreach (var b in fixes.Where(b => !b.Newest))
        {
            Count(new(EffortItem.Maintenance, b.Name), b.MaintenanceMonths ?? 1);
        }

        var updated = rows.Where(r => Covered(r) || r.Group == CoverageGroup.NeedsEnvironment).ToList();
        Count(new(EffortItem.RolloutDirect), rows.Count(r => Covered(r) && !r.ViaIntermediate));
        Count(new(EffortItem.RolloutViaIntermediate), rows.Count(r => Covered(r) && r.ViaIntermediate));
        Count(new(EffortItem.RolloutWithEnvironment), rows.Count(r => r.Group == CoverageGroup.NeedsEnvironment));
        Count(new(EffortItem.CustomerService), updated.Select(r => byId[r.InstallationId].CustomerId).Distinct().Count());

        EffortSum Sum(params EffortItem[] items)
        {
            var chosen = counts.Where(c => items.Contains(c.Key.Item)).OrderBy(c => c.Key.Item).ThenBy(c => c.Key.Branch, StringComparer.Ordinal).ToList();
            // Months nobody entered leave the maintenance open, however well the hours per month are known.
            bool Known(EffortKey k) => input.Estimates.ContainsKey(k) && (k.Item != EffortItem.Maintenance || branches[k.Branch!].MaintenanceMonths is not null);
            return new(chosen.Where(c => Known(c.Key)).Sum(c => c.Value * input.Estimates[c.Key].From), chosen.Where(c => Known(c.Key)).Sum(c => c.Value * input.Estimates[c.Key].To),
                [.. chosen.Where(c => !Known(c.Key)).Select(c => c.Key)]);
        }

        var customers = installations.GroupBy(i => i.CustomerId).ToDictionary(g => g.Key, g => g.Select(i => i.Id).ToHashSet());
        var covered = rows.Where(Covered).Select(r => r.InstallationId).ToHashSet();
        var result = new StrategyResult(strategy.Key, rows, covered.Count, rows.Count(r => Covered(r) && byId[r.InstallationId].Production), customers.Values.Count(c => c.IsSubsetOf(covered)),
            rows.Count(r => Covered(r) && r.Declared), Sum(EffortItem.Development, EffortItem.Testing, EffortItem.Release), Sum(EffortItem.Maintenance),
            Sum(EffortItem.RolloutDirect, EffortItem.RolloutViaIntermediate, EffortItem.RolloutWithEnvironment), Sum(EffortItem.CustomerService), Sum(Enum.GetValues<EffortItem>()),
            Time(input, counts), fixes.Count);
        return new(result, counts);
    }

    private static Coverage Cover(PatchInput input, PatchInstallation i, Dictionary<string, BranchPlan> plans, Dictionary<string, PatchBranch> branches)
    {
        if (i.ReleaseUnknown || i.Starts.Count == 0)
        {
            return new(i.Id, CoverageGroup.Undecided, CoverageReason.ReleaseUnknown, EnvironmentGap.None, false, false, null, null, null);
        }

        // Servers on different releases can go different ways; the installation is where its worst server is.
        return i.Starts.OrderBy(s => s.ReleaseId).Select(s => Cover(input, i, s, plans, branches)).OrderBy(c => c.Group).ThenByDescending(c => c.ViaIntermediate).First() is var worst
            && i.Starts.Count > 1 ? worst with { Declared = i.Starts.Any(s => Cover(input, i, s, plans, branches).Declared) } : worst;
    }

    private static Coverage Cover(PatchInput input, PatchInstallation i, PatchStart start, Dictionary<string, BranchPlan> plans, Dictionary<string, PatchBranch> branches)
    {
        Coverage Out(CoverageGroup group, CoverageReason reason, PatchWay? way = null, string? fix = null, Guid? target = null) => new(i.Id, group, reason, way?.Gap ?? EnvironmentGap.None,
            way?.Basis == PathBasis.Declared, way?.Outcome == UpgradeOutcome.ViaIntermediate, start.Branch, fix, target);
        if (!start.Assessed)
        {
            return Out(CoverageGroup.Undecided, CoverageReason.ReleaseNotAssessed);
        }

        if (start.Branch is null)
        {
            return Out(CoverageGroup.NotCovered, CoverageReason.NoBranch);
        }

        if (!plans.TryGetValue(start.Branch, out var plan) || plan.Action == BranchAction.NotCovered)
        {
            return Out(CoverageGroup.NotCovered, CoverageReason.BranchNotCovered);
        }

        var fixBranch = plan.Action == BranchAction.MoveTo ? plan.MoveTo! : start.Branch;
        if (branches[fixBranch].FixTarget is not { } target || !input.Ways.TryGetValue((i.Id, start.ReleaseId, target), out var way))
        {
            return Out(CoverageGroup.NotCovered, CoverageReason.PathNotDescribed, null, fixBranch);
        }

        return way.Outcome switch
        {
            UpgradeOutcome.Direct or UpgradeOutcome.ViaIntermediate or UpgradeOutcome.AtTarget =>
                Out(plan.Action == BranchAction.MoveTo ? CoverageGroup.CoveredByMove : CoverageGroup.CoveredInBranch, CoverageReason.None, way, fixBranch, target),
            UpgradeOutcome.EnvironmentFirst => Out(CoverageGroup.NeedsEnvironment, CoverageReason.EnvironmentFirst, way, fixBranch, target),
            UpgradeOutcome.InsufficientData => Out(CoverageGroup.Undecided, CoverageReason.DataMissing, way, fixBranch, target),
            _ => Out(CoverageGroup.NotCovered, way.NoPath == NoPathReason.Forbidden ? CoverageReason.PathForbidden : CoverageReason.PathNotDescribed, null, fixBranch),
        };
    }

    // ---- time --------------------------------------------------------------------------------------------------------

    private static EffortTeam? Team(EffortItem item) => item switch
    {
        EffortItem.Development or EffortItem.Release => EffortTeam.Development,
        EffortItem.Testing => EffortTeam.Testing,
        EffortItem.Maintenance => null, // goes on after the fix is out
        EffortItem.CustomerService => EffortTeam.Service,
        _ => EffortTeam.Rollout,
    };

    /// <summary>Development, then testing, then rollout and service side by side. No holidays, queues or service windows.</summary>
    private static StrategyTime Time(PatchInput input, Dictionary<EffortKey, int> counts)
    {
        // Work of zero hours, written as such, needs nobody's time.
        var teams = counts.Keys.Where(k => !(input.Estimates.TryGetValue(k, out var e) && e.To == 0)).Select(k => Team(k.Item)).OfType<EffortTeam>().Distinct().Order().ToList();
        var open = teams.Where(t => !input.WeeklyHours.ContainsKey(t)).ToList();
        if (open.Count > 0 || counts.Keys.Any(k => Team(k.Item) is not null && !input.Estimates.ContainsKey(k)))
        {
            return new(null, null, open, DeadlineVerdict.None);
        }

        decimal Weeks(EffortTeam team, Func<EffortRange, decimal> end) => !input.WeeklyHours.TryGetValue(team, out var hours) ? 0
            : counts.Where(c => Team(c.Key.Item) == team).Sum(c => c.Value * end(input.Estimates[c.Key])) / hours;
        decimal All(Func<EffortRange, decimal> end) => Weeks(EffortTeam.Development, end) + Weeks(EffortTeam.Testing, end) + Math.Max(Weeks(EffortTeam.Rollout, end), Weeks(EffortTeam.Service, end));
        var (from, to) = (All(r => r.From), All(r => r.To));
        var start = new DateTimeOffset(input.StartsOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        // Compared in days, so that a very long estimate cannot run past the calendar.
        var verdict = input.Deadline is not { } deadline ? DeadlineVerdict.None
            : to * 7 <= (decimal)(deadline - start).TotalDays ? DeadlineVerdict.Meets
            : from * 7 > (decimal)(deadline - start).TotalDays ? DeadlineVerdict.Misses : DeadlineVerdict.Uncertain;
        return new(Math.Round(from, 1, MidpointRounding.AwayFromZero), Math.Round(to, 1, MidpointRounding.AwayFromZero), [], verdict);
    }

    // ---- one against another -----------------------------------------------------------------------------------------

    private static IEnumerable<AspectComparison> Aspects(PatchInput input, Measured a, Measured b)
    {
        static AspectAnswer More(int mine, int other) => mine == other ? AspectAnswer.Same : mine > other ? AspectAnswer.Better : AspectAnswer.Worse;
        AspectComparison Is(StrategyAspect aspect, AspectAnswer answer) => new(a.Result.Key, b.Result.Key, aspect, answer);
        yield return Is(StrategyAspect.Coverage, More(a.Result.Covered, b.Result.Covered));
        yield return Is(StrategyAspect.ProductionCoverage, More(a.Result.CoveredProduction, b.Result.CoveredProduction));
        yield return Is(StrategyAspect.Effort, Less(a.Result.Total.Missing.Count > 0 || b.Result.Total.Missing.Count > 0 ? null : Most(input, a, b, _ => 1), () => Most(input, b, a, _ => 1)));
        yield return Is(StrategyAspect.Time, Less(a.Result.Time.WeeksTo is null || b.Result.Time.WeeksTo is null ? null : MostTime(input, a, b), () => MostTime(input, b, a)));
        yield return Is(StrategyAspect.Branches, More(b.Result.FixedBranches, a.Result.FixedBranches));
    }

    /// <param name="most">The most by which the first can exceed the second for any values inside the ranges.</param>
    /// <param name="reverse">The same the other way round.</param>
    private static AspectAnswer Less(decimal? most, Func<decimal> reverse) => most switch
    {
        null => AspectAnswer.Unknown,
        < 0 => AspectAnswer.Better,
        _ when reverse() is var other && other < 0 => AspectAnswer.Worse,
        0 when reverse() == 0 => AspectAnswer.Same,
        0 => AspectAnswer.Same, // never dearer, sometimes equal
        _ => AspectAnswer.Depends,
    };

    /// <summary>The largest possible difference of the two sums when every estimate has one value on both sides.</summary>
    private static decimal Most(PatchInput input, Measured a, Measured b, Func<EffortItem, decimal> weight) =>
        a.Counts.Keys.Union(b.Counts.Keys).Sum(k =>
        {
            var difference = (a.Counts.GetValueOrDefault(k) - b.Counts.GetValueOrDefault(k)) * weight(k.Item);
            return difference == 0 ? 0 : difference * (difference > 0 ? input.Estimates[k].To : input.Estimates[k].From);
        });

    /// <summary>
    /// An upper bound of the difference in weeks. The last phase is the longer of two, so for each way the first can end the
    /// closest way of the second is taken: "not longer" is only said when it is certain.
    /// </summary>
    private static decimal MostTime(PatchInput input, Measured a, Measured b)
    {
        decimal Rate(EffortTeam team) => input.WeeklyHours.TryGetValue(team, out var hours) ? 1 / hours : 0;
        decimal Part(Measured x, Measured y, EffortTeam? mine, EffortTeam? other)
        {
            // Counts of the estimates of the chosen teams, the other side with a minus.
            var keys = x.Counts.Keys.Union(y.Counts.Keys);
            return keys.Sum(k =>
            {
                var team = Team(k.Item);
                var early = team is EffortTeam.Development or EffortTeam.Testing;
                var weight = (early || team == mine ? x.Counts.GetValueOrDefault(k) * Rate(team ?? 0) : 0) - (early || team == other ? y.Counts.GetValueOrDefault(k) * Rate(team ?? 0) : 0);
                return weight == 0 || team is null ? 0 : weight * (weight > 0 ? input.Estimates[k].To : input.Estimates[k].From);
            });
        }

        EffortTeam[] last = [EffortTeam.Rollout, EffortTeam.Service];
        return Math.Round(last.Max(mine => last.Min(other => Part(a, b, mine, other))), 9);
    }
}

/// <summary>
/// A comparison somebody kept (docs/116 §8): what was asked, the whole answer and the checksum of the data. Written once;
/// estimates and capacity are internal and leave the organisation nowhere.
/// </summary>
public sealed class PatchComparison : ITenantOwned
{
    public const int MaxTitleLength = 200;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    public Guid? VulnerabilityId { get; init; }
    public Guid? KnownIssueId { get; init; }
    public required string Title { get; init; }
    public required string Request { get; init; }
    public required string Document { get; init; }
    public required string Sha256 { get; init; }
    public required string InputSha256 { get; init; }
    public List<Guid> RelatedProducts { get; init; } = [];
    public bool OutsideAccess { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>A strategy a person chose, with the reason. The next decision about the same subject replaces it and both stay.</summary>
public sealed class PatchDecision : ITenantOwned
{
    public const int MaxReasonLength = 2000;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    public Guid ComparisonId { get; init; }
    public Guid CampaignId { get; init; }
    public required string StrategyKey { get; init; }
    public required string Reason { get; init; }
    public bool WasRecommended { get; init; }
    public Guid? ReplacesId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
