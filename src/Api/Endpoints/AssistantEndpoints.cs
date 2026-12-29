// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Assistant;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>Bounds how many questions one key asks in this process: an assistant can go round in circles, and every answer is worked out anew.</summary>
internal sealed class AssistantLimiter : IDisposable
{
    public const int PerMinute = 60;

    private readonly PartitionedRateLimiter<Guid> _questions = PartitionedRateLimiter.Create<Guid, Guid>(key =>
        RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = PerMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    public bool Admits(Guid tokenId)
    {
        using var lease = _questions.AttemptAcquire(tokenId);
        return lease.IsAcquired;
    }

    public void Dispose() => _questions.Dispose();
}

/// <summary>
/// An AI assistant the company already uses reads Aftory's answers (PSCP-168, docs/111, ADR-045). Off until an Administrator
/// turns it on, reached only with a member's own key for it, inside that member's organisation, roles and products.
/// </summary>
internal static class AssistantEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AssistantAccessBody(string? Mode, int? Revision);

    public sealed record AssistantQuestionDto(string Name, string Title);

    /// <summary>Address: where an assistant connects. AddressConfirmed: the operator set it; otherwise it is the one this page was opened with.</summary>
    public sealed record AssistantAccessDto(string Mode, int Revision, DateTimeOffset? UpdatedAt, string Address, bool AddressConfirmed, IReadOnlyList<AssistantQuestionDto> Questions);

    public const string Path = "/api/v1/mcp";

    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/assistant-access", async (HttpContext http, AssistantAccessService access, WebhookOptions links, CancellationToken ct) =>
                TypedResults.Ok(ToDto(await access.GetAsync(ct), http, links)))
            .WithName("GetAssistantAccess").WithTags("Assistant").RequireTenant(Roles.All).WithinProducts().WithMetadata(new SessionRequiredMetadata());

        app.MapPut("/api/v1/assistant-access", async (AssistantAccessBody body, HttpContext http, MemberContext member, AssistantAccessService access, WebhookOptions links,
                CancellationToken ct) =>
            {
                var modes = Enum.GetValues<AssistantMode>().ToDictionary(m => SnakeEnumPublic.ToWire(m));
                if (body.Mode is null || !modes.TryGetValue(body.Mode, out var mode))
                {
                    return Problems.Validation("mode", $"One of {string.Join(", ", modes.Keys)}.");
                }

                if (body.Revision is not >= 0)
                {
                    return Problems.Validation("revision", "The revision you changed.");
                }

                return await access.SetAsync(member.TenantId, mode, body.Revision.Value, member.UserId, ct) is { } saved
                    ? TypedResults.Ok(ToDto(saved, http, links))
                    : Problems.Conflict("changed", "Somebody else changed this in the meantime.");
            })
            .WithName("SetAssistantAccess").WithTags("Assistant").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/mcp", async (HttpContext http, MemberContext member, AssistantAccessService access, AssistantTools tools, AssistantLimiter limiter,
                WebhookOptions links, CancellationToken ct) =>
            {
                if (http.User.ApiToken() is not { Scope: ApiTokenRules.AssistantScope } token)
                {
                    return Problems.Forbidden("Only a key for an AI assistant reaches this address.");
                }

                // A web page that got hold of a key must not use it from a visitor's browser (DNS rebinding included).
                if (http.Request.Headers.Origin.ToString() is { Length: > 0 } origin
                    && !(Uri.TryCreate(origin, UriKind.Absolute, out var from) && string.Equals(from.Authority, Authority(http, links), StringComparison.OrdinalIgnoreCase)))
                {
                    return Problems.Forbidden("Requests from web pages are not answered.");
                }

                if (await access.GetAsync(ct) is not { Mode: not AssistantMode.Off } allowed)
                {
                    return Problems.Forbidden("An administrator has not turned on access for AI assistants in this organisation.");
                }

                if (await ReadAsync(http, ct) is not { } body)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Too large", detail: $"At most {McpServer.MaxBody} bytes.");
                }

                var names = new AssistantNames(allowed.Mode, allowed.NameKey);
                var reply = await McpServer.HandleAsync(body, http.Request.Headers, AssistantTools.Instructions(names.Hidden), async (name, arguments) =>
                    limiter.Admits(token.TokenId)
                        ? await tools.AskAsync(name, arguments, names, path => At(http, links, path), member.TenantId, token.TokenId, ct)
                        : new AssistantAnswer(null, $"Too many questions: at most {AssistantLimiter.PerMinute} a minute. Wait a moment and ask only what is needed."));
                return reply.Body is null ? TypedResults.StatusCode(reply.Status) : TypedResults.Text(reply.Body.ToJsonString(), "application/json", statusCode: reply.Status);
            })
            .WithName("AskAsAssistant").WithTags("Assistant").RequireTenant(Roles.All).WithinProducts().WithMetadata(new AssistantRouteMetadata());

        return app;
    }

    private static async Task<ReadOnlyMemory<byte>?> ReadAsync(HttpContext http, CancellationToken ct)
    {
        if (http.Request.ContentLength > McpServer.MaxBody)
        {
            return null;
        }

        var buffer = new byte[McpServer.MaxBody + 1];
        var read = await http.Request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        return read > McpServer.MaxBody ? null : buffer.AsMemory(0, read);
    }

    /// <summary>The address people open, set by the operator; without it the one this request came to.</summary>
    private static string At(HttpContext http, WebhookOptions links, string path) => links.Link(path) ?? $"{http.Request.Scheme}://{http.Request.Host}{path}";

    private static string Authority(HttpContext http, WebhookOptions links) => new Uri(At(http, links, "/")).Authority;

    private static AssistantAccessDto ToDto(AssistantAccess? a, HttpContext http, WebhookOptions links) =>
        new(SnakeEnumPublic.ToWire(a?.Mode ?? AssistantMode.Off), a?.Revision ?? 0, a?.UpdatedAt, At(http, links, Path), links.Link("/") is not null,
            [.. AssistantTools.All.Select(t => new AssistantQuestionDto(t.Name, t.Title))]);
}
