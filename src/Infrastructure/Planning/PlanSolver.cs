// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Numerics;

namespace Aftory.Infrastructure.Planning;

public enum SolverMode
{
    /// <summary>The search finished: no feasible selection is better by the objective.</summary>
    Optimal = 1,
    /// <summary>A feasible selection without proof of optimum (too many candidates or the time ran out).</summary>
    Heuristic,
}

/// <summary>One choice the solver may take: a candidate from the coverage (docs/32) with its cost and gaps.</summary>
public sealed record SolverItem(string Id, int Minutes, IReadOnlyList<Guid> GapIds);

public sealed record SolverOptions(int ExactCandidateLimit = 40, TimeSpan? TimeLimit = null)
{
    public TimeSpan Limit => TimeLimit ?? TimeSpan.FromSeconds(2);
}

/// <summary>A selection in the order it was explained: each step names the gaps it newly covers.</summary>
public sealed record SolverStep(string Id, int Minutes, IReadOnlyList<Guid> NewGapIds);

public sealed record SolverResult(SolverMode Mode, IReadOnlyList<SolverStep> Steps, int Minutes, int Covered, IReadOnlyList<Guid> UncoveredGapIds,
    string? HeuristicReason, long Nodes);

/// <summary>
/// Chooses candidates within a minute budget (docs/05 §5): maximise distinct covered gaps, then minimise minutes,
/// then the number of actions, then the smallest ids. A gap counts once however many candidates cover it.
/// Exact branch and bound for small inputs with a hard time limit; otherwise, or on timeout, greedy marginal
/// coverage per minute with redundancy removal, reported as heuristic and never as optimal.
/// </summary>
public static class PlanSolver
{
    public const string Algorithm = "plan-solver-v1";

    public static SolverResult Solve(IReadOnlyList<SolverItem> items, IReadOnlyList<Guid> gaps, int? budget, SolverOptions? options = null)
    {
        options ??= new SolverOptions();
        var gapIndex = gaps.Distinct().Order().Select((g, i) => (g, i)).ToDictionary(x => x.g, x => x.i);
        var words = Math.Max(1, (gapIndex.Count + 63) / 64);
        // Deterministic order; candidates over budget or covering nothing known can never help.
        var usable = items.Where(i => budget is null || i.Minutes <= budget)
            .Select(i => new Item(i, Mask(i.GapIds, gapIndex, words)))
            .Where(i => Count(i.Mask) > 0)
            .OrderBy(i => i.Source.Id, StringComparer.Ordinal)
            .ToList();

        Selection best;
        SolverMode mode;
        string? reason = null;
        long nodes = 0;
        if (usable.Count > options.ExactCandidateLimit)
        {
            best = Greedy(usable, budget, words);
            mode = SolverMode.Heuristic;
            reason = "too_many_candidates";
        }
        else
        {
            var greedy = Greedy(usable, budget, words);
            var search = new Search(usable, budget, words, options.Limit, greedy);
            var finished = search.Run();
            nodes = search.Nodes;
            best = search.Best;
            mode = finished ? SolverMode.Optimal : SolverMode.Heuristic;
            reason = finished ? null : "time_limit";
        }

        return Explain(best, usable, gaps, gapIndex, words, mode, reason, nodes);
    }

