// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Evidence;

namespace Aftory.Infrastructure.KnownIssues;

/// <summary>What a known issue means for an installation, the most urgent first (docs/114 §5).</summary>
public enum IssueGroup
{
    /// <summary>A release with the fault runs there and the known conditions are met. Not a claim that the customer met the fault.</summary>
    InScope = 1,
    PossiblyInScope = 2,
    InsufficientData = 3,
    OutOfScope = 4,
}

/// <summary>What is known about the conditions under which the fault occurs, on one installation.</summary>
public enum ConditionVerdict
{
    /// <summary>The issue has no conditions: the fault is there wherever the release runs.</summary>
    None = 1,
    /// <summary>Every condition is met according to confirmed data.</summary>
    Met,
    /// <summary>At least one condition is not met according to confirmed data.</summary>
    NotMet,
    /// <summary>Data are missing, old, in conflict or only declared by a person.</summary>
    Undecided,
    /// <summary>The condition is a sentence that Aftory cannot decide.</summary>
    TextOnly,
}

/// <summary>
/// Turns the state the evidence engine gives into one of four groups. Conditions can only weaken "affected"; nothing but
/// confirmed evidence puts an installation out of scope, so missing data and a version entered by hand never do.
/// </summary>
public static class KnownIssueScope
{
    public const string ConditionNotMet = "condition_not_met";

    public const string Algorithm = "known-issue-scope-v1";

    public static readonly IReadOnlyList<IssueGroup> Order = [IssueGroup.InScope, IssueGroup.PossiblyInScope, IssueGroup.InsufficientData, IssueGroup.OutOfScope];

    public static (IssueGroup Group, string Reason) Of(InstallationState state, string stateReason, ConditionVerdict conditions) => state switch
    {
        InstallationState.Affected => conditions switch
        {
            ConditionVerdict.None => (IssueGroup.InScope, "release_with_issue"),
            ConditionVerdict.Met => (IssueGroup.InScope, "conditions_met"),
            ConditionVerdict.NotMet => (IssueGroup.OutOfScope, ConditionNotMet),
            ConditionVerdict.TextOnly => (IssueGroup.PossiblyInScope, "condition_text_only"),
            _ => (IssueGroup.PossiblyInScope, "condition_undecided"),
        },
        InstallationState.Fixed => (IssueGroup.OutOfScope, "release_fixed"),
        InstallationState.NotAffected => (IssueGroup.OutOfScope, "release_without_issue"),
        InstallationState.OutOfScope => (IssueGroup.OutOfScope, "installation_decommissioned"),
        _ => (IssueGroup.InsufficientData, stateReason),
    };

    /// <summary>A customer stands where the worst of their installations does.</summary>
    public static IssueGroup Worst(IEnumerable<IssueGroup> installations) => installations.Min();
}
