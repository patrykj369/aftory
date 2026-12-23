// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Advisories;

public sealed record CorrelationResult(int Releases, int Found, int Changed, int Resolved, int Submitted);

/// <summary>
/// Compares one organisation's current SBOMs with the local advisory cache (PSCP-090, docs/68 §3, FR-081/082). Runs in the
/// organisation's job scope; nothing leaves the installation. For each release it touches, it compares every component of
/// the release's current SBOM revision (transitive dependencies included, the SBOM lists them flat) with the packages the
/// advisories name, records what changed as match events, and passes matched and confirmed findings to the Finding
/// Registry as scanner "aftory-advisories". It never writes an assessment, evidence or a node state.
/// </summary>
public sealed class AdvisoryCorrelator(AftoryDbContext db, ITenantScope scope, FindingImports findings, Alerts.AlertTrigger alerts, AdvisoryOptions options,
    SbomPlatforms platforms, IClock clock)
{
    public const string Scanner = "aftory-advisories";
    public const string ImportPrefix = "aftory-advisories-";

    /// <summary>Correlation re-reads this much before its watermarks: writes that committed late are not missed.</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(5);

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Advisory correlation used outside a tenant scope.");

    public async Task<CorrelationResult> RunAsync(CancellationToken ct)
    {
        if (options.ComparesProducts)
        {
            await platforms.ReadNewAsync(ct);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One correlation per organisation at a time; a second job waits and then finds nothing new.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"advisories:" + Tenant.ToString("N")}, 0))", ct);
        var now = clock.UtcNow;
        var state = await db.AdvisoryCorrelationStates.SingleOrDefaultAsync(ct);
        if (state is null)
        {
            state = new AdvisoryCorrelationState { TenantId = Tenant, AdvisoryWatermark = DateTimeOffset.UnixEpoch, SbomWatermark = DateTimeOffset.UnixEpoch };
            db.AdvisoryCorrelationStates.Add(state);
        }

        var advisoryMax = await db.Advisories.MaxAsync(a => (DateTimeOffset?)a.UpdatedAt, ct);
        var current = await CurrentRevisionsAsync(ct);
        var full = state.FullRequested || state.LastFullAt is null || state.LastFullAt < now - TimeSpan.FromHours(Math.Max(1, options.FullCorrelationHours));

        HashSet<Guid> touched;
        if (full)
        {
            touched = [.. current.Keys];
        }
        else
        {
            touched = [.. current.Where(c => c.Value.ImportedAt > state.SbomWatermark - Overlap).Select(c => c.Key)];
            var since = state.AdvisoryWatermark - Overlap;
            var changed = await db.Advisories.Where(a => a.UpdatedAt > since).Select(a => a.Id).ToListAsync(ct);
            if (changed.Count > 0)
            {
                // Releases with a component one of the changed advisories names, and releases that had a match with one.
                var keys = (await db.AdvisoryPackages.Where(p => changed.Contains(p.AdvisoryId)).Select(p => new { p.Ecosystem, p.Name }).Distinct().ToListAsync(ct))
                    .Select(k => (k.Ecosystem, k.Name)).ToHashSet();
                var releaseOf = current.ToDictionary(c => c.Value.RevisionId, c => c.Key);
                foreach (var batch in releaseOf.Keys.Chunk(500))
                {
                    var rows = await db.SbomComponents.AsNoTracking().Where(c => batch.Contains(c.RevisionId) && c.Purl != null)
                        .Select(c => new { c.RevisionId, c.Purl }).ToListAsync(ct);
                    foreach (var row in rows)
                    {
                        if (PackageUrl.Parse(row.Purl) is { } p && keys.Contains((p.Ecosystem, p.Name)))
                        {
                            touched.Add(releaseOf[row.RevisionId]);
                        }
                    }

                    var products = await db.SbomPlatformComponents.AsNoTracking().Where(c => batch.Contains(c.RevisionId))
                        .Select(c => new { c.RevisionId, c.Product }).ToListAsync(ct);
                    touched.UnionWith(products.Where(p => keys.Contains((Cpe.Ecosystem, p.Product))).Select(p => releaseOf[p.RevisionId]));
                }

                touched.UnionWith(await db.AdvisoryMatches.Where(m => changed.Contains(m.AdvisoryId)).Select(m => m.ReleaseId).Distinct().ToListAsync(ct));
            }
        }

        var total = new CorrelationResult(0, 0, 0, 0, 0);
        foreach (var release in touched.Order())
        {
            var (revisionId, _) = current.TryGetValue(release, out var c) ? c : (Guid.Empty, DateTimeOffset.MinValue);
            var r = await CorrelateReleaseAsync(release, revisionId, now, ct);
            total = new(total.Releases + 1, total.Found + r.Found, total.Changed + r.Changed, total.Resolved + r.Resolved, total.Submitted + r.Submitted);
        }

        // Alerts follow the matches (PSCP-091): every change, and every full pass (KEV/EPSS or rules may have changed).
        if (full || total.Found + total.Changed + total.Resolved > 0)
        {
            await alerts.QueueAsync(ct);
        }

        state.AdvisoryWatermark = advisoryMax ?? state.AdvisoryWatermark;
        state.SbomWatermark = current.Count == 0 ? state.SbomWatermark : current.Values.Max(v => v.ImportedAt);
        state.LastRunAt = now;
        if (full)
        {
            state.LastFullAt = now;
            state.FullRequested = false;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return total;
    }

    /// <summary>Release id → its current (newest) SBOM revision and when that revision was imported.</summary>
    private async Task<Dictionary<Guid, (Guid RevisionId, DateTimeOffset ImportedAt)>> CurrentRevisionsAsync(CancellationToken ct) =>
        (await db.SbomRevisions.AsNoTracking()
            .Where(r => r.Revision == db.SbomRevisions.Where(x => x.ReleaseId == r.ReleaseId).Max(x => x.Revision))
            .Select(r => new { r.ReleaseId, r.Id, r.ImportedAt }).ToListAsync(ct))
        .ToDictionary(r => r.ReleaseId, r => (r.Id, r.ImportedAt));

    // Key: what identifies the component, its package URL, or its CPE when it has none.
    private sealed record Hit(Advisory Advisory, PackageCoordinates Component, string Key, MatchVerdict Verdict);

    private async Task<(int Found, int Changed, int Resolved, int Submitted)> CorrelateReleaseAsync(Guid releaseId, Guid revisionId, DateTimeOffset now,
        CancellationToken ct)
    {
        var hits = new Dictionary<(Guid Advisory, string Key), Hit>();
        if (revisionId != Guid.Empty)
        {
            var components = (await db.SbomComponents.AsNoTracking().Where(c => c.RevisionId == revisionId && c.Purl != null).Select(c => c.Purl!).ToListAsync(ct))
                .Where(p => p.Length <= 500)
                .Select(p => (Purl: p, Coordinates: PackageUrl.Parse(p)))
                .Where(x => x.Coordinates is not null)
                .Select(x => (Key: x.Purl, Coordinates: x.Coordinates!, x.Coordinates!.Version))
                .ToList();
            components.AddRange((await db.SbomPlatformComponents.AsNoTracking().Where(c => c.RevisionId == revisionId).OrderBy(c => c.Ordinal).ToListAsync(ct))
                .DistinctBy(c => (c.Cpe, c.Version))
                .Select(c => (c.Cpe, new PackageCoordinates("cpe", Cpe.Ecosystem, c.Product, c.Name, c.Version ?? Cpe.Parse(c.Cpe)?.Version),
                    SbomPlatforms.ComparedVersion(c))));
            var ecosystems = components.Select(c => c.Coordinates.Ecosystem).Distinct().ToList();
            var names = components.Select(c => c.Coordinates.Name).Distinct().ToList();
            var packages = new List<AdvisoryPackage>();
            foreach (var batch in names.Chunk(1000))
            {
                packages.AddRange(await db.AdvisoryPackages.AsNoTracking().Where(p => ecosystems.Contains(p.Ecosystem) && batch.Contains(p.Name)).ToListAsync(ct));
            }

            var advisoryIds = packages.Select(p => p.AdvisoryId).Distinct().ToList();
            var advisories = await db.Advisories.AsNoTracking().Where(a => advisoryIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
            var byKey = packages.ToLookup(p => (p.Ecosystem, p.Name));
            foreach (var (component, coordinates, version) in components)
            {
                foreach (var package in byKey[(coordinates.Ecosystem, coordinates.Name)])
                {
                    var advisory = advisories[package.AdvisoryId];
                    if (advisory.WithdrawnAt is not null)
                    {
                        continue;
                    }

                    var verdict = AdvisoryRules.Evaluate(coordinates.Ecosystem, OsvRecords.ReadRanges(package.Ranges), package.Versions, version);
                    if (verdict.State is null)
                    {
                        continue;
                    }

                    var key = (advisory.Id, component);
                    // One advisory can name a package twice (two ranges); a match wins over a candidate.
                    if (!hits.TryGetValue(key, out var earlier) || (earlier.Verdict.State == AdvisoryMatchState.Candidate && verdict.State == AdvisoryMatchState.Matched))
                    {
                        hits[key] = new Hit(advisory, coordinates, component, verdict);
                    }
                }
            }
        }

        var existing = await db.AdvisoryMatches.Where(m => m.ReleaseId == releaseId).ToListAsync(ct);
        var elsewhere = KeepOneSource(hits, existing);
        var withdrawn = await db.Advisories.AsNoTracking().Where(a => existing.Select(m => m.AdvisoryId).Contains(a.Id) && a.WithdrawnAt != null)
            .Select(a => a.Id).ToListAsync(ct);
        int found = 0, changed = 0, resolved = 0;
        foreach (var hit in hits.Values)
        {
            var match = existing.SingleOrDefault(m => m.AdvisoryId == hit.Advisory.Id && m.ComponentKey == hit.Key);
            var state = hit.Verdict.State!.Value;
            if (match is null)
            {
                match = new AdvisoryMatch
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = Tenant,
                    ReleaseId = releaseId,
                    AdvisoryId = hit.Advisory.Id,
                    ComponentKey = hit.Key,
                    ComponentName = hit.Component.DisplayName,
                    ComponentVersion = hit.Component.Version,
                    Ecosystem = hit.Component.Ecosystem,
                    State = state,
                    Reason = hit.Verdict.Reason,
                    AdvisoryRevision = hit.Advisory.Revision,
                    SbomRevisionId = revisionId,
                    FirstMatchedAt = now,
                    ChangedAt = now,
                    EvaluatedAt = now,
                };
                db.AdvisoryMatches.Add(match);
                Record(match, null, null);
                found++;
                continue;
            }

            match.EvaluatedAt = now;
            var reviewed = match.State is AdvisoryMatchState.Confirmed or AdvisoryMatchState.Dismissed;
            // A person's decision holds for the revision they saw, as long as the rules still cannot decide.
            if (reviewed && match.AdvisoryRevision == hit.Advisory.Revision && state == AdvisoryMatchState.Candidate)
            {
                match.SbomRevisionId = revisionId;
                continue;
            }

            if (match.State != state || match.Reason != hit.Verdict.Reason || match.AdvisoryRevision != hit.Advisory.Revision
                || match.ComponentVersion != hit.Component.Version)
            {
                var reason = reviewed && match.AdvisoryRevision != hit.Advisory.Revision ? "reopened" : hit.Verdict.Reason;
                match.State = state;
                match.Reason = hit.Verdict.Reason;
                match.AdvisoryRevision = hit.Advisory.Revision;
                match.ComponentVersion = hit.Component.Version;
                match.SbomRevisionId = revisionId;
                match.ChangedAt = now;
                Record(match, null, null, reason);
                changed++;
            }
            else
            {
                match.SbomRevisionId = revisionId;
            }
        }

        foreach (var match in existing.Where(m => m.State != AdvisoryMatchState.Resolved && !hits.ContainsKey((m.AdvisoryId, m.ComponentKey))))
        {
            match.State = AdvisoryMatchState.Resolved;
            match.Reason = withdrawn.Contains(match.AdvisoryId) ? "withdrawn" : elsewhere.Contains((match.AdvisoryId, match.ComponentKey)) ? "other_source" : "sbom_changed";
            match.ChangedAt = now;
            match.EvaluatedAt = now;
            match.SbomRevisionId = revisionId == Guid.Empty ? match.SbomRevisionId : revisionId;
            Record(match, null, null);
            resolved++;
        }

        await db.SaveChangesAsync(ct);
        var submitted = await SubmitAsync(releaseId, revisionId, now, ct) ? 1 : 0;
        return (found, changed, resolved, submitted);
    }

    /// <summary>
    /// NVD and MSRC both describe a Microsoft CVE; one product with one CVE is one match, one alert and one finding. A decided
    /// match wins over a candidate, then the source that already has an open match stays, then the vendor comes first.
    /// Returns what was left out.
    /// </summary>
    private static HashSet<(Guid, string)> KeepOneSource(Dictionary<(Guid Advisory, string Key), Hit> hits, List<AdvisoryMatch> existing)
    {
        var dropped = new HashSet<(Guid, string)>();
        var open = existing.Where(m => m.State != AdvisoryMatchState.Resolved).Select(m => (m.AdvisoryId, m.ComponentKey)).ToHashSet();
        foreach (var same in hits.Values.Where(h => h.Component.Ecosystem == Cpe.Ecosystem)
                     .GroupBy(h => (h.Key, OsvRecords.FindingIdentity(h.Advisory.Identifier, h.Advisory.Aliases).Id)).Where(g => g.Count() > 1).ToList())
        {
            foreach (var other in same.OrderBy(h => h.Verdict.State == AdvisoryMatchState.Matched ? 0 : 1)
                         .ThenBy(h => open.Contains((h.Advisory.Id, h.Key)) ? 0 : 1)
                         .ThenBy(h => h.Advisory.Identifier.StartsWith(MsrcRecords.Prefix, StringComparison.Ordinal) ? 0 : 1)
                         .ThenBy(h => h.Advisory.Identifier, StringComparer.Ordinal).Skip(1))
            {
                hits.Remove((other.Advisory.Id, other.Key));
                dropped.Add((other.Advisory.Id, other.Key));
            }
        }

        return dropped;
    }

    public void Record(AdvisoryMatch match, Guid? actor, string? note, string? reason = null) =>
        db.AdvisoryMatchEvents.Add(new AdvisoryMatchEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = match.TenantId,
            MatchId = match.Id,
            At = match.ChangedAt,
            State = match.State,
            Reason = reason ?? match.Reason,
            AdvisoryRevision = match.AdvisoryRevision,
            SbomRevisionId = match.SbomRevisionId,
            Actor = actor,
            Note = note,
        });

    /// <summary>
    /// Passes the release's matched and confirmed findings to the Finding Registry as one findings import v1 document, when
    /// they differ from what was passed last. An empty list after earlier ones is passed too, so the registry marks those
    /// findings "not reported since" (a signal for review, never "fixed").
    /// </summary>
    public async Task<bool> SubmitAsync(Guid releaseId, Guid revisionId, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await db.AdvisoryMatches.AsNoTracking()
            .Where(m => m.ReleaseId == releaseId && (m.State == AdvisoryMatchState.Matched || m.State == AdvisoryMatchState.Confirmed))
            .Join(db.Advisories.AsNoTracking(), m => m.AdvisoryId, a => a.Id, (m, a) => new { Match = m, Advisory = a })
            .ToListAsync(ct);
        var entries = rows
            .Select(r =>
            {
                var (id, aliases) = OsvRecords.FindingIdentity(r.Advisory.Identifier, r.Advisory.Aliases);
                return new
                {
                    Id = id,
                    Aliases = aliases,
                    r.Match.ComponentKey,
                    r.Match.ComponentName,
                    Version = r.Match.ComponentVersion ?? "unknown",
                    Severity = SnakeWire(r.Advisory.Severity),
                    r.Advisory.Url,
                    Source = $"{r.Advisory.Identifier}@{r.Advisory.Revision.ToString(CultureInfo.InvariantCulture)}",
                };
            })
            .OrderBy(e => e.Id, StringComparer.Ordinal).ThenBy(e => e.ComponentKey, StringComparer.Ordinal).ToList();

        var last = await db.FindingImports.AsNoTracking().Where(i => i.ReleaseId == releaseId && i.SourceImportId.StartsWith(ImportPrefix))
            .OrderByDescending(i => i.CreatedAt).Select(i => i.SourceImportId).FirstOrDefaultAsync(ct);
        if (entries.Count == 0 && last is null)
        {
            return false;
        }

        var canonical = JsonSerializer.Serialize(entries.Select(e => new object[] { e.Id, e.ComponentKey, e.Version, e.Severity, e.Source }), JsonSerializerOptions.Web);
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))[..16];
        if (last is not null && last.StartsWith($"{ImportPrefix}{digest}-", StringComparison.Ordinal))
        {
            return false;
        }

        var release = await db.Releases.AsNoTracking().Where(r => r.Id == releaseId).Select(r => r.ExternalId).SingleAsync(ct);
        var sbomDigest = revisionId == Guid.Empty ? null
            : await db.SbomRevisions.AsNoTracking().Where(r => r.Id == revisionId).Select(r => r.DocumentSha256).SingleOrDefaultAsync(ct);
        var document = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["importId"] = $"{ImportPrefix}{digest}-{now.UtcDateTime.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)}",
            ["releaseExternalId"] = release,
            ["scanner"] = new JsonObject { ["name"] = Scanner, ["version"] = AftoryVersion.Current, ["database"] = entries.Any(e => !e.ComponentKey.StartsWith("pkg:", StringComparison.Ordinal)) ? "osv, nvd, msrc" : "osv" },
            ["scannedAt"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["findings"] = new JsonArray([.. entries.Select(e =>
            {
                var finding = new JsonObject
                {
                    ["vulnerabilityId"] = e.Id,
                    ["component"] = e.ComponentKey.StartsWith("pkg:", StringComparison.Ordinal)
                        ? new JsonObject { ["purl"] = e.ComponentKey, ["name"] = e.ComponentName, ["version"] = e.Version }
                        : new JsonObject { ["name"] = e.ComponentName, ["version"] = e.Version },
                    ["severity"] = e.Severity,
                    ["sourceFindingId"] = e.Source,
                };
                if (e.Aliases.Count > 0)
                {
                    finding["aliases"] = new JsonArray([.. e.Aliases.Take(50).Select(a => (JsonNode)a)]);
                }

                if (e.Url is not null)
                {
                    finding["advisoryUrl"] = e.Url;
                }

                return (JsonNode)finding;
            })]),
        };
        if (sbomDigest is not null)
        {
            document["sbomDocumentDigest"] = sbomDigest;
        }

        var result = await findings.SubmitAsync(releaseId, Encoding.UTF8.GetBytes(document.ToJsonString()), null, ct);
        return result.Outcome == FindingSubmitOutcome.Queued;
    }

    private static string SnakeWire(AdvisorySeverity severity) => severity switch
    {
        AdvisorySeverity.Critical => "critical",
        AdvisorySeverity.High => "high",
        AdvisorySeverity.Medium => "medium",
        AdvisorySeverity.Low => "low",
        _ => "unknown",
    };
}

