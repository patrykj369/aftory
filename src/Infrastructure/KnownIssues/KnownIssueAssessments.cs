// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.KnownIssues;

/// <summary>
/// What approved assessments say about releases for known issues, in the shape <see cref="Evidence.Exposure"/> takes: the
/// counterpart of the assessments of vulnerabilities. A missing one, a draft and one sent back to review count as unknown.
/// </summary>
public sealed class KnownIssueAssessments(AftoryDbContext db)
{
    public async Task<IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment>> EffectiveAsync(IReadOnlyCollection<Guid> issueIds,
        IReadOnlyCollection<Guid> releaseIds, CancellationToken ct)
    {
        if (issueIds.Count == 0 || releaseIds.Count == 0)
        {
            return new Dictionary<(Guid, Guid), EffectiveAssessment>();
        }

        var counting = await db.KnownIssueAssessments.AsNoTracking()
            .Where(a => issueIds.Contains(a.IssueId) && releaseIds.Contains(a.ReleaseId)
                && (a.Status == AssessmentStatus.Approved || a.Status == AssessmentStatus.ReviewRequired))
            .ToListAsync(ct);
        return counting.ToDictionary(a => (a.IssueId, a.ReleaseId), KnownIssueRules.Effective);
    }
}
