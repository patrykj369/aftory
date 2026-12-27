// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Identity;

/// <summary>A producer organisation using Aftory. All tenant data is scoped by its id (ADR-007).</summary>
public sealed class Tenant
{
    public Guid Id { get; init; }
    public required string Slug { get; init; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>
/// A person known to Aftory, identified only by issuer and subject: the identity provider's, or Aftory's own for a
/// <see cref="LocalAccount"/> (PSCP-155). Email and name are display data, never keys to someone's access.
/// </summary>
public sealed class User
{
    public Guid Id { get; init; }
    public required string Issuer { get; init; }
    public required string Subject { get; init; }
    public string? Email { get; set; }
    public string? DisplayName { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>
    /// Groups from the last sign-in's groups claim (PSCP-080), exact values. Kept so a change of an organisation's group
    /// mapping applies at once to its mapped members, not only at their next sign-in. Empty when the IdP sent none.
    /// </summary>
    public string[] IdpGroups { get; set; } = [];

    /// <summary>The Aftory version whose release notes the user last dismissed (PSCP-081); null when never.</summary>
    public string? ReleaseNotesSeen { get; set; }
}

public enum MembershipStatus
{
    Active = 1,
    Revoked = 2,
}

/// <summary>The only thing that gives a user access to a tenant. Checked on every request.</summary>
public sealed class Membership : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid UserId { get; init; }
    public Role Roles { get; set; }
    public MembershipStatus Status { get; set; }

    /// <summary>Invitation (manual) or IdP group mapping (PSCP-080); decides whether sign-ins may change it.</summary>
    public MembershipSource Source { get; set; } = MembershipSource.Invitation;
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
}

/// <summary>
/// One product a member is limited to (PSCP-149, docs/104). A member without any such row sees every product; an
/// administrator always does, because they manage these rows.
/// </summary>
public sealed class MemberProduct : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid UserId { get; init; }
    public Guid ProductId { get; init; }
}

/// <summary>
/// Single-use invitation into a tenant. Only a SHA-256 of the token is stored; the token itself is
/// shown once to the administrator who created it.
/// </summary>
public sealed class Invitation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string TokenHash { get; set; }
    public Role Roles { get; init; }
    public string? Note { get; init; }

    /// <summary>The products the person will be limited to (PSCP-149); null: all of them.</summary>
    public Guid[]? ProductIds { get; init; }

    /// <summary>
    /// Who it is for (PSCP-159), until it is accepted: from then on the person's account holds their data and these are
    /// empty. Also empty when the operator named nobody; that person introduces themselves.
    /// </summary>
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public string? Login { get; set; }

    public InvitedPerson? Person => FirstName is { } first && LastName is { } last && Email is { } email && Login is { } login ? new(first, last, email, login) : null;

    public Guid? CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public Guid? AcceptedBy { get; set; }
}
