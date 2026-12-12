// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Evidence;

/// <summary>The fleet result of one installation computed now, with the revisions it used.</summary>
public sealed record InstallationFleet(Guid InstallationId, Guid ProductId, Guid CustomerId, string? Channel, FleetResult Result,
    int EvidencePolicyRevision, int? LifecyclePolicyRevision, DateTimeOffset EvaluatedAt);

/// <summary>A move of one node from one verified release to another, read from the node's recorded evaluations.</summary>
public sealed record ReleaseChange(Guid NodeId, Guid FromReleaseId, Guid ToReleaseId, ReleaseChangeKind Kind, DateTimeOffset At);

public sealed record FleetFilter(Guid? ProductId, Guid? CustomerId);

/// <summary>Totals over the installations in scope; every count has the same denominator, so a gap is never a percentage of less.</summary>
public sealed record FleetSummary(int Installations, bool Truncated, IReadOnlyDictionary<string, int> Freshness, IReadOnlyDictionary<string, int> Consistency,
    IReadOnlyDictionary<string, int> Support, IReadOnlyDictionary<string, int> Update, int NodesInScope, int NodesFresh,
    IReadOnlyList<AdoptionGroup> Adoption, IReadOnlyList<InstallationFleet> Items, int EvidencePolicyRevision, DateTimeOffset EvaluatedAt);

/// <summary>
/// Continuous fleet evaluation (FR-026/028, PSCP-047, docs/43). Reads compute everything again at read time, so an expired
/// observation, a late worker or a failed source can never leave a fresh or consistent state on screen. Events and the
/// periodic sweep record a new evaluation only when the result changes, which keeps the history (FR-028 "historia pozostaje").
/// </summary>
public sealed class FleetEvaluator(AftoryDbContext db, NodeEvaluator nodes, EvidencePolicies evidencePolicies, Outbox outbox, IClock clock)
{
    /// <summary>Installations evaluated for one fleet read; beyond it the summary says it is truncated (PSCP-051 measures).</summary>
    public const int MaxInstallations = 5000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Dictionary<Guid, InstallationFleet>> CurrentAsync(IReadOnlyCollection<Guid> installationIds, CancellationToken ct)
    {
        var result = new Dictionary<Guid, InstallationFleet>();
        if (installationIds.Count == 0)
        {
            return result;
        }

        var now = clock.UtcNow;
        var installations = await db.Installations.AsNoTracking().Where(i => installationIds.Contains(i.Id)).ToListAsync(ct);
        var inScope = await db.Nodes.AsNoTracking()
            .Where(n => installationIds.Contains(n.InstallationId) && n.Status != UnitStatus.Decommissioned)
            .Select(n => new { n.Id, n.InstallationId }).ToListAsync(ct);
        var evidence = await nodes.CurrentAsync(inScope.Select(n => n.Id).ToList(), ct);
        var productIds = installations.Select(i => i.ProductId).Distinct().ToList();
        var policies = (await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => productIds.Contains(p.ProductId)).ToListAsync(ct))
            .GroupBy(p => p.ProductId).ToDictionary(g => g.Key, g => LifecycleRules.InEffect(g, now));
        var evidenceRevision = evidence.Count > 0 ? evidence.Values.First().PolicyRevision : (await evidencePolicies.CurrentAsync(ct)).Revision;

        foreach (var installation in installations)
        {
            var inputs = inScope.Where(n => n.InstallationId == installation.Id).Select(n =>
            {
                var e = evidence.GetValueOrDefault(n.Id);
                return new FleetNodeInput(n.Id, e?.Result.State ?? NodeEvidenceState.Missing, e?.Result.ReleaseId, e?.Result.ValidUntil);
            }).ToList();
            var policy = policies.GetValueOrDefault(installation.ProductId);
            // A decommissioned installation is out of scope; its nodes count as none.
            if (!installation.InScope)
            {
                inputs.Clear();
            }

            var fleet = FleetRules.Evaluate(inputs, policy, installation.Channel, installation.Id, now);
            // The channel the policy applies: the installation's own, or the policy's default one.
            var channel = installation.Channel ?? policy?.Channels.FirstOrDefault(c => c.IsDefault)?.Name;
            result[installation.Id] = new(installation.Id, installation.ProductId, installation.CustomerId, channel, fleet, evidenceRevision,
                policy?.Revision, now);
        }

