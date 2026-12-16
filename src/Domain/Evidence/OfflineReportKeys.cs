// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Evidence;

/// <summary>
/// Active keys verify new reports. A retired key (rotation) still verifies reports uploaded until its grace period ends;
/// a revoked key (compromise) verifies nothing any more, whatever date the report claims. Both are final.
/// </summary>
public enum OfflineKeyStatus
{
    Active = 1,
    Retired,
    Revoked,
}

/// <summary>
/// A public key registered for a source that may send offline-runtime reports (FR-047, PSCP-062). The private key stays
/// at the measuring site; Aftory only verifies. The row is never deleted: observations name the key that vouched for them.
/// </summary>
public sealed class OfflineReportKey : ITenantOwned
{
    public const string EcdsaP256Sha256 = "ecdsa-p256-sha256";

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid SourceId { get; init; }
    public required string Name { get; init; }
    public required string Algorithm { get; init; }
    /// <summary>SubjectPublicKeyInfo (DER) of the key.</summary>
    public required byte[] PublicKey { get; init; }
    /// <summary>SHA-256 of <see cref="PublicKey"/>, lower-case hex; unique within a tenant, so a revoked key cannot come back.</summary>
    public required string Fingerprint { get; init; }
    public OfflineKeyStatus Status { get; set; } = OfflineKeyStatus.Active;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? RetiredAt { get; set; }
    public Guid? RetiredBy { get; set; }
    /// <summary>For a retired key: reports uploaded until then are still verified.</summary>
    public DateTimeOffset? AcceptUntil { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
    public string? RevokeReason { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>Whether a report uploaded at <paramref name="now"/> may be verified with this key.</summary>
    public bool Verifies(DateTimeOffset now) => Status switch
    {
        OfflineKeyStatus.Active => true,
        OfflineKeyStatus.Retired => AcceptUntil is { } until && now <= until,
        _ => false,
    };
}
