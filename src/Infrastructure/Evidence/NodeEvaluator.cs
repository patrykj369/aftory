// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

/// <summary>The engine's result for a node, computed now, with the policy revision it used.</summary>
public sealed record NodeEvidence(Guid NodeId, Guid InstallationId, NodeEngineResult Result, int PolicyRevision, DateTimeOffset EvaluatedAt);

/// <summary>
/// Runs the node engine over stored observations (PSCP-023). Events, policy changes, changes of source trust and of the
/// installed base record a new evaluation when the result changes (FR-045 history).
/// </summary>
/// <remarks>
/// Reads (<see cref="CurrentAsync"/>) start from the newest recorded evaluation of each node and judge its validity at
/// the moment of reading (PSCP-065): an expired observation is never shown as current even when no background job ran
/// (FR-046, T-EV-07). A node without any record and without a waiting event has no accepted observation. The engine runs
/// over the observations again only for the nodes where the record cannot answer: another policy revision, a change
/// still waiting in the outbox (new event, trust, scope or policy), a conflict, or an unrecognised observation that
/// expired. The result is the one <see cref="ComputeAsync(IReadOnlyCollection{Guid}, CancellationToken)"/> gives.
/// </remarks>
public sealed class NodeEvaluator(AftoryDbContext db, EvidencePolicies policies, Outbox outbox, IClock clock)
{
    /// <summary>Enough history for the newest observation, the newest change and the conflict window.</summary>
    private const int ObservationsPerNode = 100;

    /// <summary>The state of each node now, for reading: from the recorded evaluation where it answers, else computed.</summary>
    public async Task<Dictionary<Guid, NodeEvidence>> CurrentAsync(IReadOnlyCollection<Guid> nodeIds, CancellationToken ct)
    {
        var result = new Dictionary<Guid, NodeEvidence>();
        if (nodeIds.Count == 0)
        {
            return result;
        }

        var policy = await policies.CurrentAsync(ct);
        var now = clock.UtcNow;
        var nodes = await db.Nodes.AsNoTracking().Where(n => nodeIds.Contains(n.Id))
            .Select(n => new { n.Id, n.InstallationId, n.Status }).ToListAsync(ct);
        var pending = await PendingAsync([.. nodes.Select(n => n.Id)], [.. nodes.Select(n => n.InstallationId).Distinct()], ct);
        var recorded = pending.All ? [] : await LatestAsync([.. nodes.Where(n => n.Status != UnitStatus.Decommissioned).Select(n => n.Id)], ct);
        var compute = new List<Guid>();
        foreach (var node in nodes)
        {
            var settled = !pending.All && !pending.Nodes.Contains(node.Id) && !pending.Installations.Contains(node.InstallationId);
            NodeEngineResult? answer = node.Status == UnitStatus.Decommissioned ? NodeEngine.Evaluate([], policy, decommissioned: true, now)
                : !settled ? null
                // Every accepted observation is announced and recorded, so a settled node without a record has none.
                : !recorded.TryGetValue(node.Id, out var e) ? NodeEngine.Evaluate([], policy, decommissioned: false, now)
                : e.PolicyRevision == policy.Revision && e.Algorithm == NodeEngine.Algorithm && e.State != NodeEvidenceState.Decommissioned
                    ? NodeEngine.Project(new NodeEngineResult(e.State, e.ReleaseId, e.ValidUntil, e.Reasons, e.InputObservationIds), now)
                : null;
            if (answer is null)
            {
                compute.Add(node.Id);
            }
            else
            {
                result[node.Id] = new NodeEvidence(node.Id, node.InstallationId, answer, policy.Revision, now);
            }
        }

        foreach (var (id, evidence) in await ComputeAsync(compute, policy, now, ct))
        {
            result[id] = evidence;
        }

        ComputedOnLastRead = compute.Count;
        return result;
    }

    /// <summary>How many nodes the last <see cref="CurrentAsync"/> of this instance had to compute from observations (diagnostics, tests).</summary>
    public int ComputedOnLastRead { get; private set; }

    /// <summary>The newest recorded evaluation of each node, chosen in the database along (tenant, node, evaluated_at).</summary>
    private async Task<Dictionary<Guid, NodeEvaluation>> LatestAsync(Guid[] nodeIds, CancellationToken ct)
    {
        if (nodeIds.Length == 0)
        {
            return [];
        }

        var tenant = db.CurrentTenantId;
        return (await db.NodeEvaluations.FromSql($"""
                SELECT e.* FROM unnest({nodeIds}::uuid[]) AS n(id)
                CROSS JOIN LATERAL (
                    SELECT * FROM aftory.node_evaluations x
                    WHERE x.tenant_id = {tenant} AND x.node_id = n.id
                    ORDER BY x.evaluated_at DESC, x.id DESC
                    LIMIT 1) e
                """).AsNoTracking().ToListAsync(ct))
            .ToDictionary(e => e.NodeId);
    }

