// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.TechnicalFiles;

/// <summary>What a document is about. Follows the points of annex VII of Regulation (EU) 2024/2847 (docs/83 §2).</summary>
public enum TechnicalDocumentKind
{
    ProductDescription = 1,
    UserInstructions = 2,
    Architecture = 3,
    VulnerabilityHandling = 4,
    ProductionProcess = 5,
    RiskAssessment = 6,
    SupportPeriodBasis = 7,
    Standards = 8,
    TestReports = 9,
    DeclarationOfConformity = 10,
    Other = 11,
}

public enum TechnicalDocumentForm
{
    /// <summary>The document itself, kept in Aftory and put into packages.</summary>
    File = 1,

    /// <summary>An address of a document kept elsewhere. Never opened by Aftory and named in a package as not contained.</summary>
    Link = 2,

    /// <summary>A person's statement, with the reason, that the point does not apply to the product.</summary>
    NotApplicable = 3,

    /// <summary>A person took the document back, with the reason. Earlier versions stay.</summary>
    Withdrawn = 4,
}

/// <summary>
/// One version of a document of the technical documentation (PSCP-102, docs/83). Append-only: a change is the next version
/// under the same <see cref="DocumentId"/>, and the highest version is the current one. Without a release it covers every
/// release of the product.
/// </summary>
public sealed class TechnicalDocument : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid DocumentId { get; init; }
    public int Version { get; init; }
    public Guid ProductId { get; init; }
    public Guid? ReleaseId { get; init; }
    public TechnicalDocumentKind Kind { get; init; }
    public TechnicalDocumentForm Form { get; init; }
    public required string Title { get; init; }
    public string? FileName { get; init; }
    public string? FileSha256 { get; init; }
    public long? FileSize { get; init; }
    public string? Url { get; init; }
    public string? Note { get; init; }

    /// <summary>The date the organisation gives the document, not the date it was added.</summary>
    public DateOnly? DocumentDate { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>
/// A package of the technical documentation of one release as it was at one moment (docs/83 §4). The manifest names every
/// file with its SHA-256; the files stay in the document store, so the same package can be handed out again. Append-only.
/// </summary>
public sealed class TechnicalFile : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public int Number { get; init; }
    public required string Language { get; init; }

    /// <summary>manifest.json exactly as it is in the package.</summary>
    public required string Manifest { get; init; }
    public required string ManifestSha256 { get; init; }
    public int Files { get; init; }
    public long Size { get; init; }
    public int Missing { get; init; }
    public int Attention { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
