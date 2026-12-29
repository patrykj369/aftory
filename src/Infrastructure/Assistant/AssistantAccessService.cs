// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using Aftory.Domain.Ai;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Assistant;

/// <summary>The organisation's switch for outside AI assistants (PSCP-168, docs/111 §2).</summary>
public sealed class AssistantAccessService(AftoryDbContext db, AuditLog audit, IClock clock)
{
    /// <summary>The choice of the organisation in scope; null: nobody ever made one, so it is off.</summary>
    public Task<AssistantAccess?> GetAsync(CancellationToken ct) => db.AssistantAccesses.AsNoTracking().SingleOrDefaultAsync(ct);

    public async Task<AssistantMode> ModeAsync(CancellationToken ct) => (await GetAsync(ct))?.Mode ?? AssistantMode.Off;

    /// <summary>Applies from the next question on: every request of an assistant reads the choice again. Null: somebody else changed it meanwhile.</summary>
    public async Task<AssistantAccess?> SetAsync(Guid tenantId, AssistantMode mode, int expectedRevision, Guid actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var stored = await db.AssistantAccesses.SingleOrDefaultAsync(ct);
        if ((stored?.Revision ?? 0) != expectedRevision)
        {
            return null;
        }

        if (stored?.Mode == mode)
        {
            return stored;
        }

        var before = stored?.Mode ?? AssistantMode.Off;
        if (stored is null)
        {
            stored = new AssistantAccess { TenantId = tenantId, NameKey = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)) };
            db.AssistantAccesses.Add(stored);
        }

        stored.Mode = mode;
        stored.Revision = expectedRevision + 1;
        stored.UpdatedAt = now;
        stored.UpdatedBy = actor;
        audit.Add("assistant_access.changed", tenantId, objectType: "assistant_access", objectId: tenantId.ToString(),
            details: new { from = SnakeEnumPublic.ToWire(before), to = SnakeEnumPublic.ToWire(mode) });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return null;
        }

        return stored;
    }
}
