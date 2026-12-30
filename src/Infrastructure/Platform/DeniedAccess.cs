// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Platform;

/// <summary>
/// Audits refused keys and tokens without letting whoever sends them fill the append-only audit: the first refusals of a kind in
/// ten minutes are written one by one, the rest are counted and written as one entry when the ten minutes end (docs/47). A kind is
/// the action, the reason and the credential, so one noisy caller hides nobody else's refusals. Kept in memory of the process.
/// </summary>
public sealed class DeniedAccess(IServiceScopeFactory scopes, IClock clock)
{
    public const int WrittenPerWindow = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private sealed record Kind(string Action, string Reason, Guid? Tenant, string? ObjectType, string? ObjectId, string? Prefix);

    private sealed class Seen(DateTimeOffset since)
    {
        public DateTimeOffset Since { get; } = since;
        public int Count { get; set; }
    }

    private readonly Lock _lock = new();
    // Bounded by the credentials that exist: a token nobody knows has no identity here and shares one entry per reason.
    private readonly Dictionary<Kind, Seen> _seen = [];

    /// <summary>Writes the refusal through the caller's audit log, or counts it.</summary>
    public async Task RecordAsync(AuditLog audit, string action, string reason, Guid? tenant = null, string? objectType = null, string? objectId = null,
        string? prefix = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(audit);
        var kind = new Kind(action, reason, tenant, objectType, objectId, prefix);
        var now = clock.UtcNow;
        bool write;
        (Kind Kind, Seen Seen)? ended = null;
        lock (_lock)
        {
            if (!_seen.TryGetValue(kind, out var seen) || now - seen.Since >= Window)
            {
                ended = seen is null ? null : (kind, seen);
                _seen[kind] = seen = new Seen(now);
            }

            write = ++seen.Count <= WrittenPerWindow;
        }

        if (ended is { } e)
        {
            Summarise(audit, e.Kind, e.Seen);
        }

        if (write)
        {
            await audit.AppendAsync(action, tenant, AuditOutcome.Denied, objectType, objectId, new { reason, prefix }, ct);
        }
    }

    /// <summary>Writes what was only counted: of the windows that have ended, or of all of them when the process stops.</summary>
    public async Task FlushAsync(bool all, CancellationToken ct)
    {
        List<(Kind Kind, Seen Seen)> ended;
        var now = clock.UtcNow;
        lock (_lock)
        {
            ended = [.. _seen.Where(s => all || now - s.Value.Since >= Window).Select(s => (s.Key, s.Value))];
            foreach (var (kind, _) in ended)
            {
                _seen.Remove(kind);
            }
        }

        if (!ended.Any(e => e.Seen.Count > WrittenPerWindow))
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateCrossTenantScope();
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "denied-access", null);
            var audit = scope.ServiceProvider.GetRequiredService<AuditLog>();
            foreach (var (kind, seen) in ended)
            {
                Summarise(audit, kind, seen);
            }

            await scope.ServiceProvider.GetRequiredService<Persistence.AftoryDbContext>().SaveChangesAsync(ct);
        }
        catch
        {
            // The database was away: keep the counts for the next try, together with what came meanwhile.
            lock (_lock)
            {
                foreach (var (kind, seen) in ended.Where(e => e.Seen.Count > WrittenPerWindow))
                {
                    if (_seen.TryGetValue(kind, out var newer))
                    {
                        newer.Count += seen.Count;
                    }
                    else
                    {
                        _seen[kind] = seen;
                    }
                }
            }

            throw;
        }
    }

    private static void Summarise(AuditLog audit, Kind kind, Seen seen)
    {
        if (seen.Count > WrittenPerWindow)
        {
            audit.Add(kind.Action, kind.Tenant, AuditOutcome.Denied, kind.ObjectType, kind.ObjectId,
                new { reason = kind.Reason, prefix = kind.Prefix, more = seen.Count - WrittenPerWindow, since = seen.Since });
        }
    }
}
