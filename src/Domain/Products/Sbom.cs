// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Products;

public enum SbomImportStatus
{
    /// <summary>Stored and waiting for validation in the worker.</summary>
    Queued = 1,
    /// <summary>Valid; became a new revision of the release.</summary>
    Accepted = 2,
    /// <summary>Valid and identical to the current revision; nothing changed (idempotent).</summary>
    Unchanged = 3,
    /// <summary>Invalid; the reasons are kept, no revision was created.</summary>
    Rejected = 4,
}

/// <summary>
/// One upload of an SBOM document for a release (FR-012): what was sent, when, by whom, and what
/// became of it. Rejections stay visible with their reasons; the raw document is kept either way.
/// </summary>
public sealed class SbomImport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public required string DocumentSha256 { get; init; }
    /// <summary>The format named by the upload's media type (FR-014): cyclonedx-json, cyclonedx-xml, spdx-json or spdx-tag-value.</summary>
    public required string Format { get; init; }
    public long Size { get; init; }
    public SbomImportStatus Status { get; set; } = SbomImportStatus.Queued;
    /// <summary>JSON array of { path, message }; at most 50 entries.</summary>
    public string? Errors { get; set; }
    public Guid? RevisionId { get; set; }
    public Guid JobId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>
/// An accepted SBOM of a release (FR-013). Immutable: a correction is a new revision with a higher
/// number; the newest revision is the current one and earlier ones stay as evidence.
/// </summary>
public sealed class SbomRevision : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public int Revision { get; init; }
    public required string DocumentSha256 { get; init; }
    public required string Format { get; init; }
    public required string SpecVersion { get; init; }
    public string? SerialNumber { get; init; }
    public int? BomVersion { get; init; }
    public string? SubjectName { get; init; }
    public string? SubjectVersion { get; init; }
    public DateTimeOffset? GeneratedAt { get; init; }
    public int ComponentCount { get; init; }
    public Guid ImportId { get; init; }
    public DateTimeOffset ImportedAt { get; init; }
    public Guid? ImportedBy { get; init; }
}

/// <summary>A component listed in an SBOM revision, flattened from nested components in document order.</summary>
public sealed class SbomComponent : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid RevisionId { get; init; }
    public int Ordinal { get; init; }
    public string? BomRef { get; init; }
    public required string Type { get; init; }
    public string? Group { get; init; }
    public required string Name { get; init; }
    public string? Version { get; init; }
    public string? Purl { get; init; }
}
