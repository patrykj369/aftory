// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Notifications;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Notifications;

/// <summary>Installation settings for outgoing webhooks (section <c>Webhooks</c>, docs/55 §4). Set by the operator, not the organisation.</summary>
public sealed class WebhookOptions
{
    /// <summary>Hosts a webhook may point to, separated by commas or spaces: <c>hooks.slack.com, *.webhook.office.com, alerts.lan:8443</c>. Empty: none.</summary>
    public string AllowedHosts { get; init; } = "";

    /// <summary>Allows plain http URLs (an internal receiver without TLS). Off by default.</summary>
    public bool AllowHttp { get; init; }

    /// <summary>The address people open Aftory at (https://aftory.example.com); messages link there. Without it messages carry a path only.</summary>
    public string PublicUrl { get; init; } = "";

    public int TimeoutSeconds { get; init; } = 10;

    /// <summary>Attempts per delivery before it is marked failed; the job runner's backoff (10 s doubling, at most 15 min) spaces them.</summary>
    public int MaxAttempts { get; init; } = 8;

    public int MaxEndpoints { get; init; } = 10;

    /// <summary>How often the worker looks for alerts and expiring results to announce.</summary>
    public double SweepMinutes { get; init; } = 10;

    /// <summary>A CRA deadline closer than this is announced once as a reminder.</summary>
    public int CraWarningHours { get; init; } = 6;

    /// <summary>Delivered, failed and skipped deliveries older than this are removed by the sweep.</summary>
    public int DeliveryRetentionDays { get; init; } = 90;

    public IReadOnlyList<string> AllowList => WebhookUrls.ParseAllowList(AllowedHosts);

    public string? Link(string path) =>
        Uri.TryCreate(PublicUrl.Trim(), UriKind.Absolute, out var root) && root.Scheme is "https" or "http"
            ? root.GetLeftPart(UriPartial.Authority) + root.AbsolutePath.TrimEnd('/') + path
            : null;
}

/// <summary>The HTTP stack for webhooks; a singleton so tests can put a recording receiver behind it.</summary>
public sealed class WebhookTransport : IDisposable
{
    public WebhookTransport() : this(new SocketsHttpHandler
    {
        // A redirect could lead anywhere; the allow-list is about the URL actually requested.
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
    }

    public WebhookTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

public enum WebhookOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
}

public sealed record WebhookResult<T>(WebhookOutcome Outcome, T? Value, string? Field = null, string? Detail = null);

public sealed record WebhookInput(string? Name, string? Url, string? Format, string? Language, IReadOnlyList<string>? Topics, bool? Enabled);

public sealed record WebhookView(WebhookEndpoint Endpoint, bool HostAllowed, WebhookDelivery? LastDelivery);

/// <summary>Endpoint, together with the secret shown once (on creation and rotation).</summary>
public sealed record WebhookWithSecret(WebhookView View, string Secret);

/// <summary>
/// The organisation's webhook endpoints (PSCP-086, docs/55): administrator only. URL and secret are stored encrypted with
/// the platform's data-protection keys; the secret is shown once.
/// </summary>
public sealed class WebhookService(AftoryDbContext db, WebhookOptions options, IDataProtectionProvider protection, WebhookNotifier notifier,
    JobScheduler jobs, AuditLog audit, IClock clock)
{
    internal const string UrlPurpose = "Aftory.Webhooks.Url.v1";
    internal const string SecretPurpose = "Aftory.Webhooks.Secret.v1";

    private Guid Tenant => db.CurrentTenantId;

    public async Task<List<WebhookView>> ListAsync(CancellationToken ct)
    {
        var endpoints = await db.WebhookEndpoints.AsNoTracking().OrderBy(e => e.Name).ToListAsync(ct);
        return await ViewsAsync(endpoints, ct);
    }

    public async Task<WebhookView?> FindAsync(Guid id, CancellationToken ct) =>
        await db.WebhookEndpoints.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) is { } e ? (await ViewsAsync([e], ct)).Single() : null;

