// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.RegularExpressions;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Findings;

public sealed record AssessmentInput(AssessmentOutcome Outcome, string Reason, IReadOnlyList<string> EvidenceRefs);

public enum ReviseOutcome
{
    Created,
    NotFound,
    Invalid,
    /// <summary>If-Match named another revision than the latest: someone else changed it meanwhile.</summary>
    PreconditionFailed,
}

public sealed record ReviseResult(ReviseOutcome Outcome, Assessment? Assessment = null, int CurrentRevision = 0,
    IReadOnlyDictionary<string, string>? Errors = null);

public enum ApproveOutcome
{
    Approved,
    NotFound,
    PreconditionFailed,
    /// <summary>Not the latest revision, not a draft, or the SBOM changed since it was written.</summary>
    Conflict,
}

public sealed record ApproveResult(ApproveOutcome Outcome, Assessment? Assessment = null, string? Problem = null);

/// <summary>One vulnerability of a release with what is known about it: findings and the assessment state.</summary>
public sealed record AssessmentOverview(
    string VulnerabilityId,
    int ReportedFindings,
    int NotReportedFindings,
    Severity? HighestSeverity,
    Assessment? Current,
    Assessment? Latest,
    ExploitSignal? Exploitation,
    IReadOnlyList<LinkedAssessment> Linked);

/// <summary>Another identifier a source links by an alias (PSCP-120), with its approved assessment for this release, if any.</summary>
public sealed record LinkedAssessment(string VulnerabilityId, Assessment? Approved);

