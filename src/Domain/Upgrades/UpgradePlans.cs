// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Upgrades;

/// <summary>
/// What one customer has to do to reach a release, as it stood when a person asked for it (FR-120, PSCP-187, docs/115 §9).
/// Written once: when the data change, the plan says so and stays as it is, and a new plan is a new row.
/// </summary>
public sealed class UpgradePlan : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CustomerId { get; init; }
    public Guid ProductId { get; init; }
    public Guid TargetReleaseId { get; init; }

    /// <summary>The whole plan as JSON, exactly the bytes the checksum is of.</summary>
    public required string Document { get; init; }
    public required string Sha256 { get; init; }

    /// <summary>The checksum of everything the plan was worked out from; another one today means that the data changed.</summary>
    public required string InputSha256 { get; init; }
    public int Installations { get; init; }

    /// <summary>Other products the plan names. Only a person who may see all of them reads the plan.</summary>
    public List<Guid> RelatedProducts { get; init; } = [];

    /// <summary>The person who made it could not see every product the releases need, so the plan leaves that open.</summary>
    public bool OutsideAccess { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
