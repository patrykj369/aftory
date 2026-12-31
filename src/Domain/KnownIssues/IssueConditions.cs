// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;

namespace Aftory.Domain.KnownIssues;

public enum ConditionResult
{
    Met = 1,
    NotMet,
    Undecided,
}

/// <summary>One condition on one installation, with the versions it was compared with ("" for a component that is not there).</summary>
public sealed record ConditionFinding(ComponentRange Condition, ConditionResult Result, EnvironmentGap Gap, FactClass Class, IReadOnlyList<string> Values);

/// <summary>"The fault occurs only with this component in these versions" (FR-108, PSCP-183, docs/114 §4.3).</summary>
public static class IssueConditions
{
    public const int MaxPerIssue = 5;

    /// <summary>
    /// The readings are those of every server of the installation (a server without its own fact reads the one of the whole
    /// installation). One confirmed match meets the condition; only when all of them are confirmed and outside is it not met.
    /// </summary>
    /// <param name="condition">The component and the versions with the fault.</param>
    /// <param name="component">The component on the dictionary; null when it was taken off.</param>
    /// <param name="readings">What each server reads.</param>
    /// <param name="whole">
    /// The fact of the whole installation when every server has its own, so that no server reads it. Confirmed data that name
    /// a version with the fault then contradict the servers, and nothing is certain enough to leave the installation out.
    /// </param>
    public static ConditionFinding Judge(ComponentRange condition, EnvironmentComponent? component, IReadOnlyCollection<EnvironmentReading> readings, EnvironmentReading? whole = null)
    {
        if (component is null)
        {
            return new(condition, ConditionResult.Undecided, EnvironmentGap.ComponentRemoved, FactClass.Unknown, []);
        }

        var range = condition.Range();
        var judged = (readings.Count == 0 ? [EnvironmentReading.Unknown] : readings).Select(r => (Reading: r, Inside: r.Usable ? range.Holds(component.Comparison, r.Fact!.Value) : null)).ToList();
        var values = judged.Where(j => j.Reading.Fact is not null).Select(j => j.Reading.Fact!.Value ?? "").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (judged.Any(j => j.Reading.Class == FactClass.Confirmed && j.Inside == true))
        {
            return new(condition, ConditionResult.Met, EnvironmentGap.None, FactClass.Confirmed, values);
        }

        if (judged.All(j => j.Reading.Class == FactClass.Confirmed && j.Inside == false))
        {
            if (whole is { Class: FactClass.Confirmed, Fact: { } said } && range.Holds(component.Comparison, said.Value) != false)
            {
                return new(condition, ConditionResult.Undecided, EnvironmentGap.SourcesDisagree, FactClass.Conflicting, [.. values.Append(said.Value ?? "").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
            }

            return new(condition, ConditionResult.NotMet, EnvironmentGap.None, FactClass.Confirmed, values);
        }

        // The first reading that keeps it open, in the order in which data are weakest.
        var open = judged.Where(j => j.Reading.Class != FactClass.Confirmed || j.Inside is null)
            .OrderBy(j => j.Reading.Class switch { FactClass.Unknown => 1, FactClass.Stale => 2, FactClass.Conflicting => 3, FactClass.Declared => 4, _ => 5 }).First();
        var gap = EnvironmentGaps.Of(open.Reading);
        if (gap == EnvironmentGap.None)
        {
            gap = open.Inside is null ? EnvironmentGap.NotComparable : EnvironmentGap.DeclaredOnly;
        }

        return new(condition, ConditionResult.Undecided, gap, open.Reading.Class, values);
    }
}
