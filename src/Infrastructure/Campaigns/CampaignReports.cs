// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Campaigns;

public sealed record ReportDocument(
    int SchemaVersion,
    Guid ReportId,
    DateTimeOffset GeneratedAt,
    Guid? GeneratedBy,
    ReportCampaign Campaign,
    ReportBasis Basis,
    string Statement,
    IReadOnlyDictionary<string, int> Totals,
    ReportUncertainty Uncertainty,
    ReportClosure Closure,
    IReadOnlyList<ReportInstallation> Installations,
    IReadOnlyList<ReportScopeEntry> Excluded,
    IReadOnlyList<ReportScopeEntry> NewInstallations,
    IReadOnlyList<ReportEvidence> Evidence,
    IReadOnlyList<ReportWaiver> Exceptions,
    IReadOnlyList<ReportCommunication> Communications,
    IReadOnlyList<ReportTask> Tasks);

public sealed record ReportCampaign(Guid Id, string Title, string Status, string ProductExternalId, string ProductName, string VulnerabilityId,
    string OwnerRef, DateTimeOffset? DueAt, string? TargetRelease, DateTimeOffset CreatedAt);

public sealed record ReportBasis(DateTimeOffset EvaluatedAt, int PolicyRevision, int ScopeRevision, string Algorithm);

/// <summary>What the report cannot tell: installations without a decisive state, and the gaps behind them.</summary>
public sealed record ReportUncertainty(int Unresolved, int Gaps, int NewInstallations, IReadOnlyDictionary<string, int> GapReasons);

public sealed record ReportClosure(string? Result, int Verified, int Excepted, int Blocking);

public sealed record ReportInstallation(Guid EvaluationId, Guid InstallationId, string ExternalId, string CustomerExternalId, string CustomerName,
    string Environment, string State, string Reason, DateTimeOffset? ValidUntil, string Verdict, Guid? ExceptionId, string Topology,
    IReadOnlyList<ReportNode> Nodes, IReadOnlyList<ReportGap> Gaps, IReadOnlyList<Guid> EvidenceIds);

public sealed record ReportNode(Guid NodeId, string ExternalId, string State, string Reason, string? Release, DateTimeOffset? ValidUntil,
    Guid? AssessmentId, IReadOnlyList<Guid> EvidenceIds);

public sealed record ReportGap(Guid Id, string? NodeExternalId, string Reason, string Resolution);

public sealed record ReportScopeEntry(Guid InstallationId, string ExternalId, string CustomerName, string? Reason);

/// <summary>
/// One observation behind a result: what, from which source, when and whether it passed validation. The payload is
/// never copied into a report (T-SEC-04); the content hash identifies it.
/// </summary>
public sealed record ReportEvidence(Guid Id, string Kind, string SourceName, string SourceType, string NodeExternalId, DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAt, string? Method, string? ClaimedRelease, string Validation, string ContentSha256);

public sealed record ReportWaiver(Guid Id, string InstallationExternalId, string Reason, DateTimeOffset GrantedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt, bool InForce);

/// <summary>A communication entry without the recipient reference, which may name a person (T-SEC-04).</summary>
public sealed record ReportCommunication(string InstallationExternalId, string Channel, DateTimeOffset OccurredAt, string Outcome);

public sealed record ReportTask(string Type, string Title, string Status, string? InstallationExternalId, DateTimeOffset? DueAt);

public enum ReportFormat
{
    Json = 1,
    Csv,
    Html,
}

public sealed record ReportFile(byte[] Content, string ContentType, string FileName);

/// <summary>
/// Campaign reports (FR-065, docs/36). A report freezes what the live evaluation, the scope, the exceptions and the
/// communication log showed at one moment. It states the time of the data and the policy revision, lists unknown and
/// partial installations and their gaps as such, and never says that anything is safe in general. Creating and taking
/// out a report are audited; renderings are made from the stored bytes only.
/// </summary>
public sealed class CampaignReports(AftoryDbContext db, CampaignClosure closure, Notifications.WebhookNotifier notifier, AuditLog audit, IClock clock)
{
    public const int SchemaVersion = 1;

