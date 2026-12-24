// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>Audit trail (FR-004) and job status with manual retry (FR-074).</summary>
internal static class PlatformEndpoints
{
    public sealed record AuditEventDto(Guid Id, DateTimeOffset OccurredAt, string ActorType, string? ActorId, string Action,
        string? ObjectType, string? ObjectId, string Outcome, string? CorrelationId, JsonElement? Details,
        string? ActorName, string? ObjectName, AuditPageRef? ObjectPage);

    public sealed record AuditPageRef(string Type, Guid Id);

    public sealed record AuditPage(IReadOnlyList<AuditEventDto> Items, PageInfo Page);

    public sealed record PageInfo(string? NextCursor);

    public sealed record JobDto(Guid Id, string Type, string State, int Attempts, int MaxAttempts, DateTimeOffset CreatedAt,
        DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? NextAttemptAt, string? Error);

    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        // Newest first, keyset-paged on (occurred_at, id): stable while new events arrive.
        app.MapGet("/api/v1/tenant/audit", async (string? cursor, int? limit, MemberContext member, AftoryDbContext db, AuditObjects objects, CancellationToken ct) =>
            {
                var take = limit ?? 50;
                if (take is < 1 or > 200)
                {
                    return Problems.Validation("limit", "Between 1 and 200.");
                }

                var query = db.AuditEvents.AsNoTracking().Where(a => a.TenantId == member.TenantId);
                if (cursor is not null)
                {
                    if (!TryDecode(cursor, out var at, out var id))
                    {
                        return Problems.Validation("cursor", "Invalid cursor.");
                    }

                    query = query.Where(a => a.OccurredAt < at || (a.OccurredAt == at && a.Id.CompareTo(id) < 0));
                }

                var rows = await query.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id).Take(take + 1).ToListAsync(ct);
                var next = rows.Count > take ? Encode(rows[take - 1]) : null;
                var page = rows.Take(take).ToList();
                // An integration signs with its source's identifier; the names of people come with the list of members.
                var names = await objects.FindAsync(page.Select(a => (a.ObjectType, a.ObjectId))
                    .Concat(page.Where(a => a.ActorType == "integration").Select(a => ((string?)"source", a.ActorId))), ct);
                return TypedResults.Ok(new AuditPage(page.Select(a => ToDto(a, names)).ToList(), new PageInfo(next)));
            })
            .WithName("ListAuditEvents").WithTags("Audit").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapGet("/api/v1/jobs/{jobId:guid}", async (Guid jobId, JobScheduler jobs, CancellationToken ct) =>
                await jobs.FindAsync(jobId, ct) is { } job ? TypedResults.Ok(ToDto(job)) : Problems.NotFound())
            .WithName("GetJob").WithTags("Jobs").RequireTenant(Roles.All);

        app.MapPost("/api/v1/jobs/{jobId:guid}/retry", async (Guid jobId, MemberContext member, JobScheduler jobs, AuditLog audit, AftoryDbContext db, CancellationToken ct) =>
            {
                var (job, retried) = await jobs.RetryAsync(jobId, ct);
                if (job is null)
                {
                    return Problems.NotFound();
                }

                if (!retried)
                {
                    return Problems.Conflict($"A job in state '{Wire(job.State)}' cannot be retried; only failed or dead-lettered jobs can.");
                }

                audit.Add("job.retried", member.TenantId, objectType: "job", objectId: job.Id.ToString(), details: new { type = job.Type });
                await db.SaveChangesAsync(ct);
                return TypedResults.Accepted($"/api/v1/jobs/{job.Id}", ToDto(job));
            })
            .WithName("RetryJob").WithTags("Jobs").RequireTenant(Role.Administrator, Role.SecurityManager, Role.Operator);

        return app;
    }

    private static AuditEventDto ToDto(AuditEvent a, IReadOnlyDictionary<(string Type, string Id), AuditObject> names)
    {
        var target = a is { ObjectType: { } type, ObjectId: { } id } ? names.GetValueOrDefault((type, id)) : null;
        var actor = a is { ActorType: "integration", ActorId: { } source } ? names.GetValueOrDefault(("source", source)) : null;
        return new(a.Id, a.OccurredAt, a.ActorType, a.ActorId, a.Action, a.ObjectType, a.ObjectId, Wire(a.Outcome), a.CorrelationId,
            a.Details is null ? null : JsonDocument.Parse(a.Details).RootElement.Clone(), actor?.Name, target?.Name,
            target is { PageType: { } pageType, PageId: { } pageId } ? new(pageType, pageId) : null);
    }

    internal static JobDto ToDto(Job j) =>
        new(j.Id, j.Type, Wire(j.State), j.Attempts, j.MaxAttempts, j.CreatedAt, j.StartedAt, j.FinishedAt,
            j.State is JobState.Queued or JobState.Failed ? j.RunAfter : null, j.LastError);

    private static string Wire<T>(T value) where T : struct, Enum => Infrastructure.Persistence.Configurations.SnakeEnumPublic.ToWire(value);

    private static string Encode(AuditEvent a) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{a.OccurredAt.UtcTicks}:{a.Id:N}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryDecode(string cursor, out DateTimeOffset at, out Guid id)
    {
        at = default;
        id = default;
        if (cursor.Length > 100)
        {
            return false;
        }

        try
        {
            var b64 = cursor.Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + ((4 - (b64.Length % 4)) % 4), '=');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(b64)).Split(':');
            if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                || !Guid.TryParseExact(parts[1], "N", out id) || ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks)
            {
                return false;
            }

            at = new DateTimeOffset(ticks, TimeSpan.Zero);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
