// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Planning;

namespace Aftory.UnitTests;

/// <summary>Plan solver: objective, budget, explanation and the optimal/heuristic distinction (FR-052/053, T-PL-01–03).</summary>
public class PlanSolverTests
{
    private static Guid[] Gaps(int n) => [.. Enumerable.Range(1, n).Select(i => new Guid(i, 0, 0, new byte[8]))];

    private static SolverItem Item(string id, int minutes, params Guid[] gaps) => new(id, minutes, gaps);

    [Fact]
    public void T_PL_01_one_bulk_action_beats_several_cheap_single_ones_when_it_covers_the_same_for_less()
    {
        var g = Gaps(5);
        var items = new[]
        {
            Item("bulk", 30, g),
            Item("visit-1", 10, g[0]), Item("visit-2", 10, g[1]), Item("visit-3", 10, g[2]), Item("visit-4", 10, g[3]), Item("visit-5", 10, g[4]),
        };

        var result = PlanSolver.Solve(items, g, budget: null);

        Assert.Equal(SolverMode.Optimal, result.Mode);
        Assert.Equal(("bulk", 30, 5), (Assert.Single(result.Steps).Id, result.Minutes, result.Covered));
        Assert.Empty(result.UncoveredGapIds);
    }

    [Fact]
    public void T_PL_02_the_budget_is_never_exceeded_and_what_does_not_fit_stays_uncovered()
    {
        var g = Gaps(4);
        var items = new[] { Item("a", 20, g[0], g[1]), Item("b", 15, g[2]), Item("c", 15, g[3]), Item("d", 50, g) };

        var result = PlanSolver.Solve(items, g, budget: 35);

        Assert.True(result.Minutes <= 35);
        Assert.Equal(3, result.Covered);
        Assert.Equal(["a", "b"], result.Steps.Select(s => s.Id).Order());
        Assert.Equal(new[] { g[3] }, result.UncoveredGapIds);
    }

    [Fact]
    public void T_PL_02_overlapping_candidates_never_count_a_gap_twice_and_steps_name_only_new_gaps()
    {
        var g = Gaps(3);
        var items = new[] { Item("a", 10, g[0], g[1]), Item("b", 10, g[1], g[2]) };

        var result = PlanSolver.Solve(items, g, budget: null);

        Assert.Equal(3, result.Covered);
        Assert.Equal(3, result.Steps.Sum(s => s.NewGapIds.Count));
    }

    [Fact]
    public void A_gap_no_candidate_covers_is_reported_and_a_zero_budget_still_takes_free_candidates()
    {
        var g = Gaps(3);
        var items = new[] { Item("free", 0, g[0]), Item("paid", 5, g[1]) };

        var result = PlanSolver.Solve(items, g, budget: 0);

        Assert.Equal(("free", 0), (Assert.Single(result.Steps).Id, result.Minutes));
        Assert.Equal(new[] { g[1], g[2] }.Order(), result.UncoveredGapIds);
    }

    [Fact]
    public void Equal_coverage_and_cost_prefers_fewer_actions_then_smaller_ids()
    {
        var g = Gaps(2);
        var fewer = PlanSolver.Solve([Item("a", 5, g[0]), Item("b", 5, g[1]), Item("z", 10, g)], g, budget: null);
        Assert.Equal("z", Assert.Single(fewer.Steps).Id);

        var ids = PlanSolver.Solve([Item("y", 10, g), Item("x", 10, g)], g, budget: null);
        Assert.Equal("x", Assert.Single(ids.Steps).Id);
    }

    [Fact]
    public void Brute_force_agrees_with_the_exact_solver_on_random_problems()
    {
        var random = new Random(20261202);
        for (var round = 0; round < 300; round++)
        {
            var g = Gaps(random.Next(1, 12));
            var items = Enumerable.Range(0, random.Next(0, 11)).Select(i => Item($"c{i:00}", random.Next(0, 4) == 0 ? 0 : random.Next(1, 40),
                [.. g.Where(_ => random.Next(3) == 0)])).ToList();
            int? budget = random.Next(3) == 0 ? null : random.Next(0, 80);

            var result = PlanSolver.Solve(items, g, budget);
            var best = BruteForce(items, g, budget);

            Assert.Equal(SolverMode.Optimal, result.Mode);
            Assert.True(PlanSolver.Compare(result.Covered, result.Minutes, [.. result.Steps.Select(s => s.Id).Order(StringComparer.Ordinal)],
                best.Covered, best.Minutes, best.Ids) == 0, $"round {round}: {result.Covered}/{result.Minutes} vs {best.Covered}/{best.Minutes}");
        }
    }