    /// <summary>
    /// Of the given nodes, those whose recorded evaluation may be behind: an outbox event that re-evaluates them is not
    /// processed yet (the observation and its event commit together, and so do a new evaluation and the processed event).
    /// A pending trust or policy change can touch any node, so then every node is computed. Filtered in the database by
    /// the nodes asked for, so a long backlog (after an outage) costs a scan of the waiting events, not their parsing here.
    /// </summary>
    private async Task<(bool All, HashSet<Guid> Nodes, HashSet<Guid> Installations)> PendingAsync(Guid[] nodeIds, Guid[] installationIds,
        CancellationToken ct)
    {
        // The predicates repeat the partial indexes of migration PendingEventIndexes word for word, so the planner uses them.
        var tenant = db.CurrentTenantId;
        var all = await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM aftory.outbox_messages m
             WHERE m.tenant_id = {tenant} AND m.status IN ('pending', 'quarantined') AND m.type IN ('source.trust_changed', 'policy.changed')) AS "Value"
            """).SingleAsync(ct);
        if (all || nodeIds.Length == 0)
        {
            return (all, [], []);
        }

        var nodes = await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT (m.payload->>'nodeId')::uuid AS "Value" FROM aftory.outbox_messages m
             WHERE m.tenant_id = {tenant} AND m.status IN ('pending', 'quarantined') AND m.type = 'evidence.received'
               AND m.payload->>'nodeId' = ANY({nodeIds.Select(n => n.ToString()).ToArray()})
            """).ToListAsync(ct);
        var installations = await db.Database.SqlQuery<Guid>($"""
            SELECT DISTINCT (m.payload->>'installationId')::uuid AS "Value" FROM aftory.outbox_messages m
             WHERE m.tenant_id = {tenant} AND m.status IN ('pending', 'quarantined') AND m.type = 'installation.scope_changed'
               AND m.payload->>'installationId' = ANY({installationIds.Select(i => i.ToString()).ToArray()})
            """).ToListAsync(ct);
        return (false, [.. nodes], [.. installations]);
    }

    /// <summary>The state of each node computed by the engine over its observations now: what <see cref="RecordAsync"/> records.</summary>
    public async Task<Dictionary<Guid, NodeEvidence>> ComputeAsync(IReadOnlyCollection<Guid> nodeIds, CancellationToken ct) =>
        nodeIds.Count == 0 ? [] : await ComputeAsync(nodeIds, await policies.CurrentAsync(ct), clock.UtcNow, ct);

    private async Task<Dictionary<Guid, NodeEvidence>> ComputeAsync(IReadOnlyCollection<Guid> nodeIds, Domain.Evidence.EvidencePolicy policy,
        DateTimeOffset now, CancellationToken ct)
    {
        var result = new Dictionary<Guid, NodeEvidence>();
        if (nodeIds.Count == 0)
        {
            return result;
        }

        var nodes = await db.Nodes.AsNoTracking().Where(n => nodeIds.Contains(n.Id))
            .Select(n => new { n.Id, n.InstallationId, n.Status, n.TenantId }).ToListAsync(ct);
        var inputs = await InputsAsync(nodes.ToDictionary(n => n.Id, n => (n.InstallationId, n.TenantId)), policy.SignedOfflineReports, ct);
        foreach (var node in nodes)
        {
            var engine = NodeEngine.Evaluate(inputs.GetValueOrDefault(node.Id) ?? [], policy, node.Status == UnitStatus.Decommissioned, now);
            result[node.Id] = new NodeEvidence(node.Id, node.InstallationId, engine, policy.Revision, now);
        }

        return result;
    }

    /// <summary>Evaluates and records the nodes whose result differs from their last recorded evaluation.</summary>
    /// <remarks>
    /// Several workers may handle events about the same node at once (PSCP-082). The nodes are locked for the rest of the
    /// transaction before anything is read, so the second worker computes after the first one committed and finds its
    /// evaluation as the previous one: one change is recorded once, and the newest record is the one computed last.
    /// </remarks>
    public async Task<int> RecordAsync(IReadOnlyCollection<Guid> nodeIds, string trigger, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var recorded = await RecordAsync(nodeIds, trigger, ct);
            await tx.CommitAsync(ct);
            return recorded;
        }

        await WorkerLocks.LockNodesAsync(db, nodeIds, ct);
        var current = await ComputeAsync(nodeIds, ct);
        var ids = current.Keys.ToList();
        // Only the newest evaluation of each node, chosen in the database: a node's history grows with every change.
        var last = (await db.NodeEvaluations.AsNoTracking().Where(e => ids.Contains(e.NodeId))
                .GroupBy(e => e.NodeId).Select(g => g.OrderByDescending(e => e.EvaluatedAt).ThenByDescending(e => e.Id).First()).ToListAsync(ct))
            .ToDictionary(e => e.NodeId);
        var written = 0;
        foreach (var (nodeId, evidence) in current)
        {
            var r = evidence.Result;
            if (last.TryGetValue(nodeId, out var previous) && previous.State == r.State && previous.ReleaseId == r.ReleaseId
                && previous.ValidUntil == r.ValidUntil && previous.PolicyRevision == evidence.PolicyRevision
                && previous.Reasons.SequenceEqual(r.Reasons) && previous.InputObservationIds.SequenceEqual(r.Inputs))
            {
                continue;
            }

            var evaluation = new NodeEvaluation
            {
                Id = Guid.CreateVersion7(),
                TenantId = db.CurrentTenantId,
                NodeId = nodeId,
                Algorithm = NodeEngine.Algorithm,
                PolicyRevision = evidence.PolicyRevision,
                State = r.State,
                ReleaseId = r.ReleaseId,
                ValidUntil = r.ValidUntil,
                Reasons = [.. r.Reasons],
                InputObservationIds = [.. r.Inputs],
                Trigger = trigger,
                EvaluatedAt = evidence.EvaluatedAt,
            };
            db.NodeEvaluations.Add(evaluation);
            outbox.Add("node.evaluated", db.CurrentTenantId, new
            {
                nodeId,
                evidence.InstallationId,
                evaluationId = evaluation.Id,
                state = Persistence.Configurations.SnakeEnumPublic.ToWire(r.State),
                r.ReleaseId,
                previousState = previous is null ? null : Persistence.Configurations.SnakeEnumPublic.ToWire(previous.State),
            });
            written++;
        }

        await db.SaveChangesAsync(ct);
        return written;
    }

    public Task<List<NodeEvaluation>> HistoryAsync(Guid nodeId, int limit, CancellationToken ct) =>
        db.NodeEvaluations.AsNoTracking().Where(e => e.NodeId == nodeId).OrderByDescending(e => e.EvaluatedAt).ThenByDescending(e => e.Id)
            .Take(Math.Clamp(limit, 1, 100)).ToListAsync(ct);

    /// <summary>The approved assessment outcome of a vulnerability for a release; null when none is approved (review required counts as none).</summary>
    public async Task<(Assessment? Assessment, AssessmentOutcome? Outcome)> ApprovedAsync(Guid releaseId, Guid vulnerabilityId, CancellationToken ct)
    {
        var assessment = await db.Assessments.AsNoTracking()
            .Where(a => a.ReleaseId == releaseId && a.VulnerabilityId == vulnerabilityId && a.Status == AssessmentStatus.Approved)
            .OrderByDescending(a => a.Revision).FirstOrDefaultAsync(ct);
        return (assessment, assessment?.Outcome);
    }

    private async Task<Dictionary<Guid, List<EngineObservation>>> InputsAsync(Dictionary<Guid, (Guid Installation, Guid Tenant)> nodes,
        bool signedOfflineReports, CancellationToken ct)
    {
        if (nodes.Count == 0)
        {
            return [];
        }

        var installationOf = nodes.ToDictionary(n => n.Key, n => n.Value.Installation);
        var nodeIds = nodes.Keys.ToArray();
        var tenantIds = nodeIds.Select(n => nodes[n].Tenant).ToArray();
        var relevant = new[] { EvidenceKinds.Runtime, EvidenceKinds.OfflineRuntime, EvidenceKinds.Change, EvidenceKinds.Pipeline };
        // The newest observations of each node, taken in the database along the (tenant, node, observed_at) index: a node
        // collects a heartbeat every few minutes, so reading its whole history for every evaluation grows without bound
        // (PSCP-051, docs/48 §6). Only change and pipeline payloads are read; a runtime payload is not needed here.
        var rows = await db.Observations.FromSql($"""
                SELECT o.* FROM unnest({nodeIds}::uuid[], {tenantIds}::uuid[]) AS n(id, tenant_id)
                CROSS JOIN LATERAL (
                    SELECT * FROM aftory.observations x
                    WHERE x.tenant_id = n.tenant_id AND x.node_id = n.id AND x.validation = 'accepted' AND x.kind = ANY({relevant})
                      AND (x.kind <> 'offline-runtime' OR (x.offline_key_id IS NOT NULL AND {signedOfflineReports}))
                    ORDER BY x.observed_at DESC, x.id DESC
                    LIMIT {ObservationsPerNode}) o
                """)
            .AsNoTracking()
            .Select(o => new
            {
                o.Id,
                NodeId = o.NodeId!.Value,
                o.SourceId,
                o.OfflineKeyId,
                o.Kind,
                o.ObservedAt,
                o.ReceivedAt,
                o.ProcessStartedAt,
                Payload = o.Kind == EvidenceKinds.Runtime || o.Kind == EvidenceKinds.OfflineRuntime ? null : o.Payload,
            })
            .ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToList();
        var recognitions = (await db.ObservationRecognitions.AsNoTracking().Where(r => ids.Contains(r.ObservationId)).ToListAsync(ct))
            .GroupBy(r => r.ObservationId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.RecognisedAt).ThenByDescending(r => r.Id).First());

        // Trust is judged now, not when the event arrived: a suspended source or a narrowed scope drops its observations (T-EV-09).
        var sourceIds = rows.Select(r => r.SourceId).Distinct().ToList();
        var active = (await db.Sources.AsNoTracking().Where(s => sourceIds.Contains(s.Id) && s.Status == Domain.Evidence.SourceStatus.Active)
            .Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        // A scope entry without a node covers the whole installation.
        var scope = (await db.SourceScope.AsNoTracking().Where(e => sourceIds.Contains(e.SourceId))
            .Select(e => new { e.SourceId, e.InstallationId, e.NodeId }).ToListAsync(ct)).Select(e => (e.SourceId, e.InstallationId, e.NodeId)).ToHashSet();
        // A signed offline report whose key was revoked since (compromise, PSCP-062) no longer vouches for anything.
        var keyIds = rows.Where(r => r.OfflineKeyId is not null).Select(r => r.OfflineKeyId!.Value).Distinct().ToList();
        var revoked = keyIds.Count == 0 ? []
            : (await db.OfflineReportKeys.AsNoTracking().Where(k => keyIds.Contains(k.Id) && k.Status == Domain.Evidence.OfflineKeyStatus.Revoked)
                .Select(k => k.Id).ToListAsync(ct)).ToHashSet();
        bool Trusted(Guid source, Guid node, Guid? key) => active.Contains(source) && (key is null || !revoked.Contains(key.Value))
            && (scope.Contains((source, installationOf[node], null)) || scope.Contains((source, installationOf[node], node)));

        return rows.GroupBy(r => r.NodeId).ToDictionary(g => g.Key, g => g.Select(r =>
        {
            var recognition = recognitions.GetValueOrDefault(r.Id);
            return new EngineObservation(r.Id, r.Kind, r.ObservedAt, r.ReceivedAt, r.ProcessStartedAt, recognition?.ReleaseId, recognition?.Quality,
                ChangeTypeOf(r.Kind, r.Payload!), Trusted(r.SourceId, r.NodeId, r.OfflineKeyId));
        }).ToList());
    }

    /// <summary>Change events by their type; a pipeline counts as a change only for a succeeded deployment (docs/05 §4.2).</summary>
    private static string? ChangeTypeOf(string kind, string payload)
    {
        if (kind is EvidenceKinds.Runtime or EvidenceKinds.OfflineRuntime)
        {
            return null;
        }

        using var json = JsonDocument.Parse(payload);
        if (kind == EvidenceKinds.Change && json.RootElement.TryGetProperty("change", out var change))
        {
            return change.GetProperty("type").GetString();
        }

        return kind == EvidenceKinds.Pipeline && json.RootElement.TryGetProperty("pipeline", out var p)
            && p.GetProperty("stage").GetString() == "deployment" && p.GetProperty("result").GetString() == "succeeded"
            ? "deployment"
            : null;
    }
}

