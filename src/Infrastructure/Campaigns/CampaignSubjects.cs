// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Campaigns;

/// <summary>What a campaign is about, with the words people know it by: the CVE number, or the number and title of a known issue.</summary>
public sealed record CampaignSubject(SubjectKind Kind, Guid Id, string Identifier, string? Title)
{
    public Subject Subject => new(Kind, Id);

    public SubjectRef Ref => new(SnakeEnumPublic.ToWire(Kind), Id, Identifier, Title);

    /// <summary>The CVE or GHSA number; a known issue has none, and nothing may take its number for one.</summary>
    public string? VulnerabilityId => Kind == SubjectKind.Vulnerability ? Identifier : null;
}

/// <summary>The subject as the API and the reports write it.</summary>
/// <param name="Kind">vulnerability or known_issue.</param>
/// <param name="Id">The record in Aftory.</param>
/// <param name="Identifier">The CVE or GHSA number, or the producer's own number of the issue.</param>
/// <param name="Title">The title of a known issue; a vulnerability has none here.</param>
public sealed record SubjectRef(string Kind, Guid Id, string Identifier, string? Title);

/// <summary>Names of the subjects of campaigns; the only place that knows where each kind of subject is kept (ADR-047).</summary>
public static class CampaignSubjects
{
    public static Task<IReadOnlyDictionary<Subject, CampaignSubject>> SubjectNamesAsync(this AftoryDbContext db, IEnumerable<Campaign> campaigns,
        CancellationToken ct) => db.SubjectNamesAsync(campaigns.Select(c => c.Subject), ct);

    public static async Task<IReadOnlyDictionary<Subject, CampaignSubject>> SubjectNamesAsync(this AftoryDbContext db, IEnumerable<Subject> of, CancellationToken ct)
    {
        var subjects = of.Distinct().ToList();
        var vulnerabilityIds = subjects.Where(s => s.Kind == SubjectKind.Vulnerability).Select(s => s.Id).ToList();
        var issueIds = subjects.Where(s => s.Kind == SubjectKind.KnownIssue).Select(s => s.Id).ToList();
        var names = new Dictionary<Subject, CampaignSubject>();
        if (vulnerabilityIds.Count > 0)
        {
            foreach (var v in await db.Vulnerabilities.AsNoTracking().Where(v => vulnerabilityIds.Contains(v.Id)).Select(v => new { v.Id, v.Identifier }).ToListAsync(ct))
            {
                names[Subject.Vulnerability(v.Id)] = new(SubjectKind.Vulnerability, v.Id, v.Identifier, null);
            }
        }

        if (issueIds.Count > 0)
        {
            foreach (var i in await db.KnownIssues.AsNoTracking().Where(i => issueIds.Contains(i.Id))
                .Join(db.KnownIssueRevisions.AsNoTracking(), i => i.Id, r => r.IssueId, (i, r) => new { i, r })
                .Where(x => x.r.Number == (x.i.ApprovedRevision ?? x.i.Revision)).Select(x => new { x.i.Id, x.i.ExternalId, x.r.Title }).ToListAsync(ct))
            {
                names[Subject.KnownIssue(i.Id)] = new(SubjectKind.KnownIssue, i.Id, i.ExternalId, i.Title);
            }
        }

        return names;
    }
}
