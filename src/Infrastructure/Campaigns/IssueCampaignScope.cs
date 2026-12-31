// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Campaigns;

/// <summary>
/// Installations left out of a campaign because the fault cannot occur there (PSCP-183, docs/114 §6). They run a release with
/// the fault, so they come back by themselves as soon as confirmed data stop saying that a condition is not met.
/// </summary>
public sealed class IssueCampaignScope(AftoryDbContext db, KnownIssueImpact impact, AuditLog audit, Outbox outbox, IClock clock)
{
    /// <summary>The installations a new campaign leaves out.</summary>
    public async Task<IReadOnlySet<Guid>> LeftOutAsync(Guid issueId, CancellationToken ct) =>
        (await impact.ForAsync(issueId, null, ct))?.Rows.Where(r => r.Reason == KnownIssueScope.ConditionNotMet).Select(r => r.Exposure.Installation.Installation.Id).ToHashSet() ?? [];

    /// <summary>
    /// Brings back what is not left out any more. Returns the products whose campaigns changed. Runs inside the caller's
    /// transaction, one at a time per organisation, so that one return is written once.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> ReturnAsync(Guid? productId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"campaign-return:" + db.CurrentTenantId}, 0))", ct);
        var rows = await (from s in db.CampaignInstallations
                          where s.Status == CampaignInstallationStatus.Excluded && s.ExclusionReason == ExclusionReasons.ConditionNotMet
                          join c in db.Campaigns on s.CampaignId equals c.Id
                          where c.KnownIssueId != null && (productId == null || c.ProductId == productId)
                              && db.KnownIssues.Any(i => i.Id == c.KnownIssueId && i.Status == KnownIssueStatus.Approved)
                              && db.Installations.Any(i => i.Id == s.InstallationId && i.Status != UnitStatus.Decommissioned)
                          select new { s, c }).ToListAsync(ct);
        var products = new HashSet<Guid>();
        var now = clock.UtcNow;
        foreach (var issue in rows.GroupBy(r => r.c.KnownIssueId!.Value))
        {
            var still = await LeftOutAsync(issue.Key, ct);
            foreach (var campaign in issue.Where(r => !still.Contains(r.s.InstallationId)).GroupBy(r => r.c.Id))
            {
                var c = campaign.First().c;
                var back = campaign.Select(r => r.s.InstallationId).ToList();
                c.ScopeRevision++;
                c.UpdatedAt = now;
                foreach (var row in campaign.Select(r => r.s))
                {
                    row.Status = CampaignInstallationStatus.Included;
                    row.IncludedAt = now;
                    row.IncludedInRevision = c.ScopeRevision;
                    row.ExcludedAt = null;
                    row.ExclusionReason = null;
                }

                db.CampaignScopeEvents.Add(new CampaignScopeEvent
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = c.TenantId,
                    CampaignId = c.Id,
                    Revision = c.ScopeRevision,
                    Action = "included",
                    InstallationIds = back,
                    Reason = ExclusionReasons.ConditionNoLongerExcludes,
                    OccurredAt = now,
                });
                audit.Add("campaign.scope_included", c.TenantId, objectType: "campaign", objectId: c.Id.ToString(),
                    details: new { revision = c.ScopeRevision, installations = back, reason = ExclusionReasons.ConditionNoLongerExcludes });
                outbox.Add("campaign.scope_changed", c.TenantId, new { campaignId = c.Id, revision = c.ScopeRevision });
                products.Add(c.ProductId);
            }
        }

        if (products.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return products;
    }
}

/// <summary>
/// New facts about the environment, or another dictionary: they can bring installations back into a campaign, and nothing more,
/// so closed campaigns are reviewed only where something came back. Every other event goes through the review itself.
/// </summary>
public sealed class ReturnConditionedInstallations(IssueCampaignScope scope, CampaignClosure closure, string type) : IOutboxHandler
{
    public string Type => type;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        foreach (var product in await scope.ReturnAsync(null, ct))
        {
            await closure.ReviewAsync(product, ct);
        }
    }
}