    public async Task<WebhookResult<WebhookWithSecret>> CreateAsync(WebhookInput input, Guid? actor, CancellationToken ct)
    {
        if (await db.WebhookEndpoints.CountAsync(ct) >= options.MaxEndpoints)
        {
            return new(WebhookOutcome.Conflict, null, Detail: $"At most {options.MaxEndpoints} webhooks per organisation.");
        }

        var name = input.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100)
        {
            return new(WebhookOutcome.Invalid, null, "name", "A name of 1 to 100 characters.");
        }

        if (Check(input.Url, required: true) is { } urlError)
        {
            return urlError;
        }

        var format = WebhookWire.ParseFormat(input.Format ?? "generic");
        if (format is null)
        {
            return new(WebhookOutcome.Invalid, null, "format", "generic, slack or teams.");
        }

        var language = input.Language ?? "en";
        if (!WebhookWire.Languages.Contains(language))
        {
            return new(WebhookOutcome.Invalid, null, "language", "en or pl.");
        }

        if (Topics(input.Topics) is not { } topics)
        {
            return new(WebhookOutcome.Invalid, null, "topics", "One or more of: alerts, evidence_expiring, reports, known_issues.");
        }

        if (await db.WebhookEndpoints.AnyAsync(e => e.Name == name, ct))
        {
            return new(WebhookOutcome.Conflict, null, Detail: "A webhook with this name exists.");
        }

