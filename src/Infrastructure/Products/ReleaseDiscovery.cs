// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Products;

public sealed record DiscoveredArtifact(string Name, Guid? Mvid, string? Digest);

/// <summary>The registered release closest to a discovered build: how many of its artifacts the build has, and which not.</summary>
public sealed record ClosestRelease(Guid ReleaseId, string ReleaseExternalId, int Matching, int Total, IReadOnlyList<string> Differing);

/// <summary>
/// One build seen running in the field that no registered release of the product matched when it was observed. The
/// fingerprint is a SHA-256 over the artifact identities, so the same files on many nodes are one build.
/// </summary>
public sealed record DiscoveredBuild(
    string Fingerprint,
    IReadOnlyList<DiscoveredArtifact> Artifacts,
    IReadOnlyList<string> ClaimedReleaseExternalIds,
    int Observations,
    int Nodes,
    int CurrentOnNodes,
    IReadOnlyList<string> Installations,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    Guid LatestObservationId,
    string? RegisteredAs,
    ClosestRelease? Closest);

public sealed record ReleaseDiscoveryResult(int Days, int Scanned, bool Truncated, IReadOnlyList<DiscoveredBuild> Items);

/// <summary>
/// Release discovery (PSCP-064, docs/62): which builds of a product run at customers without a registered release.
/// Read-only and computed on request from accepted runtime observations whose recognition found no release. Aftory never
/// registers a release from what it saw: a release needs a manifest from the build (FR-042), so a field build cannot
/// confirm itself. The answer tells a person what to register, and whether a release registered since then matches.
/// </summary>
public sealed class ReleaseDiscovery(AftoryDbContext db, IClock clock)
{
    public const int MaxObservations = 5000;
    public const int MaxBuilds = 100;
    private const int MaxListed = 20;

