// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.InstalledBase;

public enum TopologyState
{
    /// <summary>The latest confirmation is valid and lists every node in scope.</summary>
    Confirmed = 1,
    /// <summary>No confirmation was ever recorded.</summary>
    Unconfirmed = 2,
    /// <summary>The latest confirmation is past its validity.</summary>
    Expired = 3,
    /// <summary>Nodes in scope are missing from the latest confirmation (added after it, or never confirmed).</summary>
    Incomplete = 4,
}

public sealed record TopologyAssessment(TopologyState State, IReadOnlyList<Guid> MissingNodeIds, IReadOnlyList<Guid> RemovedNodeIds)
{
    /// <summary>FR-022: only a confirmed, complete, current scope allows a fix to be confirmed for the installation.</summary>
    public bool BlocksFixConfirmation => State != TopologyState.Confirmed;
}

/// <summary>Decides whether the confirmed node scope of an installation can be relied on (FR-022).</summary>
public static class TopologyScope
{
    /// <param name="confirmedNodeIds">Nodes listed by the latest confirmation; null when there is none.</param>
    /// <param name="validUntil">Validity of the latest confirmation; null means it does not lapse.</param>
    /// <param name="nodesInScope">Nodes of the installation that are not decommissioned (pending withdrawals included).</param>
    /// <param name="now">The moment the scope is judged at.</param>
    public static TopologyAssessment Evaluate(IReadOnlyCollection<Guid>? confirmedNodeIds, DateTimeOffset? validUntil,
        IReadOnlyCollection<Guid> nodesInScope, DateTimeOffset now)
    {
        if (confirmedNodeIds is null)
        {
            return new(TopologyState.Unconfirmed, [.. nodesInScope], []);
        }

        var confirmed = confirmedNodeIds.ToHashSet();
        var current = nodesInScope.ToHashSet();
        var missing = nodesInScope.Where(id => !confirmed.Contains(id)).ToList();
        // Confirmed nodes decommissioned since then: their withdrawal is evidence-backed, so the scope still holds.
        var removed = confirmedNodeIds.Where(id => !current.Contains(id)).ToList();

        if (validUntil is { } until && until <= now)
        {
            return new(TopologyState.Expired, missing, removed);
        }

        // An installation whose every confirmed node is gone has nothing left to confirm a fix on.
        var state = missing.Count > 0 || current.Count == 0 ? TopologyState.Incomplete : TopologyState.Confirmed;
        return new(state, missing, removed);
    }
}
