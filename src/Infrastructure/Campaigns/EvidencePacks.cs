// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Campaigns;

public sealed record PackDocument(
    int SchemaVersion,
    Guid PackId,
    DateTimeOffset GeneratedAt,
    Guid? GeneratedBy,
    PackCustomer Customer,
    string Statement,
    PackDenominator Denominator,
    IReadOnlyList<PackInstallation> Installations,
    IReadOnlyList<PackCampaign> Campaigns,
    IReadOnlyList<ReportEvidence> Evidence);

public sealed record PackCustomer(Guid Id, string ExternalId, string Name);

/// <summary>
/// What the pack is counted against: all the customer's installations, how many any campaign reached, and how many
/// campaigns were left out because the pack holds at most <see cref="EvidencePacks.MaxCampaigns"/>.
/// </summary>
public sealed record PackDenominator(int Installations, int InCampaigns, int NotInAnyCampaign, int Campaigns, int CampaignsLeftOut);

public sealed record PackInstallation(Guid Id, string ExternalId, string Product, string Environment, string Status, int Campaigns);

/// <summary>One campaign, cut down to the customer's installations.</summary>
public sealed record PackCampaign(
    ReportCampaign Campaign,
    ReportBasis Basis,
    int InScope,
    int Verified,
    int Unresolved,
    IReadOnlyDictionary<string, int> Totals,
    IReadOnlyList<PackResult> Results,
    IReadOnlyList<ReportScopeEntry> Excluded,
    IReadOnlyList<ReportScopeEntry> NewInstallations,
    IReadOnlyList<ReportWaiver> Exceptions,
    IReadOnlyList<ReportCommunication> Communications);

/// <summary>
/// The result for one installation in one campaign: since when it was in scope (found potentially affected), the state
/// now, until when that holds, the newest observation behind it and the ids of every observation.
/// </summary>
public sealed record PackResult(Guid InstallationId, string ExternalId, string Environment, DateTimeOffset? InScopeSince, string State, string Reason,
    DateTimeOffset? ValidUntil, DateTimeOffset? LatestEvidenceAt, string Verdict, Guid? ExceptionId, IReadOnlyList<ReportNode> Nodes,
    IReadOnlyList<ReportGap> Gaps, IReadOnlyList<Guid> EvidenceIds);

public enum PackFormat
{
    Json = 1,
    Csv,
    Html,
    Pdf,
}

