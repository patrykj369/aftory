// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Intake;

/// <summary>How a vulnerability report reached the manufacturer (docs/81).</summary>
public enum ReportChannel
{
    /// <summary>The organisation's public form. Only the server sets it.</summary>
    PublicForm = 1,
    Email = 2,
    Phone = 3,
    Customer = 4,
    Authority = 5,
    Internal = 6,
    Other = 7,
}

public enum ReportStepType
{
    /// <summary>The reporter was told that the report arrived.</summary>
    Acknowledged = 1,

    /// <summary>The reporter was asked for more.</summary>
    MoreInfoRequested = 2,

    /// <summary>The report describes a possible vulnerability of a release: it became a finding to assess. One step per release.</summary>
    Accepted = 3,

    /// <summary>Not a vulnerability of the product, with the reason.</summary>
    Rejected = 4,

    /// <summary>Already known: another report or a vulnerability on record.</summary>
    Duplicate = 5,

    /// <summary>The reporter was told about the decision or the progress.</summary>
    ReporterInformed = 6,

    /// <summary>The reporter's name and address were erased; the report and its trail stay.</summary>
    ContactErased = 7,

    Note = 8,

    /// <summary>The report ends; nothing can be added afterwards.</summary>
    Closed = 9,
}

public enum ReportStatus
{
    New = 1,

    /// <summary>Acknowledged or asked about, no decision yet.</summary>
    InReview = 2,
    Accepted = 3,
    Rejected = 4,
    Duplicate = 5,
}

/// <summary>
/// A vulnerability somebody reported (PSCP-099, docs/81), as it arrived. Append-only: later knowledge is a step. It is
/// untrusted text and says nothing about the product's state; only an assessment of a finding does.
/// </summary>
public sealed class VulnerabilityReport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }

    /// <summary>What the manufacturer and the reporter call it, for example VR-7K2M9QXP. No secret, and not guessable in order.</summary>
    public required string Reference { get; init; }
    public ReportChannel Channel { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }

    /// <summary>The product and version in the reporter's words; matched to a release only by a person.</summary>
    public string? AffectedProduct { get; init; }
    public string? AffectedVersion { get; init; }

    /// <summary>The reporter says that it is being exploited. A claim, not the manufacturer's awareness.</summary>
    public bool ExploitationClaimed { get; init; }

    /// <summary>When the reporter plans to publish, if they said so.</summary>
    public DateOnly? PublicationPlannedOn { get; init; }

    /// <summary>Whether the reporter left a way to answer. Stays true after the contact is erased.</summary>
    public bool ContactGiven { get; init; }

    public DateTimeOffset ReceivedAt { get; init; }

    /// <summary>The answer times that applied when the report arrived; a later change of the settings does not move them.</summary>
    public DateTimeOffset AcknowledgeBy { get; init; }
    public DateTimeOffset DecideBy { get; init; }

    /// <summary>The form's own id of one submission, so that a repeated send is the same report.</summary>
    public Guid? SubmissionId { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }
}

/// <summary>Who reported it. Personal data, kept apart from the append-only report so that it can be erased.</summary>
public sealed class ReporterContact : ITenantOwned
{
    public Guid ReportId { get; init; }
    public Guid TenantId { get; init; }
    public string? Name { get; init; }
    public string? Address { get; init; }
}

public sealed class ReportStep : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReportId { get; init; }
    public ReportStepType Type { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public string? Note { get; init; }

    /// <summary>For a duplicate: the reference of the other report or the identifier of the known vulnerability.</summary>
    public string? DuplicateOf { get; init; }

    /// <summary>For an acceptance: what was handed to the findings import, and which import.</summary>
    public string? VulnerabilityIdentifier { get; init; }
    public Severity? Severity { get; init; }
    public string? ComponentName { get; init; }
    public string? ComponentVersion { get; init; }
    public Guid? ReleaseId { get; init; }
    public Guid? ImportId { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }
}

/// <summary>How the organisation takes reports: its contacts, its own answer times, its security.txt and the public form.</summary>
public sealed class IntakeSettings : ITenantOwned
{
    public const int DefaultAcknowledgeDays = 5;
    public const int DefaultDecisionDays = 30;

    public Guid TenantId { get; init; }