        return result;
    }

    /// <summary>Evaluates and records the installations whose result differs from their last recorded evaluation.</summary>
    /// <remarks>Locks the installations first, as <see cref="NodeEvaluator.RecordAsync"/> locks nodes (PSCP-082).</remarks>
    public async Task<int> RecordAsync(IReadOnlyCollection<Guid> installationIds, string trigger, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var recorded = await RecordAsync(installationIds, trigger, ct);
            await tx.CommitAsync(ct);
            return recorded;
        }

        await WorkerLocks.LockInstallationsAsync(db, installationIds, ct);
        var current = await CurrentAsync(installationIds, ct);
        var ids = current.Keys.ToList();
        var last = (await db.FleetEvaluations.AsNoTracking().Where(e => ids.Contains(e.InstallationId)).ToListAsync(ct))
            .GroupBy(e => e.InstallationId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.EvaluatedAt).ThenByDescending(e => e.Id).First());
        var written = 0;
        foreach (var (installationId, fleet) in current)
        {
            var r = fleet.Result;
            var releases = ReleasesJson(r.Releases);
            if (last.TryGetValue(installationId, out var previous) && previous.Freshness == r.Freshness && previous.Consistency == r.Consistency
                && previous.Support == r.Support && previous.Update == r.Update && previous.Reasons.SequenceEqual(r.Reasons)
                && previous.NodesInScope == r.NodesInScope && previous.NodesFresh == r.NodesFresh && previous.Releases == releases
                && previous.ValidUntil == r.ValidUntil && previous.EvidencePolicyRevision == fleet.EvidencePolicyRevision
                && previous.LifecyclePolicyRevision == fleet.LifecyclePolicyRevision)
            {
                continue;
            }

            var evaluation = new FleetEvaluation
            {
                Id = Guid.CreateVersion7(),
                TenantId = db.CurrentTenantId,
                InstallationId = installationId,
                Algorithm = FleetRules.Algorithm,
                EvidencePolicyRevision = fleet.EvidencePolicyRevision,
                LifecyclePolicyRevision = fleet.LifecyclePolicyRevision,
                Freshness = r.Freshness,
                Consistency = r.Consistency,
                Support = r.Support,
                Update = r.Update,
                Reasons = [.. r.Reasons],
                NodesInScope = r.NodesInScope,
                NodesFresh = r.NodesFresh,
                Releases = releases,
                ValidUntil = r.ValidUntil,
                Trigger = trigger,
                EvaluatedAt = fleet.EvaluatedAt,
            };
            db.FleetEvaluations.Add(evaluation);
            outbox.Add("fleet.evaluated", db.CurrentTenantId, new
            {
                installationId,
                evaluationId = evaluation.Id,
                freshness = SnakeEnumPublic.ToWire(r.Freshness),
                consistency = SnakeEnumPublic.ToWire(r.Consistency),
                previousFreshness = previous is null ? null : SnakeEnumPublic.ToWire(previous.Freshness),
                previousConsistency = previous is null ? null : SnakeEnumPublic.ToWire(previous.Consistency),
            });
            written++;
        }

        await db.SaveChangesAsync(ct);
        return written;
    }

    public Task<List<FleetEvaluation>> HistoryAsync(Guid installationId, int limit, CancellationToken ct) =>
        db.FleetEvaluations.AsNoTracking().Where(e => e.InstallationId == installationId).OrderByDescending(e => e.EvaluatedAt).ThenByDescending(e => e.Id)
            .Take(Math.Clamp(limit, 1, 100)).ToListAsync(ct);

    /// <summary>
    /// Release moves of the installation's nodes, newest first: consecutive verified evaluations of a node that name different
    /// releases. Update or rollback follows the order in which the releases were registered, never their version text.
    /// </summary>
    public async Task<List<ReleaseChange>> ChangesAsync(Guid installationId, int limit, CancellationToken ct)
    {
        var nodeIds = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId).Select(n => n.Id).ToListAsync(ct);
        var verified = await db.NodeEvaluations.AsNoTracking()
            .Where(e => nodeIds.Contains(e.NodeId) && e.State == NodeEvidenceState.VerifiedObservation && e.ReleaseId != null)
            .Select(e => new { e.NodeId, ReleaseId = e.ReleaseId!.Value, e.EvaluatedAt, e.Id }).ToListAsync(ct);
        var releaseIds = verified.Select(v => v.ReleaseId).Distinct().ToList();
        var registered = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Select(r => new { r.Id, r.RegisteredAt }).ToDictionaryAsync(r => r.Id, r => (r.RegisteredAt, r.Id), ct);

        var changes = new List<ReleaseChange>();
        foreach (var node in verified.GroupBy(v => v.NodeId))
        {
            Guid? previous = null;
            foreach (var e in node.OrderBy(v => v.EvaluatedAt).ThenBy(v => v.Id))
            {
                if (previous is { } from && from != e.ReleaseId)
                {
                    var kind = registered[e.ReleaseId].CompareTo(registered[from]) < 0 ? ReleaseChangeKind.Rollback : ReleaseChangeKind.Update;
                    changes.Add(new(node.Key, from, e.ReleaseId, kind, e.EvaluatedAt));
                }

                previous = e.ReleaseId;
            }
        }

        return [.. changes.OrderByDescending(c => c.At).Take(Math.Clamp(limit, 1, 200))];
    }

    /// <summary>Installations in scope (newest 500 by identifier order) with totals over exactly those installations.</summary>
    public async Task<FleetSummary> SummaryAsync(FleetFilter filter, CancellationToken ct)
    {
        var query = db.Installations.AsNoTracking().Where(i => i.Status != UnitStatus.Decommissioned);
        if (filter.ProductId is { } product)
        {
            query = query.Where(i => i.ProductId == product);
        }

        if (filter.CustomerId is { } customer)
        {
            query = query.Where(i => i.CustomerId == customer);
        }

        var total = await query.CountAsync(ct);
        var ids = await query.OrderBy(i => i.ExternalId).Select(i => i.Id).Take(MaxInstallations).ToListAsync(ct);
        var items = new List<InstallationFleet>();
        foreach (var chunk in ids.Chunk(100))
        {
            items.AddRange((await CurrentAsync(chunk, ct)).Values);
        }

        items = [.. items.OrderBy(i => ids.IndexOf(i.InstallationId))];
        static Dictionary<string, int> Count<T>(IEnumerable<T> values) where T : struct, Enum =>
            Enum.GetValues<T>().ToDictionary(SnakeEnumPublic.ToWire, v => values.Count(x => x.Equals(v)));
        var evidenceRevision = items.Count > 0 ? items[0].EvidencePolicyRevision : (await evidencePolicies.CurrentAsync(ct)).Revision;
        return new(items.Count, total > items.Count, Count(items.Select(i => i.Result.Freshness)), Count(items.Select(i => i.Result.Consistency)),
            Count(items.Select(i => i.Result.Support)), Count(items.Select(i => i.Result.Update)), items.Sum(i => i.Result.NodesInScope),
            items.Sum(i => i.Result.NodesFresh),
            FleetRollup.Adoption(items.Select(i => new FleetRollupInput(i.InstallationId, i.ProductId, i.Channel, i.LifecyclePolicyRevision, i.Result))),
            items, evidenceRevision, clock.UtcNow);
    }

    private static string ReleasesJson(IReadOnlyDictionary<Guid, int> releases) =>
        JsonSerializer.Serialize(new SortedDictionary<string, int>(releases.ToDictionary(r => r.Key.ToString(), r => r.Value), StringComparer.Ordinal), Json);
}

