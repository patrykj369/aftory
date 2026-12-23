// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.PublicAdvisories;

/// <summary>What people should do about the affected versions: the remediation categories of CSAF 2.0 Aftory writes.</summary>
public enum RemediationKind
{
    VendorFix = 1,
    Mitigation = 2,
    Workaround = 3,
    NoneAvailable = 4,
    NoFixPlanned = 5,
}

/// <summary>
/// How an organisation signs and names its public advisories (PSCP-100, docs/82): the publisher, where the files will be
/// and the public half of its OpenPGP key. The private half never comes to Aftory.
/// </summary>
public sealed class PublicAdvisorySettings : ITenantOwned
{
    public Guid TenantId { get; init; }
    public required string PublisherName { get; set; }
    /// <summary>An address the organisation controls; CSAF uses it to tell publishers apart, so it should not change.</summary>
    public required string PublisherNamespace { get; set; }
    /// <summary>The folder the files are put in, ending with a slash. A document names its own address below it.</summary>
    public required string BaseUrl { get; set; }
    /// <summary>The start of every identifier, for example EXAMPLE-SA in EXAMPLE-SA-2026-0001.</summary>
    public required string IdPrefix { get; set; }
    public string? ContactDetails { get; set; }
    /// <summary>ASCII-armoured OpenPGP public key.</summary>
    public required string SigningKey { get; set; }
    public required string SigningKeyFingerprint { get; set; }
    public int Revision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// The public advisory about one vulnerability in one product, started from an approved customer notice. This row holds
/// the text being worked on and, once prepared, the exact document waiting for its signature; published versions are
/// <see cref="PublicAdvisoryVersion"/> rows that never change.
/// </summary>
public sealed class PublicAdvisory : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CommunicationId { get; init; }
    public Guid ProductId { get; init; }
    public Guid VulnerabilityId { get; init; }
    /// <summary>The identifier readers use. Unique in the organisation and the same in every version.</summary>
    public required string TrackingId { get; init; }
    public int Year { get; init; }
    public int Sequence { get; init; }
    /// <summary>"en" or "pl".</summary>
    public required string Language { get; init; }

    public required string Title { get; set; }
    public required string Description { get; set; }
    public RemediationKind Remediation { get; set; }
    public required string RemediationText { get; set; }
    public string? RemediationUrl { get; set; }
    /// <summary>Releases a person left out, for example internal builds nobody outside has.</summary>
    public List<Guid> LeftOutReleases { get; set; } = [];
    /// <summary>Words that match a customer's name or identifier and that a person said do not mean the customer.</summary>
    public List<string> AllowedWords { get; set; } = [];
    public DateTimeOffset EditedAt { get; set; }
    public Guid? EditedBy { get; set; }

    /// <summary>The document as it will be published, byte for byte; null while the text is being edited.</summary>
    public string? PreparedDocument { get; set; }
    public string? PreparedSha256 { get; set; }
    public string? PreparedSummary { get; set; }
    public DateTimeOffset? PreparedAt { get; set; }
    public Guid? PreparedBy { get; set; }
    /// <summary>The approved revision of the notice the prepared document was made from.</summary>
    public int? PreparedFromRevision { get; set; }
    public string? PreparedFromSha256 { get; set; }

    /// <summary>Number of the latest published version; 0 when nothing was published.</summary>
    public int PublishedVersion { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    /// <summary>Grows with every change; an edit names the one it was made from.</summary>
    public int Revision { get; set; } = 1;
}

/// <summary>One published version: the signed document, its page and what it was made from. Append-only.</summary>
public sealed class PublicAdvisoryVersion : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid AdvisoryId { get; init; }
    public int Number { get; init; }
    public required string Summary { get; init; }
    /// <summary>The date the document itself carries: when it was prepared.</summary>
    public DateTimeOffset ReleasedAt { get; init; }
    public required string Document { get; init; }
    public required string Sha256 { get; init; }
    public required string Sha512 { get; init; }
    public required string Html { get; init; }
    public required string Signature { get; init; }
    /// <summary>The public key the signature was checked with, kept because the settings may change.</summary>
    public required string SigningKey { get; init; }
    public required string SigningKeyFingerprint { get; init; }
    public int SourceRevision { get; init; }
    public required string SourceSha256 { get; init; }
    public Guid? PreparedBy { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
    public Guid? PublishedBy { get; init; }
}
