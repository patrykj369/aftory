// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Communications;

// Security notices to customers (PSCP-092, docs/70): approved contacts of customers, one notice per product and
// vulnerability with revisions, a person's approval of one exact revision and a separate, explicit order to send it.
// Nothing here ever sends by itself: a proposal is a draft, an approval is not a send, and every delivery is recorded.

public enum CustomerContactStatus
{
    Active = 1,
    /// <summary>The customer asked not to be written to: never a recipient, kept for the history.</summary>
    DoNotContact = 2,
    Removed = 3,
}

/// <summary>
/// A customer's security contact (docs/64 §4): who at the customer receives security notices, in which language, and
/// whether a person confirmed it is right and when. The address is stored encrypted; lists show only a hint. A customer
/// is not an organisation of Aftory: the contact belongs to the tenant that serves the customer.
/// </summary>
public sealed class CustomerSecurityContact : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CustomerId { get; init; }
    /// <summary>The contact's id in the organisation's CRM, if it has one: a second write with the same id updates the contact.</summary>
    public string? ExternalId { get; init; }
    public required string Name { get; set; }
    /// <summary>security, technical, management or other.</summary>
    public required string Role { get; set; }
    /// <summary>"en" or "pl": the language version of a notice this contact receives.</summary>
    public required string Language { get; set; }
    public required string AddressProtected { get; set; }
    public required string Hint { get; set; }
    /// <summary>SHA-256 of the normalised address: one contact per address and customer, without storing the address in clear.</summary>
    public required string AddressHash { get; set; }
    public CustomerContactStatus Status { get; set; } = CustomerContactStatus.Active;
    /// <summary>When a person confirmed the contact is right; a changed address needs a new confirmation.</summary>
    public DateTimeOffset? VerifiedAt { get; set; }
    public Guid? VerifiedBy { get; set; }
    public string? VerificationNote { get; set; }
    public string? StatusNote { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Where a notice is (docs/64 §4). Only an explicit send of an approved revision leaves draft territory.</summary>
public enum CommunicationState
{
    Draft = 1,
    InReview,
    Approved,
    Queued,
    Sending,
    Sent,
    PartialFailed,
    Failed,
    Rejected,
    Cancelled,
    /// <summary>The approved revision no longer matches the scope, recipients or contacts; a new revision needs approval.</summary>
    Stale,
}

/// <summary>
/// One notice for a product and a vulnerability (FR-085) or a known issue (FR-110): proposed by Aftory or started by a person, edited in
/// revisions, approved by a person for one exact revision and sent only when a person orders it (FR-086). The current
/// revision is the one people see and edit; earlier revisions, approvals and deliveries stay.
/// </summary>
public sealed class CustomerCommunication : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    /// <summary>What it is about: exactly one of the two is set (ADR-047).</summary>
    public Guid? VulnerabilityId { get; init; }
    public Guid? KnownIssueId { get; init; }
    public Subject Subject => KnownIssueId is { } issue ? Subject.KnownIssue(issue) : Subject.Vulnerability(VulnerabilityId!.Value);
    /// <summary>The advisory that started a proposal, if one did.</summary>
    public Guid? AdvisoryId { get; set; }
    public Guid? CampaignId { get; set; }
    public CommunicationState State { get; set; } = CommunicationState.Draft;
    /// <summary>Number of the current revision; also the concurrency token for edits.</summary>
    public int Revision { get; set; } = 1;
    /// <summary>proposed (by monitoring) or manual.</summary>
    public required string Origin { get; init; }
    public AlertPriority? Priority { get; set; }
    public int? ApprovedRevision { get; set; }
    public string? ApprovedSha256 { get; set; }
    public string? ApprovedFingerprint { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    /// <summary>The revision of the last send order: deliveries of other revisions are not touched by it.</summary>
    public int? SentRevision { get; set; }
    public Guid? SentBy { get; set; }
    public DateTimeOffset? SendRequestedAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A frozen revision of a notice: the text in both languages, the person's choices about recipients and the recipient
/// list worked out from them at that moment. Append-only. The hash covers all three, so an approval names exactly what
/// it approved.
/// </summary>
public sealed class CommunicationRevision : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CommunicationId { get; init; }
    public int Number { get; init; }
    /// <summary>notice for the first message, follow_up for a correction or an update after something was sent.</summary>
    public required string Kind { get; init; }
    /// <summary>JSON: {"en":{"subject","body"},"pl":{"subject","body"}}.</summary>
    public required string Content { get; init; }
    /// <summary>JSON: the person's exclusions and inclusions with reasons.</summary>
    public required string Overrides { get; init; }
    /// <summary>JSON: customers with installations, states, reasons and contacts, as worked out for this revision.</summary>
    public required string Recipients { get; init; }
    public required string Fingerprint { get; init; }
    public required string Sha256 { get; init; }
    /// <summary>True while the text is the template's, untouched by a person: a new proposal may then rewrite it.</summary>
    public bool TemplateText { get; init; }
    public Guid? Author { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Append-only history of a notice: proposal, revisions, review, approval, send order, cancellations and outcomes.</summary>
public sealed class CommunicationEvent : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CommunicationId { get; init; }
    public int Revision { get; init; }
    public required string Kind { get; init; }
    public Guid? Actor { get; init; }
    public string? Note { get; init; }
    public string? Sha256 { get; init; }
    public DateTimeOffset At { get; init; }
}

public enum CommunicationDeliveryStatus
{
    Queued = 1,
    Retrying,
    /// <summary>The mail server accepted the message: not proof that anyone read it or updated anything.</summary>
    Sent,
    Failed,
    /// <summary>It is not known whether the message left (the connection broke during the transfer): never retried without a person.</summary>
    Unknown,
    Cancelled,
}

/// <summary>One email to one contact for one sent revision (FR-087): a single recipient, never a shared To or CC.</summary>
public sealed class CommunicationDelivery : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CommunicationId { get; init; }
    public int Revision { get; init; }
    public Guid CustomerId { get; init; }
    public Guid ContactId { get; init; }
    public required string Language { get; init; }
    public CommunicationDeliveryStatus Status { get; set; } = CommunicationDeliveryStatus.Queued;
    public int Attempts { get; set; }
    /// <summary>Raised by every retry a person orders: the job of an earlier round does nothing.</summary>
    public int Round { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? RequestedBy { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>
/// The organisation's rules for notices (Administrator): who may order a send, whether approval needs a second person,
/// and whether monitoring proposes notices, from which alert priority.
/// </summary>
public sealed class CommunicationSettings : ITenantOwned
{
    public Guid TenantId { get; init; }
    public List<Guid> SenderIds { get; set; } = [];
    public bool TwoPersonApproval { get; set; }
    public bool AutoPropose { get; set; } = true;
    public AlertPriority ProposeFrom { get; set; } = AlertPriority.Immediate;
    public int Revision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}
