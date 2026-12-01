// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;

namespace Aftory.Infrastructure.Platform;

/// <summary>Who is acting in the current unit of work. Set by the API per request, by the worker per job.</summary>
public sealed class AuditContext
{
    public const string User = "user";
    public const string System = "system";
    public const string Operator = "operator";

    public string ActorType { get; private set; } = System;
    public string? ActorId { get; private set; }
    public string? CorrelationId { get; private set; }

    public void Set(string actorType, string? actorId, string? correlationId)
    {
        ActorType = actorType;
        ActorId = actorId;
        CorrelationId = correlationId;
    }
}

/// <summary>
/// Writes audit events (FR-004). <see cref="Add"/> joins the caller's unit of work, so the audit
/// row commits or rolls back together with the change it describes. <see cref="AppendAsync"/>
/// commits at once, for events with no other change: denied access, sign-in.
/// </summary>
public sealed class AuditLog(AftoryDbContext db, AuditContext context, IClock clock)
{
    public void Add(string action, Guid? tenantId, AuditOutcome outcome = AuditOutcome.Succeeded,
        string? objectType = null, string? objectId = null, object? details = null) =>
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            OccurredAt = clock.UtcNow,
            ActorType = context.ActorType,
            ActorId = context.ActorId,
            Action = action,
            ObjectType = objectType,
            ObjectId = objectId,
            Outcome = outcome,
            CorrelationId = context.CorrelationId,
            Details = details is null ? null : JsonSerializer.Serialize(details, JsonOptions),
        });

    public async Task AppendAsync(string action, Guid? tenantId, AuditOutcome outcome, string? objectType = null,
        string? objectId = null, object? details = null, CancellationToken ct = default)
    {
        Add(action, tenantId, outcome, objectType, objectId, details);
        await db.SaveChangesAsync(ct);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}
