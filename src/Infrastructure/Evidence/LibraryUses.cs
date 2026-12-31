// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

/// <summary>
/// Remembers which files of its release a process had loaded (docs/108 §2). Reads the accepted observation again after it
/// was stored, so the ingest does not wait; the outbox marks the message processed in the same transaction, so an
/// observation is counted once. An observation that recognised no release says nothing about files of a release.
/// </summary>
public sealed class RecordLoadedFiles(AftoryDbContext db) : IOutboxHandler
{
    public string Type => "evidence.received";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var announced = JsonDocument.Parse(message.Payload);
        var id = announced.RootElement.GetProperty("observationId").GetGuid();
        var o = await db.Observations.AsNoTracking()
            .Where(x => x.Id == id && x.NodeId != null && (x.Kind == EvidenceKinds.Runtime || x.Kind == EvidenceKinds.OfflineRuntime)).SingleOrDefaultAsync(ct);
        var recognition = o is null ? null : await db.ObservationRecognitions.AsNoTracking().Where(r => r.ObservationId == id)
            .OrderByDescending(r => r.RecognisedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        if (o is null || recognition is not { ReleaseId: { } release, Quality: EvidenceQuality.VerifiedObservation or EvidenceQuality.ReviewRequired })
        {
            return;
        }

        using var payload = JsonDocument.Parse(o.Payload);
        var artifacts = IngestEventValidator.ArtifactsOf(payload.RootElement);
        // An assembly stays loaded until its process ends, so one look at a .NET process speaks for all of its life. In the
        // other runtimes the process start is the start of the server, whose workers come and go: there the looks count.
        var from = o.ProcessStartedAt is { } started && artifacts.Any(a => a.Mvid is not null) ? started : o.ObservedAt;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO aftory.process_watches AS w (id, tenant_id, node_id, release_id, source_id, offline_key_id, process_started_at, watched_from, last_look_at, looks)
            VALUES ({Guid.CreateVersion7()}, {o.TenantId}, {o.NodeId}, {release}, {o.SourceId}, {o.OfflineKeyId}, {o.ProcessStartedAt}, {from}, {o.ObservedAt}, 1)
            ON CONFLICT (tenant_id, node_id, release_id, source_id, offline_key_id, process_started_at) DO UPDATE
               SET watched_from = least(w.watched_from, EXCLUDED.watched_from), last_look_at = greatest(w.last_look_at, EXCLUDED.last_look_at), looks = w.looks + 1
            """, ct);
        // Sorted, so two workers with two observations of one node lock the rows in the same order.
        var names = artifacts.Where(a => a.Loaded).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO aftory.loaded_files AS f (id, tenant_id, node_id, release_id, source_id, offline_key_id, name, seen_at, observation_id)
            SELECT gen_random_uuid(), {o.TenantId}, {o.NodeId}, {release}, {o.SourceId}, {o.OfflineKeyId}, n.name, {o.ObservedAt}, {o.Id}
              FROM unnest({names}::text[]) WITH ORDINALITY AS n(name, place)
             ORDER BY n.place
            ON CONFLICT (tenant_id, node_id, release_id, name, source_id, offline_key_id) DO UPDATE
               SET seen_at = EXCLUDED.seen_at, observation_id = EXCLUDED.observation_id
             WHERE EXCLUDED.seen_at < f.seen_at
            """, ct);
    }
}

/// <summary>The libraries behind one vulnerability, and whether they were seen loaded.</summary>
/// <param name="Libraries">Names and versions as the scanners report them, in the releases that were asked about.</param>
/// <param name="Nodes">Per node that may still be affected.</param>
/// <param name="Installations">Per installation that may still be affected.</param>
public sealed record LibraryUseOverview(IReadOnlyList<string> Libraries, IReadOnlyDictionary<Guid, LibraryUseResult> Nodes,
    IReadOnlyDictionary<Guid, LibraryUseResult> Installations)
{
    /// <summary>For a subject no scanner names a library for, such as a known issue.</summary>
    public static LibraryUseOverview Empty { get; } = new([], new Dictionary<Guid, LibraryUseResult>(), new Dictionary<Guid, LibraryUseResult>());
}

