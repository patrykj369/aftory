// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Platform;

/// <summary>
/// PostgreSQL advisory locks that let several worker processes run side by side (PSCP-082, docs/48 §5). The queues already
/// hand each outbox message and job to one worker (FOR UPDATE SKIP LOCKED); these locks cover what the queues do not:
/// two messages about the same node or installation handled at once, and the periodic sweeps that every worker would
/// otherwise start on its own timer.
/// </summary>
public static class WorkerLocks
{
    /// <summary>Lock classes, the first key of pg_advisory_xact_lock(int, int). Arbitrary, but fixed: every worker must agree.</summary>
    private const int NodeEvaluationClass = 0x0AF7_0001;
    private const int FleetEvaluationClass = 0x0AF7_0002;
    private const int PeriodicClass = 0x0AF7_0003;

    /// <summary>
    /// Nodes and installations share a fixed number of lock slots, so a policy change over a whole fleet takes at most this
    /// many locks in its transaction (PostgreSQL's lock table is sized for about 64 per connection by default).
    /// </summary>
    public const int Slots = 1024;

    /// <summary>
    /// Waits until no other transaction evaluates any of these nodes, and holds them until this transaction ends. The
    /// second worker then reads the first one's evaluation as the previous one, so the same change is recorded once.
    /// </summary>
    public static Task LockNodesAsync(AftoryDbContext db, IEnumerable<Guid> nodeIds, CancellationToken ct) =>
        LockAsync(db, NodeEvaluationClass, nodeIds, ct);

    /// <summary>The same for the fleet evaluation of installations.</summary>
    public static Task LockInstallationsAsync(AftoryDbContext db, IEnumerable<Guid> installationIds, CancellationToken ct) =>
        LockAsync(db, FleetEvaluationClass, installationIds, ct);

    /// <summary>The lock slot of an identifier; Guid.GetHashCode is the same in every process (unlike a string's).</summary>
    public static int SlotOf(Guid id) => (int)((uint)id.GetHashCode() % Slots);

    private static async Task LockAsync(AftoryDbContext db, int lockClass, IEnumerable<Guid> ids, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Evaluation locks last until the transaction ends; begin one first.");
        }

        var slots = ids.Select(SlotOf).Distinct().Order().ToArray();
        if (slots.Length == 0)
        {
            return;
        }

        // Always in ascending order, so two workers that need overlapping slots wait for each other instead of deadlocking.
        await db.Database.ExecuteSqlAsync($"""
            SELECT pg_advisory_xact_lock({lockClass}, s.slot)
              FROM (SELECT slot FROM unnest({slots}) AS u(slot) ORDER BY slot) s
            """, ct);
    }

    /// <summary>The periodic work that only one worker at a time should do; the value is the second key of the lock.</summary>
    public enum Periodic
    {
        CampaignReview = 1,
        FleetSweep = 2,
        ReportSchedule = 3,
        Retention = 4,
        DependencyTrackSchedule = 5,
        WebhookSweep = 6,
        JiraSchedule = 7,
        AdvisorySync = 8,
        AdvisoryCorrelation = 9,
        CustomerPortal = 10,
        License = 11,
        AlertDeadlines = 12,
    }

    /// <summary>
    /// Runs <paramref name="work"/> unless another worker is running the same periodic work right now; then it returns
    /// false at once and this worker tries again at its next tick. The lock lives in a transaction of its own that only
    /// holds it, so the work keeps its own units of work and the lock goes when that transaction ends, also when the
    /// process dies.
    /// </summary>
    public static async Task<bool> RunAloneAsync(IServiceScopeFactory scopes, Periodic which, Func<Task> work, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var taken = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({PeriodicClass}, {(int)which}) AS \"Value\"").SingleAsync(ct);
        if (!taken)
        {
            return false;
        }

        await work();
        await tx.RollbackAsync(CancellationToken.None);
        return true;
    }
}
