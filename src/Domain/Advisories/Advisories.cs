// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Advisories;

/// <summary>Where advisories come from (PSCP-090, docs/68). All of them are whole public files; none is asked about an organisation's components.</summary>
public enum AdvisorySourceKind
{
    /// <summary>The public OSV export of one ecosystem over HTTPS (all.zip once, then modified_id.csv and single records).</summary>
    OsvFeed = 1,

    /// <summary>A directory the operator fills (air-gapped): OSV all.zip archives and single OSV JSON records.</summary>
    OsvMirror = 2,

    /// <summary>The NVD yearly and "modified" CVE feeds: scores, and products identified by CPE.</summary>
    NvdFeed = 3,

    /// <summary>The Microsoft Security Updates API: one document per month, with the build that fixes each product.</summary>
    MsrcApi = 4,

    /// <summary>The CISA KEV catalogue, passed to each organisation's exploit data (PSCP-083); it holds no advisories.</summary>
    KevCatalog = 5,
}

public enum AdvisorySyncOutcome
{
    Succeeded = 1,
    /// <summary>The run stopped at its record limit; the rest follows on the next run, from the checkpoint.</summary>
    Partial = 2,
    /// <summary>The source answered 429: the run stopped and waits at least as long as the source asked.</summary>
    RateLimited = 3,
    Failed = 4,
}

