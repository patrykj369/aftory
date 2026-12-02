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

public sealed record ObservationView(Observation Observation, ObservationRecognition? Recognition, string? ReleaseExternalId, string? ReleaseVersionLabel);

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
        ObservationRecognition? recognition = null;
        if (reasons.Count == 0)
        {
            recognition = await RecogniseAsync(observation, evt, now, ct);
            db.ObservationRecognitions.Add(recognition);
        }

        var announcement = new
        {
            observationId = observation.Id,
            observation.Kind,
            observation.NodeId,
            observation.InstallationId,
            observation.ObservedAt,
            releaseId = recognition?.ReleaseId,
            quality = recognition is null ? null : Persistence.Configurations.SnakeEnumPublic.ToWire(recognition.Quality),
        };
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

    /// <summary>
    /// Release recognition for an accepted observation (FR-042/043). Candidates are the releases of the installation's
    /// product that share at least one artifact identity with the observation, so a product with many releases is cheap.
    /// </summary>
    private async Task<ObservationRecognition> RecogniseAsync(Observation observation, IngestEvent evt, DateTimeOffset now, CancellationToken ct)
    {
        List<ReleaseCandidate> candidates = [];
        if (evt.Artifacts.Count > 0 && observation.InstallationId is { } installationId
            && evt.Kind is EvidenceKinds.Runtime or EvidenceKinds.OfflineRuntime)
        {
            var product = await db.Installations.Where(i => i.Id == installationId).Select(i => i.ProductId).SingleAsync(ct);
            var mvids = evt.Artifacts.Where(a => a.Mvid is not null).Select(a => a.Mvid).Distinct().ToList();
            var digests = evt.Artifacts.Where(a => a.Digest is not null).Select(a => a.Digest!).Distinct().ToList();
            var ids = await (from a in db.ReleaseArtifacts
                             join r in db.Releases on a.ReleaseId equals r.Id
                             where r.ProductId == product && ((a.Mvid != null && mvids.Contains(a.Mvid)) || digests.Contains(a.Digest))
                             select r.Id).Distinct().Take(500).ToListAsync(ct);
            var releases = await db.Releases.AsNoTracking().Include(r => r.Artifacts).Where(r => ids.Contains(r.Id)).ToListAsync(ct);
            candidates = [.. releases.Select(r => new ReleaseCandidate(r.Id, r.ExternalId,
                [.. r.Artifacts.Select(a => new ReleaseArtifactIdentity(a.Name, a.Mvid, a.Digest))]))];
        }

        var result = ReleaseRecognition.Recognise(evt.Kind, evt.Artifacts, candidates, evt.ClaimedReleaseExternalId);
        return new ObservationRecognition
        {
            Id = Guid.CreateVersion7(),
            TenantId = observation.TenantId,
            ObservationId = observation.Id,
            Algorithm = ReleaseRecognition.Algorithm,
            Status = result.Status,
            ReleaseId = result.Release?.ReleaseId,
            Quality = result.Quality,
            Reasons = [.. result.Reasons],
            FlaggedArtifacts = [.. result.FlaggedArtifacts],
            RecognisedAt = now,
        };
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

    /// <summary>Recent observations of one source, newest first, each with its newest recognition (the source page).</summary>
    public async Task<List<ObservationView>> RecentAsync(Guid sourceId, string? validation, int limit, CancellationToken ct)
    {
        var query = db.Observations.AsNoTracking().Where(o => o.SourceId == sourceId);
        foreach (var v in Enum.GetValues<EvidenceValidation>())
        {
            if (validation is not null && Persistence.Configurations.SnakeEnumPublic.ToWire(v) == validation)
            {
                query = query.Where(o => o.Validation == v);
            }
        }

        var observations = await query.OrderByDescending(o => o.ReceivedAt).ThenByDescending(o => o.Id).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
        return await ViewsAsync(observations, ct);
    }

    /// <summary>One stored observation with its latest recognition, for the evidence trail (FR-045); null when not this tenant's.</summary>
    public async Task<ObservationView?> FindAsync(Guid observationId, CancellationToken ct)
    {
        var observation = await db.Observations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == observationId, ct);
        return observation is null ? null : (await ViewsAsync([observation], ct))[0];
    }

    private async Task<List<ObservationView>> ViewsAsync(List<Observation> observations, CancellationToken ct)
    {
        var ids = observations.Select(o => o.Id).ToList();
        var recognitions = (await db.ObservationRecognitions.AsNoTracking().Where(r => ids.Contains(r.ObservationId)).ToListAsync(ct))
            .GroupBy(r => r.ObservationId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.RecognisedAt).ThenByDescending(r => r.Id).First());
        var releaseIds = recognitions.Values.Where(r => r.ReleaseId is not null).Select(r => r.ReleaseId!.Value).Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Select(r => new { r.Id, r.ExternalId, r.VersionLabel }).ToDictionaryAsync(r => r.Id, ct);
        return [.. observations.Select(o =>
        {
            var recognition = recognitions.GetValueOrDefault(o.Id);
            var release = recognition?.ReleaseId is { } rid ? releases.GetValueOrDefault(rid) : null;
            return new ObservationView(o, recognition, release?.ExternalId, release?.VersionLabel);
        })];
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
