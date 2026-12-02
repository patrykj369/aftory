// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Findings;

/// <summary>The impact of one vulnerability on one release, as a person decided it (FR-031).</summary>
public enum AssessmentOutcome
{
    Affected = 1,
    Fixed = 2,
    NotAffected = 3,
    Unknown = 4,
}

public enum AssessmentStatus
{
    /// <summary>Written, not yet approved; has no effect on any evaluation.</summary>
    Draft = 1,
    /// <summary>Approved by a Security Manager; the one that counts for the release.</summary>
    Approved = 2,
    /// <summary>Was approved, but its basis changed (new SBOM, finding gone); counts as unknown until revised.</summary>
    ReviewRequired = 3,
    /// <summary>Replaced by a later revision. Kept as history.</summary>
    Superseded = 4,
}

/// <summary>Why an approved assessment needs another look.</summary>
public enum ReviewReason
{
    /// <summary>The release got a new SBOM revision after the assessment was approved (FR-013).</summary>
    SbomChanged = 1,
    /// <summary>A newer scan no longer lists a finding for this vulnerability (T-SCA-02).</summary>
    FindingNotReported = 2,
}

/// <summary>
/// One revision of the assessment of a vulnerability for a release (FR-031/032). Revisions are never
/// rewritten: a change is a new revision, and only the status moves (draft → approved → review
/// required → superseded). The latest approved revision is the release's assessment.
/// </summary>
public sealed class Assessment : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public Guid VulnerabilityId { get; init; }
    public int Revision { get; init; }
    public AssessmentOutcome Outcome { get; init; }
    public required string Reason { get; init; }
    public List<string> EvidenceRefs { get; init; } = [];
    /// <summary>The release's SBOM revision current when the revision was written; null when it has none.</summary>
    public Guid? SbomRevisionId { get; init; }
    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public ReviewReason? ReviewReason { get; set; }
    public DateTimeOffset? ReviewRequiredAt { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
}