/// <summary>
/// The state of one advisory source on this installation: checkpoint, last success, next attempt and the last error.
/// Public data only: nothing here says which organisation uses which package.
/// </summary>
public sealed class AdvisorySource
{
    /// <summary>"osv:NuGet", "osv:npm" …, "mirror", "nvd", "msrc" or "kev".</summary>
    public required string Id { get; init; }
    public AdvisorySourceKind Kind { get; init; }
    public string? Ecosystem { get; init; }
    /// <summary>Configured by the operator right now; a source taken out of the configuration stays listed as switched off.</summary>
    public bool Enabled { get; set; }
    /// <summary>JSON, source specific: the newest modified time read completely, or the files of a mirror already read.</summary>
    public string? Checkpoint { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public int ConsecutiveFailures { get; set; }
    public string? LastError { get; set; }
    /// <summary>Newest "modified" of any record this source delivered: how current its data is, as the records say.</summary>
    public DateTimeOffset? NewestModifiedAt { get; set; }
    public int Records { get; set; }
}

/// <summary>One run of a source. Kept so a gap, an outage or a rate limit stays visible after the next success.</summary>
public sealed class AdvisorySyncRun
{
    public Guid Id { get; init; }
    public required string SourceId { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; set; }
    public AdvisorySyncOutcome? Outcome { get; set; }
    public int Listed { get; set; }
    public int New { get; set; }
    public int Revised { get; set; }
    public int Unchanged { get; set; }
    public int Withdrawn { get; set; }
    public int Rejected { get; set; }
    public string? CheckpointBefore { get; init; }
    public string? CheckpointAfter { get; set; }
    public string? Error { get; set; }
}

/// <summary>Severity as the advisory states it: the database's own word, else the CVSS v3 base score.</summary>
public enum AdvisorySeverity
{
    Critical = 1,
    High = 2,
    Medium = 3,
    Low = 4,
    Unknown = 5,
}

/// <summary>
/// A public advisory (an OSV, NVD or MSRC record) in its newest revision. The identifier is the record's own; aliases are kept as
/// listed and never merge two records. Public data, shared by every organisation on the installation.
/// </summary>
public sealed class Advisory
{
    public Guid Id { get; init; }
    public required string Identifier { get; init; }
    public List<string> Aliases { get; set; } = [];
    public string? Summary { get; set; }
    public AdvisorySeverity Severity { get; set; } = AdvisorySeverity.Unknown;
    public string? CvssVector { get; set; }
    public double? CvssScore { get; set; }
    public string? Url { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset ModifiedAt { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    public int Revision { get; set; }
    public required string DocumentSha256 { get; set; }
    public required string SourceId { get; set; }
    /// <summary>When this installation stored the newest revision; correlation reads advisories changed since its watermark.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Every revision of an advisory as received, with its original bytes. Append-only.</summary>
public sealed class AdvisoryRevision
{
    public Guid AdvisoryId { get; init; }
    public int Revision { get; init; }
    public DateTimeOffset ModifiedAt { get; init; }
    public DateTimeOffset? WithdrawnAt { get; init; }
    public required string DocumentSha256 { get; init; }
    public required string Document { get; init; }
    public required string SourceId { get; init; }
    public Guid RunId { get; init; }
    public DateTimeOffset FetchedAt { get; init; }
}

/// <summary>
/// One affected package of the newest revision of an advisory, the index correlation looks up by ecosystem and name.
/// Ranges are the OSV ranges as sent; versions the explicit list.
/// </summary>
public sealed class AdvisoryPackage
{
    public Guid AdvisoryId { get; init; }
    public int Ordinal { get; init; }
    public required string Ecosystem { get; init; }
    /// <summary>The package name as the ecosystem compares it (NuGet and PyPI ignore case, PyPI also - _ .).</summary>
    public required string Name { get; init; }
    public required string DisplayName { get; init; }
    public required string Ranges { get; init; }
    public List<string> Versions { get; init; } = [];
}

public enum AdvisoryMatchState
{
    /// <summary>The rules say this version is affected: passed to the Finding Registry as scanner "aftory-advisories".</summary>
    Matched = 1,
    /// <summary>The package is named but the version could not be decided: waits for a person, never dropped.</summary>
    Candidate = 2,
    /// <summary>A person confirmed a candidate for this advisory revision: passed on like a match.</summary>
    Confirmed = 3,
    /// <summary>A person dismissed a candidate for this advisory revision, with a reason; a new revision reopens it.</summary>
    Dismissed = 4,
    /// <summary>No longer matches: the SBOM changed, the advisory was revised or withdrawn. Kept with its history.</summary>
    Resolved = 5,
}

/// <summary>
/// What correlation found for one component of a release's current SBOM against one advisory. Unique per release,
/// advisory and component; every change is an <see cref="AdvisoryMatchEvent"/>. A match is not an assessment.
/// </summary>
public sealed class AdvisoryMatch : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public Guid AdvisoryId { get; init; }
    /// <summary>The component's package URL, the identity the Finding Registry uses; for a product without one, its CPE.</summary>
    public required string ComponentKey { get; init; }
    public required string ComponentName { get; set; }
    public string? ComponentVersion { get; set; }
    public required string Ecosystem { get; init; }
    public AdvisoryMatchState State { get; set; }
    /// <summary>Why: version_listed, in_range, version_missing, version_unparsed, range_unsupported, no_range, platform_condition, line_not_listed, no_fixed_build, not_affected, sbom_changed, withdrawn, other_source.</summary>
    public required string Reason { get; set; }
    public int AdvisoryRevision { get; set; }
    public Guid SbomRevisionId { get; set; }
    public DateTimeOffset FirstMatchedAt { get; init; }
    public DateTimeOffset ChangedAt { get; set; }
    public DateTimeOffset EvaluatedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

/// <summary>A change of a match: found, revised, resolved, reviewed or reopened. Append-only.</summary>
public sealed class AdvisoryMatchEvent : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid MatchId { get; init; }
    public DateTimeOffset At { get; init; }
    public AdvisoryMatchState State { get; init; }
    public required string Reason { get; init; }
    public int AdvisoryRevision { get; init; }
    public Guid SbomRevisionId { get; init; }
    public Guid? Actor { get; init; }
    public string? Note { get; init; }
}

/// <summary>How far correlation got in one organisation: advisories and SBOM revisions newer than the watermarks are still to do.</summary>
public sealed class AdvisoryCorrelationState : ITenantOwned
{
    public Guid TenantId { get; init; }
    public DateTimeOffset AdvisoryWatermark { get; set; }
    public DateTimeOffset SbomWatermark { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? LastFullAt { get; set; }
    /// <summary>Set by a person's "check now": the next run compares every release, not only what changed.</summary>
    public bool FullRequested { get; set; }
}

/// <summary>
/// A component of an SBOM revision that a package registry does not name but a CPE does: an operating system, a runtime, a
/// server (docs/68 §3a). Read from the stored SBOM document once; components with a package URL of a registry are not here,
/// because scanners guess CPEs for them and their packages are compared already.
/// </summary>
public sealed class SbomPlatformComponent : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid RevisionId { get; init; }
    public int Ordinal { get; init; }
    public required string Name { get; init; }
    public string? Version { get; init; }
    public required string Cpe { get; init; }
    /// <summary>Vendor and product of the CPE, lower case: <c>microsoft:windows_server_2022</c>.</summary>
    public required string Product { get; init; }
}

/// <summary>Records that an SBOM revision was read for products with a CPE, also when it has none.</summary>
public sealed class SbomPlatformRead : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid RevisionId { get; init; }
    public int Components { get; init; }
    public DateTimeOffset ReadAt { get; init; }
}
