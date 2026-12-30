// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Ai;
using Aftory.Domain.Alerts;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Communications;
using Aftory.Domain.Cra;
using Aftory.Domain.CustomerAccess;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Intake;
using Aftory.Domain.Integrations;
using Aftory.Domain.Notifications;
using Aftory.Domain.Planning;
using Aftory.Domain.PublicAdvisories;
using Aftory.Domain.TechnicalFiles;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Platform;

/// <summary>What an audited object is called today, and the page that shows it (its own or the one it belongs to).</summary>
public sealed record AuditObject(string Name, string? PageType, Guid? PageId);

/// <summary>
/// Names for the objects of a page of audit events (PSCP-124). The trail itself stores identifiers only (docs/18 §1), so
/// a name is looked up when somebody reads, in the reader's organisation. An object that is gone has no name; its
/// identifier in the event stays. One query per type of object, however many events there are.
/// </summary>
public sealed class AuditObjects(AftoryDbContext db)
{
    private sealed record Row(Guid Id, string? Name, Guid? Page);

    private sealed record Lookup(string? PageType, Func<AftoryDbContext, List<Guid>, IQueryable<Row>> Rows);

    private static readonly Dictionary<string, Lookup> Lookups = new(StringComparer.Ordinal)
    {
        ["product"] = new("product", (db, ids) => db.Products.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, x.Id))),
        // Two builds can share a version label, so the release's own identifier goes with it (docs/19).
        ["release"] = new("release", (db, ids) => db.Releases.Where(x => ids.Contains(x.Id))
            .Join(db.Products, x => x.ProductId, p => p.Id, (x, p) =>
                new Row(x.Id, p.Name + " " + x.VersionLabel + (x.ExternalId == x.VersionLabel ? "" : " (" + x.ExternalId + ")"), x.Id))),
        ["customer"] = new("customer", (db, ids) => db.Customers.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, x.Id))),
        ["installation"] = new("installation", (db, ids) => db.Installations.Where(x => ids.Contains(x.Id))
            .Join(db.Customers, x => x.CustomerId, c => c.Id, (x, c) => new Row(x.Id, c.Name + ", " + x.ExternalId, x.Id))),
        ["node"] = new("installation", (db, ids) => db.Nodes.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.ExternalId, x.InstallationId))),
        ["source"] = new("source", (db, ids) => db.Sources.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, x.Id))),
        ["offline_report_key"] = new("source", (db, ids) => db.OfflineReportKeys.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, x.SourceId))),
        ["observation"] = new("source", (db, ids) => db.Observations.Where(x => ids.Contains(x.Id))
            .Join(db.Sources, x => x.SourceId, s => s.Id, (x, s) => new Row(x.Id, s.Name, s.Id))),
        ["known_issue"] = new("known_issue", (db, ids) => db.KnownIssues.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.ExternalId, x.Id))),
        ["campaign"] = new("campaign", (db, ids) => db.Set<Campaign>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Title, x.Id))),
        ["campaign_task"] = new("campaign", (db, ids) => db.Set<CampaignTask>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Title, x.CampaignId))),
        ["campaign_plan"] = new("campaign", (db, ids) => db.Set<CampaignPlan>().Where(x => ids.Contains(x.Id))
            .Join(db.Set<Campaign>(), x => x.CampaignId, c => c.Id, (x, c) => new Row(x.Id, c.Title, c.Id))),
        ["campaign_report"] = new("campaign", (db, ids) => db.Set<CampaignReport>().Where(x => ids.Contains(x.Id))
            .Join(db.Set<Campaign>(), x => x.CampaignId, c => c.Id, (x, c) => new Row(x.Id, c.Title, c.Id))),
        ["jira_link"] = new("campaign", (db, ids) => db.Set<JiraLink>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.IssueKey, x.CampaignId))),
        ["customer_evidence_pack"] = new("customer", (db, ids) => db.Set<CustomerEvidencePack>().Where(x => ids.Contains(x.Id))
            .Join(db.Customers, x => x.CustomerId, c => c.Id, (x, c) => new Row(x.Id, c.Name, c.Id))),
        ["patch_comparison"] = new(null, (db, ids) => db.PatchComparisons.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Title, null))),
        ["patch_decision"] = new("campaign", (db, ids) => db.PatchDecisions.Where(x => ids.Contains(x.Id))
            .Join(db.Set<Campaign>(), x => x.CampaignId, c => c.Id, (x, c) => new Row(x.Id, c.Title, c.Id))),
        ["upgrade_plan"] = new("customer", (db, ids) => db.UpgradePlans.Where(x => ids.Contains(x.Id))
            .Join(db.Customers, x => x.CustomerId, c => c.Id, (x, c) => new { x, c.Name })
            .Join(db.Releases, x => x.x.TargetReleaseId, r => r.Id, (x, r) => new Row(x.x.Id, x.Name + ": " + r.VersionLabel, x.x.CustomerId))),
        ["customer_access_link"] = new("customer", (db, ids) => db.Set<CustomerAccessLink>().Where(x => ids.Contains(x.Id))
            .Join(db.Customers, x => x.CustomerId, c => c.Id, (x, c) => new Row(x.Id, c.Name + ": " + x.Label, c.Id))),
        ["customer_scan"] = new("customer_scan", (db, ids) => db.CustomerScans.Where(x => ids.Contains(x.Id))
            .Join(db.Customers, x => x.CustomerId, c => c.Id, (x, c) => new Row(x.Id, c.Name + ": " + x.Title, x.Id))),
        // The customer, never the person: contact data stays where it is managed and can be erased (docs/70).
        ["customer_contact"] = new("customer", (db, ids) => db.Set<CustomerSecurityContact>().Where(x => ids.Contains(x.Id))
            .Join(db.Customers, x => x.CustomerId, c => c.Id, (x, c) => new Row(x.Id, c.Name, c.Id))),
        ["customer_notice"] = new("customer_notice", (db, ids) => db.Set<CustomerCommunication>().Where(x => ids.Contains(x.Id))
            .Select(x => new
            {
                x,
                Identifier = db.Vulnerabilities.Where(v => v.Id == x.VulnerabilityId).Select(v => v.Identifier).FirstOrDefault()
                ?? db.KnownIssues.Where(k => k.Id == x.KnownIssueId).Select(k => k.ExternalId).FirstOrDefault()
            })
            .Join(db.Products, x => x.x.ProductId, p => p.Id, (x, p) => new Row(x.x.Id, x.Identifier + ", " + p.Name, x.x.Id))),
        ["public_advisory"] = new("public_advisory", (db, ids) => db.Set<PublicAdvisory>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.TrackingId, x.Id))),
        ["cra_case"] = new("cra_case", (db, ids) => db.Set<CraCase>().Where(x => ids.Contains(x.Id))
            .Select(x => new Row(x.Id, x.Title ?? db.Vulnerabilities.Where(v => v.Id == x.VulnerabilityId).Select(v => v.Identifier).FirstOrDefault(), x.Id))),
        // Its page is found by the identifier, not by a record id, so the name carries no link.
        ["vulnerability"] = new(null, (db, ids) => db.Vulnerabilities.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Identifier, null))),
        ["security_alert"] = new("security_alert", (db, ids) => db.Set<SecurityAlert>().Where(x => ids.Contains(x.Id))
            .Join(db.Products, x => x.ProductId, p => p.Id, (x, p) => new Row(x.Id, x.VulnerabilityId + ", " + p.Name, x.Id))),
        ["vulnerability_report"] = new("vulnerability_report", (db, ids) => db.Set<VulnerabilityReport>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Reference, x.Id))),
        ["technical_file"] = new("release", (db, ids) => db.Set<TechnicalFile>().Where(x => ids.Contains(x.Id))
            .Join(db.Releases, x => x.ReleaseId, r => r.Id, (x, r) => new { x.Id, r })
            .Join(db.Products, x => x.r.ProductId, p => p.Id, (x, p) => new Row(x.Id, p.Name + " " + x.r.VersionLabel + (x.r.ExternalId == x.r.VersionLabel ? "" : " (" + x.r.ExternalId + ")"), x.r.Id))),
        ["dependency_track_mapping"] = new("release", (db, ids) => db.Set<DependencyTrackMapping>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.ProjectName, x.ReleaseId))),
        ["alert_rule"] = new(null, (db, ids) => db.Set<AlertRule>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, null))),
        ["webhook"] = new(null, (db, ids) => db.Set<WebhookEndpoint>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, null))),
        ["api_token"] = new(null, (db, ids) => db.ApiTokens.Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, null))),
        ["ai_profile"] = new(null, (db, ids) => db.Set<AiProfile>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, null))),
        ["catalog_action"] = new(null, (db, ids) => db.Set<CatalogAction>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, null))),
        ["fleet_report_schedule"] = new(null, (db, ids) => db.Set<FleetReportSchedule>().Where(x => ids.Contains(x.Id)).Select(x => new Row(x.Id, x.Name, null))),
    };

    /// <summary>The types of objects that have a name.</summary>
    public static IReadOnlyCollection<string> NamedTypes => Lookups.Keys;

    /// <summary>Keyed by the event's object type and identifier. The query filter keeps the lookup inside the current organisation.</summary>
    public async Task<IReadOnlyDictionary<(string Type, string Id), AuditObject>> FindAsync(IEnumerable<(string? Type, string? Id)> objects, CancellationToken ct)
    {
        var found = new Dictionary<(string, string), AuditObject>();
        foreach (var group in objects.Where(o => o.Type is not null && o.Id is not null).Distinct().GroupBy(o => o.Type!, StringComparer.Ordinal))
        {
            if (!Lookups.TryGetValue(group.Key, out var lookup))
            {
                continue;
            }

            var ids = group.Select(o => Guid.TryParse(o.Id, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).ToList();
            if (ids.Count == 0)
            {
                continue;
            }

            foreach (var row in await lookup.Rows(db, ids).AsNoTracking().ToListAsync(ct))
            {
                if (row.Name is { Length: > 0 } name)
                {
                    found[(group.Key, row.Id.ToString())] = new(name, lookup.PageType, row.Page);
                }
            }
        }

        return found;
    }
}