/// <summary>
/// Answers, for one vulnerability, whether the vulnerable library was seen loaded where it is installed (docs/108). It reads
/// results of the evidence engine and never changes them: an affected installation stays affected.
/// </summary>
public sealed class LibraryUses(AftoryDbContext db, JoinedVulnerabilities joined, EvidencePolicies policies)
{
    public async Task<LibraryUseOverview> ForAsync(Guid vulnerabilityId, IReadOnlyCollection<InstallationExposure> exposures, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(exposures);
        // Fixed, not affected and out of scope are decided: whether the library is loaded there changes nothing.
        var open = exposures.Where(e => e.Result.State is not (InstallationState.Fixed or InstallationState.NotAffected or InstallationState.OutOfScope)).ToList();
        var nodes = open.SelectMany(e => e.Nodes.Where(Open)).ToList();
        var releases = nodes.Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().ToList();
        var ids = (await joined.GroupAsync(vulnerabilityId, ct)).Ids;
        var findings = await db.Findings.AsNoTracking().Where(f => ids.Contains(f.VulnerabilityId) && releases.Contains(f.ReleaseId))
            .Select(f => new { f.ReleaseId, f.ComponentPurl, f.ComponentName, f.ComponentVersion }).Distinct().ToListAsync(ct);
        var named = findings.Select(f => f.ReleaseId).Distinct().ToList();
        var filesOf = (await db.ReleaseArtifacts.AsNoTracking().Where(a => named.Contains(a.ReleaseId))
            .Select(a => new { a.ReleaseId, a.Name, a.Components }).ToListAsync(ct)).ToLookup(a => a.ReleaseId, a => new ReleaseFile(a.Name, a.Components));
        var libraries = findings.GroupBy(f => f.ReleaseId).ToDictionary(g => g.Key,
            g => g.Select(f => f.ComponentPurl).Distinct().Select(p => LibraryFiles.Of(p, [.. filesOf[g.Key]])).ToList());

        var policy = await policies.CurrentAsync(ct);
        var nodeIds = nodes.Select(n => n.NodeId).ToList();
        var names = libraries.Values.SelectMany(l => l).SelectMany(l => l.Files).Distinct().ToList();
        var watches = await db.ProcessWatches.AsNoTracking().Where(w => nodeIds.Contains(w.NodeId) && named.Contains(w.ReleaseId)
            && (w.OfflineKeyId == null || policy.SignedOfflineReports)).ToListAsync(ct);
        // The name comes from the sender and the release from the manifest: they compare without case, as recognition does.
        var lower = names.Select(n => n.ToLowerInvariant()).Distinct().ToList();
#pragma warning disable CA1304, CA1311, CA1862 // Translated to lower() in PostgreSQL.
        var loaded = lower.Count == 0 ? [] : await db.LoadedFiles.AsNoTracking().Where(l => nodeIds.Contains(l.NodeId) && named.Contains(l.ReleaseId)
            && lower.Contains(l.Name.ToLower()) && (l.OfflineKeyId == null || policy.SignedOfflineReports)).ToListAsync(ct);
#pragma warning restore CA1304, CA1311, CA1862
        var installationOf = open.SelectMany(e => e.Nodes.Select(n => (n.NodeId, e.Installation.Installation.Id))).ToDictionary(x => x.NodeId, x => x.Id);
        var trust = await ObservationTrust.ReadAsync(db, installationOf, [.. watches.Select(w => w.SourceId).Distinct()],
            [.. watches.Select(w => w.OfflineKeyId).OfType<Guid>().Distinct()], ct);
        var watched = watches.Where(w => trust.Holds(w.SourceId, w.NodeId, w.OfflineKeyId)).ToLookup(w => (w.NodeId, w.ReleaseId));
        var seen = loaded.Where(l => trust.Holds(l.SourceId, l.NodeId, l.OfflineKeyId)).ToLookup(l => (l.NodeId, l.ReleaseId));

        var byNode = nodes.ToDictionary(n => n.NodeId, n =>
        {
            if (n.Evidence.Result.ReleaseId is not { } release)
            {
                return new LibraryUseResult(LibraryUseState.Unknown, LibraryUseReasons.ReleaseUnknown, TimeSpan.Zero);
            }

            return libraries.TryGetValue(release, out var found)
                ? LibraryUse.Combine([.. found.Select(f => LibraryUse.Of(f, [.. seen[(n.NodeId, release)]], [.. watched[(n.NodeId, release)]]))])!
                : new LibraryUseResult(LibraryUseState.Unknown, LibraryUseReasons.LibraryNotNamed, TimeSpan.Zero);
        });
        var byInstallation = open.ToDictionary(e => e.Installation.Installation.Id, e =>
        {
            var parts = e.Nodes.Where(Open).Select(n => byNode[n.NodeId]).ToList();
            // A server nobody listed could have it loaded, so its absence elsewhere says nothing about the installation.
            if (e.Installation.Topology.BlocksFixConfirmation || parts.Count == 0)
            {
                parts.Add(new(LibraryUseState.Unknown, LibraryUseReasons.ServersNotConfirmed, TimeSpan.Zero));
            }

            return LibraryUse.Combine(parts)!;
        });
        return new([.. findings.Select(f => $"{f.ComponentName} {f.ComponentVersion}".Trim()).Distinct().Order(StringComparer.Ordinal)], byNode, byInstallation);
    }

    private static bool Open(NodeExposure n) => n.Verdict.State is not (OperationalState.Fixed or OperationalState.NotAffected or OperationalState.OutOfScope);
}
