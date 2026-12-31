// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Advisories;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Environments;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Notifications;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.KnownIssues;

/// <summary>What a person writes about an issue; the texts arrive as they were typed.</summary>
public sealed record KnownIssueContent(KnownIssueCategory? Category, KnownIssueSeverity? Severity, string? Title, string? Symptoms, string? BusinessImpact,
    WorkaroundState? Workaround, string? WorkaroundText, IReadOnlyList<string>? ComponentPurls, IReadOnlyList<Guid>? RelatedIssueIds, string? ConditionNote,
    IReadOnlyList<ComponentRangeInput>? Conditions = null);

/// <summary>A decision about one release, on top of the revision the person saw (0: none yet).</summary>
public sealed record IssueAssessmentInput(Guid ReleaseId, int ExpectedRevision, AssessmentOutcome Outcome, string Reason);

public sealed record IssueAssessmentApproval(Guid ReleaseId, int Revision);

/// <summary>An issue with the revision that counts and the newest one; they are the same until somebody edits an approved issue.</summary>
public sealed record KnownIssueView(KnownIssue Issue, string ProductName, KnownIssueRevision Counting, KnownIssueRevision Latest)
{
    /// <summary>An edit nobody approved yet.</summary>
    public bool ChangesWaiting => Issue.ApprovedRevision is { } approved && approved != Issue.Revision;
}

/// <summary><c>Own</c>: written in the newest revision of this issue, so it is changed here; the others are changed on the other issue. <c>Waiting</c>: only in a change nobody approved yet.</summary>
public sealed record RelatedIssue(Guid Id, string ExternalId, string Title, Guid ProductId, string ProductName, KnownIssueStatus Status, bool Own, bool Waiting);

/// <summary>Something about a known issue that a Security Manager has to approve: <c>issue</c> itself, <c>changes</c> to it, or <c>releases</c>, the decisions about them.</summary>
public sealed record WaitingIssue(Guid IssueId, string IssueNumber, string Title, string ProductName, string What);

public sealed record IssueCampaign(Guid Id, string Title);

/// <param name="Issue">The issue itself.</param>
/// <param name="Related">Related issues the reader may see, in both directions.</param>
/// <param name="RelatedElsewhere">How many more there are in products the reader does not see.</param>
/// <param name="References">Links to other systems that nobody removed.</param>
public sealed record KnownIssueDetail(KnownIssueView Issue, IReadOnlyList<RelatedIssue> Related, int RelatedElsewhere, IReadOnlyList<KnownIssueReference> References);

/// <summary>
/// One release of the product as the issue sees it. <c>ContainsComponent</c> is a hint from the SBOM: null when the issue
/// names no library or the release has no SBOM. It is never an assessment.
/// </summary>
public sealed record IssueRelease(Guid ReleaseId, string ExternalId, string VersionLabel, DateTimeOffset? PublishedAt, DateTimeOffset RegisteredAt,
    KnownIssueAssessment? Counting, KnownIssueAssessment? Draft, int LatestRevision, bool? ContainsComponent);

public sealed record KnownIssueHistory(IReadOnlyList<KnownIssueRevision> Revisions, IReadOnlyList<KnownIssueAssessment> Assessments,
    IReadOnlyDictionary<Guid, string> Releases, IReadOnlyDictionary<Guid, string> People);

public sealed record KnownIssueFilter(Guid? ProductId, KnownIssueCategory? Category, KnownIssueSeverity? Severity, KnownIssueStatus? Status, string? Text);

/// <summary>
/// The register of known issues (FR-105/106, PSCP-176, docs/114 §4): what a fault is, in revisions, and which releases have it.
/// Operators write, Administrators and Security Managers approve; the endpoints enforce the roles. Nothing here reaches
/// vulnerabilities, VEX, CSAF or CRA cases, and nothing opens a link.
/// </summary>
public sealed class KnownIssueRegistry(AftoryDbContext db, ITenantScope scope, WebhookNotifier notifier, AuditLog audit, Outbox outbox, IClock clock)
{
    public const int MaxAssessmentsAtOnce = 200;
    public const int MaxListed = 500;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Known issues used outside a tenant scope.");

    // ---- reading -----------------------------------------------------------------------------------------------------

