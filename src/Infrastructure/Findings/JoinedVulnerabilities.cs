// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Findings;

/// <summary>
/// The records a person joined as one vulnerability; a record nobody joined is a group of its own. <c>ConfirmedAt</c> says,
/// per record other than the primary one, when it was joined.
/// </summary>
public sealed record VulnerabilityGroup(Guid PrimaryId, IReadOnlyDictionary<Guid, DateTimeOffset> ConfirmedAt)
{
    /// <summary>Every record of the group, the primary one first.</summary>
    public IReadOnlyList<Guid> Ids { get; } = [PrimaryId, .. ConfirmedAt.Keys.Order()];

    public bool IsJoined => ConfirmedAt.Count > 0;
}

/// <summary>
/// Reads confirmed identities (ADR-038) and answers, for everything that counts assessments, which one counts for a
/// release (<see cref="AssessmentRules"/>). It only reads; <see cref="VulnerabilityIdentities"/> writes.
/// </summary>
public sealed class JoinedVulnerabilities(AftoryDbContext db)
{
    /// <summary>The group of each record asked about. Two records of one group share the same instance.</summary>
    public async Task<IReadOnlyDictionary<Guid, VulnerabilityGroup>> GroupsAsync(IReadOnlyCollection<Guid> vulnerabilityIds, CancellationToken ct)
    {
        var ids = vulnerabilityIds.Distinct().ToList();
        var primaries = await db.VulnerabilityIdentities.AsNoTracking()
            .Where(i => i.RevokedAt == null && (ids.Contains(i.VulnerabilityId) || ids.Contains(i.PrimaryId))).Select(i => i.PrimaryId).Distinct().ToListAsync(ct);
        var groups = new Dictionary<Guid, VulnerabilityGroup>();
        if (primaries.Count > 0)
        {
            var rows = await db.VulnerabilityIdentities.AsNoTracking().Where(i => i.RevokedAt == null && primaries.Contains(i.PrimaryId))
                .Select(i => new { i.PrimaryId, i.VulnerabilityId, i.ConfirmedAt }).ToListAsync(ct);
            foreach (var g in rows.GroupBy(r => r.PrimaryId))
            {
                var group = new VulnerabilityGroup(g.Key, g.ToDictionary(r => r.VulnerabilityId, r => r.ConfirmedAt));
                foreach (var id in group.Ids)
                {
                    groups[id] = group;
                }
            }
        }

        return ids.ToDictionary(id => id, id => groups.GetValueOrDefault(id) ?? new VulnerabilityGroup(id, new Dictionary<Guid, DateTimeOffset>()));
    }

    public async Task<VulnerabilityGroup> GroupAsync(Guid vulnerabilityId, CancellationToken ct) => (await GroupsAsync([vulnerabilityId], ct))[vulnerabilityId];

    /// <summary>The record by its identifier and, when it was joined with others, the primary one they are counted under.</summary>
    public async Task<Vulnerability?> PrimaryAsync(string identifier, CancellationToken ct)
    {
        var own = await db.Vulnerabilities.AsNoTracking().SingleOrDefaultAsync(v => v.Identifier == identifier, ct);
        if (own is null)
        {
            return null;
        }

        var group = await GroupAsync(own.Id, ct);
        return group.PrimaryId == own.Id ? own : await db.Vulnerabilities.AsNoTracking().SingleAsync(v => v.Id == group.PrimaryId, ct);
    }

    /// <summary>
    /// Products with any record of the vulnerability, joined identifiers included: a finding, an assessment in any state, a
    /// match of an advisory that nobody dismissed, or a campaign. For any other product the organisation knows nothing about
    /// it, which is not the same as being safe.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> ProductsAsync(Guid vulnerabilityId, CancellationToken ct)
    {
        var ids = (await GroupAsync(vulnerabilityId, ct)).Ids;
        var names = await db.Vulnerabilities.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => v.Identifier).ToListAsync(ct);
        var releases = db.Findings.Where(f => ids.Contains(f.VulnerabilityId)).Select(f => f.ReleaseId)
            .Union(db.Assessments.Where(a => ids.Contains(a.VulnerabilityId)).Select(a => a.ReleaseId))
            .Union(from m in db.AdvisoryMatches
                   where m.State != AdvisoryMatchState.Dismissed
                   join a in db.Advisories on m.AdvisoryId equals a.Id
                   where names.Contains(a.Identifier) || a.Aliases.Any(x => names.Contains(x))
                   select m.ReleaseId);
        return (await db.Releases.AsNoTracking().Where(r => releases.Contains(r.Id)).Select(r => r.ProductId)
            .Union(db.Campaigns.Where(c => c.VulnerabilityId != null && ids.Contains(c.VulnerabilityId.Value)).Select(c => c.ProductId)).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>
    /// What counts for each (record, release) that has an assessment in its group; a pair that is not there has none.
    /// Null releases mean every release of the organisation.
    /// </summary>
    public async Task<IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment>> AssessmentsAsync(
        IReadOnlyCollection<Guid> vulnerabilityIds, IReadOnlyCollection<Guid>? releaseIds, CancellationToken ct)
    {
        var groups = await GroupsAsync(vulnerabilityIds, ct);
        var members = groups.Values.SelectMany(g => g.Ids).Distinct().ToList();
        var rows = (await db.Assessments.AsNoTracking()
                .Where(a => members.Contains(a.VulnerabilityId) && (releaseIds == null || releaseIds.Contains(a.ReleaseId))
                    && (a.Status == AssessmentStatus.Approved || a.Status == AssessmentStatus.ReviewRequired)).ToListAsync(ct))
            .ToLookup(a => a.VulnerabilityId);
        var result = new Dictionary<(Guid, Guid), EffectiveAssessment>();
        foreach (var (id, group) in groups)
        {
            foreach (var release in group.Ids.SelectMany(member => rows[member]).GroupBy(a => a.ReleaseId))
            {
                result[(id, release.Key)] = AssessmentRules.Effective(release, group.PrimaryId, group.ConfirmedAt);
            }
        }

        return result;
    }

    /// <summary>What counts for one record, per release.</summary>
    public async Task<IReadOnlyDictionary<Guid, EffectiveAssessment>> AssessmentsAsync(Guid vulnerabilityId, IReadOnlyCollection<Guid>? releaseIds,
        CancellationToken ct) => (await AssessmentsAsync([vulnerabilityId], releaseIds, ct)).ToDictionary(p => p.Key.ReleaseId, p => p.Value);
}