    public const string Statement =
        "This report states what the evidence showed at the evaluation time for one vulnerability and the listed installations " +
        "only. It is not a statement that any installation is secure in general. Unknown, partial, stale and pending results " +
        "are reported as such and are not counted as fixed.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { WriteIndented = true };

    private Guid Tenant => db.CurrentTenantId;

    public async Task<CampaignReport?> CreateAsync(Guid campaignId, Guid? actor, CancellationToken ct)
    {
        if (await closure.CheckAsync(campaignId, ct) is not { } checked_)
        {
            return null;
        }

        var (view, check, exceptions) = checked_;
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7();
        var document = await BuildAsync(id, view, check, exceptions, actor, now, ct);
        var content = JsonSerializer.Serialize(document, Json);
        var report = new CampaignReport
        {
            Id = id,
            TenantId = Tenant,
            CampaignId = campaignId,
            CampaignStatus = view.Campaign.Status,
            ScopeRevision = view.Campaign.ScopeRevision,
            PolicyRevision = check.PolicyRevision,
            EvaluatedAt = check.EvaluatedAt,
            Installations = document.Installations.Count,
            Content = content,
            ContentSha256 = Sha256(content),
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.CampaignReports.Add(report);
        var vulnerabilityId = view.Campaign.VulnerabilityId;
        var byInstallation = view.Exposure.ToDictionary(e => e.Installation.Installation.Id);
        db.ReportEvaluations.AddRange(document.Installations.Select(i =>
        {
            var exposure = byInstallation[i.InstallationId];
            return new ReportEvaluation
            {
                Id = i.EvaluationId,
                TenantId = Tenant,
                ReportId = id,
                CampaignId = campaignId,
                InstallationId = i.InstallationId,
                VulnerabilityId = vulnerabilityId,
                State = i.State,
                Reason = i.Reason,
                ValidUntil = i.ValidUntil,
                InputObservationIds = [.. i.EvidenceIds],
                AssessmentIds = [.. i.Nodes.Where(n => n.AssessmentId is not null).Select(n => n.AssessmentId!.Value).Distinct()],
                ReleaseIds = [.. exposure.Nodes.Where(n => n.Verdict.Evidence.ReleaseId is not null).Select(n => n.Verdict.Evidence.ReleaseId!.Value).Distinct()],
                PolicyRevision = exposure.PolicyRevision,
                EvaluatedAt = exposure.EvaluatedAt,
            };
        }));
        audit.Add("campaign.report_created", Tenant, objectType: "campaign_report", objectId: id.ToString(),
            details: new { campaignId, sha256 = report.ContentSha256, installations = report.Installations, report.PolicyRevision });
        await notifier.QueueAsync(Domain.Notifications.WebhookTopic.Reports, new Domain.Notifications.WebhookEvent("report.created", now,
            new Dictionary<string, object?> { ["kind"] = "campaign_report", ["reportId"] = id, ["campaignId"] = campaignId, ["trigger"] = "manual" },
            $"/campaigns/{campaignId}"), ct);
        await db.SaveChangesAsync(ct);
        return report;
    }

    public Task<List<CampaignReport>> ListAsync(Guid campaignId, CancellationToken ct) =>
        db.CampaignReports.AsNoTracking().Where(r => r.CampaignId == campaignId).OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Take(100).ToListAsync(ct);

    public Task<CampaignReport?> FindAsync(Guid reportId, CancellationToken ct) =>
        db.CampaignReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == reportId, ct);

    public Task<ReportEvaluation?> EvaluationAsync(Guid evaluationId, CancellationToken ct) =>
        db.ReportEvaluations.AsNoTracking().SingleOrDefaultAsync(e => e.Id == evaluationId, ct);