        var (target, _) = WebhookUrls.Parse(input.Url, options.AllowHttp);
        var now = clock.UtcNow;
        var secret = WebhookSignature.NewSecret();
        var endpoint = new WebhookEndpoint
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Name = name,
            UrlProtected = protection.CreateProtector(UrlPurpose).Protect(target!.Url.AbsoluteUri),
            UrlHint = target.Hint,
            Host = target.Host,
            Port = target.Port,
            Format = format.Value,
            Language = language,
            Topics = topics,
            SecretProtected = protection.CreateProtector(SecretPurpose).Protect(secret),
            Enabled = input.Enabled ?? true,
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
            UpdatedBy = actor,
            SecretRotatedAt = now,
        };
        db.WebhookEndpoints.Add(endpoint);
        audit.Add("webhook.created", Tenant, objectType: "webhook", objectId: endpoint.Id.ToString(),
            details: new { endpoint.Name, url = endpoint.UrlHint, format = WebhookWire.Format(endpoint.Format), endpoint.Language, topics, endpoint.Enabled });
        await db.SaveChangesAsync(ct);
        return new(WebhookOutcome.Ok, new WebhookWithSecret((await ViewsAsync([endpoint], ct)).Single(), secret));
    }

    public async Task<WebhookResult<WebhookView>> UpdateAsync(Guid id, WebhookInput input, Guid? actor, CancellationToken ct)
    {
        if (await db.WebhookEndpoints.SingleOrDefaultAsync(e => e.Id == id, ct) is not { } endpoint)
        {
            return new(WebhookOutcome.NotFound, null);
        }

        if (input.Name is not null)
        {
            var name = input.Name.Trim();
            if (name.Length is 0 or > 100)
            {
                return new(WebhookOutcome.Invalid, null, "name", "A name of 1 to 100 characters.");
            }

            if (name != endpoint.Name && await db.WebhookEndpoints.AnyAsync(e => e.Name == name, ct))
            {
                return new(WebhookOutcome.Conflict, null, Detail: "A webhook with this name exists.");
            }

            endpoint.Name = name;
        }

        if (input.Url is not null)
        {
            if (Check(input.Url, required: true) is { } urlError)
            {
                return new(urlError.Outcome, null, urlError.Field, urlError.Detail);
            }

            var (target, _) = WebhookUrls.Parse(input.Url, options.AllowHttp);
            endpoint.UrlProtected = protection.CreateProtector(UrlPurpose).Protect(target!.Url.AbsoluteUri);
            endpoint.UrlHint = target.Hint;
            endpoint.Host = target.Host;
            endpoint.Port = target.Port;
        }

        if (input.Format is not null)
        {
            if (WebhookWire.ParseFormat(input.Format) is not { } format)
            {
                return new(WebhookOutcome.Invalid, null, "format", "generic, slack or teams.");
            }

            endpoint.Format = format;
        }

        if (input.Language is not null)
        {
            if (!WebhookWire.Languages.Contains(input.Language))
            {
                return new(WebhookOutcome.Invalid, null, "language", "en or pl.");
            }

            endpoint.Language = input.Language;
        }

        if (input.Topics is not null)
        {
            if (Topics(input.Topics) is not { } topics)
            {
                return new(WebhookOutcome.Invalid, null, "topics", "One or more of: alerts, evidence_expiring, reports, known_issues.");
            }

            endpoint.Topics = topics;
        }

        if (input.Enabled is { } enabled)
        {
            endpoint.Enabled = enabled;
        }

        endpoint.UpdatedAt = clock.UtcNow;
        endpoint.UpdatedBy = actor;
        audit.Add("webhook.changed", Tenant, objectType: "webhook", objectId: endpoint.Id.ToString(),
            details: new
            {
                endpoint.Name,
                url = endpoint.UrlHint,
                urlChanged = input.Url is not null,
                format = WebhookWire.Format(endpoint.Format),
                endpoint.Language,
                topics = endpoint.Topics,
                endpoint.Enabled,
            });
        await db.SaveChangesAsync(ct);
        return new(WebhookOutcome.Ok, (await ViewsAsync([endpoint], ct)).Single());
    }

    public async Task<WebhookResult<WebhookWithSecret>> RotateSecretAsync(Guid id, Guid? actor, CancellationToken ct)
    {
        if (await db.WebhookEndpoints.SingleOrDefaultAsync(e => e.Id == id, ct) is not { } endpoint)
        {
            return new(WebhookOutcome.NotFound, null);
        }

        var secret = WebhookSignature.NewSecret();
        var now = clock.UtcNow;
        endpoint.SecretProtected = protection.CreateProtector(SecretPurpose).Protect(secret);
        endpoint.SecretRotatedAt = now;
        endpoint.UpdatedAt = now;
        endpoint.UpdatedBy = actor;
        audit.Add("webhook.secret_rotated", Tenant, objectType: "webhook", objectId: endpoint.Id.ToString(), details: new { endpoint.Name });
        await db.SaveChangesAsync(ct);
        return new(WebhookOutcome.Ok, new WebhookWithSecret((await ViewsAsync([endpoint], ct)).Single(), secret));
    }

    public async Task<bool> RemoveAsync(Guid id, CancellationToken ct)
    {
        if (await db.WebhookEndpoints.SingleOrDefaultAsync(e => e.Id == id, ct) is not { } endpoint)
        {
            return false;
        }

        db.WebhookEndpoints.Remove(endpoint);
        audit.Add("webhook.removed", Tenant, objectType: "webhook", objectId: endpoint.Id.ToString(), details: new { endpoint.Name, url = endpoint.UrlHint });
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Queues a test message to one endpoint, also when it is switched off or subscribes to nothing.</summary>
    public async Task<WebhookResult<WebhookDelivery>> TestAsync(Guid id, CancellationToken ct)
    {
        if (await db.WebhookEndpoints.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) is not { } endpoint)
        {
            return new(WebhookOutcome.NotFound, null);
        }

        if (!WebhookUrls.IsAllowed(endpoint.Host, endpoint.Port, Scheme(endpoint), options.AllowList))
        {
            return new(WebhookOutcome.Conflict, null, Detail: "The host is no longer on this installation's list (Webhooks:AllowedHosts).");
        }

        var delivery = await notifier.QueueToAsync(endpoint, new WebhookEvent("webhook.test", clock.UtcNow, new Dictionary<string, object?>(), "/administration/notifications"), ct);
        audit.Add("webhook.test_queued", Tenant, objectType: "webhook", objectId: endpoint.Id.ToString(), details: new { deliveryId = delivery.Id });
        await db.SaveChangesAsync(ct);
        return new(WebhookOutcome.Ok, delivery);
    }

    public async Task<List<WebhookDelivery>?> DeliveriesAsync(Guid id, CancellationToken ct) =>
        await db.WebhookEndpoints.AnyAsync(e => e.Id == id, ct)
            ? await db.WebhookDeliveries.AsNoTracking().Where(d => d.EndpointId == id).OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
                .Take(50).ToListAsync(ct)
            : null;

    /// <summary>Sends a failed delivery again, with a fresh attempt budget; the receiver sees the same delivery id.</summary>
    public async Task<WebhookResult<WebhookDelivery>> RetryAsync(Guid id, Guid deliveryId, CancellationToken ct)
    {
        if (await db.WebhookDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId && d.EndpointId == id, ct) is not { } delivery)
        {
            return new(WebhookOutcome.NotFound, null);
        }

        if (delivery.Status is not (WebhookDeliveryStatus.Failed or WebhookDeliveryStatus.Skipped))
        {
            return new(WebhookOutcome.Conflict, null, Detail: "Only a failed or skipped delivery can be sent again.");
        }

        // Only one of two clicks at once takes the delivery back to the queue, so the job needs a key of its own: one made of the
        // attempts would name the finished job of a delivery that was skipped before its first attempt.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.WebhookDeliveries.Where(d => d.Id == deliveryId && (d.Status == WebhookDeliveryStatus.Failed || d.Status == WebhookDeliveryStatus.Skipped))
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.Status, WebhookDeliveryStatus.Queued), ct) == 0)
        {
            return new(WebhookOutcome.Conflict, null, Detail: "Only a failed or skipped delivery can be sent again.");
        }

        await jobs.EnqueueAsync(Tenant, WebhookDeliveryHandler.JobType, new { deliveryId = delivery.Id }, $"webhook:{delivery.Id:N}:again:{Guid.NewGuid():N}",
            options.MaxAttempts, ct);
        audit.Add("webhook.delivery_retried", Tenant, objectType: "webhook", objectId: id.ToString(), details: new { deliveryId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await db.Entry(delivery).ReloadAsync(ct);
        return new(WebhookOutcome.Ok, delivery);
    }

    internal static string Scheme(WebhookEndpoint e) => e.UrlHint.StartsWith("http://", StringComparison.Ordinal) ? "http" : "https";

    private WebhookResult<WebhookWithSecret>? Check(string? url, bool required)
    {
        if (!required && url is null)
        {
            return null;
        }

        var (target, error) = WebhookUrls.Parse(url, options.AllowHttp);
        if (target is null)
        {
            return new(WebhookOutcome.Invalid, null, "url", error);
        }

        return WebhookUrls.IsAllowed(target.Host, target.Port, target.Url.Scheme, options.AllowList)
            ? null
            : new(WebhookOutcome.Invalid, null, "url",
                "This host is not on the list this Aftory installation may send to (Webhooks:AllowedHosts, set by the operator).");
    }

    private static string[]? Topics(IReadOnlyList<string>? values)
    {
        if (values is null)
        {
            return null;
        }

        var parsed = values.Select(WebhookWire.ParseTopic).ToList();
        return parsed.Any(t => t is null) ? null : [.. parsed.Select(t => WebhookWire.Topic(t!.Value)).Distinct().Order(StringComparer.Ordinal)];
    }

    private async Task<List<WebhookView>> ViewsAsync(List<WebhookEndpoint> endpoints, CancellationToken ct)
    {
        var ids = endpoints.Select(e => e.Id).ToList();
        var last = (await db.WebhookDeliveries.AsNoTracking().Where(d => ids.Contains(d.EndpointId))
                .GroupBy(d => d.EndpointId)
                .Select(g => g.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).First())
                .ToListAsync(ct))
            .ToDictionary(d => d.EndpointId);
        var allow = options.AllowList;
        return [.. endpoints.Select(e => new WebhookView(e, WebhookUrls.IsAllowed(e.Host, e.Port, Scheme(e), allow), last.GetValueOrDefault(e.Id)))];
    }
}

