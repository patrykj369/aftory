// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.CustomerAccess;

/// <summary>
/// A link that lets one customer read its own view without an account (PSCP-103, docs/84). The customer never reaches
/// Aftory: Aftory encrypts a snapshot of the view with the link's own key and sends it out to a separate portal, where it
/// lies in the slot <see cref="PortalId"/>. The key is in the link, never in what is sent. A link names one customer, only
/// reads and always expires.
/// </summary>
public sealed class CustomerAccessLink : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CustomerId { get; init; }

    /// <summary>Who or what the link is for, in the organisation's own words. The customer never sees it.</summary>
    public required string Label { get; init; }

    /// <summary>Where the snapshot lies on the portal: 128 random bits in hex. Says nothing about the customer.</summary>
    public required string PortalId { get; init; }

    /// <summary>The link's secret, encrypted with the platform's data-protection keys so that snapshots can be renewed. Null once the link ended.</summary>
    public string? SecretProtected { get; set; }

    /// <summary>Whether snapshots carry the SBOMs of the versions the customer runs.</summary>
    public bool IncludeSbom { get; init; }

    /// <summary>Whether snapshots carry a VEX document for those versions.</summary>
    public bool IncludeVex { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When the portal last accepted a snapshot.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>When Aftory last began to send. Null: nothing of this link can lie on the portal.</summary>
    public DateTimeOffset? LastAttemptAt { get; set; }

    /// <summary>Why the last attempt to reach the portal failed, as a code (docs/84 §5); null after a success.</summary>
    public string? LastError { get; set; }

    /// <summary>Set with <see cref="LastError"/>: not before this time again.</summary>
    public DateTimeOffset? RetryAt { get; set; }

    /// <summary>How often the snapshot was fetched and when last, as the portal reports it. The portal is outside, so this is a hint, not evidence.</summary>
    public int Opens { get; set; }
    public DateTimeOffset? LastOpenedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }

    /// <summary>person, or customer_archived.</summary>
    public string? RevokedReason { get; set; }

    /// <summary>When the portal confirmed that the snapshot of an ended link is gone.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

public static class CustomerAccessRules
{
    public const int MaxLabelLength = 100;

    /// <summary>Links of one customer that work at the same time.</summary>
    public const int MaxActivePerCustomer = 10;

    /// <summary>A link always expires; these are the lifetimes on offer, in days.</summary>
    public static readonly IReadOnlyList<int> LifetimeDays = [7, 30, 90, 180, 365];

    public const int DefaultLifetimeDays = 90;
}

/// <summary>Where one installation stands for a vulnerability the customer was told about. Anything short of evidence is not confirmed.</summary>
public enum CustomerImpact
{
    Affected = 1,
    Fixed,
    NotAffected,
    NotConfirmed,
}