    /// <summary>
    /// Renders a stored report. The stored bytes are checked against their SHA-256 first; a report that no longer
    /// matches is never handed out. Every export is audited with its format and hash.
    /// </summary>
    public async Task<ReportFile?> ExportAsync(CampaignReport report, ReportFormat format, CancellationToken ct)
    {
        if (!string.Equals(Sha256(report.Content), report.ContentSha256, StringComparison.Ordinal))
        {
            audit.Add("campaign.report_exported", Tenant, Domain.Platform.AuditOutcome.Failed, "campaign_report", report.Id.ToString(),
                new { format = SnakeEnumPublic.ToWire(format), reason = "integrity_check_failed" });
            await db.SaveChangesAsync(ct);
            return null;
        }

        var document = JsonSerializer.Deserialize<ReportDocument>(report.Content, Json)
            ?? throw new InvalidOperationException("Stored report is empty.");
        var name = $"aftory-report-{FileSafe(document.Campaign.VulnerabilityId)}-{report.CreatedAt.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}-{report.ContentSha256[..8]}";
        var file = format switch
        {
            ReportFormat.Json => new ReportFile(Encoding.UTF8.GetBytes(report.Content), "application/json; charset=utf-8", name + ".json"),
            ReportFormat.Csv => new ReportFile(Encoding.UTF8.GetBytes(Csv(document, report.ContentSha256)), "text/csv; charset=utf-8", name + ".csv"),
            _ => new ReportFile(Encoding.UTF8.GetBytes(Html(document, report.ContentSha256)), "text/html; charset=utf-8", name + ".html"),
        };
        audit.Add("campaign.report_exported", Tenant, objectType: "campaign_report", objectId: report.Id.ToString(),
            details: new { format = SnakeEnumPublic.ToWire(format), sha256 = report.ContentSha256, report.CampaignId });
        await db.SaveChangesAsync(ct);
        return file;
    }

