// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Findings;

/// <summary>Severity as the scanner reported it. Ordered from most to least urgent; unknown sorts above none.</summary>
public enum Severity
{
    Critical = 1,
    High = 2,
    Medium = 3,
    Low = 4,
    Unknown = 5,
    None = 6,
}

/// <summary>
/// The format a findings report was sent in (PSCP-088, docs/57). Every native format is converted on the worker into
/// findings import v1 and validated against that schema; the original stays stored as sent.
/// </summary>
public enum FindingReportFormat
{
    /// <summary>Aftory's own findings import v1 (contracts/schemas/findings-import.v1.schema.json).</summary>
    Aftory = 1,
    /// <summary>Trivy JSON report (<c>--format json</c>, SchemaVersion 2).</summary>
    Trivy = 2,
    /// <summary>Grype JSON report (<c>-o json</c>).</summary>
    Grype = 3,
    /// <summary>OSV-Scanner JSON report (<c>--format json</c>).</summary>
    OsvScanner = 4,
    /// <summary>SARIF 2.1.0 from a dependency scanner (Trivy, Grype, OSV-Scanner and others that name the package).</summary>
    Sarif = 5,
}

public enum FindingImportStatus
{
    /// <summary>Stored and waiting for validation in the worker.</summary>
    Queued = 1,
    /// <summary>Valid; findings were recorded (possibly none new).</summary>
    Accepted = 2,
    /// <summary>Invalid; the reasons are kept and nothing was recorded.</summary>
    Rejected = 3,
}

/// <summary>
/// A vulnerability identifier seen in this tenant (CVE, GHSA or another namespace). Identifiers are
/// never merged automatically: CVE-x and GHSA-y stay two records even when a scanner lists one as the
/// other's alias (FR-030), until a reviewed identity says otherwise.
/// </summary>
public sealed class Vulnerability : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Identifier { get; init; }
    public required string Namespace { get; init; }
    public DateTimeOffset FirstSeenAt { get; init; }
}

/// <summary>
/// One upload of a scanner report for a release (FR-030). The producer's <see cref="SourceImportId"/>
/// makes retries safe: the same id with the same bytes is the same import, with other bytes a conflict.
/// </summary>
public sealed class FindingImport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public required string SourceImportId { get; init; }
    public FindingReportFormat Format { get; init; } = FindingReportFormat.Aftory;
    public required string DocumentSha256 { get; init; }
    public long Size { get; init; }
    public FindingImportStatus Status { get; set; } = FindingImportStatus.Queued;
    public string? ScannerName { get; set; }
    public string? ScannerVersion { get; set; }
    public string? ScannerDatabase { get; set; }
    public DateTimeOffset? ScannedAt { get; set; }
    public Guid? SbomRevisionId { get; set; }
    /// <summary>JSON { reported, new, seenAgain, noLongerReported } once accepted.</summary>
    public string? Counts { get; set; }
    /// <summary>JSON array of { path, message }; at most 50 entries.</summary>
    public string? Errors { get; set; }
    public Guid JobId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>
/// What one scanner reports about one vulnerability in one component of a release. A finding is not an
/// assessment: it never says affected or not affected, and its absence never means not affected.
/// Identity is (release, vulnerability, scanner, component); later reports update the latest values and
/// every report stays as an observation.
/// </summary>
public sealed class Finding : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public Guid VulnerabilityId { get; init; }
    public required string Scanner { get; init; }
    /// <summary>Package URL when reported, otherwise "name@version": what identity is matched on.</summary>
    public required string ComponentKey { get; init; }
    public required string ComponentName { get; init; }
    public required string ComponentVersion { get; init; }
    public string? ComponentPurl { get; init; }
    public Severity Severity { get; set; }
    /// <summary>Aliases as the scanner reported them last; kept for review, never used to merge.</summary>
    public List<string> Aliases { get; set; } = [];
    public string? AdvisoryUrl { get; set; }
    public string? SourceFindingId { get; set; }
    public DateTimeOffset FirstSeenAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public Guid FirstImportId { get; set; }
    public Guid LastImportId { get; set; }
    /// <summary>
    /// Scan time of the first later report by the same scanner that did not list this finding. Only a
    /// signal for review (T-SCA-02): it never marks anything fixed.
    /// </summary>
    public DateTimeOffset? NotReportedSince { get; set; }
    public Guid? NotReportedImportId { get; set; }
}

/// <summary>One report of a finding in one import: the raw reference is the import's document and the entry's position in it.</summary>
public sealed class FindingObservation : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid FindingId { get; init; }
    public Guid ImportId { get; init; }
    /// <summary>Zero-based index in the document's findings array.</summary>
    public int Position { get; init; }
    public Severity Severity { get; init; }
    public DateTimeOffset ScannedAt { get; init; }
}