    [Fact]
    public void T_PL_03_a_large_problem_is_solved_heuristically_feasible_and_said_so()
    {
        var random = new Random(7);
        var g = Gaps(300);
        var items = Enumerable.Range(0, 200).Select(i => Item($"c{i:000}", random.Next(1, 60), [.. g.Where(_ => random.Next(20) == 0)])).ToList();

        var result = PlanSolver.Solve(items, g, budget: 400);

        Assert.Equal((SolverMode.Heuristic, "too_many_candidates"), (result.Mode, result.HeuristicReason));
        Assert.True(result.Minutes <= 400);
        Assert.Equal(result.Minutes, result.Steps.Sum(s => s.Minutes));
        Assert.Equal(result.Covered + result.UncoveredGapIds.Count, g.Length);
    }

    [Fact]
    public void T_PL_03_running_out_of_time_gives_a_feasible_heuristic_result()
    {
        var random = new Random(11);
        var g = Gaps(120);
        var items = Enumerable.Range(0, 40).Select(i => Item($"c{i:00}", random.Next(1, 30), [.. g.Where(_ => random.Next(6) == 0)])).ToList();

        var result = PlanSolver.Solve(items, g, budget: 120, new SolverOptions(TimeLimit: TimeSpan.Zero));

        Assert.Equal((SolverMode.Heuristic, "time_limit"), (result.Mode, result.HeuristicReason));
        Assert.True(result.Minutes <= 120);
        Assert.True(result.Covered > 0);
    }

    [Fact]
    public void The_same_input_gives_the_same_plan_in_any_order()
    {
        var g = Gaps(6);
        var items = new[] { Item("a", 10, g[0], g[1]), Item("b", 10, g[2], g[3]), Item("c", 10, g[4], g[5]), Item("d", 25, g) };

        var first = PlanSolver.Solve(items, g, budget: 30);
        var second = PlanSolver.Solve([.. items.Reverse()], [.. g.Reverse()], budget: 30);

        Assert.Equal(first.Steps.Select(s => s.Id), second.Steps.Select(s => s.Id));
        Assert.Equal("d", Assert.Single(first.Steps).Id);
    }

    private static (int Covered, int Minutes, List<string> Ids) BruteForce(List<SolverItem> items, Guid[] gaps, int? budget)
    {
        (int Covered, int Minutes, List<string> Ids) best = (0, 0, []);
        for (var mask = 0; mask < 1 << items.Count; mask++)
        {
            var chosen = items.Where((_, i) => (mask & (1 << i)) != 0).ToList();
            var minutes = chosen.Sum(c => c.Minutes);
            if (budget is { } b && minutes > b)
            {
                continue;
            }

            var covered = chosen.SelectMany(c => c.GapIds).Where(gaps.Contains).Distinct().Count();
            var ids = chosen.Select(c => c.Id).Order(StringComparer.Ordinal).ToList();
            if (PlanSolver.Compare(covered, minutes, ids, best.Covered, best.Minutes, best.Ids) < 0)
            {
                best = (covered, minutes, ids);
            }
        }

        return best;
    }

    /// <summary>
    /// PSCP-051: the greedy was made lazy and sparse for 500 actions over 500 installations (docs/48 §6). It must choose
    /// and explain exactly what the plain greedy of PSCP-033 chose: compared here on random problems, with and without a
    /// budget, free candidates and ties included.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Fast_greedy_chooses_and_explains_exactly_what_the_plain_greedy_did(int seed)
    {
        var random = new Random(seed);
        var gaps = Gaps(150 + random.Next(150));
        var items = Enumerable.Range(0, 300 + random.Next(300)).Select(i => Item($"c{random.Next(10_000):00000}-{i}", random.Next(4) == 0 ? 0 : random.Next(1, 40),
            [.. Enumerable.Range(0, 1 + random.Next(6)).Select(_ => gaps[random.Next(gaps.Length)]).Distinct()])).ToList();
        foreach (var budget in new int?[] { null, 50 + random.Next(200) })
        {
            var fast = PlanSolver.Solve(items, gaps, budget, new SolverOptions(ExactCandidateLimit: 0));
            var plain = PlainGreedy(items, gaps, budget);
            Assert.Equal(SolverMode.Heuristic, fast.Mode);
            Assert.Equal(plain.Select(s => (s.Id, s.Minutes, string.Join(",", s.NewGapIds))), fast.Steps.Select(s => (s.Id, s.Minutes, string.Join(",", s.NewGapIds))));
        }
    }

