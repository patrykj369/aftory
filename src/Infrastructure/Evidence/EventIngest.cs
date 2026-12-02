// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

public enum IngestOutcome
{
    /// <summary>Stored now: accepted or quarantined (202).</summary>
    Stored,
    /// <summary>Same event id and same content as an earlier event: its receipt again (200).</summary>
    Duplicate,
    /// <summary>Same event id with other content (409, audited as an alert).</summary>
    Conflict,
    /// <summary>The source may not say this (403, audited, nothing stored).</summary>
    Denied,
}

/// <summary>Why a source was refused, in wire spelling.</summary>
public static class IngestDenials
{
    public const string SourceNotActive = "source_not_active";
    public const string KindNotAllowed = "kind_not_allowed";
    public const string OutOfScope = "out_of_scope";
}

public sealed record IngestResult(IngestOutcome Outcome, Observation? Observation, string? Denial = null);

/// <summary>
/// Takes one validated event from an authenticated source (FR-041, FR-070, docs/06 §4). Duplicates return the earlier
/// receipt; a reused event id with other content is a conflict. A source that is not active, a kind it may not send and a
/// node outside its scope are refused and audited (T-SEC-02). Everything else is stored, append-only, and judged against
/// the current policy: problems with time or identity put it in quarantine (T-EV-04), where it never counts as evidence.
/// </summary>
public sealed class EventIngest(AftoryDbContext db, SourceDirectory directory, EvidencePolicies policies, AuditLog audit, Outbox outbox, IClock clock)
{
    public async Task<IngestResult> IngestAsync(Source source, SourceCredential credential, IngestEvent evt, CancellationToken ct)
    {
        if (await RepeatAsync(source, evt, ct) is { } repeat)
        {
            return repeat;
        }

        if (source.Status != SourceStatus.Active || !SourceDirectory.Permits(source, evt.Kind))
        {
            return await DenyAsync(source, evt, source.Status != SourceStatus.Active ? IngestDenials.SourceNotActive : IngestDenials.KindNotAllowed, ct);
        }

        var node = await directory.ResolveNodeAsync(source.Id, evt.InstallationExternalId, evt.NodeExternalId, ct);
        if (node.Status == NodeResolutionStatus.OutOfScope)
        {
            return await DenyAsync(source, evt, IngestDenials.OutOfScope, ct);
        }

        var policy = await policies.CurrentAsync(ct);
        // PostgreSQL keeps microseconds: the receipt of a retry must equal the first one.
        var now = new DateTimeOffset(clock.UtcNow.UtcTicks / 10 * 10, TimeSpan.Zero);
        var resolved = node.Status == NodeResolutionStatus.Resolved;
        var decommissioned = resolved && await db.Nodes.AnyAsync(n => n.Id == node.NodeId && n.Status == UnitStatus.Decommissioned, ct);
        var reasons = Judge(evt, node.Status, decommissioned, policy, now);
        var observation = new Observation
        {
            Id = Guid.CreateVersion7(),
            TenantId = source.TenantId,
            SourceId = source.Id,
            EventId = evt.EventId,
            ContentHash = evt.ContentHash,
            Kind = evt.Kind,
            InstallationExternalId = evt.InstallationExternalId,
            NodeExternalId = evt.NodeExternalId,
            // A mismatched mapping is not trusted: the record keeps the ids the sender used, not a guess.
            InstallationId = resolved ? node.InstallationId : null,
            NodeId = resolved ? node.NodeId : null,
            ResolvedVia = resolved ? node.Via : null,
            ObservedAt = evt.ObservedAt,
            ReceivedAt = now,
            ProcessStartedAt = evt.ProcessStartedAt,
            Method = evt.Method,
            ClaimedReleaseExternalId = evt.ClaimedReleaseExternalId,
            Validation = reasons.Count == 0 ? EvidenceValidation.Accepted : EvidenceValidation.Quarantined,
            ValidationReasons = reasons,
            SourceTrustRevision = source.TrustRevision,
            PolicyRevision = policy.Revision,
            CredentialId = credential.Id,
            Payload = evt.CanonicalPayload,
        };
        db.Observations.Add(observation);
        var announcement = new { observationId = observation.Id, observation.Kind, observation.NodeId, observation.InstallationId, observation.ObservedAt };
        if (reasons.Count == 0)
        {
            outbox.Add("evidence.received", source.TenantId, announcement);
        }
        else
        {
            audit.Add("ingest.quarantined", source.TenantId, AuditOutcome.Succeeded, "observation", observation.Id.ToString(),
                new { sourceId = source.Id, evt.EventId, evt.Kind, reasons });
            outbox.Add("evidence.quarantined", source.TenantId, announcement);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent retry of the same event won the insert: answer as if this request came second.
            db.ChangeTracker.Clear();
            return await RepeatAsync(source, evt, ct) ?? throw new InvalidOperationException("Unique violation without a stored event.", ex);
        }

        return new IngestResult(IngestOutcome.Stored, observation);
    }

