// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.KnownIssues;

public sealed record StatementInput(Guid? InstallationId, IssueStatementKind? Kind, DateTimeOffset? StatedAt, string? Source, string? Note);

public sealed record StatementView(KnownIssueStatement Statement, string InstallationExternalId, string CustomerName, string? RecordedByName);

/// <summary>What customers say now: the newest statement of each installation counts, the older ones are history.</summary>
public sealed record StatementCounts(int Confirmed, int StillOccurs, int Reported);

/// <summary>
/// A customer still has the problem although a release assessed as having the fix runs there. Somebody should look at the
/// assessment again; Aftory changes nothing by itself.
/// </summary>
public sealed record ReviewRequest(Guid IssueId, string IssueNumber, Guid StatementId, Guid InstallationId, string InstallationExternalId, string CustomerName, DateTimeOffset StatedAt,
    IReadOnlyList<Guid> ReleaseIds);

public sealed record IssueStatements(IReadOnlyList<StatementView> Items, StatementCounts Counts, IReadOnlyList<ReviewRequest> ToReview);

/// <summary>What customers said about a known issue (FR-112, PSCP-181, docs/114 §7).</summary>
public sealed class KnownIssueStatements(AftoryDbContext db, Exposure exposure, AuditLog audit, IClock clock)
{
    public const int MaxListed = 500;

    public async Task<IssueStatements?> ListAsync(Guid issueId, CancellationToken ct)
    {
        if (!await db.KnownIssues.AnyAsync(i => i.Id == issueId, ct))
        {
            return null;
        }

        var rows = await (from s in db.KnownIssueStatements.AsNoTracking()
                          where s.IssueId == issueId
                          join i in db.Installations.AsNoTracking() on s.InstallationId equals i.Id
                          join c in db.Customers.AsNoTracking() on i.CustomerId equals c.Id
                          orderby s.StatedAt descending, s.Id descending
                          select new { s, i.ExternalId, c.Name }).Take(MaxListed).ToListAsync(ct);
        var people = await db.NamesAsync(rows.Select(r => r.s.RecordedBy), ct);
        return new([.. rows.Select(r => new StatementView(r.s, r.ExternalId, r.Name, r.s.RecordedBy is { } p ? people.GetValueOrDefault(p) : null))],
            Counts([.. (await NewestAsync([issueId], null, ct)).Select(s => s.Kind)]), await ToReviewAsync(issueId, ct));
    }

    public async Task<Change<KnownIssueStatement>> AddAsync(Guid issueId, StatementInput input, Guid? actor, CancellationToken ct)
    {
        if (await db.KnownIssues.AsNoTracking().SingleOrDefaultAsync(i => i.Id == issueId, ct) is not { } issue)
        {
            return Change.NotFound<KnownIssueStatement>();
        }

        if (issue.Status != KnownIssueStatus.Approved)
        {
            return Change.Conflict<KnownIssueStatement>("Approve the known issue first; until then nothing is recorded about customers.");
        }

        var now = clock.UtcNow;
        var errors = new Dictionary<string, string>();
        if (input.InstallationId is not { } installationId || !await db.Installations.AnyAsync(i => i.Id == installationId && i.ProductId == issue.ProductId, ct))
        {
            errors["installationId"] = "Not an installation of the product this issue is about.";
        }

        if (input.Kind is null)
        {
            errors["kind"] = "One of occurrence_reported, resolution_confirmed, still_occurs.";
        }

        if (input.StatedAt > now.AddMinutes(5))
        {
            errors["statedAt"] = "Not in the future.";
        }

        if (input.Source?.Trim() is not { Length: > 0 and <= KnownIssueStatement.MaxSourceLength })
        {
            errors["source"] = "Say where the customer said it, in 1 to 200 characters, such as a ticket number.";
        }

        if (input.Note?.Trim().Length > KnownIssueStatement.MaxNoteLength)
        {
            errors["note"] = "At most 1000 characters.";
        }

        if (errors.Count > 0)
        {
            return Change.Invalid<KnownIssueStatement>(errors);
        }

        var runs = (await exposure.EvaluateAsync(Subject.KnownIssue(issueId), [input.InstallationId!.Value], ct)).SelectMany(e => e.Nodes)
            .Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().Order().ToList();
        var statement = new KnownIssueStatement
        {
            Id = Guid.CreateVersion7(),
            TenantId = db.CurrentTenantId,
            IssueId = issueId,
            InstallationId = input.InstallationId.Value,
            Kind = input.Kind!.Value,
            StatedAt = input.StatedAt?.ToUniversalTime() ?? now,
            Source = input.Source!.Trim(),
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            ReleaseIds = runs,
            RecordedAt = now,
            RecordedBy = actor,
        };
        db.KnownIssueStatements.Add(statement);
        audit.Add("known_issue.statement_recorded", db.CurrentTenantId, objectType: "known_issue", objectId: issueId.ToString(),
            details: new { statementId = statement.Id, statement.InstallationId, kind = SnakeEnumPublic.ToWire(statement.Kind) });
        await db.SaveChangesAsync(ct);
        return Change.Done(statement);
    }