    /// <summary>The greedy as PSCP-033 wrote it: scan every candidate each round, then drop the redundant, then explain.</summary>
    private static List<SolverStep> PlainGreedy(List<SolverItem> all, Guid[] gaps, int? budget)
    {
        var items = all.Where(i => (budget is null || i.Minutes <= budget) && i.GapIds.Count > 0).OrderBy(i => i.Id, StringComparer.Ordinal).ToList();
        var covered = new HashSet<Guid>();
        var chosen = new List<int>();
        var minutes = 0;
        while (true)
        {
            var (bestIndex, bestGain, bestCost) = (-1, 0, 0);
            for (var i = 0; i < items.Count; i++)
            {
                if (chosen.Contains(i) || (budget is { } b && minutes + items[i].Minutes > b))
                {
                    continue;
                }

                var gain = items[i].GapIds.Count(g => !covered.Contains(g));
                var cost = items[i].Minutes;
                if (gain > 0 && (bestIndex < 0 || (cost == 0 && bestCost != 0) || (cost == 0 && bestCost == 0 && gain > bestGain)
                    || (cost != 0 && bestCost != 0 && (long)gain * bestCost > (long)bestGain * cost)
                    || (cost != 0 && bestCost != 0 && (long)gain * bestCost == (long)bestGain * cost && gain > bestGain)))
                {
                    (bestIndex, bestGain, bestCost) = (i, gain, cost);
                }
            }

            if (bestIndex < 0)
            {
                break;
            }

            chosen.Add(bestIndex);
            minutes += items[bestIndex].Minutes;
            covered.UnionWith(items[bestIndex].GapIds);
        }

        foreach (var i in chosen.OrderByDescending(i => items[i].Minutes).ThenByDescending(i => items[i].Id, StringComparer.Ordinal).ToList())
        {
            var others = chosen.Where(j => j != i).SelectMany(j => items[j].GapIds).ToHashSet();
            if (items[i].GapIds.All(others.Contains))
            {
                chosen.Remove(i);
            }
        }

        var shown = new HashSet<Guid>();
        var steps = new List<SolverStep>();
        while (chosen.Count > 0)
        {
            var next = chosen.OrderByDescending(i => items[i].GapIds.Count(g => !shown.Contains(g))).ThenBy(i => items[i].Minutes)
                .ThenBy(i => items[i].Id, StringComparer.Ordinal).First();
            steps.Add(new SolverStep(items[next].Id, items[next].Minutes, [.. items[next].GapIds.Distinct().Where(g => !shown.Contains(g)).Order()]));
            shown.UnionWith(items[next].GapIds);
            chosen.Remove(next);
        }

        return steps;
    }

    [Fact]
    public void Company_plan_gives_one_selection_per_budget_and_more_time_never_covers_less()
    {
        var g = Gaps(6);
        CompanyCheck Check(string id, int minutes, params Guid[] gaps) =>
            new(id, id, Guid.Empty, id, 1, "runtime_measurement", "ops", null, null, null, minutes, null, false, gaps);
        // "shared" answers two campaigns at once, so it is bought before the two single visits.
        var checks = new[] { Check("shared", 30, g[0], g[1], g[2]), Check("a", 20, g[0]), Check("b", 20, g[1], g[3]), Check("c", 45, g[4]) };

        var (points, step) = CompanyPlanner.Solve(checks, g);

        Assert.Equal(5, step);
        Assert.Equal((0, 0), (points[0].Covered, points[0].CheckIds.Count));
        Assert.Equal(["shared"], points.Single(p => p.BudgetMinutes == 30).CheckIds);
        Assert.All(points, p => Assert.True(p.Minutes <= p.BudgetMinutes));
        Assert.All(points.Zip(points.Skip(1)), p => Assert.True(p.First.Covered <= p.Second.Covered && p.First.BudgetMinutes < p.Second.BudgetMinutes));
        Assert.Equal((5, 95, "optimal"), (points[^1].Covered, points[^1].Minutes, points[^1].Mode));
        Assert.Equal(new CompanyPoint(0, 0, 0, "optimal", []).CheckIds, Assert.Single(CompanyPlanner.Solve([], g).Points).CheckIds);
    }
}
