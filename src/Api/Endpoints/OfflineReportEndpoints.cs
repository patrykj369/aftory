// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>Signed offline reports and the keys that sign them (FR-047, PSCP-062, docs/60).</summary>
internal static class OfflineReportEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record KeyBody(string? Name, string? PublicKey);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RetireBody(int? GraceDays);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RevokeBody(string? Reason);

    public sealed record KeyDto(Guid Id, Guid SourceId, string Name, string Algorithm, string Fingerprint, string PublicKey, string Status,
        DateTimeOffset CreatedAt, DateTimeOffset? RetiredAt, DateTimeOffset? AcceptUntil, DateTimeOffset? RevokedAt, string? RevokeReason,
        DateTimeOffset? LastUsedAt, bool VerifiesNow);

    public sealed record OfflineReportReceiptDto(Guid EvidenceId, string EventId, Guid SourceId, Guid? KeyId, DateTimeOffset ReceivedAt, string Validation,
        IReadOnlyList<string> ValidationReasons);

    private static readonly Role[] Readers = [Role.Administrator, Role.SecurityManager];
    private static readonly Role[] Uploaders = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapOfflineReportEndpoints(this IEndpointRouteBuilder app)
    {
        var options = app.ServiceProvider.GetRequiredService<IngestOptions>();
        // The envelope carries the event base64-encoded: a third more than the event itself, plus the fields around it.
        var envelopeLimit = options.MaxEventBytes / 3 * 4 + 4096;

        app.MapGet("/api/v1/sources/{sourceId:guid}/offline-keys", async (Guid sourceId, SourceRegistry registry, OfflineReports reports, Domain.Time.IClock clock,
                CancellationToken ct) =>
                await registry.FindAsync(sourceId, ct) is null
                    ? Problems.NotFound()
                    : TypedResults.Ok(new { items = (await reports.KeysAsync(sourceId, ct)).Select(k => ToDto(k, clock.UtcNow)).ToList() }))
            .WithName("ListOfflineKeys").WithTags("Evidence sources").RequireTenant(Readers);

        app.MapPost("/api/v1/sources/{sourceId:guid}/offline-keys", async (Guid sourceId, KeyBody body, MemberContext member, OfflineReports reports,
                Domain.Time.IClock clock, CancellationToken ct) =>
                Respond(await reports.RegisterAsync(sourceId, body.Name, body.PublicKey, member.UserId, ct), clock))
            .WithName("RegisterOfflineKey").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/offline-keys/{keyId:guid}/retire", async (Guid keyId, RetireBody? body, MemberContext member, OfflineReports reports,
                Domain.Time.IClock clock, CancellationToken ct) =>
                Respond(await reports.RetireAsync(keyId, body?.GraceDays, member.UserId, ct), clock))
            .WithName("RetireOfflineKey").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/offline-keys/{keyId:guid}/revoke", async (Guid keyId, RevokeBody body, MemberContext member, OfflineReports reports,
                Domain.Time.IClock clock, CancellationToken ct) =>
                Respond(await reports.RevokeAsync(keyId, body.Reason, member.UserId, ct), clock))
            .WithName("RevokeOfflineKey").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/offline-reports", async (HttpRequest request, MemberContext member, OfflineReports reports, CancellationToken ct) =>
            {
                var type = request.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
                if (type is not (SignedReport.MediaType or "application/json"))
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type",
                        detail: $"Send the signed report as {SignedReport.MediaType} or application/json.");
                }

                var body = await SbomEndpoints.ReadAsync(request.Body, envelopeLimit, ct);
                if (body is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"A signed report can be at most {envelopeLimit} bytes.");
                }

                var result = await reports.SubmitAsync(body.Value, member.UserId, ct);
                if (result.Outcome == OfflineReportOutcome.Invalid)
                {
                    return TypedResults.ValidationProblem(result.Issues!.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray()),
                        title: "Not a valid signed report; nothing was stored.");
                }

                if (result.Outcome == OfflineReportOutcome.Refused)
                {
                    return TypedResults.Problem(statusCode: 403, title: "Forbidden", detail: result.Refusal switch
                    {
                        OfflineReportRefusals.UnknownKey => "No key with this id is registered in this organisation.",
                        OfflineReportRefusals.KeyRevoked => "The key that signed this report was revoked; it vouches for nothing any more.",
                        OfflineReportRefusals.KeyRetired => "The key that signed this report was retired and its grace period is over.",
                        _ => "The signature does not match the report and the key.",
                    }, extensions: new Dictionary<string, object?> { ["reason"] = result.Refusal });
                }

                var ingest = result.Ingest!;
                return ingest.Outcome switch
                {
                    IngestOutcome.Stored => TypedResults.Accepted((string?)null, Receipt(ingest.Observation!)),
                    IngestOutcome.Duplicate => TypedResults.Ok(Receipt(ingest.Observation!)),
                    IngestOutcome.Conflict => Problems.Conflict($"Event id '{result.EventId}' was already used with different content."),
                    _ => TypedResults.Problem(statusCode: 403, title: "Forbidden", detail: ingest.Denial switch
                    {
                        IngestDenials.SourceNotActive => "The key's source is not active.",
                        IngestDenials.KindNotAllowed => "The key's source may not send offline-runtime reports.",
                        _ => "The node is outside the scope of the key's source.",
                    }, extensions: new Dictionary<string, object?> { ["reason"] = ingest.Denial }),
                };
            })
            .WithName("SubmitOfflineReport").WithTags("Evidence").RequireTenant(Uploaders)
            .WithMetadata(new RequestSizeLimitAttribute(envelopeLimit + 1L));

        return app;
    }

    private static IResult Respond(OfflineKeyResult result, Domain.Time.IClock clock) => result.Outcome switch
    {
        OfflineKeyOutcome.NotFound => Problems.NotFound(),
        OfflineKeyOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value })),
        OfflineKeyOutcome.Duplicate => Problems.Conflict("This public key was registered in this organisation before; a key, once registered, cannot be added again."),
        OfflineKeyOutcome.WrongState => Problems.Conflict($"The key is {SnakeEnumPublic.ToWire(result.Key!.Status)}; that cannot be undone."),
        OfflineKeyOutcome.Created => TypedResults.Created($"/api/v1/sources/{result.Key!.SourceId}/offline-keys", ToDto(result.Key, clock.UtcNow)),
        _ => TypedResults.Ok(ToDto(result.Key!, clock.UtcNow)),
    };

    private static OfflineReportReceiptDto Receipt(Observation o) =>
        new(o.Id, o.EventId, o.SourceId, o.OfflineKeyId, o.ReceivedAt, SnakeEnumPublic.ToWire(o.Validation), o.ValidationReasons);

    internal static KeyDto ToDto(OfflineReportKey k, DateTimeOffset now) =>
        new(k.Id, k.SourceId, k.Name, k.Algorithm, k.Fingerprint, Pem(k.PublicKey), SnakeEnumPublic.ToWire(k.Status), k.CreatedAt, k.RetiredAt, k.AcceptUntil,
            k.RevokedAt, k.RevokeReason, k.LastUsedAt, k.Verifies(now));

    private static string Pem(byte[] spki) => new(System.Security.Cryptography.PemEncoding.Write("PUBLIC KEY", spki));
}