/// <summary>Records fleet evaluations when something they depend on changes.</summary>
public sealed class ReevaluateFleet(AftoryDbContext db, FleetEvaluator fleet, string type) : IOutboxHandler
{
    public string Type => type;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(message.Payload).RootElement;
        List<Guid> installations = type switch
        {
            "lifecycle_policy.changed" => await db.Installations.Where(i => i.ProductId == payload.GetProperty("productId").GetGuid())
                .Select(i => i.Id).ToListAsync(ct),
            _ => payload.TryGetProperty("installationId", out var i) && i.ValueKind == JsonValueKind.String ? [i.GetGuid()] : [],
        };
        foreach (var chunk in installations.Chunk(100))
        {
            await fleet.RecordAsync(chunk, type, ct);
        }
    }
}

/// <summary>
/// The periodic part of FR-026: observations expire and deadlines pass without any event, so every few minutes each tenant's
/// nodes and installations are evaluated again and changes are recorded. If this sweep stops, reads still compute the
/// current state, so nothing stays fresh on screen; only the recorded history waits (T-FLEET-03).
/// </summary>
public sealed class FleetSweep(IServiceScopeFactory scopes)
{
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        List<Guid> tenants;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            tenants = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Installations.IgnoreQueryFilters()
                .Where(i => i.Status != UnitStatus.Decommissioned).Select(i => i.TenantId).Distinct().ToListAsync(ct);
        }

        var written = 0;
        foreach (var tenant in tenants)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<Identity.TenantScope>().Enter(tenant);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "sweep:fleet", null);
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var installations = await db.Installations.Where(i => i.Status != UnitStatus.Decommissioned).Select(i => i.Id).ToListAsync(ct);
            var nodeIds = await db.Nodes.Where(n => installations.Contains(n.InstallationId)).Select(n => n.Id).ToListAsync(ct);
            foreach (var chunk in nodeIds.Chunk(200))
            {
                await scope.ServiceProvider.GetRequiredService<NodeEvaluator>().RecordAsync(chunk, "sweep", ct);
            }

            foreach (var chunk in installations.Chunk(100))
            {
                written += await scope.ServiceProvider.GetRequiredService<FleetEvaluator>().RecordAsync(chunk, "sweep", ct);
            }
        }

        return written;
    }
}
