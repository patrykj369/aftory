// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Threading.RateLimiting;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Per-source rate limit of the ingest (FR-070). In memory, per API instance: it protects the database from one noisy
/// or broken collector, it is not a quota. The partition key is the authenticated source, never something the body says.
/// </summary>
internal sealed class IngestRateLimiter(IngestOptions options) : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(source =>
        RateLimitPartition.GetTokenBucketLimiter(source, _ => new TokenBucketRateLimiterOptions
        {
            TokenLimit = Math.Max(1, options.EventsPerMinute),
            TokensPerPeriod = PerPeriod(options),
            // A limit below 60 gives one event back every few seconds; one a second would let 60 a minute through.
            ReplenishmentPeriod = TimeSpan.FromMinutes((double)PerPeriod(options) / Math.Max(1, options.EventsPerMinute)),
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    private static int PerPeriod(IngestOptions options) => Math.Max(1, options.EventsPerMinute / 60);

    /// <summary>Null when the event may go ahead; otherwise how long to wait.</summary>
    public TimeSpan? TryAcquire(Guid sourceId)
    {
        using var lease = _limiter.AttemptAcquire(sourceId);
        return lease.IsAcquired ? null : lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromSeconds(1);
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>The ingest API for integrations and the observations a source sent, for people (FR-041, FR-070, PSCP-021).</summary>
internal static class IngestEndpoints
{
    public sealed record IngestReceiptDto(Guid EvidenceId, string EventId, DateTimeOffset ReceivedAt, string Validation, IReadOnlyList<string> ValidationReasons);

    public sealed record ObservationDto(Guid Id, string EventId, string Kind, string InstallationExternalId, string NodeExternalId, Guid? InstallationId,
        Guid? NodeId, string? ResolvedVia, DateTimeOffset ObservedAt, DateTimeOffset ReceivedAt, DateTimeOffset? ProcessStartedAt, string? Method,
        string? ClaimedReleaseExternalId, string Validation, IReadOnlyList<string> ValidationReasons, int SourceTrustRevision, int PolicyRevision,
        RecognitionDto? Recognition, Guid? RecheckOf, bool Recheckable, Guid? OfflineKeyId);

    public sealed record DryRunDto(bool DryRun, string? Refusal, string Node, string? Validation, IReadOnlyList<string> ValidationReasons,
        DryRunRecognition? Recognition, string? AlreadyReceived);

    public sealed record RecheckDto(string Outcome, IReadOnlyList<string> Reasons, ObservationDto? Copy);

    public sealed record RecognitionDto(string Algorithm, string Status, Guid? ReleaseId, string? ReleaseExternalId, string? ReleaseVersionLabel, string Quality,
        IReadOnlyList<string> Reasons, IReadOnlyList<string> FlaggedArtifacts, DateTimeOffset RecognisedAt);

    public sealed record SourceRefDto(Guid Id, string Name, string Type, string Status);

    public sealed record EvidenceDetailDto(ObservationDto Observation, SourceRefDto Source);

    private static readonly Role[] Readers = [Role.Administrator, Role.SecurityManager];

    public static IEndpointRouteBuilder MapIngestEndpoints(this IEndpointRouteBuilder app)
    {
        var options = app.ServiceProvider.GetRequiredService<IngestOptions>();

        app.MapPost("/api/v1/ingest/events", async (HttpRequest request, HttpResponse response, SourceContext context, IngestRateLimiter limiter,
                IngestEventValidator validator, EventIngest ingest, CancellationToken ct) =>
            {
                var source = context.Source!;
                if (limiter.TryAcquire(source.Id) is { } wait)
                {
                    response.Headers.RetryAfter = Math.Ceiling(Math.Max(1, wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    return TypedResults.Problem(statusCode: 429, title: "Too many requests",
                        detail: $"This source may send {options.EventsPerMinute} events a minute.");
                }

                if (request.ContentType?.Split(';')[0].Trim().ToLowerInvariant() != "application/json")
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type", detail: "Send the event as application/json.");
                }

                var body = await SbomEndpoints.ReadAsync(request.Body, options.MaxEventBytes, ct);
                if (body is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"An event can be at most {options.MaxEventBytes} bytes.");
                }

                var (evt, issues) = await validator.ParseAsync(body.Value, ct);
                if (evt is null)
                {
                    return TypedResults.ValidationProblem(issues.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray()),
                        title: "The event does not match ingest-event v1; nothing was stored.");
                }

                var result = await ingest.IngestAsync(source, context.Credential!, evt, ct);
                Aftory.Infrastructure.Platform.AftoryMetrics.Ingest(result.Observation?.Validation == Aftory.Domain.Evidence.EvidenceValidation.Quarantined && result.Outcome == IngestOutcome.Stored
                    ? "quarantined" : result.Outcome.ToString().ToLowerInvariant());
                return result.Outcome switch
                {
                    IngestOutcome.Stored => TypedResults.Accepted((string?)null, Receipt(result.Observation!)),
                    IngestOutcome.Duplicate => TypedResults.Ok(Receipt(result.Observation!)),
                    IngestOutcome.Conflict => Problems.Conflict($"Event id '{evt.EventId}' was already used with different content. Send a new id for a new observation."),
                    _ => Problems.Forbidden(result.Denial switch
                    {
                        IngestDenials.SourceNotActive => "This source is not active; an administrator has to activate it.",
                        IngestDenials.KindNotAllowed => $"This source may not send '{evt.Kind}' events.",
                        _ => "The node is outside this source's scope.",
                    }),
                };
            })
            .WithName("IngestEvent").WithTags("Evidence").RequireSource()
            .WithMetadata(new RequestSizeLimitAttribute(options.MaxEventBytes + 1L));

        // Safe onboarding (FR-074, docs/40): the same checks as POST /ingest/events, nothing stored, nothing audited.
        app.MapPost("/api/v1/ingest/events/dry-run", async (HttpRequest request, HttpResponse response, SourceContext context, IngestRateLimiter limiter,
                IngestEventValidator validator, EventIngest ingest, CancellationToken ct) =>
            {
                var source = context.Source!;
                if (limiter.TryAcquire(source.Id) is { } wait)
                {
                    response.Headers.RetryAfter = Math.Ceiling(Math.Max(1, wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    return TypedResults.Problem(statusCode: 429, title: "Too many requests",
                        detail: $"This source may send {options.EventsPerMinute} events a minute.");
                }

                if (request.ContentType?.Split(';')[0].Trim().ToLowerInvariant() != "application/json")
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type", detail: "Send the event as application/json.");
                }

                var body = await SbomEndpoints.ReadAsync(request.Body, options.MaxEventBytes, ct);
                if (body is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"An event can be at most {options.MaxEventBytes} bytes.");
                }

                var (evt, issues) = await validator.ParseAsync(body.Value, ct);
                if (evt is null)
                {
                    return TypedResults.ValidationProblem(issues.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray()),
                        title: "The event does not match ingest-event v1.");
                }

                var d = await ingest.DryRunAsync(source, evt, ct);
                return (IResult)TypedResults.Ok(new DryRunDto(true, d.Refusal, d.Node, d.Validation, d.Reasons, d.Recognition, d.AlreadyReceived));
            })
            .WithName("DryRunIngestEvent").WithTags("Evidence").RequireSource()
            .WithMetadata(new RequestSizeLimitAttribute(options.MaxEventBytes + 1L));

        app.MapPost("/api/v1/observations/{observationId:guid}/recheck", async (Guid observationId, EventIngest ingest, CancellationToken ct) =>
            {
                var result = await ingest.RecheckAsync(observationId, ct);
                var copy = result.Copy is null ? null : ToDto(new ObservationView(result.Copy, null, null, null));
                var dto = new RecheckDto(SnakeEnumPublic.ToWire(result.Outcome), result.Reasons, copy);
                return result.Outcome switch
                {
                    RecheckOutcome.NotFound => Problems.NotFound(),
                    RecheckOutcome.NotQuarantined => Problems.Conflict("Only a quarantined observation can be checked again."),
                    RecheckOutcome.NotRecheckable => Problems.Conflict(
                        $"Quarantined for a reason no configuration can cure ({string.Join(", ", result.Reasons)}); the source has to send a corrected event."),
                    RecheckOutcome.SourceRefused => Problems.Conflict($"The source may not send this event today ({string.Join(", ", result.Reasons)})."),
                    RecheckOutcome.Accepted => TypedResults.Created($"/api/v1/evidence/{result.Copy!.Id}", dto),
                    _ => TypedResults.Ok(dto),
                };
            })
            .WithName("RecheckObservation").WithTags("Evidence sources").RequireTenant(Role.Administrator);

        app.MapGet("/api/v1/sources/{sourceId:guid}/observations", async (Guid sourceId, string? validation, int? limit, SourceRegistry registry,
                EventIngest ingest, CancellationToken ct) =>
            {
                if (validation is not null && !Enum.GetValues<EvidenceValidation>().Any(v => SnakeEnumPublic.ToWire(v) == validation))
                {
                    return Problems.Validation("validation", "One of pending, accepted, quarantined, rejected.");
                }

                if (await registry.FindAsync(sourceId, ct) is null)
                {
                    return Problems.NotFound();
                }

                var items = await ingest.RecentAsync(sourceId, validation, limit ?? 50, ct);
                return TypedResults.Ok(new { items = items.Select(ToDto).ToList() });
            })
            .WithName("ListSourceObservations").WithTags("Evidence sources").RequireTenant(Readers);

        // Every role may follow an input id of a result to the observation behind it (FR-045 explainability).
        app.MapGet("/api/v1/evidence/{evidenceId:guid}", async (Guid evidenceId, EventIngest ingest, AftoryDbContext db, CancellationToken ct) =>
            {
                var view = await ingest.FindAsync(evidenceId, ct);
                if (view is null)
                {
                    return Problems.NotFound();
                }

                var source = await db.Sources.AsNoTracking().Where(x => x.Id == view.Observation.SourceId)
                    .Select(x => new { x.Id, x.Name, x.Type, x.Status }).SingleAsync(ct);
                return TypedResults.Ok(new EvidenceDetailDto(ToDto(view),
                    new SourceRefDto(source.Id, source.Name, SnakeEnumPublic.ToWire(source.Type), SnakeEnumPublic.ToWire(source.Status))));
            })
            .WithName("GetEvidence").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static IngestReceiptDto Receipt(Observation o) =>
        new(o.Id, o.EventId, o.ReceivedAt, SnakeEnumPublic.ToWire(o.Validation), o.ValidationReasons);

    private static ObservationDto ToDto(ObservationView view)
    {
        var o = view.Observation;
        var r = view.Recognition;
        return new(o.Id, o.EventId, o.Kind, o.InstallationExternalId, o.NodeExternalId, o.InstallationId, o.NodeId, o.ResolvedVia, o.ObservedAt, o.ReceivedAt,
            o.ProcessStartedAt, o.Method, o.ClaimedReleaseExternalId, SnakeEnumPublic.ToWire(o.Validation), o.ValidationReasons, o.SourceTrustRevision,
            o.PolicyRevision,
            r is null ? null : new RecognitionDto(r.Algorithm, SnakeEnumPublic.ToWire(r.Status), r.ReleaseId, view.ReleaseExternalId, view.ReleaseVersionLabel,
                SnakeEnumPublic.ToWire(r.Quality), r.Reasons, r.FlaggedArtifacts, r.RecognisedAt),
            o.RecheckOf,
            o.Validation == EvidenceValidation.Quarantined && o.RecheckOf is null && o.ValidationReasons.All(EventIngest.RecheckableReasons.Contains),
            o.OfflineKeyId);
    }
}
