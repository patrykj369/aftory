// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Evidence;

public sealed record RetentionOptions
{
    /// <summary>Off switch for an instance that must keep everything (for example during an investigation).</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Only history older than this is compacted (owner decision 2026-12-09: 90 days).</summary>
    public int CompactAfterDays { get; init; } = 90;

    /// <summary>Upper bound of node evaluations removed per organisation and run, to keep each transaction short.</summary>
    public int MaxEvaluationsPerRun { get; init; } = 50_000;
}

public sealed record CompactionResult(int Evaluations, int Observations, int Recognitions, DateTimeOffset Cutoff);

/// <summary>
/// Retention by compaction (PSCP-051, owner decision 2026-12-09, docs/48 §4). A collector heartbeat that says the same as
/// the one before and the one after adds no information once it is old, and neither does the node evaluation it caused.
/// Older than the cutoff, the middle of every run of identical node evaluations (same state, release, reasons, policy,
/// algorithm) is removed, and then the middle of every run of identical accepted runtime observations (same process
/// start, claimed and recognised release, method, artifacts) that nothing kept refers to. Always kept: every change,
/// the first and last of each run, anything a remaining evaluation or a campaign report refers to, the observation that first shows a file loaded, rechecks, and every
/// quarantined or rejected observation. Each run is one transaction per organisation and is audited with its counts.
/// The database refuses these deletes from anywhere else (migration RetentionCompaction).
/// </summary>
public sealed class RetentionCompaction(AftoryDbContext db, AuditLog audit, IClock clock, RetentionOptions options)
{
    public async Task<CompactionResult> CompactAsync(Guid tenantId, CancellationToken ct)
    {
        var cutoff = clock.UtcNow - TimeSpan.FromDays(options.CompactAfterDays);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL aftory.retention = 'compaction'", ct);
        await db.Database.ExecuteSqlAsync($"""
            CREATE TEMP TABLE doomed_evaluations ON COMMIT DROP AS
            SELECT id FROM (
                SELECT id, evaluated_at, fp,
                       lag(fp) OVER w AS before, lead(fp) OVER w AS after
                  FROM (SELECT id, node_id, evaluated_at,
                               concat_ws('|', algorithm, policy_revision, state, release_id, array_to_string(reasons, ',')) AS fp
                          FROM aftory.node_evaluations WHERE tenant_id = {tenantId}) e
                WINDOW w AS (PARTITION BY node_id ORDER BY evaluated_at, id)) x
             WHERE evaluated_at < {cutoff} AND fp = before AND fp = after
             ORDER BY evaluated_at, id
             LIMIT {options.MaxEvaluationsPerRun}
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            CREATE TEMP TABLE kept_observations ON COMMIT DROP AS
            SELECT unnest(input_observation_ids) AS id FROM aftory.node_evaluations
             WHERE tenant_id = {tenantId} AND id NOT IN (SELECT id FROM doomed_evaluations)
            UNION SELECT unnest(input_observation_ids) FROM aftory.report_evaluations WHERE tenant_id = {tenantId}
            UNION SELECT observation_id FROM aftory.loaded_files WHERE tenant_id = {tenantId}
            UNION SELECT recheck_of FROM aftory.observations WHERE tenant_id = {tenantId} AND recheck_of IS NOT NULL
            """, ct);
        await db.Database.ExecuteSqlAsync($"""
            CREATE TEMP TABLE doomed_observations ON COMMIT DROP AS
            SELECT id FROM (
                SELECT id, observed_at, kind, validation, recheck_of, fp,
                       lag(fp) OVER w AS before, lead(fp) OVER w AS after
                  FROM (SELECT o.id, o.node_id, o.source_id, o.kind, o.validation, o.recheck_of, o.observed_at,
                               concat_ws('|', o.installation_id, o.process_started_at, o.method, o.claimed_release_external_id,
                                         o.payload -> 'artifacts',
                                         (SELECT concat_ws('|', r.status, r.release_id, r.quality, array_to_string(r.reasons, ','))
                                            FROM aftory.observation_recognitions r
                                           WHERE r.tenant_id = o.tenant_id AND r.observation_id = o.id
                                           ORDER BY r.recognised_at DESC, r.id DESC LIMIT 1)) AS fp
                          FROM aftory.observations o
                         WHERE o.tenant_id = {tenantId} AND o.node_id IS NOT NULL) s
                WINDOW w AS (PARTITION BY node_id, source_id, kind ORDER BY observed_at, id)) x
             WHERE observed_at < {cutoff} AND kind = 'runtime' AND validation = 'accepted' AND recheck_of IS NULL
               AND fp = before AND fp = after
               AND id NOT IN (SELECT id FROM kept_observations WHERE id IS NOT NULL)
            """, ct);
        var recognitions = await db.Database.ExecuteSqlAsync(
            $"DELETE FROM aftory.observation_recognitions WHERE tenant_id = {tenantId} AND observation_id IN (SELECT id FROM doomed_observations)", ct);
        var observations = await db.Database.ExecuteSqlAsync(
            $"DELETE FROM aftory.observations WHERE tenant_id = {tenantId} AND id IN (SELECT id FROM doomed_observations)", ct);
        var evaluations = await db.Database.ExecuteSqlAsync(
            $"DELETE FROM aftory.node_evaluations WHERE tenant_id = {tenantId} AND id IN (SELECT id FROM doomed_evaluations)", ct);
        if (evaluations + observations > 0)
        {
            audit.Add("retention.compacted", tenantId, details: new { cutoff, evaluations, observations, recognitions, afterDays = options.CompactAfterDays });
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new CompactionResult(evaluations, observations, recognitions, cutoff);
    }
}

/// <summary>Runs the compaction for every organisation that has evaluations (worker, daily by default).</summary>
public sealed class RetentionSweep(IServiceScopeFactory scopes, RetentionOptions options)
{
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return 0;
        }

        List<Guid> tenants;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            tenants = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().NodeEvaluations.IgnoreQueryFilters()
                .Select(e => e.TenantId).Distinct().ToListAsync(ct);
        }

        var removed = 0;
        foreach (var tenant in tenants)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<Identity.TenantScope>().Enter(tenant);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "sweep:retention", null);
            var result = await scope.ServiceProvider.GetRequiredService<RetentionCompaction>().CompactAsync(tenant, ct);
            removed += result.Evaluations + result.Observations;
        }

        return removed;
    }
}
