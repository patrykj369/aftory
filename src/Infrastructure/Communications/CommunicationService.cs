// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Communications;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Communications;

public sealed record NoticeSummary(CustomerCommunication Communication, string ProductName, CampaignSubject Subject, string Kind, int Customers,
    int Contacts, int MissingContacts);

public sealed record RevisionSummary(int Number, string Kind, string Sha256, Guid? Author, string? AuthorName, DateTimeOffset CreatedAt, string? Note,
    bool TemplateText);

public sealed record NoticeEventView(CommunicationEvent Event, string? ActorName);

public sealed record NoticeDeliveryView(CommunicationDelivery Delivery, string CustomerName, string ContactName, string ContactHint);

public sealed record NoticeDetail(CustomerCommunication Communication, string ProductName, CampaignSubject Subject, CommunicationRevision Current,
    NoticeContent Content, RecipientOverrides Overrides, RecipientList Recipients, bool ScopeChanged, bool Outdated, string? ApprovedByName, bool EmailAvailable,
    bool MaySend, IReadOnlyList<RevisionSummary> Revisions, IReadOnlyList<NoticeEventView> Events, IReadOnlyList<NoticeDeliveryView> Deliveries,
    IReadOnlyList<LinkedVulnerability> Linked);

/// <summary>A person's edit. <paramref name="AiTaskId"/> names the AI draft (PSCP-096) the person started the text from, already checked by the caller.</summary>
public sealed record ReviseInput(int? Revision, NoticeContent? Content, RecipientOverrides? Overrides, bool UseTemplate, string? Note, Guid? AiTaskId = null);

public sealed record SettingsInput(IReadOnlyList<Guid>? SenderIds, bool? TwoPersonApproval, bool? AutoPropose, string? ProposeFrom, int? Revision);