    /// <summary>Lexicographic objective: more gaps, fewer minutes, fewer actions, smaller ids. Negative when a is better.</summary>
    internal static int Compare(int coveredA, int minutesA, IReadOnlyList<string> idsA, int coveredB, int minutesB, IReadOnlyList<string> idsB)
    {
        if (coveredA != coveredB)
        {
            return coveredB.CompareTo(coveredA);
        }

        if (minutesA != minutesB)
        {
            return minutesA.CompareTo(minutesB);
        }

        if (idsA.Count != idsB.Count)
        {
            return idsA.Count.CompareTo(idsB.Count);
        }

        for (var i = 0; i < idsA.Count; i++)
        {
            var c = string.CompareOrdinal(idsA[i], idsB[i]);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    private sealed record Item(SolverItem Source, ulong[] Mask);

    private sealed class Selection(List<int> chosen, ulong[] covered, int minutes)
    {
        public List<int> Chosen { get; } = chosen;
        public ulong[] Covered { get; } = covered;
        public int Minutes { get; } = minutes;
        public int Count => PlanSolver.Count(Covered);
    }

    private static int CompareSelections(Selection a, Selection b, List<Item> items) =>
        Compare(a.Count, a.Minutes, Ids(a, items), b.Count, b.Minutes, Ids(b, items));

    private static List<string> Ids(Selection s, List<Item> items) => [.. s.Chosen.Select(i => items[i].Source.Id).Order(StringComparer.Ordinal)];

    /// <summary>Greedy by new gaps per minute (a free candidate that adds gaps comes first), then drops anything redundant.</summary>
    private static Selection Greedy(List<Item> items, int? budget, int words)
    {
        var covered = new ulong[words];
        var chosen = new List<int>();
        var minutes = 0;
        while (true)
        {
            var bestIndex = -1;
            var bestGain = 0;
            var bestCost = 0;
            for (var i = 0; i < items.Count; i++)
            {
                if (chosen.Contains(i) || (budget is { } b && minutes + items[i].Source.Minutes > b))
                {
                    continue;
                }

                var gain = Gain(items[i].Mask, covered);
                if (gain == 0)
                {
                    continue;
                }

                var cost = items[i].Source.Minutes;
                // gain/cost > bestGain/bestCost without division; zero cost wins, ties keep the earlier id.
                var better = bestIndex < 0
                    || (cost == 0 && bestCost != 0)
                    || (cost == 0 && bestCost == 0 && gain > bestGain)
                    || (cost != 0 && bestCost != 0 && (long)gain * bestCost > (long)bestGain * cost)
                    || (cost != 0 && bestCost != 0 && (long)gain * bestCost == (long)bestGain * cost && gain > bestGain);
                if (better)
                {
                    (bestIndex, bestGain, bestCost) = (i, gain, cost);
                }
            }

            if (bestIndex < 0)
            {
                break;
            }

            chosen.Add(bestIndex);
            minutes += items[bestIndex].Source.Minutes;
            Or(covered, items[bestIndex].Mask);
        }

        // Remove candidates whose gaps the others already cover, most expensive first.
        foreach (var i in chosen.OrderByDescending(i => items[i].Source.Minutes).ThenByDescending(i => items[i].Source.Id, StringComparer.Ordinal).ToList())
        {
            var others = new ulong[words];
            foreach (var j in chosen.Where(j => j != i))
            {
                Or(others, items[j].Mask);
            }

            if (Gain(items[i].Mask, others) == 0)
            {
                chosen.Remove(i);
                minutes -= items[i].Source.Minutes;
            }
        }

        return new Selection(chosen, covered, minutes);
    }

    private sealed class Search(List<Item> items, int? budget, int words, TimeSpan limit, Selection start)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly ulong[][] _suffix = Suffix(items, words);
        private bool _timedOut;

        public Selection Best { get; private set; } = start;

        public long Nodes { get; private set; }

        public bool Run()
        {
            Visit(0, [], new ulong[words], 0);
            return !_timedOut;
        }

        private void Visit(int index, List<int> chosen, ulong[] covered, int minutes)
        {
            if (_timedOut)
            {
                return;
            }

            if (++Nodes % 1024 == 0 && _clock.Elapsed > limit)
            {
                _timedOut = true;
                return;
            }

            var current = new Selection([.. chosen], (ulong[])covered.Clone(), minutes);
            if (CompareSelections(current, Best, items) < 0)
            {
                Best = current;
            }

            if (index == items.Count)
            {
                return;
            }

            // Bound: even taking everything left cannot cover more, or covers the same only at a higher cost. Equal cost
            // is still explored: free candidates can tie on minutes and win on the number of actions or the ids.
            var reachable = Count(Union(covered, _suffix[index]));
            if (reachable < Best.Count || (reachable == Best.Count && minutes > Best.Minutes))
            {
                return;
            }

            var item = items[index];
            if ((budget is null || minutes + item.Source.Minutes <= budget) && Gain(item.Mask, covered) > 0)
            {
                chosen.Add(index);
                Visit(index + 1, chosen, Union(covered, item.Mask), minutes + item.Source.Minutes);
                chosen.RemoveAt(chosen.Count - 1);
            }

            Visit(index + 1, chosen, covered, minutes);
        }

        private static ulong[][] Suffix(List<Item> items, int words)
        {
            var suffix = new ulong[items.Count + 1][];
            suffix[items.Count] = new ulong[words];
            for (var i = items.Count - 1; i >= 0; i--)
            {
                suffix[i] = Union(suffix[i + 1], items[i].Mask);
            }

            return suffix;
        }
    }

    private static SolverResult Explain(Selection best, List<Item> items, IReadOnlyList<Guid> gaps, Dictionary<Guid, int> gapIndex, int words,
        SolverMode mode, string? reason, long nodes)
    {
        // Steps in the order that tells the story best: most new gaps first, then cheaper, then by id.
        var covered = new ulong[words];
        var remaining = best.Chosen.ToList();
        var steps = new List<SolverStep>();
        while (remaining.Count > 0)
        {
            var next = remaining.OrderByDescending(i => Gain(items[i].Mask, covered)).ThenBy(i => items[i].Source.Minutes)
                .ThenBy(i => items[i].Source.Id, StringComparer.Ordinal).First();
            var fresh = items[next].Source.GapIds.Distinct().Where(g => gapIndex.TryGetValue(g, out var bit) && !Has(covered, bit)).Order().ToList();
            steps.Add(new SolverStep(items[next].Source.Id, items[next].Source.Minutes, fresh));
            Or(covered, items[next].Mask);
            remaining.Remove(next);
        }

        var uncovered = gaps.Distinct().Where(g => !Has(covered, gapIndex[g])).Order().ToList();
        return new SolverResult(mode, steps, best.Minutes, Count(covered), uncovered, reason, nodes);
    }

    private static ulong[] Mask(IReadOnlyList<Guid> gapIds, Dictionary<Guid, int> index, int words)
    {
        var mask = new ulong[words];
        foreach (var g in gapIds)
        {
            if (index.TryGetValue(g, out var bit))
            {
                mask[bit / 64] |= 1UL << (bit % 64);
            }
        }

        return mask;
    }

    private static bool Has(ulong[] mask, int bit) => (mask[bit / 64] & (1UL << (bit % 64))) != 0;

    private static int Count(ulong[] mask) => mask.Sum(w => BitOperations.PopCount(w));

    private static int Gain(ulong[] mask, ulong[] covered)
    {
        var gain = 0;
        for (var i = 0; i < mask.Length; i++)
        {
            gain += BitOperations.PopCount(mask[i] & ~covered[i]);
        }

        return gain;
    }

    private static void Or(ulong[] target, ulong[] mask)
    {
        for (var i = 0; i < target.Length; i++)
        {
            target[i] |= mask[i];
        }
    }

    private static ulong[] Union(ulong[] a, ulong[] b)
    {
        var result = (ulong[])a.Clone();
        Or(result, b);
        return result;
    }
}
