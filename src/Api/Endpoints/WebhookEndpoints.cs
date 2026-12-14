// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Outgoing webhooks (PSCP-086, docs/55): optional, switched on by the organisation's administrator, sent from this
/// server to hosts the installation's operator allows. A webhook URL is often a credential (Slack, Teams), so the whole
/// area is administrator only, reading included.
/// </summary>
internal static class WebhookEndpoints
{
    private static readonly Role[] Administrators = [Role.Administrator];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record WebhookBody(string? Name, string? Url, string? Format, string? Language, string[]? Topics, bool? Enabled);

    public sealed record DeliveryDto(Guid Id, string EventType, string Status, int Attempts, DateTimeOffset CreatedAt, DateTimeOffset? LastAttemptAt,
        int? LastStatusCode, string? LastError, DateTimeOffset? DeliveredAt);

    public sealed record WebhookDto(Guid Id, string Name, string UrlHint, string Host, string Format, string Language, IReadOnlyList<string> Topics,
        bool Enabled, bool HostAllowed, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset SecretRotatedAt, DeliveryDto? LastDelivery);

    public sealed record WebhookListDto(IReadOnlyList<WebhookDto> Items, IReadOnlyList<string> AllowedHosts, bool AllowHttp, bool LinksConfigured,
        int MaxEndpoints);

    /// <summary>The signing secret, shown in this answer only.</summary>
    public sealed record WebhookSecretDto(WebhookDto Webhook, string Secret);

    public sealed record DeliveryListDto(IReadOnlyList<DeliveryDto> Items);

    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/webhooks", async (WebhookService service, WebhookOptions options, CancellationToken ct) =>
                TypedResults.Ok(new WebhookListDto([.. (await service.ListAsync(ct)).Select(ToDto)], options.AllowList, options.AllowHttp,
                    options.Link("/") is not null, options.MaxEndpoints)))
            .WithName("ListWebhooks").WithTags("Notifications").RequireTenant(Administrators);

        app.MapPost("/api/v1/webhooks", async (WebhookBody body, MemberContext member, WebhookService service, CancellationToken ct) =>
            {
                var result = await service.CreateAsync(Input(body), member.UserId, ct);
                return result.Outcome == WebhookOutcome.Ok
                    ? TypedResults.Created($"/api/v1/webhooks/{result.Value!.View.Endpoint.Id}", new WebhookSecretDto(ToDto(result.Value.View), result.Value.Secret))
                    : Answer(result, _ => (object)null!);
            })
            .WithName("CreateWebhook").WithTags("Notifications").RequireTenant(Administrators);

        app.MapPatch("/api/v1/webhooks/{webhookId:guid}", async (Guid webhookId, WebhookBody body, MemberContext member, WebhookService service,
                CancellationToken ct) => Answer(await service.UpdateAsync(webhookId, Input(body), member.UserId, ct), ToDto))
            .WithName("UpdateWebhook").WithTags("Notifications").RequireTenant(Administrators);

        app.MapDelete("/api/v1/webhooks/{webhookId:guid}", async (Guid webhookId, WebhookService service, CancellationToken ct) =>
                await service.RemoveAsync(webhookId, ct) ? TypedResults.NoContent() : Problems.NotFound())
            .WithName("RemoveWebhook").WithTags("Notifications").RequireTenant(Administrators);

        app.MapPost("/api/v1/webhooks/{webhookId:guid}/secret", async (Guid webhookId, MemberContext member, WebhookService service, CancellationToken ct) =>
                Answer(await service.RotateSecretAsync(webhookId, member.UserId, ct), v => new WebhookSecretDto(ToDto(v.View), v.Secret)))
            .WithName("RotateWebhookSecret").WithTags("Notifications").RequireTenant(Administrators);

        app.MapPost("/api/v1/webhooks/{webhookId:guid}/test", async (Guid webhookId, WebhookService service, CancellationToken ct) =>
            {
                var result = await service.TestAsync(webhookId, ct);
                return result.Outcome == WebhookOutcome.Ok
                    ? TypedResults.Accepted($"/api/v1/webhooks/{webhookId}/deliveries", ToDto(result.Value!))
                    : Answer(result, _ => (object)null!);
            })
            .WithName("TestWebhook").WithTags("Notifications").RequireTenant(Administrators);

        app.MapGet("/api/v1/webhooks/{webhookId:guid}/deliveries", async (Guid webhookId, WebhookService service, CancellationToken ct) =>
                await service.DeliveriesAsync(webhookId, ct) is { } items ? TypedResults.Ok(new DeliveryListDto([.. items.Select(ToDto)])) : Problems.NotFound())
            .WithName("ListWebhookDeliveries").WithTags("Notifications").RequireTenant(Administrators);

        app.MapPost("/api/v1/webhooks/{webhookId:guid}/deliveries/{deliveryId:guid}/retry", async (Guid webhookId, Guid deliveryId, WebhookService service,
                CancellationToken ct) =>
            {
                var result = await service.RetryAsync(webhookId, deliveryId, ct);
                return result.Outcome == WebhookOutcome.Ok
                    ? TypedResults.Accepted($"/api/v1/webhooks/{webhookId}/deliveries", ToDto(result.Value!))
                    : Answer(result, _ => (object)null!);
            })
            .WithName("RetryWebhookDelivery").WithTags("Notifications").RequireTenant(Administrators);

        return app;
    }

    private static WebhookInput Input(WebhookBody body) => new(body.Name, body.Url, body.Format, body.Language, body.Topics, body.Enabled);

    private static IResult Answer<T, TDto>(WebhookResult<T> result, Func<T, TDto> map) => result.Outcome switch
    {
        WebhookOutcome.Ok => TypedResults.Ok(map(result.Value!)),
        WebhookOutcome.NotFound => Problems.NotFound(),
        WebhookOutcome.Invalid => TypedResults.ValidationProblem(new Dictionary<string, string[]> { [result.Field ?? "body"] = [result.Detail ?? "Invalid."] }),
        _ => Problems.Conflict(result.Detail ?? "Conflict."),
    };

    private static WebhookDto ToDto(WebhookView v)
    {
        var e = v.Endpoint;
        return new WebhookDto(e.Id, e.Name, e.UrlHint, e.Host, WebhookWire.Format(e.Format), e.Language, e.Topics, e.Enabled, v.HostAllowed, e.CreatedAt,
            e.UpdatedAt, e.SecretRotatedAt, v.LastDelivery is { } d ? ToDto(d) : null);
    }

    private static DeliveryDto ToDto(WebhookDelivery d) => new(d.Id, d.EventType, SnakeEnumPublic.ToWire(d.Status), d.Attempts, d.CreatedAt, d.LastAttemptAt,
        d.LastStatusCode, d.LastError, d.DeliveredAt);
}