/// <summary>
/// Puts events on the delivery queue: one delivery row and one job per enabled endpoint that subscribes to the topic,
/// in the caller's unit of work, so a report that is not saved announces nothing (docs/55 §2).
/// </summary>
public sealed class WebhookNotifier(AftoryDbContext db, JobScheduler jobs, WebhookOptions options, IClock clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public async Task<int> QueueAsync(WebhookTopic topic, WebhookEvent evt, CancellationToken ct)
    {
        var wire = WebhookWire.Topic(topic);
        var endpoints = await db.WebhookEndpoints.AsNoTracking().Where(e => e.Enabled && e.Topics.Contains(wire)).ToListAsync(ct);
        foreach (var endpoint in endpoints)
        {
            await QueueToAsync(endpoint, evt, ct);
        }

        return endpoints.Count;
    }

    internal async Task<WebhookDelivery> QueueToAsync(WebhookEndpoint endpoint, WebhookEvent evt, CancellationToken ct)
    {
        var delivery = new WebhookDelivery
        {
            Id = Guid.CreateVersion7(),
            TenantId = endpoint.TenantId,
            EndpointId = endpoint.Id,
            EventType = evt.Type,
            Payload = JsonSerializer.Serialize(new { type = evt.Type, occurredAt = evt.OccurredAt, data = evt.Data, linkPath = evt.LinkPath }, Json),
            CreatedAt = clock.UtcNow,
        };
        db.WebhookDeliveries.Add(delivery);
        await jobs.EnqueueAsync(endpoint.TenantId, WebhookDeliveryHandler.JobType, new { deliveryId = delivery.Id }, $"webhook:{delivery.Id:N}:0",
            options.MaxAttempts, ct);
        return delivery;
    }
}

