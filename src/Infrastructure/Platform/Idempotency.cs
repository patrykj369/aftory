// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Platform;

/// <summary>
/// Canonical JSON for request hashing: object keys sorted by ordinal, no insignificant whitespace,
/// strings re-escaped consistently, numbers kept as written. Two payloads that differ only in key
/// order or formatting hash the same; any change of a value does not.
/// </summary>
public static class CanonicalJson
{
    public static string Hash(JsonElement element) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Serialize(element))));

    public static string Serialize(JsonElement element)
    {
        var sb = new StringBuilder();
        Write(element, sb);
        return sb.ToString();
    }

    private static void Write(JsonElement e, StringBuilder sb)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                var first = true;
                foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }

                    first = false;
                    sb.Append(JsonSerializer.Serialize(p.Name)).Append(':');
                    Write(p.Value, sb);
                }

                sb.Append('}');
                break;
            case JsonValueKind.Array:
                sb.Append('[');
                var i = 0;
                foreach (var item in e.EnumerateArray())
                {
                    if (i++ > 0)
                    {
                        sb.Append(',');
                    }

                    Write(item, sb);
                }

                sb.Append(']');
                break;
            case JsonValueKind.String:
                sb.Append(JsonSerializer.Serialize(e.GetString()));
                break;
            case JsonValueKind.Number:
                // Normalise 1.0 / 1e0 / 1 only when they are exactly integral; otherwise keep the text.
                sb.Append(e.TryGetInt64(out var l) ? l.ToString(CultureInfo.InvariantCulture) : e.GetRawText());
                break;
            default:
                sb.Append(e.GetRawText());
                break;
        }
    }
}

public enum IdempotencyOutcome
{
    /// <summary>First time: the work ran and its result was stored.</summary>
    Created,
    /// <summary>Same key, same content: the stored result is returned, the work did not run.</summary>
    Replayed,
    /// <summary>Same key, different content: rejected (409), nothing ran.</summary>
    Conflict,
}

public sealed record IdempotentResult<T>(IdempotencyOutcome Outcome, T? Value);

/// <summary>
/// Idempotent execution keyed by (tenant, scope, key) plus the canonical request hash (FR-070,
/// docs/06 §4). The work, its result record and anything the work adds to the context commit in
/// one transaction. Two concurrent first attempts: one wins, the other sees its record.
/// </summary>
public sealed class IdempotencyService(AftoryDbContext db, IClock clock)
{
    public async Task<IdempotentResult<T>> ExecuteAsync<T>(Guid tenantId, string scope, string key, string requestHash,
        Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        var existing = await FindAsync<T>(tenantId, scope, key, requestHash, ct);
        if (existing is not null)
        {
            return existing;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var value = await work(ct);
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            TenantId = tenantId,
            Scope = scope,
            Key = key,
            RequestHash = requestHash,
            Response = JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
            CreatedAt = clock.UtcNow,
        });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new IdempotentResult<T>(IdempotencyOutcome.Created, value);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await FindAsync<T>(tenantId, scope, key, requestHash, ct)
                ?? throw new InvalidOperationException("Idempotency record vanished after a unique violation.", ex);
        }
    }

    private async Task<IdempotentResult<T>?> FindAsync<T>(Guid tenantId, string scope, string key, string requestHash, CancellationToken ct)
    {
        var record = await db.IdempotencyRecords.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Scope == scope && r.Key == key, ct);
        if (record is null)
        {
            return null;
        }

        return record.RequestHash == requestHash
            ? new IdempotentResult<T>(IdempotencyOutcome.Replayed, JsonSerializer.Deserialize<T>(record.Response, JsonSerializerOptions.Web))
            : new IdempotentResult<T>(IdempotencyOutcome.Conflict, default);
    }
}
