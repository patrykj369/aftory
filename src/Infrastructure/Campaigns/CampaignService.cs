// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Campaigns;

public enum CampaignOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
    Unchanged,
}

public sealed record CampaignResult<T>(CampaignOutcome Outcome, T? Value, IDictionary<string, string[]>? Errors = null, string? Detail = null);

internal static class CampaignResult
{
    public static CampaignResult<T> Invalid<T>(string field, string message) =>
        new(CampaignOutcome.Invalid, default, new Dictionary<string, string[]> { [field] = [message] });
}

public sealed record CampaignInput(Guid ProductId, string? VulnerabilityId, string? Title, string OwnerRef, DateTimeOffset? DueAt, Guid? TargetReleaseId,
    IReadOnlyList<Guid>? InstallationIds, Guid? KnownIssueId = null);

public sealed record CampaignChanges(string? Title, string? OwnerRef, DateTimeOffset? DueAt, bool ClearDueAt, Guid? TargetReleaseId, bool ClearTargetRelease);

public sealed record TaskInput(CampaignTaskType Type, string Title, Guid? InstallationId, string? OwnerRef, DateTimeOffset? DueAt);

public sealed record TaskChanges(CampaignTaskStatus? Status, string? Result, string? OwnerRef, DateTimeOffset? DueAt, bool ClearDueAt);

/// <summary>A campaign with its names, its scope rows and what the evidence says about each installation right now.</summary>
public sealed record CampaignView(
    Campaign Campaign,
    string ProductName,
    CampaignSubject Subject,
    (Guid Id, string ExternalId, string VersionLabel)? TargetRelease,
    IReadOnlyList<CampaignInstallation> Scope,
    IReadOnlyList<InstallationExposure> Exposure,
    IReadOnlyList<InstallationExposure> NewInstallations,
    IReadOnlyList<CampaignTask> Tasks,
    IReadOnlyList<(Guid Id, string ExternalId, string VersionLabel)> TargetCandidates);

public sealed record CampaignSummary(Campaign Campaign, string ProductName, CampaignSubject Subject, int Included, int Excluded, int OpenTasks);