    public async Task<ReleaseDiscoveryResult> DiscoverAsync(Guid productId, int days, CancellationToken ct)
    {
        var since = clock.UtcNow.AddDays(-days);
        var kinds = new[] { EvidenceKinds.Runtime, EvidenceKinds.OfflineRuntime };
        var rows = await (from o in db.Observations.AsNoTracking()
                          join i in db.Installations.AsNoTracking() on o.InstallationId equals i.Id
                          where i.ProductId == productId && o.Validation == EvidenceValidation.Accepted && kinds.Contains(o.Kind)
                              && o.ObservedAt >= since && o.NodeId != null
                          orderby o.ObservedAt descending, o.Id descending
                          select new { o.Id, NodeId = o.NodeId!.Value, o.ObservedAt, o.ClaimedReleaseExternalId, Installation = i.ExternalId })
            .Take(MaxObservations + 1).ToListAsync(ct);
        var truncated = rows.Count > MaxObservations;
        rows = [.. rows.Take(MaxObservations)];

        // The newest recognition of each observation counts (docs/27).
        var ids = rows.Select(r => r.Id).ToList();
        var unknown = (await db.ObservationRecognitions.AsNoTracking().Where(r => ids.Contains(r.ObservationId))
                .Select(r => new { r.ObservationId, r.Status, r.RecognisedAt, r.Id }).ToListAsync(ct))
            .GroupBy(r => r.ObservationId).Select(g => g.OrderByDescending(r => r.RecognisedAt).ThenByDescending(r => r.Id).First())
            .Where(r => r.Status == RecognitionStatus.Unknown).Select(r => r.ObservationId).ToHashSet();
        if (unknown.Count == 0)
        {
            return new(days, rows.Count, truncated, []);
        }

        var unknownIds = unknown.ToList();
        var payloads = await db.Observations.AsNoTracking().Where(o => unknownIds.Contains(o.Id)).Select(o => new { o.Id, o.Payload }).ToDictionaryAsync(o => o.Id, o => o.Payload, ct);
        var fingerprints = new Dictionary<Guid, (string Fingerprint, List<ObservedArtifact> Artifacts)>();
        foreach (var (id, payload) in payloads)
        {
            using var json = JsonDocument.Parse(payload);
            var artifacts = IngestEventValidator.ArtifactsOf(json.RootElement);
            if (artifacts.Count > 0)
            {
                fingerprints[id] = (Fingerprint(artifacts), artifacts);
            }
        }

        // What runs on a node now is its newest runtime observation in the window, recognised or not.
        var newestPerNode = rows.GroupBy(r => r.NodeId).ToDictionary(g => g.Key, g => g.First().Id);
        var groups = rows.Where(r => fingerprints.ContainsKey(r.Id)).GroupBy(r => fingerprints[r.Id].Fingerprint).ToList();
        var candidates = await CandidatesAsync(productId, [.. groups.Select(g => fingerprints[g.First().Id].Artifacts)], ct);

        var builds = groups.Select(g =>
        {
            var newest = g.First();
            var artifacts = fingerprints[newest.Id].Artifacts;
            var nodes = g.Select(r => r.NodeId).Distinct().ToList();
            var recognised = ReleaseRecognition.Recognise(EvidenceKinds.Runtime, artifacts, candidates, null);
            return new DiscoveredBuild(
                g.Key,
                [.. artifacts.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(a => new DiscoveredArtifact(a.Name, a.Mvid, a.Digest))],
                [.. g.Select(r => r.ClaimedReleaseExternalId).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxListed)],
                g.Count(),
                nodes.Count,
                nodes.Count(n => g.Any(r => r.Id == newestPerNode[n])),
                [.. g.Select(r => r.Installation).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxListed)],
                g.Min(r => r.ObservedAt),
                newest.ObservedAt,
                newest.Id,
                recognised.Status == RecognitionStatus.Recognised ? recognised.Release!.ExternalId : null,
                recognised.Status == RecognitionStatus.Recognised ? null : Closest(artifacts, candidates));
        });

        return new(days, rows.Count, truncated,
            [.. builds.OrderByDescending(b => b.CurrentOnNodes).ThenByDescending(b => b.LastSeenAt).ThenBy(b => b.Fingerprint, StringComparer.Ordinal).Take(MaxBuilds)]);
    }

    /// <summary>
    /// The identity of a build: each artifact's name with its MVID, or its SHA-256 when it has none, sorted. Release
    /// recognition decides on the same identities, so two builds with one fingerprint are the same files for Aftory.
    /// </summary>
    public static string Fingerprint(IEnumerable<ObservedArtifact> artifacts)
    {
        var lines = artifacts.Select(a => $"{a.Name.ToLowerInvariant()}|{(a.Mvid is { } m ? m.ToString("D") : a.Digest?.ToLowerInvariant() ?? "")}")
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    internal static ClosestRelease? Closest(IReadOnlyList<ObservedArtifact> observed, IReadOnlyList<ReleaseCandidate> candidates)
    {
        var byName = observed.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return candidates
            .Select(c =>
            {
                var differing = c.Artifacts.Where(a => !Matches(a, byName)).Select(a => a.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
                return new ClosestRelease(c.ReleaseId, c.ExternalId, c.Artifacts.Count - differing.Count, c.Artifacts.Count, [.. differing.Take(MaxListed)]);
            })
            .Where(c => c.Matching > 0)
            .OrderByDescending(c => (double)c.Matching / c.Total).ThenByDescending(c => c.Matching).ThenBy(c => c.ReleaseExternalId, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static bool Matches(ReleaseArtifactIdentity expected, Dictionary<string, ObservedArtifact> byName) =>
        byName.TryGetValue(expected.Name, out var seen) && (expected.Mvid is { } mvid
            ? seen.Mvid == mvid
            : string.Equals(seen.Digest, expected.Digest, StringComparison.OrdinalIgnoreCase));

    /// <summary>The product's releases sharing at least one artifact identity with any discovered build.</summary>
    private async Task<List<ReleaseCandidate>> CandidatesAsync(Guid productId, List<List<ObservedArtifact>> builds, CancellationToken ct)
    {
        var mvids = builds.SelectMany(b => b).Where(a => a.Mvid is not null).Select(a => a.Mvid).Distinct().ToList();
        var digests = builds.SelectMany(b => b).Where(a => a.Digest is not null).Select(a => a.Digest!).Distinct().ToList();
        if (mvids.Count == 0 && digests.Count == 0)
        {
            return [];
        }

        var ids = await (from a in db.ReleaseArtifacts.AsNoTracking()
                         join r in db.Releases.AsNoTracking() on a.ReleaseId equals r.Id
                         where r.ProductId == productId && ((a.Mvid != null && mvids.Contains(a.Mvid)) || digests.Contains(a.Digest))
                         select r.Id).Distinct().Take(500).ToListAsync(ct);
        var releases = await db.Releases.AsNoTracking().Include(r => r.Artifacts).Where(r => ids.Contains(r.Id)).ToListAsync(ct);
        return [.. releases.Select(r => new ReleaseCandidate(r.Id, r.ExternalId, [.. r.Artifacts.Select(a => new ReleaseArtifactIdentity(a.Name, a.Mvid, a.Digest))]))];
    }
}