/// <summary>
/// Renders the body for the endpoint's format. Every format carries the same signature headers; Slack and Teams ignore
/// them, a receiver of the generic format checks them (docs/55 §3).
/// </summary>
public static class WebhookBodies
{
    public static string Render(WebhookDelivery delivery, WebhookEndpoint endpoint, string? organisation, WebhookOptions options)
    {
        var stored = JsonNode.Parse(delivery.Payload)!.AsObject();
        var type = stored["type"]!.GetValue<string>();
        var occurredAt = stored["occurredAt"]!.GetValue<DateTimeOffset>();
        var data = stored["data"]?.AsObject() ?? [];
        var linkPath = stored["linkPath"]?.GetValue<string>() ?? "/";
        var link = options.Link(linkPath);
        var evt = new WebhookEvent(type, occurredAt, data.ToDictionary(p => p.Key, p => Value(p.Value)), linkPath);
        var title = WebhookTexts.Title(evt, endpoint.Language);
        JsonNode body = endpoint.Format switch
        {
            WebhookFormat.Slack => new JsonObject
            {
                ["text"] = link is null ? $"Aftory: {title}" : $"Aftory: {title} <{link}|{WebhookTexts.OpenLabel(endpoint.Language)}>",
            },
            WebhookFormat.Teams => Teams(title, link, endpoint.Language),
            _ => new JsonObject
            {
                ["id"] = delivery.Id,
                ["type"] = type,
                ["occurredAt"] = occurredAt,
                ["organization"] = organisation,
                ["data"] = data.DeepClone(),
                ["link"] = link,
                ["linkPath"] = linkPath,
                ["text"] = title,
            },
        };
        return body.ToJsonString();
    }

    private static object? Value(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v when v.TryGetValue<DateTimeOffset>(out var d) && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>().Length >= 20 => d,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.GetValue<decimal>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        _ => node.ToJsonString(),
    };

    /// <summary>The message a Teams "When a Teams webhook request is received" workflow posts: an Adaptive Card.</summary>
    private static JsonObject Teams(string title, string? link, string language)
    {
        var card = new JsonObject
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.4",
            ["body"] = new JsonArray(
                new JsonObject { ["type"] = "TextBlock", ["text"] = "Aftory", ["weight"] = "Bolder" },
                new JsonObject { ["type"] = "TextBlock", ["text"] = title, ["wrap"] = true }),
        };
        if (link is not null)
        {
            card["actions"] = new JsonArray(new JsonObject { ["type"] = "Action.OpenUrl", ["title"] = WebhookTexts.OpenLabel(language), ["url"] = link });
        }

        return new JsonObject
        {
            ["type"] = "message",
            ["attachments"] = new JsonArray(new JsonObject { ["contentType"] = "application/vnd.microsoft.card.adaptive", ["content"] = card }),
        };
    }
}

