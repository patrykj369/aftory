// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Ai;
using Aftory.Domain.Alerts;
using Aftory.Domain.Communications;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Ai;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Security notices to customers (PSCP-092, docs/70) and customers' security contacts. Every member reads; Administrator,
/// Security Manager and Operator keep contacts and edit drafts; Administrator and Security Manager approve, reject and
/// cancel; sending and retrying also need the person on the organisation's list of senders, which only the
/// Administrator keeps.
/// </summary>
internal static class NoticeEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];
    private static readonly Role[] Managers = [Role.Administrator, Role.SecurityManager];
    private static readonly Role[] Administrators = [Role.Administrator];

    // ---- contacts ------------------------------------------------------------------------------------------------------

    public sealed record ContactDto(Guid Id, Guid CustomerId, string? ExternalId, string Name, string Role, string Language, string Hint, string? Email,
        string Status, string? StatusNote, bool Current, DateTimeOffset? VerifiedAt, Guid? VerifiedBy, string? VerifiedByName, string? VerificationNote,
        int Revision, DateTimeOffset UpdatedAt);

    public sealed record ContactListDto(IReadOnlyList<ContactDto> Items, int ValidityDays);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ContactBody(string? Name, string? Email, string? Role, string? Language, string? ExternalId, bool? Verified, string? VerificationNote,
        int? Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NoteBody(string? Note);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record StatusBody(string? Status, string? Note);

    // ---- notices -------------------------------------------------------------------------------------------------------

    public sealed record NoticeDto(Guid Id, Guid ProductId, string ProductName, SubjectRef Subject, string? VulnerabilityId, Guid? AdvisoryId, Guid? CampaignId, string State,
        int Revision, string Origin, string? Priority, int? ApprovedRevision, string? ApprovedSha256, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
        int? SentRevision, DateTimeOffset? SendRequestedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    public sealed record NoticeSummaryDto(NoticeDto Notice, string Kind, int Customers, int Contacts, int MissingContacts);

    public sealed record NoticeListDto(IReadOnlyList<NoticeSummaryDto> Items);

    public sealed record RevisionDto(int Number, string Kind, string Sha256, bool TemplateText, Guid? Author, string? AuthorName, DateTimeOffset CreatedAt,
        string? Note);

    public sealed record EventDto(DateTimeOffset At, string Kind, int Revision, Guid? Actor, string? ActorName, string? Note, string? Sha256);

    public sealed record DeliveryDto(Guid Id, int Revision, Guid CustomerId, string CustomerName, Guid ContactId, string ContactName, string ContactHint,
        string Language, string Status, int Attempts, int Round, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, string? LastError);

    public sealed record NoticeDetailDto(NoticeDto Notice, RevisionDto Current, NoticeContent Content, RecipientOverrides Overrides, RecipientList Recipients,
        bool ScopeChanged, bool Outdated, string? ApprovedByName, bool EmailAvailable, bool MaySend, IReadOnlyList<RevisionDto> Revisions, IReadOnlyList<EventDto> Events,
        IReadOnlyList<DeliveryDto> Deliveries, IReadOnlyList<VulnerabilityListEndpoints.LinkedVulnerabilityDto> Linked);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CreateBody(Guid? ProductId, string? VulnerabilityId, Guid? KnownIssueId);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReviseBody(int? Revision, NoticeContent? Content, RecipientOverrides? Overrides, bool? UseTemplate, string? Note, Guid? AiTaskId);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RevisionBody(int? Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ApproveBody(int? Revision, string? Sha256);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RejectBody(int? Revision, string? Note);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RetryBody(bool? ConfirmNotDelivered);

    public sealed record SettingsDto(IReadOnlyList<Guid> SenderIds, bool TwoPersonApproval, bool AutoPropose, string ProposeFrom, int Revision,
        bool EmailAvailable, string? Sender);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SettingsBody(Guid[]? SenderIds, bool? TwoPersonApproval, bool? AutoPropose, string? ProposeFrom, int? Revision);

    public static IEndpointRouteBuilder MapNoticeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/customers/{customerId:guid}/security-contacts", async (Guid customerId, MemberContext member, CustomerContacts contacts,
                CommunicationOptions options, CancellationToken ct) =>
                await contacts.ListAsync(customerId, (member.Roles & (Role.Administrator | Role.SecurityManager | Role.Operator)) != 0, ct) is { } list
                    ? TypedResults.Ok(new ContactListDto([.. list.Select(ToDto)], options.ContactValidityDays))
                    : Problems.NotFound())
            .WithName("ListCustomerSecurityContacts").WithTags("Customer notices").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/customers/{customerId:guid}/security-contacts", async (Guid customerId, ContactBody body, MemberContext member, CustomerContacts contacts,
                CancellationToken ct) =>
            {
                var result = await contacts.SaveAsync(customerId, Input(body), member.UserId, ct);
                if (result.Outcome != NoticeOutcome.Ok)
                {
                    return Answer(result);
                }

                var (view, created) = result.Value;
                return created ? TypedResults.Created($"/api/v1/customer-contacts/{view.Contact.Id}", ToDto(view)) : TypedResults.Ok(ToDto(view));
            })
            .WithName("SaveCustomerSecurityContact").WithTags("Customer notices").RequireTenant(Writers);

        app.MapPut("/api/v1/customer-contacts/{contactId:guid}", async (Guid contactId, ContactBody body, MemberContext member, CustomerContacts contacts,
                CancellationToken ct) =>
            {
                if (body.ExternalId is not null)
                {
                    return Problems.Validation("externalId", "The CRM id of a contact does not change.");
                }

                return Answer(await contacts.UpdateAsync(contactId, Input(body), body.Revision, member.UserId, ct), ToDto);
            })
            .WithName("UpdateCustomerSecurityContact").WithTags("Customer notices").RequireTenant(Writers);

        app.MapPost("/api/v1/customer-contacts/{contactId:guid}/verify", async (Guid contactId, NoteBody body, MemberContext member, CustomerContacts contacts,
                CancellationToken ct) => Answer(await contacts.VerifyAsync(contactId, body.Note, member.UserId, ct), ToDto))
            .WithName("VerifyCustomerSecurityContact").WithTags("Customer notices").RequireTenant(Writers);

        app.MapPost("/api/v1/customer-contacts/{contactId:guid}/status", async (Guid contactId, StatusBody body, MemberContext member, CustomerContacts contacts,
                CancellationToken ct) => Answer(await contacts.SetStatusAsync(contactId, body.Status, body.Note, member.UserId, ct), ToDto))
            .WithName("SetCustomerSecurityContactStatus").WithTags("Customer notices").RequireTenant(Writers);

        app.MapDelete("/api/v1/customer-contacts/{contactId:guid}", async (Guid contactId, MemberContext member, CustomerContacts contacts, CancellationToken ct) =>
                await contacts.RemoveAsync(contactId, member.UserId, ct) ? TypedResults.NoContent() : Problems.NotFound())
            .WithName("RemoveCustomerSecurityContact").WithTags("Customer notices").RequireTenant(Writers);

        app.MapGet("/api/v1/customer-notices", async (string? state, Guid? campaignId, CommunicationService notices, CancellationToken ct) =>
            {
                var states = new List<CommunicationState>();
                foreach (var part in (state ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (Enum.GetValues<CommunicationState>().FirstOrDefault(s => SnakeEnumPublic.ToWire(s) == part) is var parsed && parsed == 0)
                    {
                        return Problems.Validation("state", "Notice states separated by commas, for example in_review,approved.");
                    }

                    states.Add(parsed);
                }

                var items = await notices.ListAsync(states, campaignId, ct);
                return TypedResults.Ok(new NoticeListDto([.. items.Select(s => new NoticeSummaryDto(ToDto(s.Communication, s.ProductName, s.Subject),
                    s.Kind, s.Customers, s.Contacts, s.MissingContacts))]));
            })
            .WithName("ListCustomerNotices").WithTags("Customer notices").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/customer-notices", async (CreateBody body, MemberContext member, CommunicationService notices, CancellationToken ct) =>
            {
                if (body.ProductId is not { } product || (body.KnownIssueId is null && string.IsNullOrWhiteSpace(body.VulnerabilityId)))
                {
                    return Problems.Validation("productId", "A product and a vulnerability are required.");
                }

                if (body is { KnownIssueId: not null, VulnerabilityId: not null })
                {
                    return Problems.Validation("knownIssueId", "A notice has one subject: a vulnerability or a known issue, not both.");
                }

                var result = body.KnownIssueId is { } issue ? await notices.CreateForIssueAsync(product, issue, member.UserId, ct)
                    : await notices.ProposeAsync(product, body.VulnerabilityId!.Trim(), null, null, member.UserId, ct);
                if (result.Outcome != NoticeOutcome.Ok)
                {
                    return Answer(result);
                }

                var detail = await Detail(notices, result.Value.Notice.Id, member.UserId, ct);
                return result.Value.Created ? TypedResults.Created($"/api/v1/customer-notices/{result.Value.Notice.Id}", detail) : TypedResults.Ok(detail);
            })
            .WithName("CreateCustomerNotice").WithTags("Customer notices").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/customer-notices/{noticeId:guid}", async (Guid noticeId, MemberContext member, CommunicationService notices, CancellationToken ct) =>
                await notices.DetailAsync(noticeId, member.UserId, ct) is { } d ? TypedResults.Ok(ToDto(d)) : Problems.NotFound())
            .WithName("GetCustomerNotice").WithTags("Customer notices").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/customer-notices/{noticeId:guid}/preview", async (Guid noticeId, Guid? customerId, string? language, CommunicationService notices,
                CancellationToken ct) => customerId is { } customer
                    ? Answer(await notices.PreviewAsync(noticeId, customer, language ?? "en", ct), t => t)
                    : Problems.Validation("customerId", "Which customer's message to show."))
            .WithName("PreviewCustomerNotice").WithTags("Customer notices").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/customer-notices/{noticeId:guid}", async (Guid noticeId, ReviseBody body, MemberContext member, CommunicationService notices,
                AiGatewayService ai, CancellationToken ct) =>
            {
                // A text started from an AI draft names the draft: it must be the person's own finished draft of this notice (PSCP-096).
                if (body.AiTaskId is { } taskId && (body.Content is null || body.UseTemplate == true
                    || await ai.GetAsync(taskId, member.UserId, member.Roles, ct) is not { Task.State: AiTaskState.Completed, Result: not null, Withheld: null } view
                    || view.Task.Feature != AiFeatureKeys.NoticeDraft
                    || AiRegistration.Refs(view.Task)["noticeId"]?.GetValue<string>() is not { } refId || !Guid.TryParse(refId, out var refGuid) || refGuid != noticeId))
                {
                    return Problems.Validation("aiTaskId", "Not a finished AI draft of this notice that you asked for, or no edited content was sent with it.");
                }

                return await AnswerDetail(await notices.ReviseAsync(noticeId,
                    new ReviseInput(body.Revision, body.Content, body.Overrides, body.UseTemplate ?? false, body.Note, body.AiTaskId), member.UserId, ct), notices, member, ct);
            })
            .WithName("ReviseCustomerNotice").WithTags("Customer notices").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/customer-notices/{noticeId:guid}/submit", async (Guid noticeId, RevisionBody body, MemberContext member, CommunicationService notices,
                CancellationToken ct) => await AnswerDetail(await notices.SubmitAsync(noticeId, body.Revision, member.UserId, ct), notices, member, ct))
            .WithName("SubmitCustomerNotice").WithTags("Customer notices").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/customer-notices/{noticeId:guid}/approve", async (Guid noticeId, ApproveBody body, MemberContext member, CommunicationService notices,
                CancellationToken ct) => await AnswerDetail(await notices.ApproveAsync(noticeId, body.Revision, body.Sha256, member.UserId, ct), notices, member, ct))
            .WithName("ApproveCustomerNotice").WithTags("Customer notices").RequireTenant(Managers).WithinProducts();

        app.MapPost("/api/v1/customer-notices/{noticeId:guid}/reject", async (Guid noticeId, RejectBody body, MemberContext member, CommunicationService notices,
                CancellationToken ct) => await AnswerDetail(await notices.RejectAsync(noticeId, body.Revision, body.Note, member.UserId, ct), notices, member, ct))
            .WithName("RejectCustomerNotice").WithTags("Customer notices").RequireTenant(Managers).WithinProducts();

        app.MapPost("/api/v1/customer-notices/{noticeId:guid}/send", async (Guid noticeId, RevisionBody body, MemberContext member, CommunicationService notices,
                CancellationToken ct) => await AnswerDetail(await notices.SendAsync(noticeId, body.Revision, member.UserId, ct), notices, member, ct, accepted: true))
            .WithName("SendCustomerNotice").WithTags("Customer notices").RequireTenant(Managers).WithinProducts();

        app.MapPost("/api/v1/customer-notices/{noticeId:guid}/cancel", async (Guid noticeId, NoteBody body, MemberContext member, CommunicationService notices,
                CancellationToken ct) => await AnswerDetail(await notices.CancelAsync(noticeId, body.Note, member.UserId, ct), notices, member, ct))
            .WithName("CancelCustomerNotice").WithTags("Customer notices").RequireTenant(Managers).WithinProducts();

        app.MapPost("/api/v1/customer-notices/{noticeId:guid}/deliveries/{deliveryId:guid}/retry", async (Guid noticeId, Guid deliveryId, RetryBody? body,
                MemberContext member, CommunicationService notices, CancellationToken ct) =>
                await AnswerDetail(await notices.RetryAsync(noticeId, deliveryId, body?.ConfirmNotDelivered ?? false, member.UserId, ct), notices, member, ct,
                    accepted: true))
            .WithName("RetryCustomerNoticeDelivery").WithTags("Customer notices").RequireTenant(Managers).WithinProducts();

        app.MapGet("/api/v1/customer-notice-settings", async (CommunicationService notices, NoticeMailer mailer, CancellationToken ct) =>
                TypedResults.Ok(ToDto(await notices.SettingsAsync(ct), await mailer.SenderAsync(ct))))
            .WithName("GetCustomerNoticeSettings").WithTags("Customer notices").RequireTenant(Writers).WithinProducts();

        app.MapPut("/api/v1/customer-notice-settings", async (SettingsBody body, MemberContext member, CommunicationService notices, NoticeMailer mailer,
                CancellationToken ct) =>
            {
                var sender = await mailer.SenderAsync(ct);
                return Answer(await notices.SetSettingsAsync(new SettingsInput(body.SenderIds, body.TwoPersonApproval, body.AutoPropose,
                    body.ProposeFrom, body.Revision), member.UserId, ct), s => ToDto(s, sender));
            })
            .WithName("SetCustomerNoticeSettings").WithTags("Customer notices").RequireTenant(Administrators);

        return app;
    }

    private static ContactInput Input(ContactBody b) => new(b.Name, b.Email, b.Role, b.Language, b.ExternalId, b.Verified, b.VerificationNote);

    private static async Task<NoticeDetailDto> Detail(CommunicationService notices, Guid id, Guid viewer, CancellationToken ct) =>
        ToDto((await notices.DetailAsync(id, viewer, ct))!);

    private static async Task<IResult> AnswerDetail(NoticeResult<CustomerCommunication> result, CommunicationService notices, MemberContext member,
        CancellationToken ct, bool accepted = false)
    {
        if (result.Outcome != NoticeOutcome.Ok)
        {
            return Answer(result);
        }

        var detail = await Detail(notices, result.Value!.Id, member.UserId, ct);
        return accepted ? TypedResults.Accepted($"/api/v1/customer-notices/{result.Value.Id}", detail) : TypedResults.Ok(detail);
    }

    private static IResult Answer<T>(NoticeResult<T> result) => result.Outcome switch
    {
        NoticeOutcome.NotFound => Problems.NotFound(),
        NoticeOutcome.Invalid => Problems.Validation(result.Field ?? "body", result.Detail ?? "Invalid."),
        NoticeOutcome.Forbidden => Problems.Forbidden(result.Detail ?? "Not allowed."),
        _ => Problems.Conflict(result.Detail ?? "Conflict."),
    };

    private static IResult Answer<T, TDto>(NoticeResult<T> result, Func<T, TDto> map) =>
        result.Outcome == NoticeOutcome.Ok ? TypedResults.Ok(map(result.Value!)) : Answer(result);

    private static ContactDto ToDto(ContactView v)
    {
        var c = v.Contact;
        return new ContactDto(c.Id, c.CustomerId, c.ExternalId, c.Name, c.Role, c.Language, c.Hint, v.Address, SnakeEnumPublic.ToWire(c.Status), c.StatusNote,
            v.Current, c.VerifiedAt, c.VerifiedBy, v.VerifiedByName, c.VerificationNote, c.Revision, c.UpdatedAt);
    }

    private static NoticeDto ToDto(CustomerCommunication c, string product, CampaignSubject subject) => new(c.Id, c.ProductId, product, subject.Ref, subject.VulnerabilityId, c.AdvisoryId,
        c.CampaignId, SnakeEnumPublic.ToWire(c.State), c.Revision, c.Origin, c.Priority is { } p ? AlertWire.Priority(p) : null, c.ApprovedRevision,
        c.ApprovedSha256, c.ApprovedBy, c.ApprovedAt, c.SentRevision, c.SendRequestedAt, c.CreatedAt, c.UpdatedAt);

    private static RevisionDto ToDto(RevisionSummary r) => new(r.Number, r.Kind, r.Sha256, r.TemplateText, r.Author, r.AuthorName, r.CreatedAt, r.Note);

    private static NoticeDetailDto ToDto(NoticeDetail d) => new(ToDto(d.Communication, d.ProductName, d.Subject),
        ToDto(d.Revisions.Single(r => r.Number == d.Current.Number)), d.Content, d.Overrides, d.Recipients, d.ScopeChanged, d.Outdated, d.ApprovedByName, d.EmailAvailable,
        d.MaySend, [.. d.Revisions.Select(ToDto)],
        [.. d.Events.Select(e => new EventDto(e.Event.At, e.Event.Kind, e.Event.Revision, e.Event.Actor, e.ActorName, e.Event.Note, e.Event.Sha256))],
        [.. d.Deliveries.Select(x => new DeliveryDto(x.Delivery.Id, x.Delivery.Revision, x.Delivery.CustomerId, x.CustomerName, x.Delivery.ContactId,
            x.ContactName, x.ContactHint, x.Delivery.Language, SnakeEnumPublic.ToWire(x.Delivery.Status), x.Delivery.Attempts, x.Delivery.Round,
            x.Delivery.CreatedAt, x.Delivery.SentAt, x.Delivery.LastError))], VulnerabilityListEndpoints.ToDto(d.Linked));

    private static SettingsDto ToDto(CommunicationSettings s, string? sender) => new(s.SenderIds, s.TwoPersonApproval, s.AutoPropose,
        AlertWire.Priority(s.ProposeFrom), s.Revision, sender is not null, sender);
}
