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
            .Select(i => Item.Of(i, Mask(i.GapIds, gapIndex, words)))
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

    /// <summary>A candidate with its gaps as a bit mask; <c>Words</c> lists the mask words that are not zero,
    /// since a candidate usually covers the gaps of one installation and the rest of its mask is empty.</summary>
    /// <summary>
    /// The greedy order, smallest first: a free candidate before any paid one, then more new gaps per minute (compared
    /// without division), then more new gaps, then the earlier candidate.
    /// </summary>
    private readonly record struct Rank(int Gain, int Cost, int Index) : IComparable<Rank>
    {
        public int CompareTo(Rank other)
        {
            if ((Cost == 0) != (other.Cost == 0))
            {
                return Cost == 0 ? -1 : 1;
            }

            if (Cost != 0)
            {
                var ratio = ((long)other.Gain * Cost).CompareTo((long)Gain * other.Cost);
                if (ratio != 0)
                {
                    return ratio;
                }
            }

            return Gain != other.Gain ? other.Gain.CompareTo(Gain) : Index.CompareTo(other.Index);
        }
    }

    private sealed record Item(SolverItem Source, ulong[] Mask, int[] Words)
    {
        public static Item Of(SolverItem source, ulong[] mask) =>
            new(source, mask, [.. Enumerable.Range(0, mask.Length).Where(w => mask[w] != 0)]);
    }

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
        // Lazy greedy: covered gaps only grow while choosing, so a candidate's gain can only fall and the gain it had when
        // it was queued is an upper bound. The queue's first candidate, once its gain is fresh, beats every other one,
        // which is the same choice as scanning all candidates each round, at a fraction of the work. Spent minutes only
        // grow too, so a candidate that no longer fits, or adds nothing, leaves the queue for good.
        var queue = new PriorityQueue<int, Rank>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            queue.Enqueue(i, new Rank(Count(items[i].Mask), items[i].Source.Minutes, i));
        }

        while (queue.TryDequeue(out var i, out var rank))
        {
            var cost = items[i].Source.Minutes;
            if (budget is { } b && minutes + cost > b)
            {
                continue;
            }

            var gain = Gain(items[i], covered);
            if (gain == 0)
            {
                continue;
            }

            if (gain != rank.Gain)
            {
                queue.Enqueue(i, rank with { Gain = gain });
                continue;
            }

            chosen.Add(i);
            minutes += cost;
            Or(covered, items[i].Mask);
        }

        // Remove candidates whose gaps the others already cover, most expensive first. A gap is covered by the others
        // when at least two of the chosen cover it, so a count per gap answers that without rebuilding the union.
        var holders = new int[words * 64];
        foreach (var i in chosen)
        {
            ForEachBit(items[i], bit => holders[bit]++);
        }

        foreach (var i in chosen.OrderByDescending(i => items[i].Source.Minutes).ThenByDescending(i => items[i].Source.Id, StringComparer.Ordinal).ToList())
        {
            var redundant = true;
            ForEachBit(items[i], bit => redundant &= holders[bit] >= 2);
            if (redundant)
            {
                ForEachBit(items[i], bit => holders[bit]--);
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
            if ((budget is null || minutes + item.Source.Minutes <= budget) && Gain(item, covered) > 0)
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
            // Most new gaps, then fewer minutes, then the smaller id.
            var next = remaining[0];
            var nextGain = Gain(items[next], covered);
            foreach (var i in remaining.Skip(1))
            {
                var gain = Gain(items[i], covered);
                var c = gain != nextGain ? nextGain.CompareTo(gain)
                    : items[i].Source.Minutes != items[next].Source.Minutes ? items[i].Source.Minutes.CompareTo(items[next].Source.Minutes)
                    : string.CompareOrdinal(items[i].Source.Id, items[next].Source.Id);
                if (c < 0)
                {
                    (next, nextGain) = (i, gain);
                }
            }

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

    private static int Gain(Item item, ulong[] covered)
    {
        var gain = 0;
        foreach (var w in item.Words)
        {
            gain += BitOperations.PopCount(item.Mask[w] & ~covered[w]);
        }

        return gain;
    }

    private static void ForEachBit(Item item, Action<int> visit)
    {
        foreach (var w in item.Words)
        {
            for (var word = item.Mask[w]; word != 0; word &= word - 1)
            {
                visit(w * 64 + BitOperations.TrailingZeroCount(word));
            }
        }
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