/// <summary>Runs <see cref="AdvisoryCorrelator"/> for the job's organisation.</summary>
public sealed class AdvisoryCorrelationHandler(AdvisoryCorrelator correlator) : IJobHandler
{
    public const string JobType = "advisories.correlate";

    public string Type => JobType;

    public Task HandleAsync(Job job, CancellationToken ct) => correlator.RunAsync(ct);
}

/// <summary>
/// Queues a correlation for each organisation with something new: a new or changed advisory, a new SBOM revision, a full
/// comparison that is due or that a person asked for (docs/68 §3). One worker at a time
/// (<see cref="WorkerLocks.Periodic.AdvisoryCorrelation"/>); at most one waiting correlation per organisation.
/// </summary>
public sealed class AdvisoryCorrelationScheduler(IServiceScopeFactory scopes, AdvisoryOptions options, IClock clock)
{
    public async Task<int> EnqueueDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        List<(Guid Tenant, string Key)> due;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var sboms = await db.SbomRevisions.IgnoreQueryFilters().GroupBy(r => r.TenantId)
                .Select(g => new { Tenant = g.Key, Newest = g.Max(r => r.ImportedAt) }).ToListAsync(ct);
            var states = await db.AdvisoryCorrelationStates.IgnoreQueryFilters().ToDictionaryAsync(s => s.TenantId, ct);
            var waiting = (await db.Jobs.IgnoreQueryFilters()
                .Where(j => j.Type == AdvisoryCorrelationHandler.JobType && (j.State == JobState.Queued || j.State == JobState.Running || j.State == JobState.Failed))
                .Select(j => j.TenantId).ToListAsync(ct)).ToHashSet();
            var advisoryMax = await db.Advisories.MaxAsync(a => (DateTimeOffset?)a.UpdatedAt, ct);
            var fullEvery = TimeSpan.FromHours(Math.Max(1, options.FullCorrelationHours));
            due = [.. sboms.Where(s => !waiting.Contains(s.Tenant))
                .Where(s => !states.TryGetValue(s.Tenant, out var st) || st.FullRequested || st.LastFullAt is null || st.LastFullAt < now - fullEvery
                    || s.Newest > st.SbomWatermark || (advisoryMax is { } a && a > st.AdvisoryWatermark))
                .Select(s => (s.Tenant, string.Join(':', "advisories",
                    Ticks(states.GetValueOrDefault(s.Tenant)?.LastRunAt), Ticks(advisoryMax), Ticks(s.Newest),
                    states.GetValueOrDefault(s.Tenant)?.FullRequested == true ? "full" : "changes")))];
        }

        foreach (var (tenant, key) in due)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "scheduler:advisories", null);
            await scope.ServiceProvider.GetRequiredService<JobScheduler>().EnqueueAsync(tenant, AdvisoryCorrelationHandler.JobType, new { }, key, ct: ct);
            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().SaveChangesAsync(ct);
        }

        return due.Count;
    }

    private static string Ticks(DateTimeOffset? t) => t?.UtcTicks.ToString(CultureInfo.InvariantCulture) ?? "never";
}
