// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.CustomerScans;

/// <summary>What a customer's list was read from.</summary>
public enum CustomerScanFormat
{
    /// <summary>A sheet or a delimited file with a column of identifiers.</summary>
    Table = 1,

    /// <summary>Identifiers found in running text, such as a pasted e-mail.</summary>
    Text = 2,

    Trivy = 3,
    Grype = 4,
    OsvScanner = 5,
    Sarif = 6,
}

/// <summary>What the organisation can tell the customer about one row, the most urgent first.</summary>
public enum ScanAnswerKind
{
    /// <summary>Affected, and a release with the fix exists for every affected product.</summary>
    UpdateAvailable = 1,
    Affected = 2,

    /// <summary>Nobody can answer yet; the reason says what is missing.</summary>
    Checking = 3,
    Fixed = 4,
    NotAffected = 5,

    /// <summary>The SBOM of every version the customer has does not list the library the scanner named.</summary>
    NotIncluded = 6,
}

/// <summary>Why a row cannot be answered yet. For the organisation only; the customer reads that the row is being checked.</summary>
public static class ScanCheckReasons
{
    public const string NoInstallation = "no_installation";
    public const string VersionUnknown = "version_unknown";
    public const string MeasurementUnclear = "measurement_unclear";
    public const string NotAssessed = "not_assessed";
    public const string ReviewRequired = "review_required";
    public const string AssessmentUnknown = "assessment_unknown";

    /// <summary>The version the customer has holds another version of the library than the scanner reported.</summary>
    public const string OtherLibraryVersion = "other_library_version";

    /// <summary>Known under another identifier that nobody has confirmed as the same vulnerability (ADR-038).</summary>
    public const string IdentifierNotConfirmed = "identifier_not_confirmed";

    /// <summary>The customer has more installations than one answer reads, so nothing may be said about all of them.</summary>
    public const string TooManyInstallations = "too_many_installations";

    /// <summary>In the order they are reported when installations differ: what blocks the most first.</summary>
    public static readonly IReadOnlyList<string> All =
        [NoInstallation, VersionUnknown, MeasurementUnclear, IdentifierNotConfirmed, ReviewRequired, AssessmentUnknown, OtherLibraryVersion, NotAssessed, TooManyInstallations];
}

/// <summary>
/// One line of the customer's list; equal lines, such as one per host, are counted instead of repeated. <c>Ids</c> are the
/// identifiers the scanner gave for one vulnerability, a CVE first.
/// </summary>
public sealed record ScanRow(int Number, IReadOnlyList<string> Ids, string? Component, string? Version, string Severity, int Count);

/// <summary>
/// A list of vulnerabilities a customer's own scanner found, with the question what the organisation says to them
/// (PSCP-169, docs/112). Only the columns needed for an answer are kept, never the file: a scan names the customer's hosts.
/// </summary>
public sealed class CustomerScan : ITenantOwned
{
    public const int MaxRows = 5000;
    public const int MaxNoteLength = 1000;
    public const int MaxTitleLength = 200;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CustomerId { get; init; }

    /// <summary>The product the scan is about; null when it is about everything the customer has.</summary>
    public Guid? ProductId { get; init; }
    public required string Title { get; init; }
    public CustomerScanFormat Format { get; init; }
    public string? Scanner { get; init; }
    public DateTimeOffset? ScannedAt { get; init; }

    /// <summary>Checksum of the file as it came, to recognise it again.</summary>
    public required string DocumentSha256 { get; init; }

    /// <summary>JSON array of <see cref="ScanRow"/>.</summary>
    public required string Rows { get; init; }
    public int RowCount { get; init; }

    /// <summary>Lines without an identifier, or that the scanner's format could not explain.</summary>
    public int SkippedRows { get; init; }

    /// <summary>JSON object: what a person adds to the answer of a row, by row number.</summary>
    public string Notes { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>An answer as it was handed out. Written once: a later answer is another reply.</summary>
public sealed class CustomerScanReply : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ScanId { get; init; }
    public int Number { get; init; }

    /// <summary>JSON of everything the documents are written from, in both languages.</summary>
    public required string Answers { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
