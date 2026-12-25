// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Advisories;

/// <summary>How a source is doing, decided on read: off, pending (no run yet), ok, degraded (last run failed), stale, failing (never succeeded).</summary>
public enum AdvisorySourceHealth
{
    Off,
    Pending,
    Ok,
    Degraded,
    Stale,
    Failing,
}

public sealed record AdvisorySourceView(AdvisorySource Source, AdvisorySourceHealth Health, AdvisorySyncRun? LastRun);

/// <summary>Components of the current SBOMs by what monitoring can do with them (docs/68 §3).</summary>
public sealed record AdvisoryCoverage(int Releases, int ReleasesWithSbom, int Components, int Compared, int Products, int ListOnly, int NotMonitored);

public sealed record AdvisoryMonitoringStatus(IReadOnlyList<AdvisorySourceView> Sources, AdvisoryCorrelationState? Correlation, JobState? PendingJob,
    IReadOnlyDictionary<AdvisoryMatchState, int> Counts, AdvisoryCoverage Coverage, bool FeedConfigured, bool MirrorConfigured,
    IReadOnlyList<string> Products);

public sealed record AdvisoryMatchView(AdvisoryMatch Match, Advisory Advisory, string ReleaseExternalId, string ReleaseVersion, Guid ProductId, string ProductName);

public sealed record AdvisoryMatchDetail(AdvisoryMatchView View, IReadOnlyList<AdvisoryMatchEvent> Events, IReadOnlyList<AdvisoryRevisionView> Revisions);

public sealed record AdvisoryRevisionView(int Revision, DateTimeOffset ModifiedAt, DateTimeOffset? WithdrawnAt, string DocumentSha256, string SourceId, DateTimeOffset FetchedAt);

public enum AdvisoryReviewOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
}

