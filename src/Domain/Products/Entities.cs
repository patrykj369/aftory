// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Products;

public enum ProductStatus
{
    Active = 1,
    Archived = 2,
}

/// <summary>
/// A product of the producer (FR-010). Archived products keep their whole history and accept no
/// new releases until reactivated. Never deleted.
/// </summary>
public sealed class Product : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    /// <summary>The producer's own identifier, unique in the tenant. Used for matching, never the name.</summary>
    public required string ExternalId { get; init; }
    public required string Name { get; set; }
    public ProductStatus Status { get; set; } = ProductStatus.Active;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public Guid? ArchivedBy { get; set; }
}

/// <summary>
/// One build of a product (FR-011): an immutable identity defined by its artifacts, not by the
/// version label. The database rejects any change to the identity columns and to the artifacts.
/// </summary>
public sealed class Release : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    public required string ExternalId { get; init; }
    /// <summary>Informational only. Two builds may share it; matching never uses it (T-REG-01).</summary>
    public required string VersionLabel { get; init; }
    public string? IdentityNote { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    /// <summary>SHA-256 of the normalised manifest: decides "same manifest again" (idempotent) vs conflict.</summary>
    public required string ManifestDigest { get; init; }
    /// <summary>SHA-256 of the normalised artifact set alone: two releases of a product cannot share it.</summary>
    public required string ArtifactSetDigest { get; init; }
    public DateTimeOffset RegisteredAt { get; init; }
    public Guid? RegisteredBy { get; init; }
    public List<ReleaseArtifact> Artifacts { get; init; } = [];
}

/// <summary>One file of a release. .NET assemblies carry their MVID, which is what runtime recognition matches.</summary>
public sealed class ReleaseArtifact : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public required string Name { get; init; }
    public Guid? Mvid { get; init; }
    public required string Algorithm { get; init; }
    public required string Digest { get; init; }
    /// <summary>Package URLs of the libraries the file is or holds, as the manifest named them (docs/108); empty when it did not.</summary>
    public List<string> Components { get; init; } = [];
}
