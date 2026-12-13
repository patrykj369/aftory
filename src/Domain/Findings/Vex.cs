// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Findings;

/// <summary>The VEX formats Aftory reads and writes (PSCP-061, FR-035).</summary>
public enum VexFormat
{
    /// <summary>OpenVEX 0.2.0 (JSON-LD context https://openvex.dev/ns/v0.2.0).</summary>
    Openvex = 1,
    /// <summary>CycloneDX 1.4 to 1.7 with a vulnerabilities[].analysis section.</summary>
    Cyclonedx = 2,
}

/// <summary>What happened to one statement of an imported VEX document.</summary>
public enum VexStatementResult
{
    /// <summary>A new draft revision was written; it counts only after a Security Manager approves it.</summary>
    DraftCreated = 1,
    /// <summary>The release's approved assessment already says the same.</summary>
    Unchanged = 2,
    /// <summary>The vulnerability has an open draft; the import does not overwrite someone's work in progress.</summary>
    OpenDraft = 3,
    /// <summary>The document says different things about the same vulnerability; nothing was written.</summary>
    Ambiguous = 4,
    /// <summary>The statement could not be read (identifier, status); nothing was written.</summary>
    Invalid = 5,
    /// <summary>Another revision was written while the import ran; nothing was written.</summary>
    ChangedMeanwhile = 6,
}

/// <summary>
/// One imported VEX document (PSCP-061). Append-only: the import is a record of what a document said and what
/// it led to. Statements only ever become draft assessment revisions; an unapproved statement closes nothing (FR-035).
/// </summary>
public sealed class VexImport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReleaseId { get; init; }
    public VexFormat Format { get; init; }
    public required string FileName { get; init; }
    public required string DocumentSha256 { get; init; }
    public long Size { get; init; }
    /// <summary>The document's own identifier (OpenVEX @id, CycloneDX serialNumber).</summary>
    public string? DocumentId { get; init; }
    public string? Author { get; init; }
    /// <summary>When the document says it was issued.</summary>
    public DateTimeOffset? IssuedAt { get; init; }
    public int Statements { get; init; }
    public int DraftsCreated { get; init; }
    /// <summary>Per-statement results as JSON: [{ vulnerabilityId, status, outcome, result, revision? }].</summary>
    public required string Results { get; init; }
    public DateTimeOffset ImportedAt { get; init; }
    public Guid? ImportedBy { get; init; }
}