/// <summary>
/// Sends one delivery (job <c>webhook.deliver</c>). Retries ride on the job runner's backoff; a receiver's 4xx (other
/// than 408, 425 and 429), a host taken off the allow-list or the last attempt end the delivery as failed. A switched-off
/// endpoint skips it. Nothing of the response body is kept.
/// </summary>
public sealed partial class WebhookDeliveryHandler(AftoryDbContext db, WebhookTransport transport, WebhookOptions options, IDataProtectionProvider protection,
    IClock clock) : IJobHandler
{
    public const string JobType = "webhook.deliver";

    public string Type => JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var deliveryId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("deliveryId").GetGuid();
        if (await db.WebhookDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId, ct) is not { } delivery
            || delivery.Status is WebhookDeliveryStatus.Delivered or WebhookDeliveryStatus.Failed or WebhookDeliveryStatus.Skipped)
        {
            return;
        }

        var endpoint = await db.WebhookEndpoints.AsNoTracking().SingleOrDefaultAsync(e => e.Id == delivery.EndpointId, ct);
        if (endpoint is null || (!endpoint.Enabled && delivery.EventType != "webhook.test"))
        {
            delivery.Status = WebhookDeliveryStatus.Skipped;
            delivery.LastError = "The webhook is switched off.";
            await db.SaveChangesAsync(ct);
            return;
        }

        if (!WebhookUrls.IsAllowed(endpoint.Host, endpoint.Port, WebhookService.Scheme(endpoint), options.AllowList))
        {
            await FinishAsync(delivery, WebhookDeliveryStatus.Failed, null, "The host is no longer on this installation's list (Webhooks:AllowedHosts).", ct);
            return;
        }

        var organisation = await db.Tenants.AsNoTracking().Where(t => t.Id == endpoint.TenantId).Select(t => t.Slug).SingleOrDefaultAsync(ct);
        var body = WebhookBodies.Render(delivery, endpoint, organisation, options);
        var timestamp = clock.UtcNow.ToUnixTimeSeconds();
        var secret = protection.CreateProtector(WebhookService.SecretPurpose).Unprotect(endpoint.SecretProtected);
        var url = new Uri(protection.CreateProtector(WebhookService.UrlPurpose).Unprotect(endpoint.UrlProtected));

        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.UserAgent.ParseAdd("Aftory-Webhook/1");
        request.Headers.Add("X-Aftory-Event", delivery.EventType);
        request.Headers.Add("X-Aftory-Delivery", delivery.Id.ToString());
        request.Headers.Add("X-Aftory-Timestamp", timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("X-Aftory-Signature", WebhookSignature.Sign(secret, timestamp, body));

        delivery.Attempts++;
        delivery.LastAttemptAt = clock.UtcNow;
        int? status = null;
        string? error;
        bool retry;
        try
        {
            using var client = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                delivery.DeliveredAt = clock.UtcNow;
                await FinishAsync(delivery, WebhookDeliveryStatus.Delivered, status, null, ct);
                return;
            }

            var code = response.StatusCode;
            retry = (int)code >= 500 || code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or (HttpStatusCode)425;
            error = (int)code is >= 300 and < 400 ? $"HTTP {status}: redirects are not followed." : $"HTTP {status}.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            retry = true;
            error = ex is TaskCanceledException ? $"No answer within {options.TimeoutSeconds} s." : $"Not reachable: {Short(ex.Message)}";
        }

        if (!retry || job.Attempts >= job.MaxAttempts)
        {
            await FinishAsync(delivery, WebhookDeliveryStatus.Failed, status, error, ct);
            return;
        }

        await FinishAsync(delivery, WebhookDeliveryStatus.Retrying, status, error, ct);
        throw new WebhookDeliveryException(error);
    }

    private async Task FinishAsync(WebhookDelivery delivery, WebhookDeliveryStatus status, int? code, string? error, CancellationToken ct)
    {
        delivery.Status = status;
        delivery.LastStatusCode = code;
        delivery.LastError = error;
        await db.SaveChangesAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
    }

    private static string Short(string text) => text.Length <= 200 ? text : text[..200];
}

/// <summary>Makes the job runner retry with backoff; the reason is already on the delivery.</summary>
public sealed class WebhookDeliveryException(string message) : Exception(message);
