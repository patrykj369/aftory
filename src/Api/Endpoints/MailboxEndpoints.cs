// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Infrastructure.Notifications;

namespace Aftory.Api.Endpoints;

/// <summary>The mailbox an organisation sends its messages from (PSCP-158, docs/106). It holds a password, so administrators only.</summary>
internal static class MailboxEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record MailboxBody(string? Host, int? Port, bool? StartTls, string? UserName, string? Password, string? FromAddress, string? FromName, string? ReplyTo,
        string? TestTo, string? Language);

    public sealed record MailboxDto(string Host, int Port, bool StartTls, string? UserName, bool PasswordSet, string FromAddress, string? FromName, string? ReplyTo, DateTimeOffset UpdatedAt);

    /// <summary>InstallationSender: the address of the operator's mail server, used without a mailbox. LinksReady: the installation knows its own address.</summary>
    public sealed record MailSettingsDto(MailboxDto? Mailbox, string? InstallationSender, bool LinksReady);

    public static IEndpointRouteBuilder MapMailboxEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/tenant/mailbox", async (OrganisationMail mail, WebhookOptions links, CancellationToken ct) =>
                TypedResults.Ok(ToDto(await mail.SettingsAsync(ct), mail, links)))
            .WithName("GetMailbox").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapPut("/api/v1/tenant/mailbox", async (MailboxBody body, MemberContext member, OrganisationMail mail, WebhookOptions links, CancellationToken ct) =>
            {
                var saved = await mail.SaveAsync(new MailboxInput(body.Host, body.Port, body.StartTls, body.UserName, body.Password, body.FromAddress, body.FromName, body.ReplyTo),
                    body.TestTo, body.Language, member.UserId, ct);
                return saved switch
                {
                    { Mailbox: { } mailbox } => TypedResults.Ok(ToDto(mailbox, mail, links)),
                    { Field: { } field } => Problems.Validation(field, saved.Detail!),
                    _ => TypedResults.Problem(statusCode: 502, title: "Mail server refused the test message", detail: saved.Detail,
                        extensions: new Dictionary<string, object?> { ["code"] = saved.Code }),
                };
            })
            .WithName("SetMailbox").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapDelete("/api/v1/tenant/mailbox", async (OrganisationMail mail, CancellationToken ct) =>
                await mail.RemoveAsync(ct) ? Results.NoContent() : Problems.NotFound())
            .WithName("RemoveMailbox").WithTags("Identity").RequireTenant(Role.Administrator);

        return app;
    }

    private static MailSettingsDto ToDto(OrganisationMailbox? m, OrganisationMail mail, WebhookOptions links) =>
        new(m is null ? null : new(m.Host, m.Port, m.StartTls, m.UserName, m.PasswordProtected is not null, m.FromAddress, m.FromName, m.ReplyTo, m.UpdatedAt),
            mail.Installation?.From, links.Link("/") is not null);
}