/// <summary>
/// What an organisation sees of advisory monitoring (PSCP-090, docs/68 §5): the health of the installation's sources, its
/// own correlation and coverage, its matches with their history, and the review of candidates by a person.
/// </summary>
public sealed class AdvisoryMonitoring(AftoryDbContext db, ITenantScope scope, AdvisoryCorrelator correlator, Alerts.AlertTrigger alerts, AdvisoryOptions options, AuditLog audit,
    IClock clock)
{
    private static readonly string[] Compared = ["nuget", "npm", "maven", "pypi", "golang", "cargo", "hex", "pub"];
    private static readonly string[] ListOnly = ["gem", "composer"];

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Advisory monitoring used outside a tenant scope.");

    public AdvisorySourceHealth HealthOf(AdvisorySource s, DateTimeOffset now)
    {
        if (!s.Enabled)
        {
            return AdvisorySourceHealth.Off;
        }

        if (s.LastSuccessAt is null)
        {
            return s.ConsecutiveFailures > 0 ? AdvisorySourceHealth.Failing : AdvisorySourceHealth.Pending;
        }

        if (now - s.LastSuccessAt > TimeSpan.FromMinutes(Math.Max(options.IntervalOf(s.Kind).TotalMinutes * 2, options.StaleAfterMinutes)))
        {
            return AdvisorySourceHealth.Stale;
        }

        return s.ConsecutiveFailures > 0 ? AdvisorySourceHealth.Degraded : AdvisorySourceHealth.Ok;
    }

    public async Task<AdvisoryMonitoringStatus> StatusAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var sources = await db.AdvisorySources.AsNoTracking().OrderBy(s => s.Id).ToListAsync(ct);
        var views = new List<AdvisorySourceView>();
        foreach (var s in sources)
        {
            var run = await db.AdvisorySyncRuns.AsNoTracking().Where(r => r.SourceId == s.Id).OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct);
            views.Add(new AdvisorySourceView(s, HealthOf(s, now), run));
        }

        var state = await db.AdvisoryCorrelationStates.AsNoTracking().SingleOrDefaultAsync(ct);
        var pending = await db.Jobs.AsNoTracking()
            .Where(j => j.Type == AdvisoryCorrelationHandler.JobType && (j.State == JobState.Queued || j.State == JobState.Running || j.State == JobState.Failed))
            .OrderByDescending(j => j.CreatedAt).Select(j => (JobState?)j.State).FirstOrDefaultAsync(ct);
        var counts = (await db.AdvisoryMatches.GroupBy(m => m.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .ToDictionary(c => c.Key, c => c.Count);
        return new AdvisoryMonitoringStatus(views, state, pending, counts, await CoverageAsync(ct), options.Ecosystems.Count > 0 || options.Nvd || options.Msrc,
            !string.IsNullOrWhiteSpace(options.MirrorPath), options.ComparesProducts ? options.ProductKeys : []);
    }

    private async Task<AdvisoryCoverage> CoverageAsync(CancellationToken ct)
    {
        var tenant = Tenant;
        var releases = await db.Releases.CountAsync(ct);
        var withSbom = await db.SbomRevisions.Select(r => r.ReleaseId).Distinct().CountAsync(ct);
        // Grouped by purl type in the database: a large inventory is counted without loading it.
        var rows = await db.Database.SqlQuery<TypeCount>($"""
            SELECT lower(split_part(substr(c.purl, 5), '/', 1)) AS "Type", count(*)::int AS "Count"
              FROM aftory.sbom_components c
              JOIN aftory.sbom_revisions r ON r.id = c.revision_id AND r.tenant_id = c.tenant_id
             WHERE c.tenant_id = {tenant}
               AND r.revision = (SELECT max(x.revision) FROM aftory.sbom_revisions x WHERE x.tenant_id = r.tenant_id AND x.release_id = r.release_id)
               AND c.purl LIKE 'pkg:%'
             GROUP BY 1
            """).ToListAsync(ct);
        var total = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value"
              FROM aftory.sbom_components c
              JOIN aftory.sbom_revisions r ON r.id = c.revision_id AND r.tenant_id = c.tenant_id
             WHERE c.tenant_id = {tenant}
               AND r.revision = (SELECT max(x.revision) FROM aftory.sbom_revisions x WHERE x.tenant_id = r.tenant_id AND x.release_id = r.release_id)
            """).SingleAsync(ct);
        var compared = rows.Where(r => Compared.Contains(r.Type)).Sum(r => r.Count);
        var listOnly = rows.Where(r => ListOnly.Contains(r.Type)).Sum(r => r.Count);
        var followed = options.ComparesProducts ? options.ProductKeys.ToArray() : [];
        var products = followed.Length == 0 ? 0 : await db.SbomPlatformComponents.AsNoTracking()
            .CountAsync(c => followed.Contains(c.Product) && db.SbomRevisions.Any(r => r.Id == c.RevisionId
                && r.Revision == db.SbomRevisions.Where(x => x.ReleaseId == r.ReleaseId).Max(x => x.Revision)), ct);
        return new AdvisoryCoverage(releases, withSbom, total, compared, products, listOnly, total - compared - listOnly - products);
    }

    private sealed record TypeCount(string Type, int Count);

    /// <summary>Matches with their advisory, release and product; filtered on the match before the projection, so it translates to SQL.</summary>
    private IQueryable<AdvisoryMatchView> Views(IQueryable<AdvisoryMatch> matches) =>
        from m in matches
        join a in db.Advisories.AsNoTracking() on m.AdvisoryId equals a.Id
        join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
        join p in db.Products.AsNoTracking() on r.ProductId equals p.Id
        select new AdvisoryMatchView(m, a, r.ExternalId, r.VersionLabel, p.Id, p.Name);

    /// <summary>Matches, newest change first. Without states: the open ones (matched, confirmed, candidate).</summary>
    public async Task<(IReadOnlyList<AdvisoryMatchView> Items, int Total)> MatchesAsync(IReadOnlyCollection<AdvisoryMatchState>? states, Guid? releaseId, int skip,
        int take, CancellationToken ct)
    {
        var wanted = states is { Count: > 0 } ? states.ToList() : [AdvisoryMatchState.Matched, AdvisoryMatchState.Confirmed, AdvisoryMatchState.Candidate];
        var query = db.AdvisoryMatches.AsNoTracking().Where(m => wanted.Contains(m.State));
        if (releaseId is { } release)
        {
            query = query.Where(m => m.ReleaseId == release);
        }

        var total = await query.CountAsync(ct);
        var items = await Views(query.OrderByDescending(m => m.ChangedAt).ThenBy(m => m.Id).Skip(skip).Take(take)).ToListAsync(ct);
        return ([.. items.OrderByDescending(v => v.Match.ChangedAt).ThenBy(v => v.Match.Id)], total);
    }

    public async Task<AdvisoryMatchDetail?> MatchAsync(Guid id, CancellationToken ct)
    {
        var view = await Views(db.AdvisoryMatches.AsNoTracking().Where(m => m.Id == id)).SingleOrDefaultAsync(ct);
        if (view is null)
        {
            return null;
        }

        var events = await db.AdvisoryMatchEvents.AsNoTracking().Where(e => e.MatchId == id).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);
        var revisions = await db.AdvisoryRevisions.AsNoTracking().Where(r => r.AdvisoryId == view.Advisory.Id).OrderByDescending(r => r.Revision)
            .Select(r => new AdvisoryRevisionView(r.Revision, r.ModifiedAt, r.WithdrawnAt, r.DocumentSha256, r.SourceId, r.FetchedAt)).ToListAsync(ct);
        return new AdvisoryMatchDetail(view, events, revisions);
    }

    /// <summary>The advisory as received in one revision, for the record; untrusted text, served as a download only.</summary>
    public async Task<string?> RevisionDocumentAsync(Guid matchId, int revision, CancellationToken ct)
    {
        var advisoryId = await db.AdvisoryMatches.Where(m => m.Id == matchId).Select(m => (Guid?)m.AdvisoryId).SingleOrDefaultAsync(ct);
        return advisoryId is null ? null
            : await db.AdvisoryRevisions.AsNoTracking().Where(r => r.AdvisoryId == advisoryId && r.Revision == revision).Select(r => r.Document).SingleOrDefaultAsync(ct);
    }

    /// <summary>
    /// A person decides a candidate for the advisory revision they saw: confirm (passed to the Finding Registry like a match)
    /// or dismiss (kept, with the reason). A newer revision of the advisory reopens the decision.
    /// </summary>
    public async Task<(AdvisoryReviewOutcome Outcome, string? Detail)> ReviewAsync(Guid id, string? decision, string? note, int? advisoryRevision, Guid actor,
        CancellationToken ct)
    {
        var text = note?.Trim() ?? "";
        if (decision is not ("confirm" or "dismiss"))
        {
            return (AdvisoryReviewOutcome.Invalid, "decision: confirm or dismiss.");
        }

        if (text.Length is 0 or > 500)
        {
            return (AdvisoryReviewOutcome.Invalid, "note: the reason, 1 to 500 characters.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"advisories:" + Tenant.ToString("N")}, 0))", ct);
        var match = await db.AdvisoryMatches.SingleOrDefaultAsync(m => m.Id == id, ct);
        if (match is null)
        {
            return (AdvisoryReviewOutcome.NotFound, null);
        }

        if (match.State != AdvisoryMatchState.Candidate)
        {
            return (AdvisoryReviewOutcome.Conflict, "Only a candidate waits for a decision; this match is no longer one.");
        }

        if (advisoryRevision != match.AdvisoryRevision)
        {
            return (AdvisoryReviewOutcome.Conflict, $"The advisory changed meanwhile: revision {match.AdvisoryRevision} is current. Look at it again.");
        }

        var now = clock.UtcNow;
        match.State = decision == "confirm" ? AdvisoryMatchState.Confirmed : AdvisoryMatchState.Dismissed;
        match.ReviewedBy = actor;
        match.ReviewedAt = now;
        match.ReviewNote = text;
        match.ChangedAt = now;
        correlator.Record(match, actor, text, decision == "confirm" ? "confirmed" : "dismissed");
        audit.Add("advisory_match.reviewed", Tenant, objectType: "advisory_match", objectId: id.ToString(),
            details: new { decision, advisoryRevision = match.AdvisoryRevision, releaseId = match.ReleaseId });
        await alerts.QueueAsync(ct);
        await db.SaveChangesAsync(ct);
        await correlator.SubmitAsync(match.ReleaseId, match.SbomRevisionId, now, ct);
        await tx.CommitAsync(ct);
        return (AdvisoryReviewOutcome.Ok, null);
    }

    /// <summary>"Check now": the next correlation compares every release of the organisation with the advisories stored now.</summary>
    public async Task RequestFullAsync(CancellationToken ct)
    {
        var state = await db.AdvisoryCorrelationStates.SingleOrDefaultAsync(ct);
        if (state is null)
        {
            db.AdvisoryCorrelationStates.Add(new AdvisoryCorrelationState
            {
                TenantId = Tenant,
                AdvisoryWatermark = DateTimeOffset.UnixEpoch,
                SbomWatermark = DateTimeOffset.UnixEpoch,
                FullRequested = true,
            });
        }
        else
        {
            state.FullRequested = true;
        }

        audit.Add("advisory_correlation.requested", Tenant, objectType: "tenant", objectId: Tenant.ToString());
        await db.SaveChangesAsync(ct);
    }
}