/// <summary>
/// Assessments of releases (FR-031/032, PSCP-015): revisions written by Security Managers and
/// Operators, approved only by a Security Manager, and sent back to review when their basis changes.
/// A missing, draft or review-required assessment counts as unknown everywhere (docs/05 §4.3).
/// </summary>
public sealed partial class ReleaseAssessments(AftoryDbContext db, ITenantScope scope, AuditLog audit, Outbox outbox, IClock clock, ExploitDataService exploitData,
    VulnerabilityLinks links)
{
    public const int MaxEvidenceRefs = 20;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Assessments used outside a tenant scope.");

    public static bool IsVulnerabilityId(string value) => value.Length <= 100 && VulnerabilityPattern().IsMatch(value);

    public async Task<IReadOnlyList<AssessmentOverview>?> OverviewAsync(Guid releaseId, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return null;
        }

        var findings = await db.Findings.AsNoTracking().Where(f => f.ReleaseId == releaseId)
            .GroupBy(f => f.VulnerabilityId)
            .Select(g => new
            {
                VulnerabilityId = g.Key,
                Reported = g.Count(f => f.NotReportedSince == null),
                NotReported = g.Count(f => f.NotReportedSince != null),
                Highest = g.Where(f => f.NotReportedSince == null).Min(f => (Severity?)f.Severity),
            })
            .ToListAsync(ct);
        var revisions = await db.Assessments.AsNoTracking().Where(a => a.ReleaseId == releaseId).ToListAsync(ct);
        var ids = findings.Select(f => f.VulnerabilityId).Concat(revisions.Select(a => a.VulnerabilityId)).Distinct().ToList();
        var names = await db.Vulnerabilities.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        var signals = await exploitData.SignalsAsync(ids, ct);
        var linked = await links.ForAsync(ids, [releaseId], ct);

        return ids.Select(id =>
            {
                var f = findings.SingleOrDefault(x => x.VulnerabilityId == id);
                var mine = revisions.Where(a => a.VulnerabilityId == id).OrderByDescending(a => a.Revision).ToList();
                return new AssessmentOverview(names[id], f?.Reported ?? 0, f?.NotReported ?? 0, f?.Highest,
                    mine.FirstOrDefault(a => a.Status is AssessmentStatus.Approved or AssessmentStatus.ReviewRequired), mine.FirstOrDefault(),
                    signals.GetValueOrDefault(id),
                    [.. linked[id].Select(l => new LinkedAssessment(l.Identifier,
                        revisions.SingleOrDefault(a => a.VulnerabilityId == l.Id && a.Status == AssessmentStatus.Approved)))]);
            })
            .OrderBy(o => Attention(o))
            // Within the same need for a decision, known exploitation and the EPSS score come before severity (PSCP-083).
            .ThenBy(o => o.Exploitation, ExploitPriority.Comparer)
            .ThenBy(o => o.HighestSeverity ?? (Severity)99)
            .ThenBy(o => o.VulnerabilityId, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>0 = needs a decision now (review required, or reported with no approved assessment), 1 = draft waiting, 2 = settled.</summary>
    private static int Attention(AssessmentOverview o) => o.Current?.Status == AssessmentStatus.ReviewRequired || (o.Current is null && o.Latest is null) ? 0
        : o.Latest?.Status == AssessmentStatus.Draft ? 1
        : o.Current is null ? 0
        : 2;

    /// <summary>All revisions, newest first; empty when the vulnerability was never assessed. Null when the release is not this tenant's.</summary>
    public async Task<IReadOnlyList<Assessment>?> HistoryAsync(Guid releaseId, string vulnerabilityId, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return null;
        }

        return await db.Assessments.AsNoTracking()
            .Where(a => a.ReleaseId == releaseId && db.Vulnerabilities.Any(v => v.Id == a.VulnerabilityId && v.Identifier == vulnerabilityId))
            .OrderByDescending(a => a.Revision).ToListAsync(ct);
    }

    public async Task<(Assessment Assessment, string VulnerabilityId)?> FindAsync(Guid assessmentId, CancellationToken ct) =>
        await db.Assessments.AsNoTracking().Where(a => a.Id == assessmentId)
            .Join(db.Vulnerabilities, a => a.VulnerabilityId, v => v.Id, (a, v) => new { a, v.Identifier })
            .SingleOrDefaultAsync(ct) is { } row ? (row.a, row.Identifier) : null;

    /// <summary>Writes a new draft revision. <paramref name="expectedRevision"/> is the latest revision the caller saw (0 for none).</summary>
    public async Task<ReviseResult> ReviseAsync(Guid releaseId, string vulnerabilityId, int expectedRevision, AssessmentInput input, Guid? actor,
        CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return new(ReviseOutcome.NotFound);
        }

        var errors = Validate(vulnerabilityId, input);
        if (errors.Count > 0)
        {
            return new(ReviseOutcome.Invalid, Errors: errors);
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await ReviseOnceAsync(releaseId, vulnerabilityId, expectedRevision, input, actor, ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
            {
                db.ChangeTracker.Clear();
                if (pg.ConstraintName?.Contains("vulnerabilities", StringComparison.Ordinal) == true && attempt == 0)
                {
                    continue; // Another request created the vulnerability record first; use it.
                }

                // Two writers raced for the same revision number: the loser sees what the winner wrote.
                var current = await LatestRevisionAsync(releaseId, vulnerabilityId, ct);
                return new(ReviseOutcome.PreconditionFailed, CurrentRevision: current);
            }
        }
    }

    private async Task<ReviseResult> ReviseOnceAsync(Guid releaseId, string vulnerabilityId, int expectedRevision, AssessmentInput input, Guid? actor,
        CancellationToken ct)
    {
        var vulnerability = await db.Vulnerabilities.SingleOrDefaultAsync(v => v.Identifier == vulnerabilityId, ct);
        if (vulnerability is null)
        {
            // An assessment may come before any scanner reports the vulnerability (an advisory, a customer question).
            vulnerability = new Vulnerability
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                Identifier = vulnerabilityId,
                Namespace = FindingReportValidator.NamespaceOf(vulnerabilityId),
                FirstSeenAt = clock.UtcNow,
            };
            db.Vulnerabilities.Add(vulnerability);
        }

        var earlier = await db.Assessments.Where(a => a.ReleaseId == releaseId && a.VulnerabilityId == vulnerability.Id).ToListAsync(ct);
        var latest = earlier.Count == 0 ? 0 : earlier.Max(a => a.Revision);
        if (latest != expectedRevision)
        {
            db.ChangeTracker.Clear();
            return new(ReviseOutcome.PreconditionFailed, CurrentRevision: latest);
        }

        var now = clock.UtcNow;
        foreach (var draft in earlier.Where(a => a.Status == AssessmentStatus.Draft))
        {
            draft.Status = AssessmentStatus.Superseded;
            draft.SupersededAt = now;
        }

        var assessment = new Assessment
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ReleaseId = releaseId,
            VulnerabilityId = vulnerability.Id,
            Revision = latest + 1,
            Outcome = input.Outcome,
            Reason = input.Reason.Trim(),
            EvidenceRefs = [.. input.EvidenceRefs.Select(e => e.Trim())],
            SbomRevisionId = await CurrentSbomRevisionAsync(releaseId, ct),
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.Assessments.Add(assessment);
        audit.Add("assessment.revised", Tenant, objectType: "release", objectId: releaseId.ToString(),
            details: new { assessmentId = assessment.Id, vulnerabilityId, assessment.Revision, outcome = Wire(assessment.Outcome) });
        await db.SaveChangesAsync(ct);
        return new(ReviseOutcome.Created, assessment);
    }

    /// <summary>Approves the latest draft (Security Manager only; the endpoint enforces the role).</summary>
    public async Task<ApproveResult> ApproveAsync(Guid assessmentId, int expectedRevision, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var assessment = await db.Assessments.SingleOrDefaultAsync(a => a.Id == assessmentId, ct);
        if (assessment is null)
        {
            return new(ApproveOutcome.NotFound);
        }

        // One decision at a time per release and vulnerability.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"assessment:{assessment.TenantId:N}:{assessment.ReleaseId:N}:{assessment.VulnerabilityId:N}"}, 0))", ct);
        await db.Entry(assessment).ReloadAsync(ct);
        if (assessment.Revision != expectedRevision)
        {
            return new(ApproveOutcome.PreconditionFailed, assessment);
        }

        var siblings = await db.Assessments.Where(a => a.ReleaseId == assessment.ReleaseId && a.VulnerabilityId == assessment.VulnerabilityId && a.Id != assessment.Id)
            .ToListAsync(ct);
        if (assessment.Status != AssessmentStatus.Draft || siblings.Any(a => a.Revision > assessment.Revision))
        {
            return new(ApproveOutcome.Conflict, assessment, "Only the latest revision can be approved, and only while it is a draft.");
        }

        if (await CurrentSbomRevisionAsync(assessment.ReleaseId, ct) != assessment.SbomRevisionId)
        {
            return new(ApproveOutcome.Conflict, assessment,
                "The release has a new SBOM revision since this draft was written. Write a new revision against the current SBOM.");
        }

        var now = clock.UtcNow;
        var previous = siblings.Where(a => a.Status is AssessmentStatus.Approved or AssessmentStatus.ReviewRequired).ToList();
        foreach (var old in previous)
        {
            old.Status = AssessmentStatus.Superseded;
            old.SupersededAt = now;
        }

        // The partial unique index allows one counting revision: retire the old one before approving the new.
        await db.SaveChangesAsync(ct);
        assessment.Status = AssessmentStatus.Approved;
        assessment.ApprovedAt = now;
        assessment.ApprovedBy = actor;
        var identifier = await db.Vulnerabilities.Where(v => v.Id == assessment.VulnerabilityId).Select(v => v.Identifier).SingleAsync(ct);
        var before = previous.OrderByDescending(a => a.Revision).FirstOrDefault();
        audit.Add("assessment.approved", assessment.TenantId, objectType: "release", objectId: assessment.ReleaseId.ToString(),
            details: new { assessmentId, vulnerabilityId = identifier, assessment.Revision, outcome = Wire(assessment.Outcome), previousOutcome = before is null ? null : Wire(before.Outcome) });
        // Node and installation evaluations (PSCP-023/024) and campaigns (PSCP-030) are recomputed from this event (FR-032).
        outbox.Add("assessment.approved", assessment.TenantId, new
        {
            releaseId = assessment.ReleaseId,
            vulnerabilityId = identifier,
            assessmentId,
            assessment.Revision,
            outcome = Wire(assessment.Outcome),
            previousOutcome = before is null ? null : Wire(before.Outcome),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(ApproveOutcome.Approved, assessment);
    }

    /// <summary>
    /// Sends approved assessments back to review. Their outcome stays visible as history, but they stop
    /// counting until a new revision is approved. Returns how many were flagged.
    /// </summary>
    public async Task<int> RequireReviewAsync(Guid releaseId, IReadOnlyCollection<Guid>? vulnerabilityIds, ReviewReason reason, Guid? sbomRevisionId,
        CancellationToken ct)
    {
        var approved = db.Assessments.Where(a => a.ReleaseId == releaseId && a.Status == AssessmentStatus.Approved);
        if (vulnerabilityIds is not null)
        {
            approved = approved.Where(a => vulnerabilityIds.Contains(a.VulnerabilityId));
        }

        if (sbomRevisionId is { } current)
        {
            approved = approved.Where(a => a.SbomRevisionId == null || a.SbomRevisionId != current);
        }

        var flagged = await approved.ToListAsync(ct);
        var now = clock.UtcNow;
        foreach (var a in flagged)
        {
            a.Status = AssessmentStatus.ReviewRequired;
            a.ReviewReason = reason;
            a.ReviewRequiredAt = now;
            audit.Add("assessment.review_required", a.TenantId, objectType: "release", objectId: releaseId.ToString(),
                details: new { assessmentId = a.Id, a.Revision, reason = Wire(reason) });
            outbox.Add("assessment.review_required", a.TenantId, new { releaseId, assessmentId = a.Id, reason = Wire(reason) });
        }

        return flagged.Count;
    }

    private async Task<int> LatestRevisionAsync(Guid releaseId, string vulnerabilityId, CancellationToken ct) =>
        await db.Assessments.Where(a => a.ReleaseId == releaseId && db.Vulnerabilities.Any(v => v.Id == a.VulnerabilityId && v.Identifier == vulnerabilityId))
            .MaxAsync(a => (int?)a.Revision, ct) ?? 0;

    private Task<Guid?> CurrentSbomRevisionAsync(Guid releaseId, CancellationToken ct) =>
        db.SbomRevisions.Where(r => r.ReleaseId == releaseId).OrderByDescending(r => r.Revision).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);

    private static Dictionary<string, string> Validate(string vulnerabilityId, AssessmentInput input)
    {
        var errors = new Dictionary<string, string>();
        if (!IsVulnerabilityId(vulnerabilityId))
        {
            errors["vulnerabilityId"] = "A CVE, GHSA or other PREFIX-id identifier, at most 100 characters.";
        }

        if (!Enum.IsDefined(input.Outcome))
        {
            errors["outcome"] = "One of affected, fixed, not_affected, unknown.";
        }

        if (input.Reason.Trim() is { Length: < 10 or > 4000 })
        {
            errors["reason"] = "Explain the decision in 10 to 4000 characters.";
        }

        if (input.EvidenceRefs.Count > MaxEvidenceRefs || input.EvidenceRefs.Any(e => e.Trim() is { Length: 0 or > 500 }))
        {
            errors["evidenceRefs"] = $"At most {MaxEvidenceRefs} references, each 1 to 500 characters.";
        }
        else if (input.Outcome is AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected && input.EvidenceRefs.Count == 0)
        {
            // FR-031: "fixed" and "not affected" close a question, so they must point at what shows it.
            errors["evidenceRefs"] = "Fixed and not affected need at least one reference to the evidence (ticket, analysis, VEX statement, commit).";
        }

        return errors;
    }

    private static string Wire<T>(T value) where T : struct, Enum => Persistence.Configurations.SnakeEnumPublic.ToWire(value);

    [GeneratedRegex("^(CVE-[0-9]{4}-[0-9]{4,}|GHSA(-[23456789cfghjmpqrvwx]{4}){3}|[A-Z][A-Z0-9]*-[A-Za-z0-9._:-]+)$")]
    private static partial Regex VulnerabilityPattern();
}

/// <summary>A new SBOM revision sends every approved assessment of the release that was made against another one back to review (FR-013).</summary>
public sealed class ReviewOnSbomRevision(ReleaseAssessments assessments) : IOutboxHandler
{
    public string Type => "sbom.revision_created";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(message.Payload).RootElement;
        await assessments.RequireReviewAsync(payload.GetProperty("releaseId").GetGuid(), null, ReviewReason.SbomChanged,
            payload.GetProperty("revisionId").GetGuid(), ct);
    }
}

/// <summary>A finding a newer scan no longer lists sends the approved assessment of that vulnerability back to review, never to "fixed" (T-SCA-02).</summary>
public sealed class ReviewOnFindingNotReported(ReleaseAssessments assessments) : IOutboxHandler
{
    public string Type => "findings.imported";

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(message.Payload).RootElement;
        if (!payload.TryGetProperty("notReportedVulnerabilityIds", out var ids) || ids.GetArrayLength() == 0)
        {
            return;
        }

        await assessments.RequireReviewAsync(payload.GetProperty("releaseId").GetGuid(), [.. ids.EnumerateArray().Select(i => i.GetGuid())],
            ReviewReason.FindingNotReported, null, ct);
    }
}