    /// <summary>mailto:, tel: or https:// addresses, the preferred one first.</summary>
    public List<string> Contacts { get; set; } = [];
    public string? PolicyUrl { get; set; }
    public string? EncryptionUrl { get; set; }
    public string? AcknowledgmentsUrl { get; set; }

    /// <summary>Where the security.txt file is published.</summary>
    public string? CanonicalUrl { get; set; }
    public List<string> Languages { get; set; } = [];

    /// <summary>The Expires field of security.txt.</summary>
    public DateTimeOffset? SecurityTxtExpiresAt { get; set; }

    /// <summary>The organisation's own targets. The CRA gives no number of days for either.</summary>
    public int AcknowledgeDays { get; set; } = DefaultAcknowledgeDays;
    public int DecisionDays { get; set; } = DefaultDecisionDays;
    public bool PublicForm { get; set; }

    /// <summary>The random part of the form's address; a new one retires the old address.</summary>
    public string? FormKey { get; set; }
    public int Revision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public enum AnswerState
{
    Due = 1,
    Overdue = 2,
    DoneOnTime = 3,
    DoneLate = 4,

    /// <summary>The reporter left no contact, so there is nobody to acknowledge the report to.</summary>
    NoContact = 5,
}

public sealed record AnswerClock(DateTimeOffset DueAt, DateTimeOffset? DoneAt, AnswerState State);

public sealed record ReportClock(ReportStatus Status, AnswerClock Acknowledgement, AnswerClock Decision, DateTimeOffset? ReporterInformedAt,
    DateTimeOffset? ClosedAt, DateTimeOffset? NextDueAt)
{
    public bool IsOpen => ClosedAt is null;

    public bool Decided => Status is ReportStatus.Accepted or ReportStatus.Rejected or ReportStatus.Duplicate;
}

/// <summary>The state of a report and its two answer times, computed the same way every time from the report, its steps and the time now.</summary>
public static class ReportClocks
{
    public static ReportClock Compute(VulnerabilityReport report, IEnumerable<ReportStep> steps, DateTimeOffset now)
    {
        var ordered = steps.OrderBy(s => s.RecordedAt).ThenBy(s => s.Id).ToList();
        DateTimeOffset? First(params ReportStepType[] types) =>
            ordered.Where(s => types.Contains(s.Type)).Select(s => (DateTimeOffset?)s.OccurredAt).Min();

        // Any message to the reporter shows them that the report arrived.
        var answered = First(ReportStepType.Acknowledged, ReportStepType.MoreInfoRequested, ReportStepType.ReporterInformed);
        var lastDecision = ordered.LastOrDefault(s => IsDecision(s.Type));
        var status = lastDecision?.Type switch
        {
            ReportStepType.Accepted => ReportStatus.Accepted,
            ReportStepType.Rejected => ReportStatus.Rejected,
            ReportStepType.Duplicate => ReportStatus.Duplicate,
            _ => answered is null ? ReportStatus.New : ReportStatus.InReview,
        };

        AnswerClock Clock(DateTimeOffset due, DateTimeOffset? done) => done is { } d
            ? new(due, d, d <= due ? AnswerState.DoneOnTime : AnswerState.DoneLate)
            : new(due, null, now > due ? AnswerState.Overdue : AnswerState.Due);

        var acknowledgement = report.ContactGiven || answered is not null
            ? Clock(report.AcknowledgeBy, answered)
            : new AnswerClock(report.AcknowledgeBy, null, AnswerState.NoContact);
        var decision = Clock(report.DecideBy, ordered.Where(s => IsDecision(s.Type)).Select(s => (DateTimeOffset?)s.OccurredAt).Min());
        var closed = ordered.FirstOrDefault(s => s.Type == ReportStepType.Closed)?.OccurredAt;
        var informed = lastDecision is null ? null : ordered.Where(s => s.Type == ReportStepType.ReporterInformed && s.RecordedAt >= lastDecision.RecordedAt)
            .Select(s => (DateTimeOffset?)s.OccurredAt).Min();
        var next = closed is not null ? null
            : new[] { acknowledgement, decision }.Where(c => c.State is AnswerState.Due or AnswerState.Overdue).Select(c => (DateTimeOffset?)c.DueAt).Min();
        return new(status, acknowledgement, decision, informed, closed, next);
    }

    public static bool IsDecision(ReportStepType type) => type is ReportStepType.Accepted or ReportStepType.Rejected or ReportStepType.Duplicate;
}