/// <summary>
/// Campaigns (FR-060) and their tasks (FR-061). The scope is remembered as revisions with an append-only history;
/// installations of the product that are in neither list are signalled as new until someone includes or excludes them.
/// Nothing here sets a security state: that is always the evidence engine's (PSCP-023/024).
/// </summary>
public sealed class CampaignService(AftoryDbContext db, Exposure exposure, JoinedVulnerabilities joined, IssueCampaignScope issueScope, AuditLog audit, Outbox outbox,
    IClock clock)
{
    public const int MaxScope = 2000;

    private Guid Tenant => db.CurrentTenantId;

    public async Task<IReadOnlyList<CampaignSummary>> ListAsync(CancellationToken ct)
    {
        var campaigns = await db.Campaigns.AsNoTracking().OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Take(500).ToListAsync(ct);
        var ids = campaigns.Select(c => c.Id).ToList();
        var scope = await db.CampaignInstallations.AsNoTracking().Where(s => ids.Contains(s.CampaignId))
            .GroupBy(s => new { s.CampaignId, s.Status }).Select(g => new { g.Key.CampaignId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        var open = await db.CampaignTasks.AsNoTracking()
            .Where(t => ids.Contains(t.CampaignId) && (t.Status == CampaignTaskStatus.Open || t.Status == CampaignTaskStatus.InProgress))
            .GroupBy(t => t.CampaignId).Select(g => new { CampaignId = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.CampaignId, g => g.Count, ct);
        var names = await NamesAsync(campaigns, ct);
        return [.. campaigns.Select(c => new CampaignSummary(c, names.Products[c.ProductId], names.Subjects[c.Subject],
            scope.Where(s => s.CampaignId == c.Id && s.Status == CampaignInstallationStatus.Included).Sum(s => s.Count),
            scope.Where(s => s.CampaignId == c.Id && s.Status == CampaignInstallationStatus.Excluded).Sum(s => s.Count),
            open.GetValueOrDefault(c.Id)))];
    }

    public async Task<CampaignView?> FindAsync(Guid campaignId, CancellationToken ct)
    {
        var campaign = await db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == campaignId, ct);
        if (campaign is null)
        {
            return null;
        }

        var names = await NamesAsync([campaign], ct);
        var scope = await db.CampaignInstallations.AsNoTracking().Where(s => s.CampaignId == campaignId).ToListAsync(ct);
        var listed = scope.Select(s => s.InstallationId).ToHashSet();
        // New: installations of the product that still count and that nobody has decided on for this campaign (FR-060).
        var candidates = await db.Installations.AsNoTracking()
            .Where(i => i.ProductId == campaign.ProductId && i.Status != UnitStatus.Decommissioned).Select(i => i.Id).ToListAsync(ct);
        var unlisted = candidates.Where(id => !listed.Contains(id)).Take(MaxScope).ToList();
        var included = scope.Where(s => s.Status == CampaignInstallationStatus.Included).Select(s => s.InstallationId).ToList();
        var evaluated = await exposure.EvaluateAsync(campaign.Subject, [.. included, .. unlisted], ct);
        var target = campaign.TargetReleaseId is { } r
            ? await db.Releases.AsNoTracking().Where(x => x.Id == r).Select(x => new { x.Id, x.ExternalId, x.VersionLabel }).SingleAsync(ct)
            : null;
        var tasks = await db.CampaignTasks.AsNoTracking().Where(t => t.CampaignId == campaignId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ToListAsync(ct);
        var includedSet = included.ToHashSet();
        return new CampaignView(campaign, names.Products[campaign.ProductId], names.Subjects[campaign.Subject],
            target is null ? null : (target.Id, target.ExternalId, target.VersionLabel), scope,
            ImpactView.Sort(evaluated.Where(e => includedSet.Contains(e.Installation.Installation.Id))),
            ImpactView.Sort(evaluated.Where(e => !includedSet.Contains(e.Installation.Installation.Id))), tasks,
            await TargetCandidatesAsync(campaign, ct));
    }

    /// <summary>The releases <see cref="TargetProblemAsync"/> would accept, newest first: the page offers only these.</summary>
    private async Task<IReadOnlyList<(Guid Id, string ExternalId, string VersionLabel)>> TargetCandidatesAsync(Campaign campaign, CancellationToken ct)
    {
        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == campaign.ProductId)
            .Select(r => new { r.Id, r.ExternalId, r.VersionLabel, r.RegisteredAt }).ToListAsync(ct);
        var counting = await exposure.DecidedAsync(campaign.Subject, [.. releases.Select(r => r.Id)], ct);
        return [.. releases.Where(r => counting.GetValueOrDefault(r.Id)?.Outcome is AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected)
            .OrderByDescending(r => r.RegisteredAt).ThenBy(r => r.ExternalId, StringComparer.Ordinal).Select(r => (r.Id, r.ExternalId, r.VersionLabel))];
    }

    public Task<List<CampaignScopeEvent>> ScopeHistoryAsync(Guid campaignId, CancellationToken ct) =>
        db.CampaignScopeEvents.AsNoTracking().Where(e => e.CampaignId == campaignId).OrderByDescending(e => e.Revision).ThenByDescending(e => e.OccurredAt)
            .Take(100).ToListAsync(ct);

    public async Task<CampaignResult<Campaign>> CreateAsync(CampaignInput input, Guid? actor, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().Where(p => p.Id == input.ProductId).Select(p => new { p.Id, p.Name }).SingleOrDefaultAsync(ct);
        if (product is null)
        {
            return CampaignResult.Invalid<Campaign>("productId", "Not a product of this organisation.");
        }

        // The issue stays locked until the campaign is written, so nobody withdraws it in between.
        await using var tx = input.KnownIssueId is null || db.Database.CurrentTransaction is not null ? null : await db.Database.BeginTransactionAsync(ct);
        var (found, refusal) = input.KnownIssueId is { } issueId ? await IssueAsync(product.Id, issueId, ct) : await VulnerabilityAsync(product.Id, input.VulnerabilityId ?? "", ct);
        if (found is not { } subject)
        {
            return refusal!;
        }

        if (input.TargetReleaseId is { } target && await TargetProblemAsync(product.Id, subject.Subject, target, ct) is { } problem)
        {
            return CampaignResult.Invalid<Campaign>("targetReleaseId", problem);
        }

        var inProduct = await db.Installations.AsNoTracking()
            .Where(i => i.ProductId == product.Id && i.Status != UnitStatus.Decommissioned).Select(i => i.Id).ToListAsync(ct);
        List<Guid> scope;
        if (input.InstallationIds is { } chosen)
        {
            var allowed = inProduct.ToHashSet();
            if (chosen.Any(id => !allowed.Contains(id)))
            {
                return CampaignResult.Invalid<Campaign>("installationIds", "Only installations of this product that are not decommissioned can be in scope.");
            }

            scope = [.. chosen.Distinct()];
        }
        else
        {
            // By default every installation of the product that still counts, known state or not (WF-03 step 3).
            scope = inProduct;
        }

        if (scope.Count > MaxScope)
        {
            return CampaignResult.Invalid<Campaign>("installationIds", $"At most {MaxScope} installations per campaign.");
        }

        // The choice of a person stands; by default confirmed data may leave an installation out, and it stays listed with the reason.
        var leftOut = input.InstallationIds is null && subject.Kind == SubjectKind.KnownIssue
            ? (await issueScope.LeftOutAsync(subject.Id, ct)).Where(scope.Contains).ToHashSet() : [];
        scope.RemoveAll(leftOut.Contains);

        var now = clock.UtcNow;
        var campaign = new Campaign
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = product.Id,
            VulnerabilityId = subject.Kind == SubjectKind.Vulnerability ? subject.Id : null,
            KnownIssueId = subject.Kind == SubjectKind.KnownIssue ? subject.Id : null,
            Title = string.IsNullOrWhiteSpace(input.Title) ? DefaultTitle(subject, product.Name) : input.Title.Trim(),
            OwnerRef = input.OwnerRef.Trim(),
            TargetReleaseId = input.TargetReleaseId,
            DueAt = input.DueAt,
            ScopeRevision = 1,
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
        };
        db.Campaigns.Add(campaign);
        foreach (var id in scope)
        {
            db.CampaignInstallations.Add(new CampaignInstallation
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                CampaignId = campaign.Id,
                InstallationId = id,
                Status = CampaignInstallationStatus.Included,
                InclusionReason = InclusionReasons.InitialScope,
                IncludedAt = now,
                IncludedInRevision = 1,
            });
        }

        foreach (var id in leftOut)
        {
            db.CampaignInstallations.Add(new CampaignInstallation
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                CampaignId = campaign.Id,
                InstallationId = id,
                Status = CampaignInstallationStatus.Excluded,
                InclusionReason = InclusionReasons.InitialScope,
                IncludedAt = now,
                ExcludedAt = now,
                ExclusionReason = ExclusionReasons.ConditionNotMet,
            });
        }

        ScopeEvent(campaign, "created", scope, null, actor, now);
        if (leftOut.Count > 0)
        {
            ScopeEvent(campaign, "excluded", [.. leftOut], ExclusionReasons.ConditionNotMet, null, now);
        }

        audit.Add("campaign.created", Tenant, objectType: "campaign", objectId: campaign.Id.ToString(),
            details: subject.Kind == SubjectKind.Vulnerability
                ? new { productId = product.Id, vulnerability = subject.Identifier, installations = scope.Count }
                : new { productId = product.Id, knownIssueId = subject.Id, installations = scope.Count });
        outbox.Add("campaign.created", Tenant, new { campaignId = campaign.Id, productId = product.Id, vulnerabilityId = campaign.VulnerabilityId, knownIssueId = campaign.KnownIssueId });
        try
        {
            await db.SaveChangesAsync(ct);
            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ux_campaigns_running" or "ux_campaigns_running_issue" })
        {
            return new(CampaignOutcome.Conflict, null, Detail: subject.Kind == SubjectKind.Vulnerability ? AlreadyRunning : IssueAlreadyRunning);
        }

        return new(CampaignOutcome.Ok, campaign);
    }

    public async Task<CampaignResult<Campaign>> UpdateAsync(Guid campaignId, CampaignChanges changes, Guid? actor, CancellationToken ct)
    {
        var campaign = await db.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId, ct);
        if (campaign is null)
        {
            return new(CampaignOutcome.NotFound, null);
        }

        var fields = new List<string>();
        if (changes.Title is { } title && title.Trim() != campaign.Title)
        {
            campaign.Title = title.Trim();
            fields.Add("title");
        }

        if (changes.OwnerRef is { } owner && owner.Trim() != campaign.OwnerRef)
        {
            campaign.OwnerRef = owner.Trim();
            fields.Add("ownerRef");
        }

        var due = changes.ClearDueAt ? null : changes.DueAt ?? campaign.DueAt;
        if (due != campaign.DueAt)
        {
            campaign.DueAt = due;
            fields.Add("dueAt");
        }

        var target = changes.ClearTargetRelease ? null : changes.TargetReleaseId ?? campaign.TargetReleaseId;
        if (target != campaign.TargetReleaseId)
        {
            if (target is { } t && await TargetProblemAsync(campaign.ProductId, campaign.Subject, t, ct) is { } problem)
            {
                return CampaignResult.Invalid<Campaign>("targetReleaseId", problem);
            }

            campaign.TargetReleaseId = target;
            fields.Add("targetReleaseId");
        }

        if (fields.Count == 0)
        {
            return new(CampaignOutcome.Unchanged, campaign);
        }

        campaign.UpdatedAt = clock.UtcNow;
        audit.Add("campaign.updated", Tenant, objectType: "campaign", objectId: campaign.Id.ToString(), details: new { fields, actor });
        await db.SaveChangesAsync(ct);
        return new(CampaignOutcome.Ok, campaign);
    }

    /// <summary>
    /// The release chosen installations go to, before the one of the campaign (PSCP-192); null takes their own target away.
    /// The same rule as for the campaign: a release of the product with an approved decision that it has the fix.
    /// </summary>
    public async Task<CampaignResult<Campaign>> TargetAsync(Guid campaignId, IReadOnlyList<Guid> installationIds, Guid? releaseId, CancellationToken ct)
    {
        if (await db.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId, ct) is not { } campaign)
        {
            return new(CampaignOutcome.NotFound, null);
        }

        if (releaseId is { } target && await TargetProblemAsync(campaign.ProductId, campaign.Subject, target, ct) is { } problem)
        {
            return CampaignResult.Invalid<Campaign>("targetReleaseId", problem);
        }

        var ids = installationIds.Distinct().ToList();
        var rows = await db.CampaignInstallations.Where(s => s.CampaignId == campaignId && s.Status == CampaignInstallationStatus.Included && ids.Contains(s.InstallationId)).ToListAsync(ct);
        if (ids.Count == 0 || rows.Count != ids.Count)
        {
            return CampaignResult.Invalid<Campaign>("installationIds", "Only installations in the campaign's scope can have a target.");
        }

        foreach (var row in rows)
        {
            row.TargetReleaseId = releaseId;
        }

        campaign.UpdatedAt = clock.UtcNow;
        audit.Add("campaign.targets_set", Tenant, objectType: "campaign", objectId: campaignId.ToString(), details: new { targetReleaseId = releaseId, installations = ids.Count });
        await db.SaveChangesAsync(ct);
        return new(CampaignOutcome.Ok, campaign);
    }

    /// <summary>
    /// Includes installations of the product (new ones or excluded earlier) or excludes included or new ones with a
    /// reason. Each call is one scope revision; <paramref name="expectedRevision"/> guards against a stale view.
    /// </summary>
    public async Task<CampaignResult<Campaign>> ChangeScopeAsync(Guid campaignId, int expectedRevision, bool include, IReadOnlyList<Guid> installationIds,
        string? reason, Guid? actor, CancellationToken ct)
    {
        var campaign = await db.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId, ct);
        if (campaign is null)
        {
            return new(CampaignOutcome.NotFound, null);
        }

        if (campaign.ScopeRevision != expectedRevision)
        {
            return new(CampaignOutcome.Conflict, campaign, Detail: "The scope changed meanwhile. Reload and try again.");
        }

        var ids = installationIds.Distinct().ToList();
        var allowed = (await db.Installations.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && i.ProductId == campaign.ProductId && (!include || i.Status != UnitStatus.Decommissioned))
            .Select(i => i.Id).ToListAsync(ct)).ToHashSet();
        if (ids.Count == 0 || ids.Any(id => !allowed.Contains(id)))
        {
            return CampaignResult.Invalid<Campaign>("installationIds",
                include ? "Only installations of this product that are not decommissioned can be included." : "Only installations of this product can be excluded.");
        }

        var rows = await db.CampaignInstallations.Where(s => s.CampaignId == campaignId && ids.Contains(s.InstallationId)).ToDictionaryAsync(s => s.InstallationId, ct);
        var wanted = include ? CampaignInstallationStatus.Included : CampaignInstallationStatus.Excluded;
        var changed = ids.Where(id => !rows.TryGetValue(id, out var row) || row.Status != wanted).ToList();
        if (changed.Count == 0)
        {
            return new(CampaignOutcome.Unchanged, campaign);
        }

        if (include && await db.CampaignInstallations.CountAsync(s => s.CampaignId == campaignId && s.Status == CampaignInstallationStatus.Included, ct)
            + changed.Count > MaxScope)
        {
            return CampaignResult.Invalid<Campaign>("installationIds", $"At most {MaxScope} installations per campaign.");
        }

        var now = clock.UtcNow;
        campaign.ScopeRevision++;
        campaign.UpdatedAt = now;
        foreach (var id in changed)
        {
            if (!rows.TryGetValue(id, out var row))
            {
                row = new CampaignInstallation
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = Tenant,
                    CampaignId = campaignId,
                    InstallationId = id,
                    InclusionReason = InclusionReasons.AddedByUser,
                };
                db.CampaignInstallations.Add(row);
            }

            row.Status = wanted;
            if (include)
            {
                row.IncludedAt = now;
                row.IncludedInRevision = campaign.ScopeRevision;
                row.ExcludedAt = null;
                row.ExclusionReason = null;
            }
            else
            {
                if (row.IncludedInRevision == 0)
                {
                    row.IncludedAt = now; // never included: the row records the decision about a new installation
                }

                row.ExcludedAt = now;
                row.ExclusionReason = reason;
            }
        }

        ScopeEvent(campaign, include ? "included" : "excluded", changed, reason, actor, now);
        audit.Add(include ? "campaign.scope_included" : "campaign.scope_excluded", Tenant, objectType: "campaign", objectId: campaign.Id.ToString(),
            details: new { revision = campaign.ScopeRevision, installations = changed, reason });
        outbox.Add("campaign.scope_changed", Tenant, new { campaignId, revision = campaign.ScopeRevision });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(CampaignOutcome.Conflict, null, Detail: "The scope changed meanwhile. Reload and try again.");
        }

        return new(CampaignOutcome.Ok, campaign);
    }

    public async Task<CampaignResult<CampaignTask>> AddTaskAsync(Guid campaignId, TaskInput input, Guid? actor, CancellationToken ct)
    {
        var campaign = await db.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == campaignId, ct);
        if (campaign is null)
        {
            return new(CampaignOutcome.NotFound, null);
        }

        if (input.InstallationId is { } installation
            && !await db.CampaignInstallations.AnyAsync(s => s.CampaignId == campaignId && s.InstallationId == installation
                && s.Status == CampaignInstallationStatus.Included, ct))
        {
            return CampaignResult.Invalid<CampaignTask>("installationId", "Tasks can only name an installation in the campaign's scope.");
        }

        var now = clock.UtcNow;
        var task = new CampaignTask
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CampaignId = campaignId,
            InstallationId = input.InstallationId,
            Type = input.Type,
            Title = input.Title.Trim(),
            OwnerRef = input.OwnerRef?.Trim(),
            DueAt = input.DueAt,
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
        };
        db.CampaignTasks.Add(task);
        audit.Add("campaign.task_created", Tenant, objectType: "campaign_task", objectId: task.Id.ToString(),
            details: new { campaignId, type = Persistence.Configurations.SnakeEnumPublic.ToWire(task.Type) });
        await db.SaveChangesAsync(ct);
        return new(CampaignOutcome.Ok, task);
    }

    public async Task<CampaignResult<CampaignTask>> UpdateTaskAsync(Guid taskId, TaskChanges changes, Guid? actor, CancellationToken ct)
    {
        var task = await db.CampaignTasks.SingleOrDefaultAsync(t => t.Id == taskId, ct);
        if (task is null)
        {
            return new(CampaignOutcome.NotFound, null);
        }

        if (CampaignTask.IsFinal(task.Status))
        {
            return new(CampaignOutcome.Conflict, task, Detail: "A finished task does not change; create a new task to try again.");
        }

        var fields = new List<string>();
        if (changes.Status is { } status && status != task.Status)
        {
            if (status is CampaignTaskStatus.Done or CampaignTaskStatus.Failed && string.IsNullOrWhiteSpace(changes.Result))
            {
                return CampaignResult.Invalid<CampaignTask>("result", "Say what happened when a task is done or failed.");
            }

            task.Status = status;
            fields.Add("status");
            if (CampaignTask.IsFinal(status))
            {
                task.CompletedAt = clock.UtcNow;
            }
        }

        if (changes.Result is { } result && result.Trim() != task.Result)
        {
            task.Result = result.Trim();
            fields.Add("result");
        }

        if (changes.OwnerRef is { } owner && owner.Trim() != task.OwnerRef)
        {
            task.OwnerRef = owner.Trim();
            fields.Add("ownerRef");
        }

        var due = changes.ClearDueAt ? null : changes.DueAt ?? task.DueAt;
        if (due != task.DueAt)
        {
            task.DueAt = due;
            fields.Add("dueAt");
        }

        if (fields.Count == 0)
        {
            return new(CampaignOutcome.Unchanged, task);
        }

        task.UpdatedAt = clock.UtcNow;
        audit.Add("campaign.task_updated", Tenant, objectType: "campaign_task", objectId: task.Id.ToString(),
            details: new { task.CampaignId, fields, status = Persistence.Configurations.SnakeEnumPublic.ToWire(task.Status), actor });
        await db.SaveChangesAsync(ct);
        return new(CampaignOutcome.Ok, task);
    }

    private const string AlreadyRunning = "A running campaign for this product and vulnerability already exists.";
    private const string IssueAlreadyRunning = "A running campaign for this known issue already exists.";

    private async Task<(CampaignSubject? Subject, CampaignResult<Campaign>? Refusal)> VulnerabilityAsync(Guid productId, string identifier, CancellationToken ct)
    {
        // Identifiers a person joined as one vulnerability have one campaign, under the primary one (ADR-038).
        if (await joined.PrimaryAsync(identifier, ct) is not { } vulnerability)
        {
            return (null, CampaignResult.Invalid<Campaign>("vulnerabilityId", "Not a vulnerability known to this organisation. Import findings or write an assessment first."));
        }

        var same = await joined.GroupAsync(vulnerability.Id, ct);
        return same.IsJoined && await db.Campaigns.AnyAsync(c => c.ProductId == productId && c.VulnerabilityId != null && same.Ids.Contains(c.VulnerabilityId.Value)
                && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened), ct)
            ? (null, new(CampaignOutcome.Conflict, null, Detail: AlreadyRunning))
            : (new(SubjectKind.Vulnerability, vulnerability.Id, vulnerability.Identifier, null), null);
    }

    /// <summary>Only an approved issue may start work.</summary>
    private async Task<(CampaignSubject? Subject, CampaignResult<Campaign>? Refusal)> IssueAsync(Guid productId, Guid issueId, CancellationToken ct)
    {
        var issue = await db.KnownIssues.FromSql($"SELECT * FROM aftory.known_issues WHERE id = {issueId} FOR SHARE").AsNoTracking().SingleOrDefaultAsync(ct);
        if (issue is null || issue.ProductId != productId)
        {
            return (null, CampaignResult.Invalid<Campaign>("knownIssueId", "Not a known issue of this product."));
        }

        if (issue.Status != KnownIssueStatus.Approved)
        {
            return (null, new(CampaignOutcome.Conflict, null, Detail: "Approve the known issue first: a campaign needs approved content and assessments."));
        }

        var title = await db.KnownIssueRevisions.AsNoTracking().Where(r => r.IssueId == issueId && r.Number == issue.ApprovedRevision).Select(r => r.Title).SingleAsync(ct);
        return (new(SubjectKind.KnownIssue, issue.Id, issue.ExternalId, title), null);
    }

    private static string DefaultTitle(CampaignSubject subject, string productName)
    {
        var title = subject.Title is { } said ? $"{subject.Identifier}: {said}" : $"{subject.Identifier} in {productName}";
        return title.Length <= Campaign.MaxTitleLength ? title : title[..(Campaign.MaxTitleLength - 1)].TrimEnd() + "…";
    }

    /// <summary>The target must be a release of the product whose approved assessment says fixed or not affected.</summary>
    internal async Task<string?> TargetProblemAsync(Guid productId, Subject subject, Guid releaseId, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId && r.ProductId == productId, ct))
        {
            return "Not a release of this product.";
        }

        var outcome = (await exposure.DecidedAsync(subject, [releaseId], ct)).GetValueOrDefault(releaseId)?.Outcome;
        return outcome is AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected
            ? null
            : subject.Kind == SubjectKind.KnownIssue ? "The target release needs an approved decision that it has the fix or never had the fault."
            : "The target release needs an approved fixed or not affected assessment for this vulnerability.";
    }

    private void ScopeEvent(Campaign campaign, string action, List<Guid> installations, string? reason, Guid? actor, DateTimeOffset now) =>
        db.CampaignScopeEvents.Add(new CampaignScopeEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CampaignId = campaign.Id,
            Revision = campaign.ScopeRevision,
            Action = action,
            InstallationIds = installations,
            Reason = reason,
            ActorId = actor,
            OccurredAt = now,
        });

    private async Task<(Dictionary<Guid, string> Products, IReadOnlyDictionary<Subject, CampaignSubject> Subjects)> NamesAsync(IReadOnlyCollection<Campaign> campaigns,
        CancellationToken ct)
    {
        var productIds = campaigns.Select(c => c.ProductId).Distinct().ToList();
        return (await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct),
            await db.SubjectNamesAsync(campaigns, ct));
    }
}