/// <summary>
/// Customer evidence packs (PSCP-084): for one customer, every campaign whose scope reaches the customer's installations,
/// each evaluated exactly like a campaign report and cut down to that customer. The pack counts against all the
/// customer's installations, lists unknown and partial results as such, and never says that anything is secure in
/// general. Creating and taking out a pack are audited; renderings are made from the stored bytes only.
/// </summary>
public sealed class EvidencePacks(AftoryDbContext db, CampaignClosure closure, CampaignReports reports, Notifications.WebhookNotifier notifier, AuditLog audit,
    IClock clock)
{
    public const int SchemaVersion = 1;

    /// <summary>Each campaign is evaluated in full, so a pack holds the newest campaigns only and says how many it left out.</summary>
    public const int MaxCampaigns = 50;

    public const string Statement =
        "This pack states what the evidence showed at the evaluation time for the listed vulnerabilities and this customer's " +
        "installations only. It is not a statement that any installation is secure in general. Unknown, partial, stale and " +
        "pending results are reported as such and are not counted as verified. Installations that no campaign reached were " +
        "not evaluated for any vulnerability here.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { WriteIndented = true };

    private Guid Tenant => db.CurrentTenantId;

    public async Task<CustomerEvidencePack?> CreateAsync(Guid customerId, Guid? actor, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return null;
        }

        var installations = await db.Installations.AsNoTracking().Where(i => i.CustomerId == customerId)
            .Join(db.Products.AsNoTracking(), i => i.ProductId, p => p.Id, (i, p) => new { i.Id, i.ExternalId, Product = p.Name, i.Environment, i.Status })
            .OrderBy(i => i.ExternalId).ToListAsync(ct);
        var ids = installations.Select(i => i.Id).ToList();
        var scope = await db.CampaignInstallations.AsNoTracking().Where(s => ids.Contains(s.InstallationId))
            .Select(s => new { s.CampaignId, s.InstallationId, s.Status, s.IncludedAt }).ToListAsync(ct);
        var campaignIds = scope.Select(s => s.CampaignId).Distinct().ToList();
        var newest = await db.Campaigns.AsNoTracking().Where(c => campaignIds.Contains(c.Id))
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Select(c => c.Id).Take(MaxCampaigns).ToListAsync(ct);

        var now = clock.UtcNow;
        var id = Guid.CreateVersion7();
        var mine = ids.ToHashSet();
        var since = scope.Where(s => s.Status == CampaignInstallationStatus.Included)
            .ToDictionary(s => (s.CampaignId, s.InstallationId), s => s.IncludedAt);
        var campaigns = new List<PackCampaign>();
        var evidence = new Dictionary<Guid, ReportEvidence>();
        foreach (var campaignId in newest)
        {
            if (await closure.CheckAsync(campaignId, ct) is not { } evaluated)
            {
                continue;
            }

            var (view, check, exceptions) = evaluated;

            var full = await reports.BuildAsync(Guid.Empty, view, check, exceptions, actor, now, ct);
            var observed = full.Evidence.ToDictionary(e => e.Id);
            var results = full.Installations.Where(i => mine.Contains(i.InstallationId)).Select(i => new PackResult(i.InstallationId, i.ExternalId,
                i.Environment, since.TryGetValue((campaignId, i.InstallationId), out var at) ? at : null, i.State, i.Reason, i.ValidUntil,
                i.EvidenceIds.Select(observed.GetValueOrDefault).OfType<ReportEvidence>().Select(e => (DateTimeOffset?)e.ObservedAt).Max(),
                i.Verdict, i.ExceptionId, i.Nodes, i.Gaps, i.EvidenceIds)).ToList();
            foreach (var e in results.SelectMany(r => r.EvidenceIds).Distinct())
            {
                if (observed.TryGetValue(e, out var o))
                {
                    evidence.TryAdd(e, o);
                }
            }

            var names = results.Select(r => r.ExternalId).ToHashSet(StringComparer.Ordinal);
            var excluded = full.Excluded.Where(e => mine.Contains(e.InstallationId)).ToList();
            var fresh = full.NewInstallations.Where(e => mine.Contains(e.InstallationId)).ToList();
            var totals = full.Totals.Keys.ToDictionary(k => k, k => results.Count(r => r.State == k), StringComparer.Ordinal);
            campaigns.Add(new PackCampaign(full.Campaign, full.Basis, results.Count, results.Count(r => r.State is "fixed" or "not_affected"),
                results.Count(r => r.State is not ("fixed" or "not_affected")), totals, results, excluded, fresh,
                [.. full.Exceptions.Where(x => names.Contains(x.InstallationExternalId))],
                [.. full.Communications.Where(m => names.Contains(m.InstallationExternalId))]));
        }

        var reached = campaigns.SelectMany(c => c.Results.Select(r => r.InstallationId)).ToHashSet();
        var document = new PackDocument(SchemaVersion, id, now, actor, new PackCustomer(customer.Id, customer.ExternalId, customer.Name), Statement,
            new PackDenominator(installations.Count, reached.Count, installations.Count - reached.Count, campaigns.Count, campaignIds.Count - newest.Count),
            [.. installations.Select(i => new PackInstallation(i.Id, i.ExternalId, i.Product, SnakeEnumPublic.ToWire(i.Environment),
                SnakeEnumPublic.ToWire(i.Status), campaigns.Count(c => c.Results.Any(r => r.InstallationId == i.Id))))],
            campaigns,
            [.. evidence.Values.OrderBy(e => e.ObservedAt).ThenBy(e => e.Id)]);
        var content = JsonSerializer.Serialize(document, Json);
        var pack = new CustomerEvidencePack
        {
            Id = id,
            TenantId = Tenant,
            CustomerId = customerId,
            Campaigns = campaigns.Count,
            Installations = installations.Count,
            Content = content,
            ContentSha256 = CampaignReports.Sha256(content),
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.CustomerEvidencePacks.Add(pack);
        audit.Add("customer.evidence_pack_created", Tenant, objectType: "customer_evidence_pack", objectId: id.ToString(),
            details: new { customerId, sha256 = pack.ContentSha256, campaigns = pack.Campaigns, installations = pack.Installations });
        await notifier.QueueAsync(Domain.Notifications.WebhookTopic.Reports, new Domain.Notifications.WebhookEvent("report.created", now,
            new Dictionary<string, object?> { ["kind"] = "evidence_pack", ["reportId"] = id, ["customerId"] = customerId, ["trigger"] = "manual" },
            $"/customers/{customerId}"), ct);
        await db.SaveChangesAsync(ct);
        return pack;
    }

    public Task<bool> CustomerExistsAsync(Guid customerId, CancellationToken ct) => db.Customers.AnyAsync(c => c.Id == customerId, ct);

    public Task<List<CustomerEvidencePack>> ListAsync(Guid customerId, CancellationToken ct) =>
        db.CustomerEvidencePacks.AsNoTracking().Where(p => p.CustomerId == customerId).OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Take(100).ToListAsync(ct);

    public Task<CustomerEvidencePack?> FindAsync(Guid packId, CancellationToken ct) =>
        db.CustomerEvidencePacks.AsNoTracking().SingleOrDefaultAsync(p => p.Id == packId, ct);

    /// <summary>Renders a stored pack after checking its bytes against their SHA-256. Every export is audited with its format and hash.</summary>
    public async Task<ReportFile?> ExportAsync(CustomerEvidencePack pack, PackFormat format, CancellationToken ct)
    {
        if (!string.Equals(CampaignReports.Sha256(pack.Content), pack.ContentSha256, StringComparison.Ordinal))
        {
            audit.Add("customer.evidence_pack_exported", Tenant, Domain.Platform.AuditOutcome.Failed, "customer_evidence_pack", pack.Id.ToString(),
                new { format = SnakeEnumPublic.ToWire(format), reason = "integrity_check_failed" });
            await db.SaveChangesAsync(ct);
            return null;
        }

        var d = JsonSerializer.Deserialize<PackDocument>(pack.Content, Json) ?? throw new InvalidOperationException("Stored pack is empty.");
        var name = $"aftory-evidence-{FileSafe(d.Customer.ExternalId)}-{pack.CreatedAt.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}-{pack.ContentSha256[..8]}";
        var file = format switch
        {
            PackFormat.Json => new ReportFile(Encoding.UTF8.GetBytes(pack.Content), "application/json; charset=utf-8", name + ".json"),
            PackFormat.Csv => new ReportFile(Encoding.UTF8.GetBytes(Csv(d, pack.ContentSha256)), "text/csv; charset=utf-8", name + ".csv"),
            PackFormat.Html => new ReportFile(Encoding.UTF8.GetBytes(Html(d, pack.ContentSha256)), "text/html; charset=utf-8", name + ".html"),
            _ => new ReportFile(Pdf(d, pack.ContentSha256), "application/pdf", name + ".pdf"),
        };
        audit.Add("customer.evidence_pack_exported", Tenant, objectType: "customer_evidence_pack", objectId: pack.Id.ToString(),
            details: new { format = SnakeEnumPublic.ToWire(format), sha256 = pack.ContentSha256, pack.CustomerId });
        await db.SaveChangesAsync(ct);
        return file;
    }

    public static readonly string[] CsvColumns =
    [
        "pack_id", "pack_sha256", "customer", "vulnerability_id", "product", "campaign_status", "installation_id", "environment", "in_scope_since",
        "state", "reason", "valid_until", "latest_evidence_at", "closure_verdict", "exception_id", "nodes", "gaps", "evidence_ids", "policy_revision",
        "evaluated_at",
    ];

    /// <summary>One row per campaign and installation, then one row per installation no campaign reached. Every cell is formula-guarded (T-SEC-05).</summary>
    public static string Csv(PackDocument d, string sha256)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(',', CsvColumns)).Append("\r\n");
        void Row(params string[] cells) => csv.Append(string.Join(',', cells.Select(ImpactView.Cell))).Append("\r\n");
        foreach (var c in d.Campaigns)
        {
            foreach (var r in c.Results)
            {
                Row(d.PackId.ToString(), sha256, d.Customer.Name, c.Campaign.VulnerabilityId, c.Campaign.ProductExternalId, c.Campaign.Status, r.ExternalId,
                    r.Environment, Time(r.InScopeSince), r.State, r.Reason, Time(r.ValidUntil), Time(r.LatestEvidenceAt), r.Verdict,
                    r.ExceptionId?.ToString() ?? "", string.Join(' ', r.Nodes.Select(n => $"{n.ExternalId}:{n.State}")),
                    string.Join(' ', r.Gaps.Select(g => g.Reason)), string.Join(' ', r.EvidenceIds),
                    c.Basis.PolicyRevision.ToString(CultureInfo.InvariantCulture), Time(c.Basis.EvaluatedAt));
            }
        }

        foreach (var i in d.Installations.Where(i => i.Campaigns == 0))
        {
            Row(d.PackId.ToString(), sha256, d.Customer.Name, "", i.Product, "", i.ExternalId, i.Environment, "", "not_evaluated",
                "no_campaign_reached_this_installation", "", "", "", "", "", "", "", "", "");
        }

        return csv.ToString();
    }

    /// <summary>A printable page with no script, no external resource and every value HTML-encoded (T-SEC-05).</summary>
    public static string Html(PackDocument d, string sha256)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var h = new StringBuilder();
        h.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        h.Append("<title>").Append(E($"Aftory evidence pack · {d.Customer.Name}")).Append("</title><style>");
        h.Append(":root{color-scheme:light;--ink:#0b1a3a;--muted:#4a5878;--line:#d5ddef;--accent:#1d4ed8;--soft:#eef3ff}");
        h.Append("body{font:14px/1.5 system-ui,-apple-system,'Segoe UI',sans-serif;color:var(--ink);margin:32px auto;max-width:1100px;padding:0 16px}");
        h.Append("h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:28px 0 8px;border-bottom:2px solid var(--accent);padding-bottom:4px}");
        h.Append("h3{font-size:14px;margin:16px 0 4px}");
        h.Append("table{border-collapse:collapse;width:100%;margin:8px 0}th,td{border:1px solid var(--line);padding:4px 6px;text-align:left;vertical-align:top}");
        h.Append("th{background:var(--soft)}.muted{color:var(--muted)}.mono{font-family:ui-monospace,Consolas,monospace;font-size:12px;word-break:break-all}");
        h.Append(".statement{border-left:4px solid var(--accent);background:var(--soft);padding:8px 12px}dl{display:grid;grid-template-columns:max-content 1fr;gap:2px 16px}");
        h.Append("dt{color:var(--muted)}dd{margin:0}@media print{body{margin:0}h2{break-after:avoid}tr{break-inside:avoid}}</style></head><body>");

        h.Append("<h1>Evidence pack: ").Append(E(d.Customer.Name)).Append("</h1><p class=\"muted\">").Append(E(d.Customer.ExternalId)).Append("</p>");
        h.Append("<p class=\"statement\">").Append(E(d.Statement)).Append("</p><dl>");
        void Fact(string label, string? value, bool mono = false) =>
            h.Append("<dt>").Append(E(label)).Append("</dt><dd").Append(mono ? " class=\"mono\"" : "").Append('>').Append(E(value)).Append("</dd>");
        Fact("Generated at", Time(d.GeneratedAt));
        Fact("Installations of the customer", N(d.Denominator.Installations));
        Fact("Reached by a campaign", N(d.Denominator.InCampaigns));
        Fact("Not evaluated (no campaign)", N(d.Denominator.NotInAnyCampaign));
        Fact("Campaigns", N(d.Denominator.Campaigns) + (d.Denominator.CampaignsLeftOut > 0 ? $" ({N(d.Denominator.CampaignsLeftOut)} older left out)" : ""));
        Fact("Pack id", d.PackId.ToString(), true);
        Fact("SHA-256 of the JSON pack", sha256, true);
        h.Append("</dl>");

        h.Append("<h2>Summary</h2>");
        if (d.Campaigns.Count == 0)
        {
            h.Append("<p class=\"muted\">No campaign reaches this customer's installations.</p>");
        }
        else
        {
            h.Append("<table><tr><th>Vulnerability</th><th>Product</th><th>Campaign</th><th>In scope</th><th>Verified</th><th>Not verified</th>")
                .Append("<th>Evaluated at</th></tr>");
            foreach (var c in d.Campaigns)
            {
                h.Append("<tr><td>").Append(E(c.Campaign.VulnerabilityId)).Append("</td><td>").Append(E(c.Campaign.ProductName)).Append("</td><td>")
                    .Append(E(c.Campaign.Status)).Append("</td><td>").Append(N(c.InScope)).Append("</td><td>").Append(N(c.Verified)).Append("</td><td>")
                    .Append(N(c.Unresolved)).Append("</td><td>").Append(E(Time(c.Basis.EvaluatedAt))).Append("</td></tr>");
            }

            h.Append("</table><p class=\"muted\">Verified means fixed or not affected, backed by evidence that is valid at the evaluation time.</p>");
        }

        foreach (var c in d.Campaigns)
        {
            h.Append("<h2>").Append(E(c.Campaign.VulnerabilityId)).Append(" · ").Append(E(c.Campaign.ProductName)).Append("</h2>");
            h.Append("<p class=\"muted\">").Append(E(c.Campaign.Title)).Append(" · campaign ").Append(E(c.Campaign.Status)).Append(" · policy revision ")
                .Append(N(c.Basis.PolicyRevision)).Append(" · evaluated ").Append(E(Time(c.Basis.EvaluatedAt))).Append("</p>");
            h.Append("<table><tr><th>Installation</th><th>In scope since</th><th>State</th><th>Reason</th><th>Valid until</th><th>Latest evidence</th>")
                .Append("<th>Closure</th><th>Gaps</th></tr>");
            foreach (var r in c.Results)
            {
                h.Append("<tr><td>").Append(E(r.ExternalId)).Append("<br><span class=\"muted\">").Append(E(r.Environment)).Append("</span></td><td>")
                    .Append(E(Time(r.InScopeSince))).Append("</td><td>").Append(E(r.State)).Append("</td><td>").Append(E(r.Reason)).Append("</td><td>")
                    .Append(E(Time(r.ValidUntil))).Append("</td><td>").Append(E(Time(r.LatestEvidenceAt))).Append("</td><td>").Append(E(r.Verdict))
                    .Append("</td><td>").Append(string.Join("<br>", r.Gaps.Select(g => E(g.NodeExternalId is null ? g.Reason : $"{g.NodeExternalId}: {g.Reason}"))))
                    .Append("</td></tr>");
            }

            h.Append("</table>");
            if (c.NewInstallations.Count > 0)
            {
                h.Append("<p>Not yet decided for this campaign: ").Append(E(string.Join(", ", c.NewInstallations.Select(n => n.ExternalId)))).Append("</p>");
            }

            if (c.Excluded.Count > 0)
            {
                h.Append("<p>Excluded from scope: ").Append(E(string.Join("; ", c.Excluded.Select(n => $"{n.ExternalId} ({n.Reason})")))).Append("</p>");
            }

            foreach (var x in c.Exceptions)
            {
                h.Append("<p>Exception for ").Append(E(x.InstallationExternalId)).Append(": ").Append(E(x.Reason)).Append(" (")
                    .Append(E(x.InForce ? "in force until " + Time(x.ExpiresAt) : x.RevokedAt is null ? "expired" : "revoked")).Append(")</p>");
            }
        }

        h.Append("<h2>Installations not evaluated</h2>");
        var untouched = d.Installations.Where(i => i.Campaigns == 0).ToList();
        if (untouched.Count == 0)
        {
            h.Append("<p class=\"muted\">none</p>");
        }
        else
        {
            h.Append("<table><tr><th>Installation</th><th>Product</th><th>Environment</th><th>Status</th></tr>");
            foreach (var i in untouched)
            {
                h.Append("<tr><td>").Append(E(i.ExternalId)).Append("</td><td>").Append(E(i.Product)).Append("</td><td>").Append(E(i.Environment))
                    .Append("</td><td>").Append(E(i.Status)).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<h2>Evidence</h2>");
        if (d.Evidence.Count == 0)
        {
            h.Append("<p class=\"muted\">No observation stands behind these results.</p>");
        }
        else
        {
            h.Append("<table><tr><th>Observed</th><th>Kind</th><th>Source</th><th>Node</th><th>Release claimed</th><th>Validation</th><th>Content SHA-256</th></tr>");
            foreach (var o in d.Evidence)
            {
                h.Append("<tr><td>").Append(E(Time(o.ObservedAt))).Append("</td><td>").Append(E(o.Kind)).Append("</td><td>").Append(E(o.SourceName))
                    .Append(" <span class=\"muted\">").Append(E(o.SourceType)).Append("</span></td><td>").Append(E(o.NodeExternalId)).Append("</td><td>")
                    .Append(E(o.ClaimedRelease ?? "—")).Append("</td><td>").Append(E(o.Validation)).Append("</td><td class=\"mono\">").Append(E(o.ContentSha256))
                    .Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<p class=\"muted\">Generated by Aftory. Times are UTC.</p></body></html>");
        return h.ToString();
    }

    /// <summary>The same content as the HTML page, as a PDF written without third-party libraries (docs/53).</summary>
    public static byte[] Pdf(PackDocument d, string sha256)
    {
        var pdf = new PdfReport($"Aftory evidence pack · {d.Customer.Name}");
        pdf.Title($"Evidence pack: {d.Customer.Name}");
        pdf.Muted(d.Customer.ExternalId);
        pdf.Statement(d.Statement);
        pdf.Facts(
        [
            ("Generated at", Time(d.GeneratedAt)),
            ("Installations of the customer", N(d.Denominator.Installations)),
            ("Reached by a campaign", N(d.Denominator.InCampaigns)),
            ("Not evaluated (no campaign)", N(d.Denominator.NotInAnyCampaign)),
            ("Campaigns", N(d.Denominator.Campaigns) + (d.Denominator.CampaignsLeftOut > 0 ? $" ({N(d.Denominator.CampaignsLeftOut)} older left out)" : "")),
            ("Pack id", d.PackId.ToString()),
            ("SHA-256 of the JSON pack", sha256),
        ]);

        pdf.Heading("Summary");
        if (d.Campaigns.Count == 0)
        {
            pdf.Muted("No campaign reaches this customer's installations.");
        }
        else
        {
            pdf.Table(["Vulnerability", "Product", "Campaign", "In scope", "Verified", "Not verified", "Evaluated at"], [3, 3, 2, 1.2, 1.2, 1.4, 2.6],
                [.. d.Campaigns.Select(c => new[]
                {
                    c.Campaign.VulnerabilityId, c.Campaign.ProductName, c.Campaign.Status, N(c.InScope), N(c.Verified), N(c.Unresolved), Time(c.Basis.EvaluatedAt),
                })]);
            pdf.Muted("Verified means fixed or not affected, backed by evidence that is valid at the evaluation time.");
        }

        foreach (var c in d.Campaigns)
        {
            pdf.Heading($"{c.Campaign.VulnerabilityId} · {c.Campaign.ProductName}");
            pdf.Muted($"{c.Campaign.Title} · campaign {c.Campaign.Status} · policy revision {N(c.Basis.PolicyRevision)} · evaluated {Time(c.Basis.EvaluatedAt)}");
            pdf.Table(["Installation", "In scope since", "State", "Reason", "Valid until", "Latest evidence", "Closure", "Gaps"], [2.4, 2.2, 1.6, 2.4, 2.2, 2.2, 1.6, 2],
                [.. c.Results.Select(r => new[]
                {
                    $"{r.ExternalId}\n{r.Environment}", Time(r.InScopeSince), r.State, r.Reason, Time(r.ValidUntil), Time(r.LatestEvidenceAt), r.Verdict,
                    string.Join("\n", r.Gaps.Select(g => g.NodeExternalId is null ? g.Reason : $"{g.NodeExternalId}: {g.Reason}")),
                })]);
            if (c.NewInstallations.Count > 0)
            {
                pdf.Text($"Not yet decided for this campaign: {string.Join(", ", c.NewInstallations.Select(n => n.ExternalId))}");
            }

            if (c.Excluded.Count > 0)
            {
                pdf.Text($"Excluded from scope: {string.Join("; ", c.Excluded.Select(n => $"{n.ExternalId} ({n.Reason})"))}");
            }

            foreach (var x in c.Exceptions)
            {
                pdf.Text($"Exception for {x.InstallationExternalId}: {x.Reason} ({(x.InForce ? "in force until " + Time(x.ExpiresAt) : x.RevokedAt is null ? "expired" : "revoked")})");
            }
        }

        pdf.Heading("Installations not evaluated");
        var untouched = d.Installations.Where(i => i.Campaigns == 0).ToList();
        if (untouched.Count == 0)
        {
            pdf.Muted("none");
        }
        else
        {
            pdf.Table(["Installation", "Product", "Environment", "Status"], [3, 3, 2, 2],
                [.. untouched.Select(i => new[] { i.ExternalId, i.Product, i.Environment, i.Status })]);
        }

        pdf.Heading("Evidence");
        if (d.Evidence.Count == 0)
        {
            pdf.Muted("No observation stands behind these results.");
        }
        else
        {
            pdf.Table(["Observed", "Kind", "Source", "Node", "Release claimed", "Validation", "Content SHA-256"], [2.2, 1.8, 2.2, 1.6, 1.8, 1.4, 4],
                [.. d.Evidence.Select(o => new[]
                {
                    Time(o.ObservedAt), o.Kind, $"{o.SourceName}\n{o.SourceType}", o.NodeExternalId, o.ClaimedRelease ?? "—", o.Validation, o.ContentSha256,
                })]);
        }

        pdf.Muted("Generated by Aftory. Times are UTC.");
        return pdf.ToBytes();
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string FileSafe(string s) => new([.. s.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' ? ch : '_')]);

    private static string Time(DateTimeOffset? t) =>
        t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? "";
}