    /// <summary>Quarantine reasons for an event whose source and scope are already fine; empty means accepted.</summary>
    public static List<string> Judge(IngestEvent evt, NodeResolutionStatus node, bool decommissioned, EvidencePolicy policy, DateTimeOffset now)
    {
        var reasons = new List<string>();
        if (node == NodeResolutionStatus.Unmapped)
        {
            reasons.Add(QuarantineReasons.NodeUnknown);
        }
        else if (node == NodeResolutionStatus.Mismatch)
        {
            reasons.Add(QuarantineReasons.IdentityMismatch);
        }
        else if (decommissioned && evt.Kind != EvidenceKinds.Change)
        {
            reasons.Add(QuarantineReasons.NodeDecommissioned);
        }

        var latest = now.AddSeconds(policy.FutureToleranceSeconds);
        if (evt.ObservedAt > latest || evt.ProcessStartedAt > latest)
        {
            reasons.Add(QuarantineReasons.ObservedInFuture);
        }

        if (evt.ProcessStartedAt > evt.ObservedAt)
        {
            reasons.Add(QuarantineReasons.ProcessStartAfterObservation);
        }

        if (evt.Kind is EvidenceKinds.Runtime or EvidenceKinds.OfflineRuntime
            && !policy.RuntimeMethods.Contains(evt.Method ?? "", StringComparer.Ordinal))
        {
            reasons.Add(QuarantineReasons.MethodNotInPolicy);
        }

        return reasons;
    }

    /// <summary>Recent observations of one source, newest first (the source page, PSCP-021).</summary>
    public Task<List<Observation>> RecentAsync(Guid sourceId, string? validation, int limit, CancellationToken ct)
    {
        var query = db.Observations.AsNoTracking().Where(o => o.SourceId == sourceId);
        foreach (var v in Enum.GetValues<EvidenceValidation>())
        {
            if (validation is not null && Persistence.Configurations.SnakeEnumPublic.ToWire(v) == validation)
            {
                query = query.Where(o => o.Validation == v);
            }
        }

        return query.OrderByDescending(o => o.ReceivedAt).ThenByDescending(o => o.Id).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
    }

    private async Task<IngestResult?> RepeatAsync(Source source, IngestEvent evt, CancellationToken ct)
    {
        var earlier = await db.Observations.AsNoTracking().SingleOrDefaultAsync(o => o.SourceId == source.Id && o.EventId == evt.EventId, ct);
        if (earlier is null)
        {
            return null;
        }

        if (earlier.ContentHash == evt.ContentHash)
        {
            return new IngestResult(IngestOutcome.Duplicate, earlier);
        }

        // FR-070: a reused id with other content is either a bug or a replay with tampering; either way someone must look.
        await audit.AppendAsync("ingest.conflict", source.TenantId, AuditOutcome.Denied, "observation", earlier.Id.ToString(),
            new { sourceId = source.Id, evt.EventId, storedHash = earlier.ContentHash, receivedHash = evt.ContentHash }, ct);
        return new IngestResult(IngestOutcome.Conflict, earlier);
    }

    private async Task<IngestResult> DenyAsync(Source source, IngestEvent evt, string reason, CancellationToken ct)
    {
        await audit.AppendAsync("ingest.denied", source.TenantId, AuditOutcome.Denied, "source", source.Id.ToString(),
            new { reason, evt.EventId, evt.Kind, evt.InstallationExternalId, evt.NodeExternalId }, ct);
        return new IngestResult(IngestOutcome.Denied, null, reason);
    }
}

/// <summary>Limits of the ingest API (FR-070, T-SEC-05), from the "Ingest" configuration section.</summary>
public sealed class IngestOptions
{
    /// <summary>One event; a runtime manifest of 5000 artifacts fits comfortably.</summary>
    public int MaxEventBytes { get; init; } = 1024 * 1024;
    /// <summary>Per source, as a token bucket refilled every second; a burst up to this many is allowed.</summary>
    public int EventsPerMinute { get; init; } = 600;
}
