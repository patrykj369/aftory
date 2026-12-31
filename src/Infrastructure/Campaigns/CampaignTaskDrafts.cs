// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Campaigns;

/// <summary>A task that a plan or a strategy proposes. The key says which piece of work it is, so the same work gets one task.</summary>
public sealed record TaskDraft(string Key, CampaignTaskType Type, string Title, Guid? InstallationId, string? InstallationExternalId);

public sealed record TaskDraftRow(Guid? InstallationId, string? InstallationExternalId, string Type, string Title, string Status, Guid? TaskId);

/// <summary>What would be added to the campaign, and the mark of exactly this list, which the confirmation has to bring back.</summary>
public sealed record TaskDraftPreview(Guid CampaignId, IReadOnlyList<TaskDraftRow> Rows, int New, string PreviewSha256);

/// <summary>
/// Tasks out of an upgrade plan or a patch strategy (docs/115 §9, docs/116 §8): first the list, then the same list confirmed.
/// They are ordinary tasks of a running campaign; a finished one proves nothing.
/// </summary>
public sealed class CampaignTaskDrafts(AftoryDbContext db, AuditLog audit, IClock clock)
{
    public const int MaxTasks = 200;

    /// <summary>The running campaign about the product, locked until the transaction ends.</summary>
    public async Task<Change<Campaign>> LockAsync(Guid? campaignId, Guid productId, CancellationToken ct)
    {
        var campaign = campaignId is null ? null : await db.Campaigns.FromSql($"SELECT * FROM aftory.campaigns WHERE id = {campaignId} FOR UPDATE").AsNoTracking().SingleOrDefaultAsync(ct);
        return campaign is null || campaign.ProductId != productId ? Change.Invalid<Campaign>("campaignId", "A campaign about the product of this plan.")
            : campaign.Status is not (CampaignStatus.Open or CampaignStatus.Reopened) ? Change.Conflict<Campaign>("Tasks can only be added to a running campaign.", "campaign_not_running")
            : Change.Done(campaign);
    }

    /// <summary>
    /// Without <paramref name="confirmed"/> nothing is saved. With the mark of a preview the list is worked out again, and only
    /// when it is the same the tasks are created. The caller holds the transaction and commits it.
    /// </summary>
    public async Task<Change<TaskDraftPreview>> AddAsync(Campaign campaign, string origin, Guid originId, IReadOnlyList<TaskDraft> drafts, string? confirmed, Guid? actor, CancellationToken ct)
    {
        var inScope = (await db.CampaignInstallations.AsNoTracking().Where(s => s.CampaignId == campaign.Id && s.Status == CampaignInstallationStatus.Included).Select(s => s.InstallationId).ToListAsync(ct)).ToHashSet();
        var keys = drafts.Select(d => d.Key).ToList();
        var had = (await db.CampaignTasks.AsNoTracking().Where(t => t.CampaignId == campaign.Id && t.PlanCandidateId != null && keys.Contains(t.PlanCandidateId)
            && t.Status != CampaignTaskStatus.Cancelled && t.Status != CampaignTaskStatus.Failed).Select(t => new { t.Id, t.PlanCandidateId }).ToListAsync(ct))
            .GroupBy(t => t.PlanCandidateId!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Id, StringComparer.Ordinal);
        var rows = drafts.DistinctBy(d => d.Key).Select(d => (Draft: d, Title: d.Title.Length <= 200 ? d.Title : d.Title[..200])).Select(d => (d.Draft, Row: new TaskDraftRow(d.Draft.InstallationId,
            d.Draft.InstallationExternalId, SnakeEnumPublic.ToWire(d.Draft.Type), d.Title,
            d.Draft.InstallationId is { } i && !inScope.Contains(i) ? "not_in_campaign" : had.ContainsKey(d.Draft.Key) ? "exists" : "new", had.TryGetValue(d.Draft.Key, out var task) ? task : null))).ToList();
        var mark = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', rows.Select(r => $"{r.Draft.Key} {r.Row.Status} {r.Row.Title}").Prepend($"{origin} {originId} {campaign.Id}")))));
        var preview = new TaskDraftPreview(campaign.Id, [.. rows.Select(r => r.Row)], rows.Count(r => r.Row.Status == "new"), mark);
        if (confirmed is null)
        {
            return Change.Done(preview);
        }

        if (!string.Equals(confirmed, mark, StringComparison.Ordinal))
        {
            return Change.Conflict<TaskDraftPreview>("The list of tasks changed since it was shown. Look at it again.", "preview_changed");
        }

        var now = clock.UtcNow;
        var added = new List<TaskDraftRow>();
        foreach (var (draft, row) in rows)
        {
            if (row.Status != "new")
            {
                added.Add(row);
                continue;
            }

            var task = new CampaignTask
            {
                Id = Guid.CreateVersion7(),
                TenantId = campaign.TenantId,
                CampaignId = campaign.Id,
                InstallationId = row.InstallationId,
                Type = draft.Type,
                Title = row.Title,
                CreatedAt = now,
                CreatedBy = actor,
                UpdatedAt = now,
                PlanCandidateId = draft.Key,
            };
            db.CampaignTasks.Add(task);
            audit.Add("campaign.task_created", campaign.TenantId, objectType: "campaign_task", objectId: task.Id.ToString(), details: new { campaignId = campaign.Id, type = row.Type, origin, originId });
            added.Add(row with { Status = "created", TaskId = task.Id });
        }

        await db.SaveChangesAsync(ct);
        return Change.Done(preview with { Rows = added });
    }
}
