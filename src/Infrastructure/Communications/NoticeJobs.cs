// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Alerts;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Communications;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Communications;

/// <summary>
/// Job <c>notices.propose</c>, queued by an alert that notifies (docs/69 §2) when the organisation lets monitoring
/// propose notices from that priority: creates the notice's draft or brings it up to date. It never sends.
/// </summary>
public sealed class NoticeProposalHandler(CommunicationService notices) : IJobHandler
{
    public const string JobType = "notices.propose";

    public string Type => JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(job.Payload).RootElement;
        var priority = AlertWire.ParsePriority(payload.GetProperty("priority").GetString());
        await notices.ProposeAsync(payload.GetProperty("productId").GetGuid(), payload.GetProperty("vulnerabilityId").GetString()!,
            payload.GetProperty("advisoryId").GetGuid(), priority, null, ct);
    }
}

/// <summary>
/// Job <c>notice.deliver</c>: one email to one contact for the revision a person ordered sent. Before writing it checks
/// again that the send still stands (not cancelled, same revision, this round), that the contact is still active and
/// confirmed and that the customer is not archived. The result goes to the delivery, the notice's history and, for each
/// of the customer's installations in the campaign, the campaign's communication register (FR-062/087). A sent email
/// is the relay's acceptance, not proof of reading or of an update.
/// </summary>
public sealed class NoticeDeliveryHandler(AftoryDbContext db, CommunicationService notices, CustomerContacts contacts, NoticeMailer mailer, IClock clock)
    : IJobHandler
{
    public const string JobType = "notice.deliver";

    public string Type => JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(job.Payload).RootElement;
        var deliveryId = payload.GetProperty("deliveryId").GetGuid();
        var round = payload.GetProperty("round").GetInt32();
        var delivery = await db.CommunicationDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId, ct);
        if (delivery is null || delivery.Round != round || delivery.Status is not (CommunicationDeliveryStatus.Queued or CommunicationDeliveryStatus.Retrying))
        {
            return;
        }

        var notice = await db.CustomerCommunications.AsNoTracking().SingleAsync(c => c.Id == delivery.CommunicationId, ct);
        var contact = await db.CustomerSecurityContacts.AsNoTracking().SingleAsync(c => c.Id == delivery.ContactId, ct);
        var customerActive = await db.Customers.AsNoTracking().AnyAsync(c => c.Id == delivery.CustomerId && c.Status == CustomerStatus.Active, ct);
        var now = clock.UtcNow;
        string? stop = notice.State is not (CommunicationState.Queued or CommunicationState.Sending) || notice.SentRevision != delivery.Revision
            ? "The send was cancelled or replaced before this email left."
            : !contacts.IsCurrent(contact, now) ? "The contact is no longer active and confirmed."
            : !customerActive ? "The customer was archived."
            : notice.KnownIssueId is { } issue && !await db.KnownIssues.AnyAsync(i => i.Id == issue && i.Status == Domain.KnownIssues.KnownIssueStatus.Approved, ct)
                ? "The known issue was withdrawn before this email left."
            : null;
        if (stop is not null)
        {
            delivery.Status = CommunicationDeliveryStatus.Cancelled;
            delivery.LastError = stop;
            await CloseAsync(delivery, "delivery_cancelled", null, ct);
            return;
        }

        var revision = await db.CommunicationRevisions.AsNoTracking().SingleAsync(r => r.CommunicationId == notice.Id && r.Number == delivery.Revision, ct);
        var customer = Notices.Deserialize<RecipientList>(revision.Recipients).Customers.Single(c => c.CustomerId == delivery.CustomerId);
        var text = Notices.Personalise(Notices.Deserialize<NoticeContent>(revision.Content).For(delivery.Language), customer, delivery.Language, notice.Subject.Kind);
        delivery.Attempts++;
        try
        {
            await mailer.SendAsync(contacts.Unprotect(contact), text.Subject, text.Body, $"{delivery.Id:N}.{delivery.Round}", ct);
            delivery.Status = CommunicationDeliveryStatus.Sent;
            delivery.SentAt = clock.UtcNow;
            delivery.LastError = null;
            await CloseAsync(delivery, "delivery_sent", customer, CancellationToken.None);
        }
        catch (MailSendException ex)
        {
            delivery.LastError = ex.Message;
            if (ex.Failure == SendFailure.Retry && job.Attempts < job.MaxAttempts)
            {
                delivery.Status = CommunicationDeliveryStatus.Retrying;
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }

            delivery.Status = ex.Failure == SendFailure.Unknown ? CommunicationDeliveryStatus.Unknown : CommunicationDeliveryStatus.Failed;
            await CloseAsync(delivery, ex.Failure == SendFailure.Unknown ? "delivery_unknown" : "delivery_failed", customer, CancellationToken.None);
        }
    }

    /// <summary>Records the outcome and ends the send when it was the last one waiting, under the notice's row lock.</summary>
    private async Task CloseAsync(CommunicationDelivery delivery, string kind, RecipientCustomer? customer, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.customer_communications WHERE id = {delivery.CommunicationId} FOR UPDATE", ct);
        var notice = await db.CustomerCommunications.SingleAsync(c => c.Id == delivery.CommunicationId, ct);
        await db.Entry(notice).ReloadAsync(ct);
        var now = clock.UtcNow;
        if (notice.State == CommunicationState.Queued && kind == "delivery_sent")
        {
            notice.State = CommunicationState.Sending;
        }

        db.CommunicationEvents.Add(new CommunicationEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = notice.TenantId,
            CommunicationId = notice.Id,
            Revision = delivery.Revision,
            Kind = kind,
            Note = $"delivery {delivery.Id}",
            At = now,
        });
        if (customer is not null && notice.CampaignId is { } campaignId)
        {
            await RegisterAsync(campaignId, notice, delivery, customer, now, ct);
        }

        await db.SaveChangesAsync(ct);
        await notices.FinishAsync(notice, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>One entry per installation of the customer that is in the campaign's scope: what was told, never a sign of an update.</summary>
    private async Task RegisterAsync(Guid campaignId, Domain.Communications.CustomerCommunication notice, CommunicationDelivery delivery, RecipientCustomer customer,
        DateTimeOffset now, CancellationToken ct)
    {
        var concerned = customer.Installations.Where(Notices.Concerns).Select(i => i.InstallationId).ToList();
        var inScope = await db.CampaignInstallations.AsNoTracking()
            .Where(i => i.CampaignId == campaignId && i.Status == CampaignInstallationStatus.Included && concerned.Contains(i.InstallationId))
            .Select(i => i.InstallationId).ToListAsync(ct);
        var about = notice.KnownIssueId is null ? "Security notice" : "Customer notice";
        var outcome = delivery.Status switch
        {
            CommunicationDeliveryStatus.Sent => $"{about} revision {delivery.Revision} accepted by the mail server for a {delivery.Language} contact. Not a confirmation of reading or of an update.",
            CommunicationDeliveryStatus.Unknown => $"{about} revision {delivery.Revision}: not known whether the email left.",
            _ => $"{about} revision {delivery.Revision} not delivered ({delivery.LastError}).",
        };
        foreach (var installation in inScope)
        {
            db.CampaignCommunications.Add(new CampaignCommunication
            {
                Id = Guid.CreateVersion7(),
                TenantId = notice.TenantId,
                CampaignId = campaignId,
                InstallationId = installation,
                Channel = CommunicationChannel.Email,
                RecipientRef = $"contact:{delivery.ContactId}",
                OccurredAt = now,
                Outcome = outcome,
                RecordedAt = now,
                RecordedBy = notice.SentBy,
            });
        }
    }
}
