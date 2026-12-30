// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Upgrades;

/// <summary>One thing a release needs. Any of the alternatives is enough, such as one database or another.</summary>
/// <remarks>With a role it is asked of the servers in that role, otherwise of the whole installation.</remarks>
public sealed record ReleaseNeed(List<ComponentRange> AnyOf, string? Role);

/// <summary>The release needs another product of the producer in one of these releases (PSCP-188, docs/115 §7).</summary>
public sealed record ProductNeed(Guid ProductId, List<Guid> ReleaseIds);

/// <summary>
/// What one release needs. Only a person can say that the list is complete; an empty list without that word means "not known",
/// never "needs nothing".
/// </summary>
public sealed record ReleaseRequirements(Guid ReleaseId, bool Complete, List<ReleaseNeed> Needs, List<ProductNeed> Products);

public enum TransitionRule
{
    Allowed = 1,
    Forbidden,
}

public enum SchemaMigration
{
    /// <summary>Nobody has said.</summary>
    Unknown = 1,
    None,
    /// <summary>The product does it by itself.</summary>
    Automatic,
    /// <summary>A person does it.</summary>
    Manual,
}

public enum Reversibility
{
    Unknown = 1,
    Yes,
    No,
}

/// <summary>Whether one release may be replaced by another, as the producer decided it. A pair nobody wrote down is not confirmed.</summary>
public sealed record ReleaseTransition(Guid FromReleaseId, Guid ToReleaseId, TransitionRule Rule, SchemaMigration Schema, Reversibility Reversible, string? Note)
{
    public const int MaxNoteLength = 2000;
}

/// <summary>
/// The upgrade policy of a product (FR-114, FR-115, PSCP-184, docs/115 §5): what releases need and which transitions are
/// allowed. Each revision is a document of its own and never changes; saving one approves it. Releases are named by id only.
/// </summary>
public sealed class UpgradePolicy : ITenantOwned
{
    public const int MaxTransitions = 5000;
    public const int MaxNeeds = 30;
    public const int MaxAlternatives = 10;
    public const int MaxProductNeeds = 10;
    public const int MaxNoteLength = 1000;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    public int Revision { get; init; }
    public List<ReleaseRequirements> Releases { get; init; } = [];
    public List<ReleaseTransition> Transitions { get; init; } = [];
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