    /// <summary>Issues that match, the most recently changed first; one more than <see cref="MaxListed"/> says there are more.</summary>
    public async Task<IReadOnlyList<KnownIssueView>> ListAsync(KnownIssueFilter filter, CancellationToken ct)
    {
        var query = from i in db.KnownIssues.AsNoTracking()
                    join p in db.Products.AsNoTracking() on i.ProductId equals p.Id
                    join c in db.KnownIssueRevisions.AsNoTracking() on new { Id = i.Id, Number = i.ApprovedRevision ?? i.Revision } equals new { Id = c.IssueId, c.Number }
                    join l in db.KnownIssueRevisions.AsNoTracking() on new { Id = i.Id, Number = i.Revision } equals new { Id = l.IssueId, l.Number }
                    select new { i, p.Name, c, l };
        if (filter.ProductId is { } product)
        {
            query = query.Where(x => x.i.ProductId == product);
        }

        if (filter.Category is { } category)
        {
            query = query.Where(x => x.c.Category == category);
        }

        if (filter.Severity is { } severity)
        {
            query = query.Where(x => x.c.Severity == severity);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(x => x.i.Status == status);
        }

        if (filter.Text?.Trim() is { Length: > 0 } text)
        {
            var like = $"%{Escape(text)}%";
            query = query.Where(x => EF.Functions.ILike(x.i.ExternalId, like, @"\") || EF.Functions.ILike(x.c.Title, like, @"\") || EF.Functions.ILike(x.c.Symptoms, like, @"\"));
        }

        var rows = await query.OrderByDescending(x => x.i.UpdatedAt).ThenBy(x => x.i.Id).Take(MaxListed + 1).ToListAsync(ct);
        return [.. rows.Select(x => new KnownIssueView(x.i, x.Name, x.c, x.l))];
    }

    public async Task<KnownIssueView?> FindAsync(Guid id, CancellationToken ct)
    {
        var row = await (from i in db.KnownIssues.AsNoTracking()
                         where i.Id == id
                         join p in db.Products.AsNoTracking() on i.ProductId equals p.Id
                         select new { i, p.Name }).SingleOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var numbers = new[] { row.i.CountingRevision, row.i.Revision };
        var revisions = await db.KnownIssueRevisions.AsNoTracking().Where(r => r.IssueId == id && numbers.Contains(r.Number)).ToDictionaryAsync(r => r.Number, ct);
        return new(row.i, row.Name, revisions[row.i.CountingRevision], revisions[row.i.Revision]);
    }

    public async Task<KnownIssueDetail?> DetailAsync(Guid id, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } issue)
        {
            return null;
        }

        // A relation is written on one side and read on both; from the other side only where the reader sees that issue anyway.
        var linked = await (from i in db.KnownIssues.AsNoTracking()
                            join r in db.KnownIssueRevisions.AsNoTracking() on new { Id = i.Id, Number = i.ApprovedRevision ?? i.Revision } equals new { Id = r.IssueId, r.Number }
                            where r.RelatedIssueIds.Contains(id)
                            select i.Id).ToListAsync(ct);
        var own = issue.Latest.RelatedIssueIds;
        var counting = linked.Concat(issue.Counting.RelatedIssueIds).ToHashSet();
        linked = [.. counting.Concat(own).Distinct().Where(x => x != id)];
        var related = await (from i in db.KnownIssues.AsNoTracking()
                             where linked.Contains(i.Id)
                             join p in db.Products.AsNoTracking() on i.ProductId equals p.Id
                             join r in db.KnownIssueRevisions.AsNoTracking() on new { Id = i.Id, Number = i.ApprovedRevision ?? i.Revision } equals new { Id = r.IssueId, r.Number }
                             orderby i.ExternalId
                             select new RelatedIssue(i.Id, i.ExternalId, r.Title, i.ProductId, p.Name, i.Status, own.Contains(i.Id), !counting.Contains(i.Id))).ToListAsync(ct);
        var references = await db.KnownIssueReferences.AsNoTracking().Where(r => r.IssueId == id && r.RemovedAt == null)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync(ct);
        return new(issue, related, linked.Count - related.Count, references);
    }