/// <summary>
/// Notices to customers about vulnerabilities (PSCP-092, FR-085–087, docs/70) and known issues (PSCP-180, FR-110). A proposal is a draft: nothing is sent until a person
/// approves one exact revision and a person allowed to send orders that revision sent. Each step locks the notice row,
/// checks the revision the person saw and is recorded; anything that changes the text, recipients or contacts after an
/// approval makes it stale. Sending creates one delivery per contact; the worker checks again before each email.
/// </summary>
public sealed class CommunicationService(AftoryDbContext db, ITenantScope scope, Exposure exposure, CampaignService campaigns, CustomerContacts contacts,
    NoticeMailer mailer, JobScheduler jobs, AuditLog audit, CommunicationOptions options, VulnerabilityLinks links, JoinedVulnerabilities joined, KnownIssueImpact issues,
    IClock clock)
{
    public const string OriginProposed = "proposed";
    public const string OriginManual = "manual";

    private static readonly AdvisoryMatchState[] OpenMatch = [AdvisoryMatchState.Matched, AdvisoryMatchState.Confirmed, AdvisoryMatchState.Candidate];
    private static readonly CommunicationState[] Editable =
        [CommunicationState.Draft, CommunicationState.InReview, CommunicationState.Rejected, CommunicationState.Stale, CommunicationState.Approved,
         CommunicationState.Sent, CommunicationState.PartialFailed, CommunicationState.Failed, CommunicationState.Cancelled];

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Notices used outside a tenant scope.");

    // ---- reading -----------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<NoticeSummary>> ListAsync(IReadOnlyCollection<CommunicationState>? states, Guid? campaignId, CancellationToken ct)
    {
        var query = db.CustomerCommunications.AsNoTracking();
        if (states is { Count: > 0 })
        {
            query = query.Where(c => states.Contains(c.State));
        }

        if (campaignId is { } campaign)
        {
            query = query.Where(c => c.CampaignId == campaign);
        }

        var rows = await (from c in query
                          join p in db.Products.AsNoTracking() on c.ProductId equals p.Id
                          join r in db.CommunicationRevisions.AsNoTracking() on new { c.Id, c.Revision } equals new { Id = r.CommunicationId, Revision = r.Number }
                          orderby c.UpdatedAt descending
                          select new { c, p.Name, r.Kind, r.Recipients }).Take(500).ToListAsync(ct);
        var subjects = await db.SubjectNamesAsync(rows.Select(r => r.c.Subject), ct);
        return [.. rows.Select(r =>
        {
            var list = Notices.Deserialize<RecipientList>(r.Recipients);
            return new NoticeSummary(r.c, r.Name, subjects[r.c.Subject], r.Kind, list.Included.Count(), list.Deliverable,
                list.Included.Count(x => x.Contacts.Count == 0));
        })];
    }

    public async Task<NoticeDetail?> DetailAsync(Guid id, Guid viewer, CancellationToken ct)
    {
        var c = await db.CustomerCommunications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (c is null)
        {
            return null;
        }

        var product = await db.Products.AsNoTracking().Where(p => p.Id == c.ProductId).Select(p => p.Name).SingleAsync(ct);
        var subject = await SubjectAsync(c, ct);
        var revisions = await db.CommunicationRevisions.AsNoTracking().Where(r => r.CommunicationId == id).OrderByDescending(r => r.Number).ToListAsync(ct);
        var current = revisions.First(r => r.Number == c.Revision);
        var overrides = Notices.Deserialize<RecipientOverrides>(current.Overrides);
        var recipients = Notices.Deserialize<RecipientList>(current.Recipients);
        var scopeChanged = false;
        if (c.State is not (CommunicationState.Queued or CommunicationState.Sending or CommunicationState.Cancelled))
        {
            var now = await RecipientsAsync(c, overrides, ct);
            scopeChanged = Notices.Fingerprint(now) != current.Fingerprint;
        }

        var events = await db.CommunicationEvents.AsNoTracking().Where(e => e.CommunicationId == id).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);
        var deliveries = await db.CommunicationDeliveries.AsNoTracking().Where(d => d.CommunicationId == id)
            .OrderByDescending(d => d.Revision).ThenBy(d => d.CreatedAt).ThenBy(d => d.Id).ToListAsync(ct);
        var contactIds = deliveries.Select(d => d.ContactId).Distinct().ToList();
        var contactRows = await db.CustomerSecurityContacts.AsNoTracking().Where(x => contactIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => new { x.Name, x.Hint }, ct);
        var customerIds = deliveries.Select(d => d.CustomerId).Distinct().ToList();
        var customerNames = await db.Customers.AsNoTracking().Where(x => customerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var names = await NamesAsync([.. revisions.Select(r => r.Author), .. events.Select(e => e.Actor), c.ApprovedBy], ct);
        var settings = await SettingsAsync(ct);
        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == c.ProductId).Select(r => r.Id).ToListAsync(ct);
        var linked = subject.Kind == SubjectKind.Vulnerability ? await links.ForAsync(subject.Identifier, releases, ct) : [];
        return new NoticeDetail(c, product, subject, current, Notices.Deserialize<NoticeContent>(current.Content), overrides, recipients, scopeChanged, await OutdatedAsync(c, ct),
            c.ApprovedBy is { } a ? names.GetValueOrDefault(a) : null, await mailer.AvailableAsync(ct), settings.SenderIds.Contains(viewer),
            [.. revisions.Select(r => new RevisionSummary(r.Number, r.Kind, r.Sha256, r.Author, r.Author is { } au ? names.GetValueOrDefault(au) : null, r.CreatedAt,
                r.Note, r.TemplateText))],
            [.. events.Select(e => new NoticeEventView(e, e.Actor is { } ac ? names.GetValueOrDefault(ac) : null))],
            [.. deliveries.Select(d => new NoticeDeliveryView(d, customerNames.GetValueOrDefault(d.CustomerId) ?? "", contactRows.GetValueOrDefault(d.ContactId)?.Name ?? "",
                contactRows.GetValueOrDefault(d.ContactId)?.Hint ?? ""))], linked);
    }

    /// <summary>The message one customer's contacts would get from the current revision, in one language.</summary>
    public async Task<NoticeResult<NoticeText>> PreviewAsync(Guid id, Guid customerId, string language, CancellationToken ct)
    {
        if (language is not ("en" or "pl"))
        {
            return NoticeResult.Invalid<NoticeText>("language", "en or pl.");
        }

        var c = await db.CustomerCommunications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (c is null)
        {
            return NoticeResult.NotFound<NoticeText>();
        }

        var revision = await db.CommunicationRevisions.AsNoTracking().SingleAsync(r => r.CommunicationId == id && r.Number == c.Revision, ct);
        var customer = Notices.Deserialize<RecipientList>(revision.Recipients).Customers.FirstOrDefault(x => x.CustomerId == customerId);
        return customer is null
            ? NoticeResult.Invalid<NoticeText>("customerId", "This customer is not on the notice's list.")
            : NoticeResult.Ok<NoticeText>(Notices.Personalise(Notices.Deserialize<NoticeContent>(revision.Content).For(language), customer, language, c.Subject.Kind));
    }

    /// <summary>
    /// The verified facts of a notice as its template uses them (PSCP-096: the only data an AI draft is written from), or
    /// null when the notice is not readable in this organisation. No customer, contact or address is part of them.
    /// </summary>
    public async Task<NoticeFacts?> FactsAsync(Guid id, CancellationToken ct)
    {
        var notice = await db.CustomerCommunications.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (notice?.VulnerabilityId is null)
        {
            return null; // A notice about a known issue has a template of its own and no AI draft.
        }

        var product = await db.Products.AsNoTracking().Where(p => p.Id == notice.ProductId).Select(p => p.Name).SingleAsync(ct);
        var vulnerability = await db.Vulnerabilities.AsNoTracking().Where(v => v.Id == notice.VulnerabilityId).Select(v => v.Identifier).SingleAsync(ct);
        return await FactsAsync(notice, product, vulnerability, notice.SentRevision is not null, ct);
    }

    // ---- proposals ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Creates the notice for a product and vulnerability, or (for a proposal from monitoring) brings an existing one up
    /// to date: a draft gets a new revision when its recipients changed, an approved one turns stale, a sent or cancelled
    /// one gets a follow-up draft only when more customers or installations are concerned. Never sends.
    /// </summary>
    public async Task<NoticeResult<(CustomerCommunication Notice, bool Created)>> ProposeAsync(Guid productId, string vulnerabilityId, Guid? advisoryId,
        AlertPriority? priority, Guid? actor, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => new { p.Id, p.Name }).SingleOrDefaultAsync(ct);
        if (product is null)
        {
            return NoticeResult.Invalid<(CustomerCommunication, bool)>("productId", "Not a product of this organisation.");
        }

        var manual = actor is not null;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Identifiers a person joined as one vulnerability have one notice per product, new ones under the primary one (ADR-038).
        var vulnerability = await joined.PrimaryAsync(vulnerabilityId, ct);
        vulnerabilityId = vulnerability?.Identifier ?? vulnerabilityId;
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"notice:{Tenant:N}:{productId:N}:{vulnerabilityId}"}, 0))", ct);
        vulnerability ??= await db.Vulnerabilities.SingleOrDefaultAsync(v => v.Identifier == vulnerabilityId, ct);
        if (vulnerability is null)
        {
            if (manual)
            {
                return NoticeResult.Invalid<(CustomerCommunication, bool)>("vulnerabilityId", "Not a vulnerability known to this organisation.");
            }

            // Monitoring found it before any scanner reported it, as an assessment may (docs/24).
            vulnerability = new Vulnerability
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                Identifier = vulnerabilityId,
                Namespace = FindingReportValidator.NamespaceOf(vulnerabilityId),
                FirstSeenAt = clock.UtcNow,
            };
            db.Vulnerabilities.Add(vulnerability);
            await db.SaveChangesAsync(ct);
        }

        var now = clock.UtcNow;
        var same = (await joined.GroupAsync(vulnerability.Id, ct)).Ids;
        var notice = await db.CustomerCommunications.Where(c => c.ProductId == productId && c.VulnerabilityId != null && same.Contains(c.VulnerabilityId.Value))
            .OrderByDescending(c => c.VulnerabilityId == vulnerability.Id).ThenBy(c => c.Id).FirstOrDefaultAsync(ct);
        if (notice is null)
        {
            notice = new CustomerCommunication
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                ProductId = productId,
                VulnerabilityId = vulnerability.Id,
                AdvisoryId = advisoryId ?? await AdvisoryAsync(productId, vulnerabilityId, ct),
                Origin = manual ? OriginManual : OriginProposed,
                Priority = priority,
                Revision = 0,
                CreatedAt = now,
                CreatedBy = actor,
                UpdatedAt = now,
            };
            notice.CampaignId = await OpenCampaignAsync(notice, ct);
            db.CustomerCommunications.Add(notice);
            var recipients = await RecipientsAsync(notice, RecipientOverrides.None, ct);
            var content = Notices.Render(await FactsAsync(notice, product.Name, vulnerability.Identifier, false, ct));
            AddRevision(notice, "notice", content, RecipientOverrides.None, recipients, true, actor, null, now);
            Event(notice, manual ? "created" : "proposed", actor, null, now);
            audit.Add(manual ? "customer_notice.created" : "customer_notice.proposed", Tenant, objectType: "customer_notice", objectId: notice.Id.ToString(),
                details: new { productId, vulnerability = vulnerability.Identifier, customers = recipients.Included.Count() });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return NoticeResult.Ok<(CustomerCommunication, bool)>((notice, true));
        }

        if (notice.VulnerabilityId != vulnerability.Id)
        {
            // Written before the identifiers were joined: it goes on under its own.
            vulnerability = await db.Vulnerabilities.AsNoTracking().SingleAsync(v => v.Id == notice.VulnerabilityId, ct);
        }

        if (manual)
        {
            return NoticeResult.Ok<(CustomerCommunication, bool)>((notice, false));
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.customer_communications WHERE id = {notice.Id} FOR UPDATE", ct);
        await db.Entry(notice).ReloadAsync(ct);
        notice.AdvisoryId ??= advisoryId;
        if (priority is { } p && (notice.Priority is null || p < notice.Priority))
        {
            notice.Priority = p;
        }

        notice.CampaignId ??= await OpenCampaignAsync(notice, ct);
        await RefreshAsync(notice, product.Name, vulnerability.Identifier, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<(CustomerCommunication, bool)>((notice, false));
    }

    /// <summary>
    /// Starts the notice about an approved known issue, or returns the one there is. Only a person asks for it: nothing proposes
    /// a message about a known issue on its own (docs/114 §8).
    /// </summary>
    public async Task<NoticeResult<(CustomerCommunication Notice, bool Created)>> CreateForIssueAsync(Guid productId, Guid issueId, Guid actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var issue = await db.KnownIssues.FromSql($"SELECT * FROM aftory.known_issues WHERE id = {issueId} FOR UPDATE").AsNoTracking().SingleOrDefaultAsync(ct);
        if (issue is null || issue.ProductId != productId)
        {
            return NoticeResult.Invalid<(CustomerCommunication, bool)>("knownIssueId", "Not a known issue of this product.");
        }

        if (await db.CustomerCommunications.AsNoTracking().SingleOrDefaultAsync(c => c.KnownIssueId == issueId, ct) is { } existing)
        {
            return NoticeResult.Ok<(CustomerCommunication, bool)>((existing, false));
        }

        if (issue.Status != KnownIssueStatus.Approved)
        {
            return NoticeResult.Conflict<(CustomerCommunication, bool)>("Approve the known issue first: customers are told only what was approved.");
        }

        var product = await db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Name).SingleAsync(ct);
        var now = clock.UtcNow;
        var notice = new CustomerCommunication
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = productId,
            KnownIssueId = issueId,
            Origin = OriginManual,
            Revision = 0,
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
        };
        notice.CampaignId = await OpenCampaignAsync(notice, ct);
        db.CustomerCommunications.Add(notice);
        var recipients = await RecipientsAsync(notice, RecipientOverrides.None, ct);
        AddRevision(notice, "notice", await TemplateAsync(notice, product, null, false, ct), RecipientOverrides.None, recipients, true, actor, null, now);
        Event(notice, "created", actor, null, now);
        audit.Add("customer_notice.created", Tenant, objectType: "customer_notice", objectId: notice.Id.ToString(),
            details: new { productId, knownIssueId = issueId, customers = recipients.Included.Count() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<(CustomerCommunication, bool)>((notice, true));
    }

    /// <summary>Whether the notice is about a known issue that no longer counts; such a message is neither approved nor sent.</summary>
    private async Task<bool> WithdrawnAsync(CustomerCommunication notice, CancellationToken ct) =>
        notice.KnownIssueId is { } issue && !await db.KnownIssues.AnyAsync(i => i.Id == issue && i.Status == KnownIssueStatus.Approved, ct);

    /// <summary>Whether another description of the known issue was approved after this text was written.</summary>
    private async Task<bool> OutdatedAsync(CustomerCommunication notice, CancellationToken ct)
    {
        if (notice.KnownIssueId is not { } issue)
        {
            return false;
        }

        // A revision the system made for new recipients carries a person's older text on, so it does not count as written.
        var written = await db.CommunicationRevisions.Where(r => r.CommunicationId == notice.Id && (r.Author != null || r.TemplateText)).MaxAsync(r => (DateTimeOffset?)r.CreatedAt, ct);
        return await db.KnownIssues.AnyAsync(i => i.Id == issue && db.KnownIssueRevisions.Any(r => r.IssueId == issue && r.Number == i.ApprovedRevision && r.ApprovedAt > written), ct);
    }

    private const string OutdatedText = "The description of the known issue changed after this message was written. Check the message, save it and approve it again.";

    private const string WithdrawnIssue = "The known issue is withdrawn or has not been approved, so nobody is written to about it.";

    private async Task RefreshAsync(CustomerCommunication notice, string productName, string vulnerability, DateTimeOffset now, CancellationToken ct)
    {
        if (notice.State is CommunicationState.Queued or CommunicationState.Sending)
        {
            return; // An ordered send carries its approved snapshot; the worker checks each contact before it writes.
        }

        var current = await db.CommunicationRevisions.AsNoTracking().SingleAsync(r => r.CommunicationId == notice.Id && r.Number == notice.Revision, ct);
        var overrides = Notices.Deserialize<RecipientOverrides>(current.Overrides);
        notice.AdvisoryId ??= await AdvisoryAsync(notice.ProductId, vulnerability, ct);
        var recipients = await RecipientsAsync(notice, overrides, ct);
        if (Notices.Fingerprint(recipients) == current.Fingerprint)
        {
            return;
        }

        var before = Notices.Deserialize<RecipientList>(current.Recipients);
        var finished = notice.State is CommunicationState.Sent or CommunicationState.PartialFailed or CommunicationState.Failed or CommunicationState.Cancelled;
        if (finished && !Notices.Widens(recipients, before))
        {
            return; // Fewer customers concerned is nothing to write about.
        }

        var followUp = notice.SentRevision is not null;
        var content = current.TemplateText || finished
            ? Notices.Render(await FactsAsync(notice, productName, vulnerability, followUp, ct))
            : Notices.Deserialize<NoticeContent>(current.Content);
        var wasApproved = notice.State == CommunicationState.Approved;
        AddRevision(notice, followUp ? "follow_up" : "notice", content, overrides, recipients, current.TemplateText || finished, null,
            "Recipients changed with new monitoring data.", now);
        if (wasApproved)
        {
            ClearApproval(notice);
            notice.State = CommunicationState.Stale;
            Event(notice, "approval_invalidated", null, "scope_changed", now);
        }
        else
        {
            notice.State = notice.State == CommunicationState.Stale ? CommunicationState.Stale : CommunicationState.Draft;
        }

        Event(notice, finished ? "follow_up_proposed" : "refreshed", null, null, now);
    }

    // ---- a person's steps --------------------------------------------------------------------------------------------

    public async Task<NoticeResult<CustomerCommunication>> ReviseAsync(Guid id, ReviseInput input, Guid actor, CancellationToken ct)
    {
        if (input.Revision is null)
        {
            return NoticeResult.Invalid<CustomerCommunication>("revision", "The revision you edited is required.");
        }

        if (input.Content is { } given && (Notices.Problem(given.En) ?? Notices.Problem(given.Pl)) is { } textProblem)
        {
            return NoticeResult.Invalid<CustomerCommunication>("content", textProblem);
        }

        if (input.Note is { Length: > 500 })
        {
            return NoticeResult.Invalid<CustomerCommunication>("note", "At most 500 characters.");
        }

        if (input.Overrides is { } o && await OverridesProblemAsync(o, ct) is { } overrideProblem)
        {
            return NoticeResult.Invalid<CustomerCommunication>("recipients", overrideProblem);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        if (!Editable.Contains(notice.State))
        {
            return NoticeResult.Conflict<CustomerCommunication>("The notice is being sent; it cannot change until the sending ends or is cancelled.");
        }

        if (notice.Revision != input.Revision)
        {
            return NoticeResult.Conflict<CustomerCommunication>("The notice changed meanwhile. Reload and try again.");
        }

        var current = await db.CommunicationRevisions.AsNoTracking().SingleAsync(r => r.CommunicationId == id && r.Number == notice.Revision, ct);
        var product = await db.Products.AsNoTracking().Where(p => p.Id == notice.ProductId).Select(p => p.Name).SingleAsync(ct);
        var vulnerability = await db.Vulnerabilities.AsNoTracking().Where(v => v.Id == notice.VulnerabilityId).Select(v => v.Identifier).SingleOrDefaultAsync(ct);
        var followUp = notice.SentRevision is not null;
        var templateText = input.UseTemplate || (input.Content is null && current.TemplateText);
        if (input.UseTemplate && vulnerability is not null)
        {
            notice.AdvisoryId ??= await AdvisoryAsync(notice.ProductId, vulnerability, ct);
        }

        var content = input.UseTemplate ? await TemplateAsync(notice, product, vulnerability, followUp, ct)
            : input.Content ?? Notices.Deserialize<NoticeContent>(current.Content);
        var overrides = input.Overrides ?? Notices.Deserialize<RecipientOverrides>(current.Overrides);
        var recipients = await RecipientsAsync(notice, overrides, ct);
        var now = clock.UtcNow;
        var finished = notice.State is CommunicationState.Sent or CommunicationState.PartialFailed or CommunicationState.Failed or CommunicationState.Cancelled;
        if (!finished && Notices.RevisionHash(Notices.Serialize(content), Notices.Serialize(overrides), Notices.Serialize(recipients)) == current.Sha256 && !await OutdatedAsync(notice, ct))
        {
            return NoticeResult.Ok<CustomerCommunication>(notice); // Nothing changed: no new revision. After a new description of the issue, the same text saved again says that somebody checked it.
        }

        if (notice.State == CommunicationState.Approved)
        {
            ClearApproval(notice);
            Event(notice, "approval_invalidated", actor, "revised", now);
        }

        AddRevision(notice, followUp ? "follow_up" : "notice", content, overrides, recipients, templateText, actor, input.Note?.Trim(), now);
        notice.State = CommunicationState.Draft;
        Event(notice, "revised", actor, input.Note?.Trim(), now);
        audit.Add("customer_notice.revised", Tenant, objectType: "customer_notice", objectId: id.ToString(), details: new { notice.Revision });
        if (input.AiTaskId is { } aiTask)
        {
            // The text started from an AI draft: recorded, and the revision still needs the usual approval and send order.
            Event(notice, "ai_draft_used", actor, aiTask.ToString(), now);
            audit.Add("customer_notice.ai_draft_used", Tenant, objectType: "customer_notice", objectId: id.ToString(),
                details: new { notice.Revision, aiTask });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    public async Task<NoticeResult<CustomerCommunication>> SubmitAsync(Guid id, int? revision, Guid actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        if (notice.State is not (CommunicationState.Draft or CommunicationState.Rejected or CommunicationState.Stale))
        {
            return NoticeResult.Conflict<CustomerCommunication>("Only a draft goes to review.");
        }

        if (revision != notice.Revision)
        {
            return NoticeResult.Conflict<CustomerCommunication>("The notice changed meanwhile. Reload and try again.");
        }

        var now = clock.UtcNow;
        notice.State = CommunicationState.InReview;
        notice.UpdatedAt = now;
        Event(notice, "submitted", actor, null, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    /// <summary>
    /// A person approves one exact revision (its hash). Approval sends nothing. The recipients are worked out again and
    /// must still be what the revision lists; with the organisation's two-person rule, the approver is neither the
    /// author of the revision nor the one who sent it to review.
    /// </summary>
    public async Task<NoticeResult<CustomerCommunication>> ApproveAsync(Guid id, int? revision, string? sha256, Guid actor, CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        if (notice.State != CommunicationState.InReview)
        {
            return NoticeResult.Conflict<CustomerCommunication>("Only a notice in review can be approved.");
        }

        var current = await db.CommunicationRevisions.AsNoTracking().SingleAsync(r => r.CommunicationId == id && r.Number == notice.Revision, ct);
        if (revision != notice.Revision || !string.Equals(sha256, current.Sha256, StringComparison.Ordinal))
        {
            return NoticeResult.Conflict<CustomerCommunication>("This is not the revision you saw. Reload and check it again.");
        }

        if (await WithdrawnAsync(notice, ct))
        {
            return NoticeResult.Conflict<CustomerCommunication>(WithdrawnIssue);
        }

        if (await OutdatedAsync(notice, ct))
        {
            return NoticeResult.Conflict<CustomerCommunication>(OutdatedText);
        }

        var recipients = Notices.Deserialize<RecipientList>(current.Recipients);
        if (recipients.Truncated)
        {
            return NoticeResult.Invalid<CustomerCommunication>("recipients",
                $"The product has more than {options.MaxInstallations} installations; a notice cannot cover them all.");
        }

        if (recipients.Deliverable == 0)
        {
            return NoticeResult.Invalid<CustomerCommunication>("recipients", "No included customer has a confirmed, current contact.");
        }

        var live = await RecipientsAsync(notice, Notices.Deserialize<RecipientOverrides>(current.Overrides), ct);
        if (Notices.Fingerprint(live) != current.Fingerprint)
        {
            return NoticeResult.Conflict<CustomerCommunication>("The customers, installations or contacts changed since this revision. Refresh the recipients first.");
        }

        if (settings.TwoPersonApproval)
        {
            var submitter = await db.CommunicationEvents.AsNoTracking().Where(e => e.CommunicationId == id && e.Kind == "submitted")
                .OrderByDescending(e => e.At).Select(e => e.Actor).FirstOrDefaultAsync(ct);
            if (current.Author == actor || submitter == actor)
            {
                return new(NoticeOutcome.Forbidden, null, null, "This organisation needs a second person to approve: someone other than the author.");
            }
        }

        var now = clock.UtcNow;
        notice.State = CommunicationState.Approved;
        notice.ApprovedRevision = notice.Revision;
        notice.ApprovedSha256 = current.Sha256;
        notice.ApprovedFingerprint = current.Fingerprint;
        notice.ApprovedBy = actor;
        notice.ApprovedAt = now;
        notice.UpdatedAt = now;
        db.CommunicationEvents.Add(new CommunicationEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CommunicationId = id,
            Revision = notice.Revision,
            Kind = "approved",
            Actor = actor,
            Sha256 = current.Sha256,
            At = now,
        });
        audit.Add("customer_notice.approved", Tenant, objectType: "customer_notice", objectId: id.ToString(),
            details: new { notice.Revision, sha256 = current.Sha256, customers = recipients.Included.Count(), contacts = recipients.Deliverable });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (notice.CampaignId is null)
        {
            await LinkCampaignAsync(notice, actor, ct);
        }

        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    public async Task<NoticeResult<CustomerCommunication>> RejectAsync(Guid id, int? revision, string? note, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 500)
        {
            return NoticeResult.Invalid<CustomerCommunication>("note", "Say what needs to change (at most 500 characters).");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        if (notice.State != CommunicationState.InReview || revision != notice.Revision)
        {
            return NoticeResult.Conflict<CustomerCommunication>("Only the revision in review can be rejected. Reload and try again.");
        }

        var now = clock.UtcNow;
        notice.State = CommunicationState.Rejected;
        notice.UpdatedAt = now;
        Event(notice, "rejected", actor, note.Trim(), now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    /// <summary>
    /// "Send approved notice": only a person on the organisation's list of senders, only the approved revision, and only
    /// if its recipients and contacts are still exactly what was approved. Creates one delivery per contact (unique per
    /// revision and contact) and their jobs; a second press finds the notice already queued.
    /// </summary>
    public async Task<NoticeResult<CustomerCommunication>> SendAsync(Guid id, int? revision, Guid actor, CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        if (!settings.SenderIds.Contains(actor))
        {
            return new(NoticeOutcome.Forbidden, null, null, "You are not on this organisation's list of people who may send notices.");
        }

        if (!await mailer.AvailableAsync(ct))
        {
            return NoticeResult.Conflict<CustomerCommunication>("No SMTP relay is set up, neither for the organisation nor for this installation; nothing can be sent.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        if (notice.State != CommunicationState.Approved || notice.ApprovedRevision != notice.Revision || revision != notice.Revision)
        {
            return NoticeResult.Conflict<CustomerCommunication>(notice.State is CommunicationState.Queued or CommunicationState.Sending
                ? "This notice is already being sent."
                : "Only the approved revision can be sent. Reload and try again.");
        }

        if (await WithdrawnAsync(notice, ct))
        {
            return NoticeResult.Conflict<CustomerCommunication>(WithdrawnIssue);
        }

        var current = await db.CommunicationRevisions.AsNoTracking().SingleAsync(r => r.CommunicationId == id && r.Number == notice.Revision, ct);
        if (await OutdatedAsync(notice, ct))
        {
            return NoticeResult.Conflict<CustomerCommunication>(OutdatedText);
        }

        var live = await RecipientsAsync(notice, Notices.Deserialize<RecipientOverrides>(current.Overrides), ct);
        var now = clock.UtcNow;
        if (current.Sha256 != notice.ApprovedSha256 || Notices.Fingerprint(live) != notice.ApprovedFingerprint)
        {
            ClearApproval(notice);
            notice.State = CommunicationState.Stale;
            notice.UpdatedAt = now;
            Event(notice, "approval_invalidated", actor, "scope_changed", now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return NoticeResult.Conflict<CustomerCommunication>(
                "The customers, installations or contacts changed after the approval. The approval no longer holds; a new revision needs approval.");
        }

        var recipients = Notices.Deserialize<RecipientList>(current.Recipients);
        var created = new List<CommunicationDelivery>();
        foreach (var customer in recipients.Included)
        {
            foreach (var contact in customer.Contacts)
            {
                var delivery = new CommunicationDelivery
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = Tenant,
                    CommunicationId = id,
                    Revision = notice.Revision,
                    CustomerId = customer.CustomerId,
                    ContactId = contact.ContactId,
                    Language = contact.Language,
                    CreatedAt = now,
                    RequestedBy = actor,
                };
                db.CommunicationDeliveries.Add(delivery);
                created.Add(delivery);
            }
        }

        notice.State = CommunicationState.Queued;
        notice.SentRevision = notice.Revision;
        notice.SentBy = actor;
        notice.SendRequestedAt = now;
        notice.UpdatedAt = now;
        db.CommunicationEvents.Add(new CommunicationEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CommunicationId = id,
            Revision = notice.Revision,
            Kind = "send_requested",
            Actor = actor,
            Sha256 = current.Sha256,
            Note = $"{created.Count} deliveries",
            At = now,
        });
        foreach (var delivery in created)
        {
            await jobs.EnqueueAsync(Tenant, NoticeDeliveryHandler.JobType, new { deliveryId = delivery.Id, round = delivery.Round }, $"{delivery.Id:N}:{delivery.Round}",
                options.MaxAttempts, ct);
        }

        audit.Add("customer_notice.send_requested", Tenant, objectType: "customer_notice", objectId: id.ToString(),
            details: new { notice.Revision, sha256 = current.Sha256, deliveries = created.Count });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return NoticeResult.Conflict<CustomerCommunication>("This revision was already sent.");
        }

        await tx.CommitAsync(ct);
        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    /// <summary>
    /// Cancels what is not yet out: a draft or approved notice is set aside, a queued or sending one stops before the
    /// next email. An email that already left cannot be called back; its delivery stays as sent.
    /// </summary>
    public async Task<NoticeResult<CustomerCommunication>> CancelAsync(Guid id, string? note, Guid actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 500)
        {
            return NoticeResult.Invalid<CustomerCommunication>("note", "A reason is required (at most 500 characters).");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        var now = clock.UtcNow;
        if (notice.State is CommunicationState.Queued or CommunicationState.Sending)
        {
            var waiting = await db.CommunicationDeliveries.Where(d => d.CommunicationId == id && d.Revision == notice.SentRevision
                && (d.Status == CommunicationDeliveryStatus.Queued || d.Status == CommunicationDeliveryStatus.Retrying)).ToListAsync(ct);
            foreach (var d in waiting)
            {
                d.Status = CommunicationDeliveryStatus.Cancelled;
                d.LastError = "Cancelled by a person before it was sent.";
            }

            Event(notice, "queue_cancelled", actor, note.Trim(), now);
            await db.SaveChangesAsync(ct);
            await FinishAsync(notice, now, ct);
        }
        else if (notice.State is CommunicationState.Draft or CommunicationState.InReview or CommunicationState.Approved or CommunicationState.Stale
            or CommunicationState.Rejected)
        {
            ClearApproval(notice);
            notice.State = CommunicationState.Cancelled;
            notice.UpdatedAt = now;
            Event(notice, "cancelled", actor, note.Trim(), now);
        }
        else
        {
            return NoticeResult.Conflict<CustomerCommunication>("Nothing is waiting to be sent.");
        }

        audit.Add("customer_notice.cancelled", Tenant, objectType: "customer_notice", objectId: id.ToString(), details: new { notice.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    /// <summary>
    /// Sends one failed delivery of the last send again, on a person's order. A delivery whose fate is unknown needs the
    /// person to say it did not arrive (<paramref name="confirmNotDelivered"/>), so nobody is written to twice by accident.
    /// </summary>
    public async Task<NoticeResult<CustomerCommunication>> RetryAsync(Guid id, Guid deliveryId, bool confirmNotDelivered, Guid actor, CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        if (!settings.SenderIds.Contains(actor))
        {
            return new(NoticeOutcome.Forbidden, null, null, "You are not on this organisation's list of people who may send notices.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } notice)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        var delivery = await db.CommunicationDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId && d.CommunicationId == id, ct);
        if (delivery is null)
        {
            return NoticeResult.NotFound<CustomerCommunication>();
        }

        if (delivery.Revision != notice.SentRevision || notice.State is not (CommunicationState.Sent or CommunicationState.PartialFailed or CommunicationState.Failed
            or CommunicationState.Sending))
        {
            return NoticeResult.Conflict<CustomerCommunication>("Only a delivery of the last send can be tried again.");
        }

        if (delivery.Status == CommunicationDeliveryStatus.Unknown && !confirmNotDelivered)
        {
            return NoticeResult.Conflict<CustomerCommunication>("It is not known whether this email left. Check with the recipient, then confirm it did not arrive.");
        }

        if (delivery.Status is not (CommunicationDeliveryStatus.Failed or CommunicationDeliveryStatus.Unknown))
        {
            return NoticeResult.Conflict<CustomerCommunication>("Only a failed delivery can be tried again.");
        }

        var contact = await db.CustomerSecurityContacts.AsNoTracking().SingleAsync(c => c.Id == delivery.ContactId, ct);
        if (!contacts.IsCurrent(contact, clock.UtcNow))
        {
            return NoticeResult.Conflict<CustomerCommunication>("The contact is no longer active and confirmed.");
        }

        var now = clock.UtcNow;
        delivery.Status = CommunicationDeliveryStatus.Queued;
        delivery.Round++;
        delivery.RequestedBy = actor;
        delivery.LastError = null;
        notice.State = CommunicationState.Sending;
        notice.UpdatedAt = now;
        Event(notice, "retry_requested", actor, $"delivery {delivery.Id}", now);
        await jobs.EnqueueAsync(Tenant, NoticeDeliveryHandler.JobType, new { deliveryId = delivery.Id, round = delivery.Round }, $"{delivery.Id:N}:{delivery.Round}",
            options.MaxAttempts, ct);
        audit.Add("customer_notice.retry_requested", Tenant, objectType: "customer_notice", objectId: id.ToString(), details: new { deliveryId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok<CustomerCommunication>(notice);
    }

    // ---- settings ----------------------------------------------------------------------------------------------------

    public async Task<CommunicationSettings> SettingsAsync(CancellationToken ct) =>
        await db.CommunicationSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new CommunicationSettings { TenantId = Tenant };

    public async Task<NoticeResult<CommunicationSettings>> SetSettingsAsync(SettingsInput input, Guid actor, CancellationToken ct)
    {
        AlertPriority? from = null;
        if (input.ProposeFrom is not null && (from = AlertWire.ParsePriority(input.ProposeFrom)) is null)
        {
            return NoticeResult.Invalid<CommunicationSettings>("proposeFrom", "immediate, high or normal.");
        }

        var settings = await db.CommunicationSettings.SingleOrDefaultAsync(ct);
        var created = settings is null;
        settings ??= new CommunicationSettings { TenantId = Tenant };
        if (input.Revision != settings.Revision)
        {
            return NoticeResult.Conflict<CommunicationSettings>("The settings changed meanwhile. Reload and try again.");
        }

        if (input.SenderIds is { } senders)
        {
            var distinct = senders.Distinct().ToList();
            var allowed = await db.Memberships.AsNoTracking()
                .Where(m => distinct.Contains(m.UserId) && m.Status == MembershipStatus.Active
                    && ((m.Roles & Role.Administrator) != 0 || (m.Roles & Role.SecurityManager) != 0))
                .Select(m => m.UserId).ToListAsync(ct);
            if (allowed.Count != distinct.Count)
            {
                return NoticeResult.Invalid<CommunicationSettings>("senderIds", "Only active Administrators and Security Managers of this organisation may send.");
            }

            settings.SenderIds = distinct;
        }

        settings.TwoPersonApproval = input.TwoPersonApproval ?? settings.TwoPersonApproval;
        settings.AutoPropose = input.AutoPropose ?? settings.AutoPropose;
        settings.ProposeFrom = from ?? settings.ProposeFrom;
        settings.Revision++;
        settings.UpdatedAt = clock.UtcNow;
        settings.UpdatedBy = actor;
        if (created)
        {
            db.CommunicationSettings.Add(settings);
        }

        audit.Add("customer_notice.settings_changed", Tenant, objectType: "communication_settings", objectId: Tenant.ToString(),
            details: new { senders = settings.SenderIds.Count, settings.TwoPersonApproval, settings.AutoPropose, proposeFrom = AlertWire.Priority(settings.ProposeFrom) });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return NoticeResult.Conflict<CommunicationSettings>("The settings changed meanwhile. Reload and try again.");
        }

        return NoticeResult.Ok<CommunicationSettings>(settings);
    }

    // ---- shared ------------------------------------------------------------------------------------------------------

    private async Task<CustomerCommunication?> LockAsync(Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.customer_communications WHERE id = {id} FOR UPDATE", ct);
        var notice = await db.CustomerCommunications.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (notice is not null)
        {
            await db.Entry(notice).ReloadAsync(ct);
        }

        return notice;
    }

    /// <summary>Ends a send when no delivery of it waits: sent, partly failed, failed, or cancelled when nothing left.</summary>
    internal async Task FinishAsync(CustomerCommunication notice, DateTimeOffset now, CancellationToken ct)
    {
        if (notice.State is not (CommunicationState.Queued or CommunicationState.Sending))
        {
            return;
        }

        // Callers save their delivery changes first, so the database has every status.
        var statuses = await db.CommunicationDeliveries.AsNoTracking().Where(d => d.CommunicationId == notice.Id && d.Revision == notice.SentRevision)
            .Select(d => d.Status).ToListAsync(ct);
        if (statuses.Any(s => s is CommunicationDeliveryStatus.Queued or CommunicationDeliveryStatus.Retrying))
        {
            return;
        }

        var sent = statuses.Count(s => s == CommunicationDeliveryStatus.Sent);
        var notSent = statuses.Count(s => s is CommunicationDeliveryStatus.Failed or CommunicationDeliveryStatus.Unknown);
        var cancelled = statuses.Count(s => s == CommunicationDeliveryStatus.Cancelled);
        notice.State = sent > 0 && notSent == 0 && cancelled == 0 ? CommunicationState.Sent
            : sent == 0 && notSent == 0 ? CommunicationState.Cancelled
            : sent == 0 ? CommunicationState.Failed
            : CommunicationState.PartialFailed;
        notice.UpdatedAt = now;
        Event(notice, "finished", null, $"{sent} sent, {notSent} not sent, {cancelled} cancelled", now);
    }

    private void AddRevision(CustomerCommunication notice, string kind, NoticeContent content, RecipientOverrides overrides, RecipientList recipients,
        bool templateText, Guid? author, string? note, DateTimeOffset now)
    {
        var c = Notices.Serialize(content);
        var o = Notices.Serialize(overrides);
        var r = Notices.Serialize(recipients);
        notice.Revision++;
        notice.UpdatedAt = now;
        db.CommunicationRevisions.Add(new CommunicationRevision
        {
            Id = Guid.CreateVersion7(),
            TenantId = notice.TenantId,
            CommunicationId = notice.Id,
            Number = notice.Revision,
            Kind = kind,
            Content = c,
            Overrides = o,
            Recipients = r,
            Fingerprint = Notices.Fingerprint(recipients),
            Sha256 = Notices.RevisionHash(c, o, r),
            TemplateText = templateText,
            Author = author,
            Note = note,
            CreatedAt = now,
        });
    }

    private static void ClearApproval(CustomerCommunication notice)
    {
        notice.ApprovedRevision = null;
        notice.ApprovedSha256 = null;
        notice.ApprovedFingerprint = null;
        notice.ApprovedBy = null;
        notice.ApprovedAt = null;
    }

    private void Event(CustomerCommunication notice, string kind, Guid? actor, string? note, DateTimeOffset at) =>
        db.CommunicationEvents.Add(new CommunicationEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = notice.TenantId,
            CommunicationId = notice.Id,
            Revision = notice.Revision,
            Kind = kind,
            Actor = actor,
            Note = note,
            At = at,
        });

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? u.Id.ToString(), ct);
    }

    private async Task<string?> OverridesProblemAsync(RecipientOverrides o, CancellationToken ct)
    {
        var all = o.Exclude.Concat(o.Include).ToList();
        if (all.Count > options.MaxInstallations)
        {
            return "Too many decisions.";
        }

        if (all.Any(x => string.IsNullOrWhiteSpace(x.Reason) || x.Reason.Length > 500))
        {
            return "Every decision about a customer needs a reason (at most 500 characters).";
        }

        if (all.GroupBy(x => x.CustomerId).Any(g => g.Count() > 1))
        {
            return "A customer is either excluded or included, once.";
        }

        var ids = all.Select(x => x.CustomerId).ToList();
        return await db.Customers.AsNoTracking().CountAsync(c => ids.Contains(c.Id), ct) == ids.Count ? null : "Not a customer of this organisation.";
    }

    private async Task<Guid?> OpenCampaignAsync(CustomerCommunication notice, CancellationToken ct)
    {
        if (notice.VulnerabilityId is not { } vulnerabilityId)
        {
            return await db.Campaigns.AsNoTracking().Where(c => c.KnownIssueId == notice.KnownIssueId && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened))
                .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        }

        var same = (await joined.GroupAsync(vulnerabilityId, ct)).Ids;
        return await db.Campaigns.AsNoTracking()
            .Where(c => c.ProductId == notice.ProductId && c.VulnerabilityId != null && same.Contains(c.VulnerabilityId.Value)
                && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened))
            .OrderByDescending(c => c.VulnerabilityId == notice.VulnerabilityId).ThenBy(c => c.Id)
            .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>After an approval without a campaign: the running campaign of the product and vulnerability, or a new one owned by the approver.</summary>
    private async Task LinkCampaignAsync(CustomerCommunication notice, Guid actor, CancellationToken ct)
    {
        var campaignId = await OpenCampaignAsync(notice, ct);
        // Telling customers about a known issue and its workaround does not mean that anybody has to update: no campaign is started.
        if (campaignId is null && notice.VulnerabilityId is not null)
        {
            var owner = (await NamesAsync([actor], ct)).GetValueOrDefault(actor) ?? actor.ToString();
            var vulnerability = await db.Vulnerabilities.AsNoTracking().Where(v => v.Id == notice.VulnerabilityId).Select(v => v.Identifier).SingleAsync(ct);
            var result = await campaigns.CreateAsync(new CampaignInput(notice.ProductId, vulnerability, null, owner, null, null, null), actor, ct);
            db.ChangeTracker.Clear();
            campaignId = result.Value?.Id ?? await OpenCampaignAsync(notice, ct);
        }

        if (campaignId is null)
        {
            return;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(notice.Id, ct) is { CampaignId: null } locked)
        {
            locked.CampaignId = campaignId;
            Event(locked, "campaign_linked", actor, campaignId.ToString(), clock.UtcNow);
            await db.SaveChangesAsync(ct);
            notice.CampaignId = campaignId;
        }

        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The recipient list from the evidence engine (FR-033) for every installation of the product that still counts:
    /// affected and unknown in, resolved by evidence suggested out, a person's decisions applied, and the confirmed,
    /// current contacts of each included customer. A customer without one is flagged, never guessed.
    /// </summary>
    internal async Task<RecipientList> RecipientsAsync(CustomerCommunication notice, RecipientOverrides overrides, CancellationToken ct)
    {
        // For a known issue the groups of docs/114 §5 decide: conditions that are confirmed not to be met take a customer out.
        var groups = new Dictionary<Guid, IssueInstallation>();
        IReadOnlyList<InstallationExposure> results;
        bool truncated;
        if (notice.VulnerabilityId is { } vulnerabilityId)
        {
            var ids = await exposure.InstallationsInScopeAsync(notice.ProductId, null, options.MaxInstallations + 1, ct);
            truncated = ids.Count > options.MaxInstallations;
            results = await exposure.EvaluateAsync(vulnerabilityId, [.. ids.Take(options.MaxInstallations)], ct);
        }
        else
        {
            // Nothing for an issue that is not approved: a withdrawn one is told to nobody.
            var impact = await issues.ForAsync(notice.KnownIssueId!.Value, null, ct);
            groups = (impact?.Rows ?? []).Where(r => r.Exposure.Installation.Installation.Status != UnitStatus.Decommissioned)
                .ToDictionary(r => r.Exposure.Installation.Installation.Id);
            truncated = impact?.Truncated ?? false;
            results = [.. groups.Values.Select(r => r.Exposure)];
        }

        var matched = notice.AdvisoryId is { } advisory
            ? (await db.AdvisoryMatches.AsNoTracking().Where(m => m.AdvisoryId == advisory && OpenMatch.Contains(m.State)).Select(m => m.ReleaseId).ToListAsync(ct)).ToHashSet()
            : [];
        var releaseIds = results.SelectMany(r => r.Nodes).Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().ToList();
        var versions = await ReleaseLabels.ReadAsync(db, releaseIds, ct);
        var customerIds = results.Select(r => r.Installation.Installation.CustomerId).Distinct().ToList();
        var archived = (await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id) && c.Status == CustomerStatus.Archived).Select(c => c.Id)
            .ToListAsync(ct)).ToHashSet();
        var contactRows = await db.CustomerSecurityContacts.AsNoTracking()
            .Where(c => customerIds.Contains(c.CustomerId) && c.Status != CustomerContactStatus.Removed).ToListAsync(ct);
        var byCustomer = contactRows.ToLookup(c => c.CustomerId);
        var now = clock.UtcNow;
        // A fault in the product goes to the people who run it, and nobody else is chosen for them.
        var technical = notice.KnownIssueId is null ? null : TechnicalRole;

        var suggested = results.Where(r => !archived.Contains(r.Installation.Installation.CustomerId))
            .GroupBy(r => r.Installation.Installation.CustomerId)
            .Select(g =>
            {
                var first = g.First().Installation;
                var installations = g.Select(r =>
                {
                    var releases = r.Nodes.Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().ToList();
                    var state = SnakeEnumPublic.ToWire(r.Result.State);
                    return new RecipientInstallation(r.Installation.Installation.Id, r.Installation.Installation.ExternalId,
                        SnakeEnumPublic.ToWire(r.Installation.Installation.Environment), state, r.Result.Reason,
                        [.. releases.Select(id => versions.GetValueOrDefault(id)).OfType<string>().Distinct().Order(StringComparer.Ordinal)],
                        groups.TryGetValue(r.Installation.Installation.Id, out var row) ? Inclusion(row) : Notices.Inclusion(state, releases.Any(matched.Contains)));
                }).OrderBy(i => i.ExternalId, StringComparer.Ordinal).ToList();
                var reason = Notices.CustomerReason(installations);
                var all = byCustomer[g.Key].ToList();
                var current = all.Where(c => contacts.IsCurrent(c, now) && (technical is null || c.Role == technical)).OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Id)
                    .Select(c => new RecipientContact(c.Id, c.Name, c.Role, c.Language, c.Hint)).ToList();
                return new RecipientCustomer(g.Key, first.CustomerExternalId, first.CustomerName, reason != "resolved_by_evidence", reason, null, installations,
                    current, current.Count > 0 ? null : ContactProblem(all, technical));
            })
            .OrderBy(c => c.ExternalId, StringComparer.Ordinal).ToList();

        var applied = Notices.Apply(suggested, overrides)
            .Select(c => c.Included ? c : c with { Contacts = [], ContactProblem = null })
            .Select(c => c.Included && c.Contacts.Count == 0 && c.ContactProblem is null
                ? c with { ContactProblem = ContactProblem(byCustomer[c.CustomerId].ToList(), technical) }
                : c)
            .ToList();
        return new RecipientList(applied, truncated);
    }

    private const string TechnicalRole = "technical";

    private static string Inclusion(IssueInstallation row) => row.Group switch
    {
        IssueGroup.InScope => "affected",
        IssueGroup.PossiblyInScope => "potentially_affected",
        IssueGroup.InsufficientData => "to_verify",
        _ => row.Reason switch { "release_fixed" => "evidence_fixed", "release_without_issue" => "evidence_not_affected", _ => "out_of_scope" },
    };

    private static string ContactProblem(List<CustomerSecurityContact> all, string? role)
    {
        if (role is not null && all.Count > 0 && all.All(c => c.Role != role))
        {
            return "no_technical_contact";
        }

        all = role is null ? all : [.. all.Where(c => c.Role == role)];
        var active = all.Where(c => c.Status == CustomerContactStatus.Active).ToList();
        if (active.Count == 0)
        {
            return all.Any(c => c.Status == CustomerContactStatus.DoNotContact) ? "do_not_contact" : "no_contact";
        }

        // Nobody active is current: either nobody was confirmed, or every confirmation is too old.
        return active.Any(c => c.VerifiedAt is not null) ? "stale" : "unverified";
    }

    /// <summary>
    /// The advisory behind a notice a person starts: one that monitoring matched to a release of the product under this
    /// identifier. Without it the customer would get no description, severity or source although Aftory has them.
    /// </summary>
    private async Task<Guid?> AdvisoryAsync(Guid productId, string vulnerability, CancellationToken ct) =>
        await (from m in db.AdvisoryMatches.AsNoTracking()
               join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
               join a in db.Advisories.AsNoTracking() on m.AdvisoryId equals a.Id
               where r.ProductId == productId && OpenMatch.Contains(m.State) && a.WithdrawnAt == null
                   && (a.Identifier == vulnerability || a.Aliases.Contains(vulnerability))
               orderby a.Identifier == vulnerability descending, a.CvssScore != null descending, a.Identifier
               select (Guid?)a.Id).FirstOrDefaultAsync(ct);

    private async Task<CampaignSubject> SubjectAsync(CustomerCommunication notice, CancellationToken ct) => (await db.SubjectNamesAsync([notice.Subject], ct))[notice.Subject];

    private async Task<NoticeContent> TemplateAsync(CustomerCommunication notice, string productName, string? vulnerability, bool followUp, CancellationToken ct) =>
        notice.KnownIssueId is { } issueId
            ? IssueNotices.Render(await IssueFactsAsync(notice, issueId, productName, followUp, ct))
            : Notices.Render(await FactsAsync(notice, productName, vulnerability!, followUp, ct));

    /// <summary>The approved words of the issue and the approved decisions about releases; nothing meant for the producer alone.</summary>
    private async Task<IssueNoticeFacts> IssueFactsAsync(CustomerCommunication notice, Guid issueId, string productName, bool followUp, CancellationToken ct)
    {
        var issue = await db.KnownIssues.AsNoTracking().SingleAsync(i => i.Id == issueId, ct);
        var said = await db.KnownIssueRevisions.AsNoTracking().SingleAsync(r => r.IssueId == issueId && r.Number == (issue.ApprovedRevision ?? issue.Revision), ct);
        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == notice.ProductId).OrderByDescending(r => r.RegisteredAt).Select(r => r.Id).ToListAsync(ct);
        var decided = await exposure.DecidedAsync(notice.Subject, releases, ct);
        var faulty = releases.Where(r => decided.GetValueOrDefault(r)?.Outcome == AssessmentOutcome.Affected).ToList();
        var campaign = notice.CampaignId is { } cid ? await db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cid, ct) : null;
        var fix = campaign?.TargetReleaseId ?? releases.Where(r => decided.GetValueOrDefault(r)?.Outcome == AssessmentOutcome.Fixed).Select(r => (Guid?)r).FirstOrDefault();
        var targets = await TargetsAsync(campaign, fix, ct);
        var names = await ReleaseLabels.ReadAsync(db, [.. faulty.Concat(targets).Distinct()], ct);
        return new(issue.ExternalId, said.Title, productName, said.Symptoms, Conditions(said), [.. faulty.Select(id => names[id]).Distinct().Order(StringComparer.Ordinal)],
            said.Workaround, said.WorkaroundText, Fix(targets, names), campaign?.DueAt, await mailer.ReplyToAsync(ct), followUp);
    }

    /// <summary>
    /// Releases the installations of a campaign go to: with fixes in several channels no one release is right for everybody
    /// (docs/116 §8). An installation without its own target goes to <paramref name="common"/>, so that release stays named too.
    /// </summary>
    private async Task<List<Guid>> TargetsAsync(Campaign? campaign, Guid? common, CancellationToken ct)
    {
        var goes = campaign is null ? [] : await db.CampaignInstallations.AsNoTracking().Where(s => s.CampaignId == campaign.Id && s.Status == CampaignInstallationStatus.Included)
            .Select(s => s.TargetReleaseId).Distinct().ToListAsync(ct);
        return [.. goes.DefaultIfEmpty(null).Select(r => r ?? common).OfType<Guid>().Distinct()];
    }

    private static string? Fix(List<Guid> targets, IReadOnlyDictionary<Guid, string> names) => targets.Count == 0 ? null
        : string.Join(" / ", targets.Select(names.GetValueOrDefault).OfType<string>().Distinct().Order(StringComparer.Ordinal));

    /// <summary>When the fault occurs, in one text: the comparable conditions line by line, then the sentence of the producer.</summary>
    private static string? Conditions(KnownIssueRevision said) =>
        string.Join("\n", said.Conditions.Select(c => c.ToString()).Append(said.ConditionNote ?? "").Where(l => l.Length > 0)) is { Length: > 0 } text ? text : null;

    /// <summary>The verified facts a template may use: the advisory as published, assessed releases, the campaign's target and date.</summary>
    private async Task<NoticeFacts> FactsAsync(CustomerCommunication notice, string productName, string vulnerability, bool followUp, CancellationToken ct)
    {
        var advisory = notice.AdvisoryId is { } a ? await db.Advisories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == a, ct) : null;
        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == notice.ProductId).Select(r => new { r.Id, r.RegisteredAt }).ToListAsync(ct);
        var counting = await joined.AssessmentsAsync(notice.VulnerabilityId!.Value, [.. releases.Select(r => r.Id)], ct);
        var latest = releases.Where(r => counting.GetValueOrDefault(r.Id)?.Outcome is not null)
            .Select(r => new { ReleaseId = r.Id, counting[r.Id].Outcome, r.RegisteredAt }).ToList();
        var affected = latest.Where(x => x.Outcome == AssessmentOutcome.Affected).Select(x => x.ReleaseId).ToList();
        if (advisory is not null)
        {
            // An approved decision about a release stands above the match that led to it.
            var cleared = latest.Where(x => x.Outcome is AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected).Select(x => x.ReleaseId).ToList();
            affected.AddRange(await (from m in db.AdvisoryMatches.AsNoTracking()
                                     join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
                                     where m.AdvisoryId == advisory.Id && r.ProductId == notice.ProductId
                                         && (m.State == AdvisoryMatchState.Matched || m.State == AdvisoryMatchState.Confirmed) && !cleared.Contains(r.Id)
                                     select r.Id).ToListAsync(ct));
        }

        var campaign = notice.CampaignId is { } cid ? await db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cid, ct) : null;
        var fix = campaign?.TargetReleaseId
            ?? latest.Where(x => x.Outcome == AssessmentOutcome.Fixed).OrderByDescending(x => x.RegisteredAt).Select(x => (Guid?)x.ReleaseId).FirstOrDefault();
        var targets = await TargetsAsync(campaign, fix, ct);
        var names = await ReleaseLabels.ReadAsync(db, [.. affected.Concat(targets).Distinct()], ct);
        return new NoticeFacts(vulnerability, advisory?.Aliases.Append(advisory.Identifier).Distinct().ToList() ?? [], productName, advisory?.Summary,
            advisory?.Url, advisory is null ? null : SnakeEnumPublic.ToWire(advisory.Severity), advisory?.CvssScore,
            [.. affected.Select(id => names[id]).Distinct().Order(StringComparer.Ordinal)], Fix(targets, names),
            campaign?.DueAt, await mailer.ReplyToAsync(ct), followUp)
        { HasSource = advisory is not null };
    }
}