/// <summary>Re-evaluates nodes when something they depend on changes (FR-046, T-EV-08/09).</summary>
public sealed class ReevaluateNodes(AftoryDbContext db, NodeEvaluator evaluator, string type) : IOutboxHandler
{
    public string Type => type;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(message.Payload).RootElement;
        List<Guid> nodes = type switch
        {
            "evidence.received" => payload.TryGetProperty("nodeId", out var n) && n.ValueKind == JsonValueKind.String ? [n.GetGuid()] : [],
            "source.trust_changed" => await NodesObservedByAsync(payload.GetProperty("sourceId").GetGuid(), ct),
            "installation.scope_changed" => await db.Nodes.Where(x => x.InstallationId == payload.GetProperty("installationId").GetGuid())
                .Select(x => x.Id).ToListAsync(ct),
            // A new policy can change every node that has observations.
            _ => await db.Observations.Where(o => o.NodeId != null).Select(o => o.NodeId!.Value).Distinct().ToListAsync(ct),
        };
        foreach (var chunk in nodes.Chunk(200))
        {
            await evaluator.RecordAsync(chunk, type, ct);
        }
    }

    private Task<List<Guid>> NodesObservedByAsync(Guid sourceId, CancellationToken ct) =>
        db.Observations.Where(o => o.SourceId == sourceId && o.NodeId != null).Select(o => o.NodeId!.Value).Distinct().ToListAsync(ct);
}