    public static string Sha256(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    internal async Task<ReportDocument> BuildAsync(Guid id, CampaignView view, ClosureCheck check, IReadOnlyList<CampaignWaiver> exceptions, Guid? actor,
        DateTimeOffset now, CancellationToken ct)
    {
        var c = view.Campaign;
        var product = await db.Products.AsNoTracking().Where(p => p.Id == c.ProductId).Select(p => p.ExternalId).SingleAsync(ct);
        var releaseIds = view.Exposure.SelectMany(e => e.Nodes).Select(n => n.Verdict.Evidence.ReleaseId).OfType<Guid>().Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => $"{r.ExternalId} ({r.VersionLabel})", ct);
        var units = check.Units.ToDictionary(u => u.InstallationId);
        var installations = view.Exposure.Select(e =>
        {
            var i = e.Installation;
            var unit = units[i.Installation.Id];
            var nodeNames = e.Nodes.ToDictionary(n => n.NodeId, n => n.ExternalId);
            var nodes = e.Nodes.Select(n => new ReportNode(n.NodeId, n.ExternalId, SnakeEnumPublic.ToWire(n.Verdict.State), n.Verdict.Reason,
                n.Verdict.Evidence.ReleaseId is { } r ? releases.GetValueOrDefault(r) : null, n.Verdict.Evidence.ValidUntil, n.Verdict.AssessmentId,
                n.Verdict.Evidence.Inputs)).ToList();
            var gaps = e.Result.Gaps.Select(g => new ReportGap(g.Id, g.NodeId is { } nid ? nodeNames.GetValueOrDefault(nid) : null, g.Reason, g.Resolution)).ToList();
            var evidence = e.Result.Inputs.Concat(e.Nodes.SelectMany(n => n.Verdict.Evidence.Inputs)).Distinct().ToList();
            return new ReportInstallation(Guid.CreateVersion7(), i.Installation.Id, i.Installation.ExternalId, i.CustomerExternalId, i.CustomerName,
                SnakeEnumPublic.ToWire(i.Installation.Environment), SnakeEnumPublic.ToWire(e.Result.State), e.Result.Reason, e.Result.ValidUntil,
                unit.Verdict, unit.ExceptionId, SnakeEnumPublic.ToWire(i.Topology.State), nodes, gaps, evidence);
        }).ToList();

        var evidenceIds = installations.SelectMany(i => i.EvidenceIds).Distinct().ToList();
        var observations = await db.Observations.AsNoTracking().Where(o => evidenceIds.Contains(o.Id))
            .Join(db.Sources.AsNoTracking(), o => o.SourceId, s => s.Id, (o, s) => new { o, s.Name, s.Type })
            .OrderBy(x => x.o.ObservedAt).ThenBy(x => x.o.Id).ToListAsync(ct);
        var evidenceList = observations.Select(x => new ReportEvidence(x.o.Id, x.o.Kind, x.Name, SnakeEnumPublic.ToWire(x.Type), x.o.NodeExternalId,
            x.o.ObservedAt, x.o.ReceivedAt, x.o.Method, x.o.ClaimedReleaseExternalId, SnakeEnumPublic.ToWire(x.o.Validation), x.o.ContentHash)).ToList();

        var externalIds = view.Scope.Select(s => s.InstallationId).Concat(view.NewInstallations.Select(n => n.Installation.Installation.Id)).Distinct().ToList();
        var names = await db.Installations.AsNoTracking().Where(i => externalIds.Contains(i.Id))
            .Join(db.Customers.AsNoTracking(), i => i.CustomerId, cu => cu.Id, (i, cu) => new { i.Id, i.ExternalId, cu.Name })
            .ToDictionaryAsync(x => x.Id, x => (x.ExternalId, x.Name), ct);
        var excluded = view.Scope.Where(s => s.Status == CampaignInstallationStatus.Excluded)
            .Select(s => new ReportScopeEntry(s.InstallationId, names[s.InstallationId].ExternalId, names[s.InstallationId].Name, s.ExclusionReason))
            .OrderBy(s => s.ExternalId, StringComparer.Ordinal).ToList();
        var fresh = view.NewInstallations.Select(n => new ReportScopeEntry(n.Installation.Installation.Id, n.Installation.Installation.ExternalId,
            n.Installation.CustomerName, null)).ToList();

        var installationNames = names.ToDictionary(n => n.Key, n => n.Value.ExternalId);
        string NameOf(Guid installationId) => installationNames.GetValueOrDefault(installationId) ?? installationId.ToString();
        var communications = await closure.CommunicationsAsync(c.Id, ct);
        var tasks = view.Tasks.Select(t => new ReportTask(SnakeEnumPublic.ToWire(t.Type), t.Title, SnakeEnumPublic.ToWire(t.Status),
            t.InstallationId is { } tid ? NameOf(tid) : null, t.DueAt)).ToList();

        var unresolved = installations.Count(i => i.State is not ("fixed" or "not_affected"));
        var gapReasons = installations.SelectMany(i => i.Gaps).GroupBy(g => g.Reason).OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count());
        return new ReportDocument(
            SchemaVersion, id, now, actor,
            new ReportCampaign(c.Id, c.Title, SnakeEnumPublic.ToWire(c.Status), product, view.ProductName, view.VulnerabilityIdentifier, c.OwnerRef,
                c.DueAt, view.TargetRelease is { } t ? $"{t.ExternalId} ({t.VersionLabel})" : null, c.CreatedAt),
            new ReportBasis(check.EvaluatedAt, check.PolicyRevision, c.ScopeRevision, NodeEngine.Algorithm),
            Statement,
            ImpactView.Totals(view.Exposure),
            new ReportUncertainty(unresolved, installations.Sum(i => i.Gaps.Count), fresh.Count, gapReasons),
            new ReportClosure(check.Result is { } r ? SnakeEnumPublic.ToWire(r) : null, check.Units.Count(u => u.Verdict == ClosureVerdicts.Verified),
                check.Units.Count(u => u.Verdict == ClosureVerdicts.Exception), check.Units.Count(u => u.Verdict == ClosureVerdicts.Blocking)),
            installations, excluded, fresh, evidenceList,
            [.. exceptions.Select(e => new ReportWaiver(e.Id, NameOf(e.InstallationId), e.Reason, e.GrantedAt, e.ExpiresAt, e.RevokedAt, e.InForceAt(now)))],
            [.. communications.Select(m => new ReportCommunication(NameOf(m.InstallationId), SnakeEnumPublic.ToWire(m.Channel), m.OccurredAt, m.Outcome))],
            tasks);
    }

    public static readonly string[] CsvColumns =
    [
        "report_id", "report_sha256", "vulnerability_id", "product", "campaign_status", "installation_id", "customer", "environment", "state", "reason",
        "valid_until", "closure_verdict", "exception_id", "topology", "nodes", "gaps", "evidence_ids", "policy_revision", "scope_revision", "evaluated_at",
    ];

    /// <summary>One row per installation in scope. Every cell goes through the formula guard (T-SEC-05).</summary>
    public static string Csv(ReportDocument d, string sha256)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(',', CsvColumns)).Append("\r\n");
        foreach (var i in d.Installations)
        {
            string[] cells =
            [
                d.ReportId.ToString(), sha256, d.Campaign.VulnerabilityId, d.Campaign.ProductExternalId, d.Campaign.Status, i.ExternalId, i.CustomerName,
                i.Environment, i.State, i.Reason, Time(i.ValidUntil), i.Verdict, i.ExceptionId?.ToString() ?? "", i.Topology,
                string.Join(' ', i.Nodes.Select(n => $"{n.ExternalId}:{n.State}")), string.Join(' ', i.Gaps.Select(g => g.Reason)),
                string.Join(' ', i.EvidenceIds), d.Basis.PolicyRevision.ToString(CultureInfo.InvariantCulture),
                d.Basis.ScopeRevision.ToString(CultureInfo.InvariantCulture), Time(d.Basis.EvaluatedAt),
            ];
            csv.Append(string.Join(',', cells.Select(ImpactView.Cell))).Append("\r\n");
        }

        return csv.ToString();
    }

    /// <summary>
    /// A printable page with no script, no external resource and every value HTML-encoded (T-SEC-05). Served with a
    /// sandboxing content security policy as well.
    /// </summary>
    public static string Html(ReportDocument d, string sha256)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var h = new StringBuilder();
        h.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        h.Append("<title>").Append(E($"Aftory report {d.Campaign.VulnerabilityId} · {d.Campaign.ProductName}")).Append("</title><style>");
        h.Append(":root{color-scheme:light;--ink:#0b1a3a;--muted:#4a5878;--line:#d5ddef;--accent:#1d4ed8;--soft:#eef3ff}");
        h.Append("body{font:14px/1.5 system-ui,-apple-system,'Segoe UI',sans-serif;color:var(--ink);margin:32px auto;max-width:1100px;padding:0 16px}");
        h.Append("h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:28px 0 8px;border-bottom:2px solid var(--accent);padding-bottom:4px}");
        h.Append("table{border-collapse:collapse;width:100%;margin:8px 0}th,td{border:1px solid var(--line);padding:4px 6px;text-align:left;vertical-align:top}");
        h.Append("th{background:var(--soft)}.muted{color:var(--muted)}.mono{font-family:ui-monospace,Consolas,monospace;font-size:12px;word-break:break-all}");
        h.Append(".statement{border-left:4px solid var(--accent);background:var(--soft);padding:8px 12px}dl{display:grid;grid-template-columns:max-content 1fr;gap:2px 16px}");
        h.Append("dt{color:var(--muted)}dd{margin:0}@media print{body{margin:0}h2{break-after:avoid}tr{break-inside:avoid}}</style></head><body>");

        h.Append("<h1>").Append(E(d.Campaign.Title)).Append("</h1><p class=\"muted\">").Append(E(d.Campaign.VulnerabilityId)).Append(" · ")
            .Append(E(d.Campaign.ProductName)).Append(" (").Append(E(d.Campaign.ProductExternalId)).Append(")</p>");
        h.Append("<p class=\"statement\">").Append(E(d.Statement)).Append("</p><dl>");
        void Fact(string label, string? value, bool mono = false) =>
            h.Append("<dt>").Append(E(label)).Append("</dt><dd").Append(mono ? " class=\"mono\"" : "").Append('>').Append(E(value)).Append("</dd>");
        Fact("Campaign status", d.Campaign.Status);
        Fact("Evidence evaluated at", Time(d.Basis.EvaluatedAt));
        Fact("Report generated at", Time(d.GeneratedAt));
        Fact("Policy revision", d.Basis.PolicyRevision.ToString(CultureInfo.InvariantCulture));
        Fact("Scope revision", d.Basis.ScopeRevision.ToString(CultureInfo.InvariantCulture));
        Fact("Algorithm", d.Basis.Algorithm);
        Fact("Owner", d.Campaign.OwnerRef);
        Fact("Target release", d.Campaign.TargetRelease ?? "—");
        Fact("Closure now", d.Closure.Result ?? "not possible");
        Fact("Report id", d.ReportId.ToString(), true);
        Fact("SHA-256 of the JSON report", sha256, true);
        h.Append("</dl>");

        h.Append("<h2>Totals</h2><table><tr>");
        foreach (var k in d.Totals.Keys)
        {
            h.Append("<th>").Append(E(k)).Append("</th>");
        }

        h.Append("</tr><tr>");
        foreach (var v in d.Totals.Values)
        {
            h.Append("<td>").Append(v.ToString(CultureInfo.InvariantCulture)).Append("</td>");
        }

        h.Append("</tr></table>");
        h.Append("<h2>Uncertainty</h2><p>").Append(d.Uncertainty.Unresolved.ToString(CultureInfo.InvariantCulture))
            .Append(" installation(s) without a fixed or not-affected result, ").Append(d.Uncertainty.Gaps.ToString(CultureInfo.InvariantCulture))
            .Append(" open gap(s), ").Append(d.Uncertainty.NewInstallations.ToString(CultureInfo.InvariantCulture))
            .Append(" new installation(s) not yet decided for this campaign.</p>");
        if (d.Uncertainty.GapReasons.Count > 0)
        {
            h.Append("<table><tr><th>Gap reason</th><th>Count</th></tr>");
            foreach (var (reason, count) in d.Uncertainty.GapReasons)
            {
                h.Append("<tr><td>").Append(E(reason)).Append("</td><td>").Append(count.ToString(CultureInfo.InvariantCulture)).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<h2>Installations in scope</h2><table><tr><th>Installation</th><th>Customer</th><th>State</th><th>Reason</th><th>Valid until</th>")
            .Append("<th>Closure</th><th>Nodes</th><th>Gaps</th></tr>");
        foreach (var i in d.Installations)
        {
            h.Append("<tr><td>").Append(E(i.ExternalId)).Append("<br><span class=\"muted\">").Append(E(i.Environment)).Append("</span></td><td>")
                .Append(E(i.CustomerName)).Append("</td><td>").Append(E(i.State)).Append("</td><td>").Append(E(i.Reason)).Append("</td><td>")
                .Append(E(Time(i.ValidUntil))).Append("</td><td>").Append(E(i.Verdict)).Append("</td><td>")
                .Append(string.Join("<br>", i.Nodes.Select(n => E($"{n.ExternalId}: {n.State}{(n.Release is null ? "" : " · " + n.Release)}"))))
                .Append("</td><td>").Append(string.Join("<br>", i.Gaps.Select(g => E(g.NodeExternalId is null ? g.Reason : $"{g.NodeExternalId}: {g.Reason}"))))
                .Append("</td></tr>");
        }

        h.Append("</table>");
        Entries(h, "New installations not yet decided", d.NewInstallations, "none");
        Entries(h, "Excluded from scope", d.Excluded, "none");

        h.Append("<h2>Evidence</h2>");
        if (d.Evidence.Count == 0)
        {
            h.Append("<p class=\"muted\">No observation stands behind these results.</p>");
        }
        else
        {
            h.Append("<table><tr><th>Observed</th><th>Kind</th><th>Source</th><th>Node</th><th>Release claimed</th><th>Validation</th><th>Id</th></tr>");
            foreach (var o in d.Evidence)
            {
                h.Append("<tr><td>").Append(E(Time(o.ObservedAt))).Append("</td><td>").Append(E(o.Kind)).Append("</td><td>").Append(E(o.SourceName))
                    .Append(" <span class=\"muted\">").Append(E(o.SourceType)).Append("</span></td><td>").Append(E(o.NodeExternalId)).Append("</td><td>")
                    .Append(E(o.ClaimedRelease ?? "—")).Append("</td><td>").Append(E(o.Validation)).Append("</td><td class=\"mono\">").Append(E(o.Id.ToString()))
                    .Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<h2>Exceptions</h2>");
        if (d.Exceptions.Count == 0)
        {
            h.Append("<p class=\"muted\">none</p>");
        }
        else
        {
            h.Append("<table><tr><th>Installation</th><th>Reason</th><th>Granted</th><th>Expires</th><th>Status</th></tr>");
            foreach (var x in d.Exceptions)
            {
                h.Append("<tr><td>").Append(E(x.InstallationExternalId)).Append("</td><td>").Append(E(x.Reason)).Append("</td><td>").Append(E(Time(x.GrantedAt)))
                    .Append("</td><td>").Append(E(Time(x.ExpiresAt))).Append("</td><td>")
                    .Append(E(x.InForce ? "in force" : x.RevokedAt is null ? "expired" : "revoked " + Time(x.RevokedAt))).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<h2>Communication</h2><p class=\"muted\">A record of contact. It does not confirm any update; only evidence does.</p>");
        if (d.Communications.Count > 0)
        {
            h.Append("<table><tr><th>When</th><th>Installation</th><th>Channel</th><th>Outcome</th></tr>");
            foreach (var m in d.Communications)
            {
                h.Append("<tr><td>").Append(E(Time(m.OccurredAt))).Append("</td><td>").Append(E(m.InstallationExternalId)).Append("</td><td>").Append(E(m.Channel))
                    .Append("</td><td>").Append(E(m.Outcome)).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        if (d.Tasks.Count > 0)
        {
            h.Append("<h2>Tasks</h2><table><tr><th>Task</th><th>Type</th><th>Status</th><th>Installation</th><th>Due</th></tr>");
            foreach (var t in d.Tasks)
            {
                h.Append("<tr><td>").Append(E(t.Title)).Append("</td><td>").Append(E(t.Type)).Append("</td><td>").Append(E(t.Status)).Append("</td><td>")
                    .Append(E(t.InstallationExternalId ?? "—")).Append("</td><td>").Append(E(Time(t.DueAt))).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<p class=\"muted\">Generated by Aftory. Times are UTC.</p></body></html>");
        return h.ToString();
    }

    private static void Entries(StringBuilder h, string title, IReadOnlyList<ReportScopeEntry> entries, string empty)
    {
        h.Append("<h2>").Append(WebUtility.HtmlEncode(title)).Append("</h2>");
        if (entries.Count == 0)
        {
            h.Append("<p class=\"muted\">").Append(WebUtility.HtmlEncode(empty)).Append("</p>");
            return;
        }

        h.Append("<table><tr><th>Installation</th><th>Customer</th><th>Reason</th></tr>");
        foreach (var e in entries)
        {
            h.Append("<tr><td>").Append(WebUtility.HtmlEncode(e.ExternalId)).Append("</td><td>").Append(WebUtility.HtmlEncode(e.CustomerName))
                .Append("</td><td>").Append(WebUtility.HtmlEncode(e.Reason ?? "—")).Append("</td></tr>");
        }

        h.Append("</table>");
    }

    private static string FileSafe(string s) => new([.. s.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' ? ch : '_')]);

    private static string Time(DateTimeOffset? t) =>
        t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? "";
}