    /// <summary>The running campaigns about these issues, by issue; there is at most one for each.</summary>
    public async Task<IReadOnlyDictionary<Guid, IssueCampaign>> CampaignsAsync(IReadOnlyCollection<Guid> issueIds, CancellationToken ct) =>
        (await db.Campaigns.AsNoTracking().Where(c => c.KnownIssueId != null && issueIds.Contains(c.KnownIssueId.Value) && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened))
            .OrderByDescending(c => c.CreatedAt).Select(c => new { Issue = c.KnownIssueId!.Value, c.Id, c.Title }).ToListAsync(ct))
        .GroupBy(c => c.Issue).ToDictionary(g => g.Key, g => new IssueCampaign(g.First().Id, g.First().Title));

    /// <summary>What waits for a Security Manager, the oldest first (docs/114 §8: work that waits stands under "To do").</summary>
    public async Task<IReadOnlyList<WaitingIssue>> WaitingAsync(int limit, CancellationToken ct) =>
        [.. (await (from i in db.KnownIssues.AsNoTracking()
                    where i.Status != KnownIssueStatus.Withdrawn
                    join p in db.Products.AsNoTracking() on i.ProductId equals p.Id
                    join r in db.KnownIssueRevisions.AsNoTracking() on new { Id = i.Id, Number = i.Revision } equals new { Id = r.IssueId, r.Number }
                    let decisions = db.KnownIssueAssessments.Any(a => a.IssueId == i.Id && a.Status == AssessmentStatus.Draft)
                    where i.ApprovedRevision == null || i.ApprovedRevision != i.Revision || decisions
                    orderby i.UpdatedAt, i.Id
                    select new { i.Id, i.ExternalId, r.Title, p.Name, i.ApprovedRevision, i.Revision }).Take(limit).ToListAsync(ct))
            .Select(x => new WaitingIssue(x.Id, x.ExternalId, x.Title, x.Name, x.ApprovedRevision is null ? "issue" : x.ApprovedRevision != x.Revision ? "changes" : "releases"))];

    /// <summary>Every release of the issue's product, the newest first, with what was decided and what waits.</summary>
    public async Task<IReadOnlyList<IssueRelease>?> ReleasesAsync(Guid id, CancellationToken ct)
    {
        if (await FindAsync(id, ct) is not { } issue)
        {
            return null;
        }

        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == issue.Issue.ProductId)
            .OrderByDescending(r => r.PublishedAt ?? r.RegisteredAt).ThenByDescending(r => r.Id)
            .Select(r => new { r.Id, r.ExternalId, r.VersionLabel, r.PublishedAt, r.RegisteredAt }).ToListAsync(ct);
        var assessments = (await db.KnownIssueAssessments.AsNoTracking().Where(a => a.IssueId == id).ToListAsync(ct)).ToLookup(a => a.ReleaseId);
        var containing = await ContainingAsync(issue.Latest.ComponentPurls, [.. releases.Select(r => r.Id)], ct);
        return [.. releases.Select(r =>
        {
            var own = assessments[r.Id].OrderByDescending(a => a.Revision).ToList();
            return new IssueRelease(r.Id, r.ExternalId, r.VersionLabel, r.PublishedAt, r.RegisteredAt,
                own.FirstOrDefault(a => a.Status is AssessmentStatus.Approved or AssessmentStatus.ReviewRequired),
                own.FirstOrDefault(a => a.Status == AssessmentStatus.Draft), own.Count == 0 ? 0 : own[0].Revision,
                containing.TryGetValue(r.Id, out var contains) ? contains : null);
        })];
    }

    public async Task<KnownIssueHistory?> HistoryAsync(Guid id, CancellationToken ct)
    {
        if (!await db.KnownIssues.AnyAsync(i => i.Id == id, ct))
        {
            return null;
        }

        var revisions = await db.KnownIssueRevisions.AsNoTracking().Where(r => r.IssueId == id).OrderByDescending(r => r.Number).ToListAsync(ct);
        var assessments = await db.KnownIssueAssessments.AsNoTracking().Where(a => a.IssueId == id).OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id).ToListAsync(ct);
        var releaseIds = assessments.Select(a => a.ReleaseId).Distinct().ToList();
        return new(revisions, assessments,
            await ReleaseLabels.ReadAsync(db, releaseIds, ct),
            await db.NamesAsync([.. revisions.SelectMany(r => new[] { r.CreatedBy, r.ApprovedBy }), .. assessments.SelectMany(a => new[] { a.CreatedBy, a.ApprovedBy, a.ReviewRequiredBy })], ct));
    }

    // ---- the issue ---------------------------------------------------------------------------------------------------

    public async Task<Change<KnownIssue>> CreateAsync(Guid productId, string? externalId, KnownIssueContent content, Guid? actor, CancellationToken ct)
    {
        var errors = await ValidateAsync(content, null, ct);
        var conditions = await ConditionsAsync(content, null, errors, ct);
        var number = externalId?.Trim();
        if (!KnownIssueRules.IsExternalId(number))
        {
            errors["externalId"] = "1–60 characters: letters, digits, -, _ and .";
        }

        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            errors["productId"] = "Not a product of this organisation.";
        }

        if (errors.Count > 0)
        {
            return Change.Invalid<KnownIssue>(errors);
        }

        var now = clock.UtcNow;
        var issue = new KnownIssue
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = productId,
            ExternalId = number!,
            Revision = 1,
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
        };
        db.KnownIssues.Add(issue);
        db.KnownIssueRevisions.Add(Revision(issue, 1, content, conditions, [], actor, now));
        audit.Add("known_issue.created", Tenant, objectType: "known_issue", objectId: issue.Id.ToString(), details: new { productId, issue.ExternalId });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return Change.Invalid<KnownIssue>("externalId", "Another known issue of this product has this number.");
        }

        return Change.Done(issue);
    }

    /// <summary>Writes a new revision. An approved issue keeps saying what was approved until somebody approves the new one.</summary>
    public async Task<Change<KnownIssue>> ReviseAsync(Guid id, int expectedRevision, KnownIssueContent content, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } issue)
        {
            return Change.NotFound<KnownIssue>();
        }

        if (issue.Revision != expectedRevision)
        {
            return Change.Stale<KnownIssue>(issue.Revision);
        }

        if (issue.Status == KnownIssueStatus.Withdrawn)
        {
            return Change.Conflict<KnownIssue>("A withdrawn issue cannot be edited. Approve it again first.");
        }

        var previous = await db.KnownIssueRevisions.AsNoTracking().Where(r => r.IssueId == id && r.Number == issue.Revision).Select(r => new { r.RelatedIssueIds, r.Conditions }).SingleAsync(ct);
        var errors = await ValidateAsync(content, id, ct);
        var conditions = await ConditionsAsync(content, previous.Conditions, errors, ct);
        if (errors.Count > 0)
        {
            return Change.Invalid<KnownIssue>(errors);
        }

        // Relations with products this person does not see were not on their screen, so they stay.
        var before = previous.RelatedIssueIds;
        var seen = await db.KnownIssues.Where(i => before.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct);
        var now = clock.UtcNow;
        issue.Revision++;
        issue.UpdatedAt = now;
        db.KnownIssueRevisions.Add(Revision(issue, issue.Revision, content, conditions, before.Except(seen), actor, now));
        audit.Add("known_issue.revised", Tenant, objectType: "known_issue", objectId: id.ToString(), details: new { issue.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Change.Done(issue);
    }

    /// <summary>Makes the newest revision the one that counts. Approving a withdrawn issue brings it back.</summary>
    public async Task<Change<KnownIssue>> ApproveAsync(Guid id, int expectedRevision, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } issue)
        {
            return Change.NotFound<KnownIssue>();
        }

        if (issue.Revision != expectedRevision)
        {
            return Change.Stale<KnownIssue>(issue.Revision);
        }

        if (issue.Status == KnownIssueStatus.Approved && issue.ApprovedRevision == issue.Revision)
        {
            return Change.Conflict<KnownIssue>("This revision is already approved.");
        }

        await ApproveRevisionAsync(issue, actor, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Change.Done(issue);
    }

    private async Task ApproveRevisionAsync(KnownIssue issue, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var first = issue.ApprovedRevision is null;
        var revision = await db.KnownIssueRevisions.SingleAsync(r => r.IssueId == issue.Id && r.Number == issue.Revision, ct);
        // An issue brought back after a withdrawal keeps who approved this revision first; the audit has the return.
        if (revision.ApprovedAt is null)
        {
            revision.ApprovedAt = now;
            revision.ApprovedBy = actor;
        }

        issue.ApprovedRevision = issue.Revision;
        issue.Status = KnownIssueStatus.Approved;
        issue.WithdrawnAt = null;
        issue.WithdrawnBy = null;
        issue.WithdrawnReason = null;
        issue.UpdatedAt = now;
        audit.Add("known_issue.approved", Tenant, objectType: "known_issue", objectId: issue.Id.ToString(), details: new { issue.Revision });
        outbox.Add("known_issue.approved", Tenant, new { issueId = issue.Id, issue.ProductId, issue.Revision, first });
        await notifier.QueueAsync(WebhookTopic.KnownIssues, new WebhookEvent("known_issue.approved", now,
            new Dictionary<string, object?> { ["issueId"] = issue.Id, ["productId"] = issue.ProductId, ["revision"] = issue.Revision }, $"/known-issues/{issue.Id}"), ct);
    }

    public async Task<Change<KnownIssue>> WithdrawAsync(Guid id, string? reason, Guid? actor, CancellationToken ct)
    {
        if (reason?.Trim() is not { Length: >= 3 and <= 1000 } because)
        {
            return Change.Invalid<KnownIssue>("reason", "Say why the issue is withdrawn, in 3 to 1000 characters.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } issue)
        {
            return Change.NotFound<KnownIssue>();
        }

        if (issue.Status == KnownIssueStatus.Withdrawn)
        {
            return Change.Conflict<KnownIssue>("The issue is already withdrawn.");
        }

        if (await db.Campaigns.AnyAsync(c => c.KnownIssueId == id && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened), ct))
        {
            return Change.Conflict<KnownIssue>("A campaign for this issue is running. Close it first, then withdraw the issue.");
        }

        var now = clock.UtcNow;
        issue.Status = KnownIssueStatus.Withdrawn;
        issue.WithdrawnAt = now;
        issue.WithdrawnBy = actor;
        issue.WithdrawnReason = because;
        issue.UpdatedAt = now;
        audit.Add("known_issue.withdrawn", Tenant, objectType: "known_issue", objectId: id.ToString(), details: new { issue.Revision });
        outbox.Add("known_issue.withdrawn", Tenant, new { issueId = id, issue.ProductId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Change.Done(issue);
    }

    // ---- releases ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Writes decisions about releases, all or none. They are drafts and count for nothing, unless the person may approve
    /// and asks for it, in which case the issue itself is approved with them.
    /// </summary>
    public async Task<Change<IReadOnlyList<KnownIssueAssessment>>> AssessAsync(Guid id, IReadOnlyList<IssueAssessmentInput> items, bool approve, int? issueRevision, Guid? actor,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } issue)
        {
            return Change.NotFound<IReadOnlyList<KnownIssueAssessment>>();
        }

        if (issue.Status == KnownIssueStatus.Withdrawn)
        {
            return Change.Conflict<IReadOnlyList<KnownIssueAssessment>>("The issue is withdrawn.");
        }

        var errors = new Dictionary<string, string>();
        if (approve && issue.Status == KnownIssueStatus.Draft)
        {
            // The draft is approved with the releases, so it has to be the text this person saw.
            if (issueRevision is null)
            {
                errors["issueRevision"] = "The issue is still a draft. Say which of its revisions you approve together with the releases.";
            }
            else if (issueRevision != issue.Revision)
            {
                return Change.Stale<IReadOnlyList<KnownIssueAssessment>>(issue.Revision);
            }
        }

        if (items.Count is 0 or > MaxAssessmentsAtOnce)
        {
            errors["items"] = $"1–{MaxAssessmentsAtOnce} releases at once.";
        }

        var ids = items.Select(i => i.ReleaseId).Distinct().ToList();
        var known = (await db.Releases.AsNoTracking().Where(r => r.ProductId == issue.ProductId && ids.Contains(r.Id)).Select(r => r.Id).ToListAsync(ct)).ToHashSet();
        for (var n = 0; n < items.Count && n < MaxAssessmentsAtOnce; n++)
        {
            var at = $"items[{n.ToString(CultureInfo.InvariantCulture)}]";
            if (!known.Contains(items[n].ReleaseId))
            {
                errors[$"{at}.releaseId"] = "A registered release of this product.";
            }

            if (items[n].Reason.Trim() is { Length: < 10 or > KnownIssueAssessment.MaxReasonLength })
            {
                errors[$"{at}.reason"] = "Explain the decision in 10 to 2000 characters.";
            }

            if (!Enum.IsDefined(items[n].Outcome))
            {
                errors[$"{at}.outcome"] = "One of affected, fixed, not_affected, unknown.";
            }
        }

        if (errors.Count == 0 && ids.Count != items.Count)
        {
            errors["items"] = "Each release once.";
        }

        if (errors.Count > 0)
        {
            return Change.Invalid<IReadOnlyList<KnownIssueAssessment>>(errors);
        }

        var now = clock.UtcNow;
        var earlier = (await db.KnownIssueAssessments.Where(a => a.IssueId == id && ids.Contains(a.ReleaseId)).ToListAsync(ct)).ToLookup(a => a.ReleaseId);
        var written = new List<KnownIssueAssessment>();
        foreach (var item in items)
        {
            var latest = earlier[item.ReleaseId].Select(a => a.Revision).DefaultIfEmpty(0).Max();
            if (latest != item.ExpectedRevision)
            {
                return Change.Stale<IReadOnlyList<KnownIssueAssessment>>(latest);
            }

            foreach (var draft in earlier[item.ReleaseId].Where(a => a.Status == AssessmentStatus.Draft))
            {
                draft.Status = AssessmentStatus.Superseded;
                draft.SupersededAt = now;
            }

            var assessment = new KnownIssueAssessment
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                IssueId = id,
                ReleaseId = item.ReleaseId,
                Revision = latest + 1,
                Outcome = item.Outcome,
                Reason = item.Reason.Trim(),
                CreatedAt = now,
                CreatedBy = actor,
            };
            db.KnownIssueAssessments.Add(assessment);
            written.Add(assessment);
            audit.Add("known_issue.assessment_revised", Tenant, objectType: "known_issue", objectId: id.ToString(),
                details: new { assessment.ReleaseId, assessment.Revision, outcome = SnakeEnumPublic.ToWire(assessment.Outcome) });
        }

        issue.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (approve)
        {
            if (issue.Status == KnownIssueStatus.Draft)
            {
                await ApproveRevisionAsync(issue, actor, ct);
            }

            await ApproveDraftsAsync(issue, written, actor, ct);
        }

        await tx.CommitAsync(ct);
        return Change.Done<IReadOnlyList<KnownIssueAssessment>>(written);
    }

    /// <summary>Approves the newest drafts of the named releases, all or none.</summary>
    public async Task<Change<IReadOnlyList<KnownIssueAssessment>>> ApproveAssessmentsAsync(Guid id, IReadOnlyList<IssueAssessmentApproval> items, Guid? actor,
        CancellationToken ct)
    {
        if (items.Count is 0 or > MaxAssessmentsAtOnce || items.DistinctBy(i => i.ReleaseId).Count() != items.Count)
        {
            return Change.Invalid<IReadOnlyList<KnownIssueAssessment>>("items", $"1–{MaxAssessmentsAtOnce} releases, each once.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } issue)
        {
            return Change.NotFound<IReadOnlyList<KnownIssueAssessment>>();
        }

        if (issue.Status == KnownIssueStatus.Withdrawn)
        {
            return Change.Conflict<IReadOnlyList<KnownIssueAssessment>>("The issue is withdrawn.");
        }

        if (issue.Status == KnownIssueStatus.Draft)
        {
            return Change.Conflict<IReadOnlyList<KnownIssueAssessment>>("Approve the issue first. Decisions about releases count only for an approved issue.");
        }

        var ids = items.Select(i => i.ReleaseId).ToList();
        var all = (await db.KnownIssueAssessments.Where(a => a.IssueId == id && ids.Contains(a.ReleaseId)).ToListAsync(ct)).ToLookup(a => a.ReleaseId);
        var drafts = new List<KnownIssueAssessment>();
        foreach (var item in items)
        {
            if (all[item.ReleaseId].MaxBy(a => a.Revision) is not { } latest)
            {
                return Change.Invalid<IReadOnlyList<KnownIssueAssessment>>("items", "A release without a draft cannot be approved.");
            }

            if (latest.Revision != item.Revision)
            {
                return Change.Stale<IReadOnlyList<KnownIssueAssessment>>(latest.Revision);
            }

            if (latest.Status != AssessmentStatus.Draft)
            {
                return Change.Conflict<IReadOnlyList<KnownIssueAssessment>>("Only the latest revision can be approved, and only while it is a draft.");
            }

            drafts.Add(latest);
        }

        await ApproveDraftsAsync(issue, drafts, actor, ct);
        await tx.CommitAsync(ct);
        return Change.Done<IReadOnlyList<KnownIssueAssessment>>(drafts);
    }

    private async Task ApproveDraftsAsync(KnownIssue issue, IReadOnlyList<KnownIssueAssessment> drafts, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var releases = drafts.Select(d => d.ReleaseId).ToList();
        var counting = await db.KnownIssueAssessments.Where(a => a.IssueId == issue.Id && releases.Contains(a.ReleaseId)
            && (a.Status == AssessmentStatus.Approved || a.Status == AssessmentStatus.ReviewRequired)).ToListAsync(ct);
        foreach (var old in counting)
        {
            old.Status = AssessmentStatus.Superseded;
            old.SupersededAt = now;
        }

        // The partial unique index allows one counting revision: retire the old ones before approving the new.
        await db.SaveChangesAsync(ct);
        foreach (var draft in drafts)
        {
            draft.Status = AssessmentStatus.Approved;
            draft.ApprovedAt = now;
            draft.ApprovedBy = actor;
            audit.Add("known_issue.assessment_approved", Tenant, objectType: "known_issue", objectId: issue.Id.ToString(),
                details: new { draft.ReleaseId, draft.Revision, outcome = SnakeEnumPublic.ToWire(draft.Outcome) });
        }

        issue.UpdatedAt = now;
        outbox.Add("known_issue.assessments_changed", Tenant, new { issueId = issue.Id, issue.ProductId, releaseIds = releases });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A person doubts an approved decision, for example because a customer says the fault still occurs. The decision stays
    /// visible and stops counting until a new revision is approved.
    /// </summary>
    public async Task<Change<KnownIssueAssessment>> RequireReviewAsync(Guid id, Guid releaseId, int revision, string? reason, Guid? actor, CancellationToken ct)
    {
        if (reason?.Trim() is not { Length: >= 3 and <= 1000 } because)
        {
            return Change.Invalid<KnownIssueAssessment>("reason", "Say what should be checked again, in 3 to 1000 characters.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } issue)
        {
            return Change.NotFound<KnownIssueAssessment>();
        }

        var counting = await db.KnownIssueAssessments.SingleOrDefaultAsync(a => a.IssueId == id && a.ReleaseId == releaseId
            && (a.Status == AssessmentStatus.Approved || a.Status == AssessmentStatus.ReviewRequired), ct);
        if (counting is null)
        {
            return Change.NotFound<KnownIssueAssessment>();
        }

        if (counting.Revision != revision)
        {
            return Change.Stale<KnownIssueAssessment>(counting.Revision);
        }

        if (counting.Status == AssessmentStatus.ReviewRequired)
        {
            return Change.Conflict<KnownIssueAssessment>("This decision already waits for a review.");
        }

        var now = clock.UtcNow;
        counting.Status = AssessmentStatus.ReviewRequired;
        counting.ReviewReason = because;
        counting.ReviewRequiredAt = now;
        counting.ReviewRequiredBy = actor;
        issue.UpdatedAt = now;
        audit.Add("known_issue.review_required", Tenant, objectType: "known_issue", objectId: id.ToString(), details: new { releaseId, revision });
        outbox.Add("known_issue.assessments_changed", Tenant, new { issueId = id, issue.ProductId, releaseIds = new[] { releaseId } });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Change.Done(counting);
    }

    // ---- links to other systems --------------------------------------------------------------------------------------

    public async Task<Change<KnownIssueReference>> AddReferenceAsync(Guid id, IssueReferenceSystem? system, string? key, string? url, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is null)
        {
            return Change.NotFound<KnownIssueReference>();
        }

        var errors = new Dictionary<string, string>();
        if (system is not { } kind)
        {
            errors["system"] = "One of jira, azure_devops, other.";
            kind = default;
        }

        if (key?.Trim() is not { Length: > 0 and <= KnownIssueReference.MaxKeyLength })
        {
            errors["key"] = "1–100 characters, such as APP-123.";
        }

        if (!KnownIssueRules.IsReferenceUrl(url?.Trim()))
        {
            errors["url"] = "A full https address without a user name or password.";
        }

        if (errors.Count > 0)
        {
            return Change.Invalid<KnownIssueReference>(errors);
        }

        if (await db.KnownIssueReferences.CountAsync(r => r.IssueId == id && r.RemovedAt == null, ct) >= KnownIssueReference.MaxPerIssue)
        {
            return Change.Conflict<KnownIssueReference>($"An issue has at most {KnownIssueReference.MaxPerIssue} links.");
        }

        var reference = new KnownIssueReference
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            IssueId = id,
            System = kind,
            Key = key!.Trim(),
            // The scheme may be typed in capitals; the database keeps one spelling.
            Url = "https" + url!.Trim()[5..],
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.KnownIssueReferences.Add(reference);
        audit.Add("known_issue.reference_added", Tenant, objectType: "known_issue", objectId: id.ToString(), details: new { referenceId = reference.Id });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Change.Done(reference);
    }

    public async Task<Change<KnownIssueReference>> RemoveReferenceAsync(Guid id, Guid referenceId, Guid? actor, CancellationToken ct)
    {
        var reference = await db.KnownIssueReferences.SingleOrDefaultAsync(r => r.Id == referenceId && r.IssueId == id && r.RemovedAt == null, ct);
        if (reference is null)
        {
            return Change.NotFound<KnownIssueReference>();
        }

        reference.RemovedAt = clock.UtcNow;
        reference.RemovedBy = actor;
        audit.Add("known_issue.reference_removed", Tenant, objectType: "known_issue", objectId: id.ToString(), details: new { referenceId });
        await db.SaveChangesAsync(ct);
        return Change.Done(reference);
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------

    /// <summary>One change of an issue at a time: the row is locked for the transaction, then read.</summary>
    private async Task<KnownIssue?> LockAsync(Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.known_issues WHERE id = {id} FOR UPDATE", ct);
        return await db.KnownIssues.SingleOrDefaultAsync(i => i.Id == id, ct);
    }

    private KnownIssueRevision Revision(KnownIssue issue, int number, KnownIssueContent c, List<ComponentRange> conditions, IEnumerable<Guid> keptRelations, Guid? actor, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        TenantId = Tenant,
        IssueId = issue.Id,
        Number = number,
        Category = c.Category!.Value,
        Severity = c.Severity!.Value,
        Title = c.Title!.Trim(),
        Symptoms = c.Symptoms!.Trim(),
        BusinessImpact = Text(c.BusinessImpact),
        Workaround = c.Workaround ?? WorkaroundState.Unknown,
        WorkaroundText = Text(c.WorkaroundText),
        ComponentPurls = [.. (c.ComponentPurls ?? []).Select(p => PackageUrl.WithoutVersion(p.Trim())).Distinct(StringComparer.Ordinal)],
        RelatedIssueIds = [.. (c.RelatedIssueIds ?? []).Concat(keptRelations).Distinct()],
        ConditionNote = Text(c.ConditionNote),
        Conditions = conditions,
        CreatedAt = now,
        CreatedBy = actor,
    };

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<Dictionary<string, string>> ValidateAsync(KnownIssueContent c, Guid? self, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        if (c.Category is null)
        {
            errors["category"] = "One of regression, performance, integration, functional, migration, data_integrity.";
        }

        if (c.Severity is null)
        {
            errors["severity"] = "One of critical, high, medium, low.";
        }

        if (c.Workaround is { } workaround && !Enum.IsDefined(workaround))
        {
            errors["workaround"] = "One of unknown, none, available.";
        }

        if (c.Title?.Trim() is not { Length: >= 3 and <= KnownIssueRevision.MaxTitleLength } title || title.Any(char.IsControl))
        {
            errors["title"] = "A title in one line, 3 to 200 characters.";
        }

        if (c.Symptoms?.Trim() is not { Length: >= 10 and <= KnownIssueRevision.MaxTextLength })
        {
            errors["symptoms"] = "Describe what happens in 10 to 4000 characters.";
        }

        if (c.BusinessImpact is { Length: > KnownIssueRevision.MaxTextLength })
        {
            errors["businessImpact"] = "At most 4000 characters.";
        }

        if (c.WorkaroundText is { Length: > KnownIssueRevision.MaxTextLength })
        {
            errors["workaroundText"] = "At most 4000 characters.";
        }
        else if (c.Workaround == WorkaroundState.Available && string.IsNullOrWhiteSpace(c.WorkaroundText))
        {
            errors["workaroundText"] = "Describe the workaround, or choose that there is none.";
        }

        if (c.ConditionNote is { Length: > KnownIssueRevision.MaxConditionNoteLength })
        {
            errors["conditionNote"] = "At most 1000 characters.";
        }

        if (c.ComponentPurls is { Count: > KnownIssueRevision.MaxComponents }
            || c.ComponentPurls?.Any(p => p is null || p.Trim() is { Length: > 300 } || PackageUrl.TypeOf(p.Trim()) is null) == true)
        {
            errors["componentPurls"] = "At most 20 package URLs, such as pkg:nuget/Newtonsoft.Json.";
        }

        if (c.RelatedIssueIds is { Count: > 0 } related)
        {
            var distinct = related.Distinct().ToList();
            if (distinct.Count > KnownIssueRevision.MaxRelated || (self is { } own && distinct.Contains(own))
                || await db.KnownIssues.CountAsync(i => distinct.Contains(i.Id), ct) != distinct.Count)
            {
                errors["relatedIssueIds"] = "At most 20 other known issues of this organisation.";
            }
        }

        return errors;
    }

    /// <summary>The conditions with their components from the dictionary; a mistake goes to <paramref name="errors"/>.</summary>
    private async Task<List<ComponentRange>> ConditionsAsync(KnownIssueContent c, IReadOnlyList<ComponentRange>? stored, Dictionary<string, string> errors, CancellationToken ct)
    {
        var resolved = new List<ComponentRange>();
        if (c.Conditions is not { Count: > 0 } given)
        {
            return resolved;
        }

        if (given.Count > IssueConditions.MaxPerIssue)
        {
            errors["conditions"] = "At most 5 conditions.";
            return resolved;
        }

        var resolver = await ComponentRangeResolver.ReadAsync(db, ct);
        resolved.AddRange(given.Select((g, i) => resolver.Resolve(g, $"conditions[{i}]", errors, stored)).OfType<ComponentRange>());
        return resolved;
    }

    /// <summary>Which releases carry one of the libraries in their current SBOM; releases without an SBOM are left out.</summary>
    private async Task<IReadOnlyDictionary<Guid, bool>> ContainingAsync(List<string> purls, List<Guid> releaseIds, CancellationToken ct)
    {
        if (purls.Count == 0)
        {
            return new Dictionary<Guid, bool>();
        }

        var current = await db.SbomRevisions.AsNoTracking().Where(r => releaseIds.Contains(r.ReleaseId))
            .GroupBy(r => r.ReleaseId).Select(g => new { ReleaseId = g.Key, Id = g.OrderByDescending(r => r.Revision).First().Id }).ToListAsync(ct);
        var ids = current.Select(c => c.Id).ToList();
        var found = new HashSet<Guid>();
        foreach (var purl in purls)
        {
            var like = Escape(purl) + "%";
            var rows = await db.SbomComponents.AsNoTracking().Where(c => ids.Contains(c.RevisionId) && c.Purl != null && EF.Functions.ILike(c.Purl, like, @"\"))
                .Select(c => new { c.RevisionId, c.Purl }).ToListAsync(ct);
            found.UnionWith(rows.Where(r => PackageUrl.SamePackage(purl, r.Purl)).Select(r => r.RevisionId));
        }

        return current.ToDictionary(c => c.ReleaseId, c => found.Contains(c.Id));
    }

    private static string Escape(string text) =>
        text.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal);
}