    /// <summary>What the customers of these installations say now, for a report or a campaign.</summary>
    public async Task<StatementCounts> CountsAsync(Guid issueId, IReadOnlyCollection<Guid> installationIds, CancellationToken ct) =>
        Counts([.. (await NewestAsync([issueId], installationIds, ct)).Select(s => s.Kind)]);

    /// <summary>
    /// Where a customer still has the problem on a release that people decided has the fix: for one issue or for every approved
    /// one. A decision approved after the statement answers it, and so does a newer statement.
    /// </summary>
    public async Task<IReadOnlyList<ReviewRequest>> ToReviewAsync(Guid? issueId, CancellationToken ct)
    {
        var issues = await db.KnownIssues.AsNoTracking().Where(i => i.Status == KnownIssueStatus.Approved && (issueId == null || i.Id == issueId)
            && db.KnownIssueStatements.Any(s => s.IssueId == i.Id && s.Kind != IssueStatementKind.ResolutionConfirmed)).ToDictionaryAsync(i => i.Id, i => i.ExternalId, ct);
        if (issues.Count == 0)
        {
            return [];
        }

        var newest = (await NewestAsync([.. issues.Keys], null, ct)).Where(s => s.Kind != IssueStatementKind.ResolutionConfirmed && s.ReleaseIds.Count > 0).ToList();
        var ids = newest.Select(s => s.IssueId).Distinct().ToList();
        var decisions = await db.KnownIssueAssessments.AsNoTracking().Where(a => ids.Contains(a.IssueId) && a.Status == AssessmentStatus.Approved)
            .ToDictionaryAsync(a => (a.IssueId, a.ReleaseId), ct);
        // Every release that ran there has the fix by a decision older than what the customer said.
        var open = newest.Where(s => s.ReleaseIds.All(r => decisions.GetValueOrDefault((s.IssueId, r)) is { Outcome: AssessmentOutcome.Fixed } a && a.ApprovedAt <= s.RecordedAt)).ToList();
        var installationIds = open.Select(s => s.InstallationId).Distinct().ToList();
        var installations = await db.Installations.AsNoTracking().Where(i => installationIds.Contains(i.Id))
            .Join(db.Customers.AsNoTracking(), i => i.CustomerId, c => c.Id, (i, c) => new { i.Id, i.ExternalId, c.Name }).ToDictionaryAsync(i => i.Id, ct);
        return [.. open.OrderByDescending(s => s.StatedAt).ThenBy(s => s.Id)
            .Select(s => new ReviewRequest(s.IssueId, issues[s.IssueId], s.Id, s.InstallationId, installations[s.InstallationId].ExternalId,
                installations[s.InstallationId].Name, s.StatedAt, s.ReleaseIds))];
    }

    private async Task<List<KnownIssueStatement>> NewestAsync(IReadOnlyCollection<Guid> issueIds, IReadOnlyCollection<Guid>? installationIds, CancellationToken ct) =>
        await db.KnownIssueStatements.AsNoTracking()
            .Where(s => issueIds.Contains(s.IssueId) && (installationIds == null || installationIds.Contains(s.InstallationId))
                && !db.KnownIssueStatements.Any(n => n.IssueId == s.IssueId && n.InstallationId == s.InstallationId
                    && (n.StatedAt > s.StatedAt || (n.StatedAt == s.StatedAt && n.RecordedAt > s.RecordedAt))))
            .ToListAsync(ct);

    private static StatementCounts Counts(IReadOnlyCollection<IssueStatementKind> kinds) => new(kinds.Count(k => k == IssueStatementKind.ResolutionConfirmed),
        kinds.Count(k => k == IssueStatementKind.StillOccurs), kinds.Count(k => k == IssueStatementKind.OccurrenceReported));
}
