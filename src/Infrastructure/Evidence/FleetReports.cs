// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Evidence;

public sealed record FleetReportDocument(
    int SchemaVersion,
    Guid ReportId,
    DateTimeOffset GeneratedAt,
    Guid? GeneratedBy,
    string Trigger,
    FleetReportScheduleRef? Schedule,
    FleetReportScope Scope,
    FleetReportBasis Basis,
    string Statement,
    FleetReportTotals Totals,
    FleetReportUncertainty Uncertainty,
    IReadOnlyList<FleetReportAdoption> Adoption,
    IReadOnlyList<FleetReportRow> Backlog,
    IReadOnlyList<FleetReportRow> Gaps,
    IReadOnlyList<FleetReportRow> Installations);

public sealed record FleetReportScheduleRef(Guid Id, string Name, string Cadence, string TimeZone, DateTimeOffset ScheduledFor);

public sealed record FleetReportNamed(Guid Id, string Name);

public sealed record FleetReportScope(FleetReportNamed? Product, FleetReportNamed? Customer);

public sealed record FleetReportPolicy(Guid ProductId, string Product, int? Revision);

public sealed record FleetReportBasis(DateTimeOffset EvaluatedAt, string Algorithm, int EvidencePolicyRevision, IReadOnlyList<FleetReportPolicy> LifecyclePolicies,
    bool Truncated, int MaxInstallations);

public sealed record FleetReportTotals(int Installations, int NodesInScope, int NodesFresh, IReadOnlyDictionary<string, int> Freshness,
    IReadOnlyDictionary<string, int> Consistency, IReadOnlyDictionary<string, int> Support, IReadOnlyDictionary<string, int> Update);

/// <summary>What the snapshot cannot tell: installations and nodes without current verified evidence, and unknown states.</summary>
public sealed record FleetReportUncertainty(int InstallationsWithoutCurrentEvidence, int NodesUnknown, int UpdateUnknown, int SupportUnknown,
    IReadOnlyDictionary<string, int> GapReasons);

public sealed record FleetReportAdoptionRelease(string Release, int Nodes, int Installations, string Support, DateTimeOffset? SupportUntil, bool Recommended);

public sealed record FleetReportAdoption(string Product, string? Channel, int Installations, int NodesInScope, int NodesKnown, string? RecommendedRelease,
    DateTimeOffset? UpdateDeadline, int? LifecyclePolicyRevision, IReadOnlyList<FleetReportAdoptionRelease> Releases);

public sealed record FleetReportRow(Guid InstallationId, string ExternalId, string Customer, string Product, string? Channel, string Freshness,
    string Consistency, string Support, string Update, IReadOnlyList<string> Reasons, int NodesInScope, int NodesFresh, DateTimeOffset? ValidUntil,
    DateTimeOffset? UpdateDeadline, DateTimeOffset? SupportUntil, string? RecommendedRelease, int? LifecyclePolicyRevision);

/// <summary>A schedule definition as the API takes it.</summary>
public sealed record FleetReportScheduleInput(string Name, Guid? ProductId, Guid? CustomerId, ReportCadence Cadence, TimeOnly TimeOfDay, int? DayOfWeek,
    int? DayOfMonth, string TimeZone, bool Active);

public abstract record ScheduleOutcome
{
    public sealed record Saved(FleetReportSchedule Schedule) : ScheduleOutcome;
    public sealed record Invalid(string Field, string Message) : ScheduleOutcome;
    public sealed record NotFound : ScheduleOutcome;
    public sealed record Stale(int Revision) : ScheduleOutcome;
}

/// <summary>
/// Periodic fleet reports (FR-029, T-FLEET-03, PSCP-049, docs/45). A report freezes the fleet evaluation of one scope at
/// one moment: its time, the policy revisions, the denominator and every unknown or stale state, with adoption, backlog
/// and evidence gaps. It never says that anything is secure; update state and end of support are not vulnerabilities.
/// Snapshots are append-only and every rendering is made from the stored bytes, checked against their SHA-256.
/// </summary>
public sealed class FleetReports(AftoryDbContext db, FleetEvaluator fleet, Notifications.WebhookNotifier notifier, AuditLog audit, IClock clock)
{
    public const int SchemaVersion = 1;
    public const int MaxSchedules = 50;

    public const string Statement =
        "This snapshot states what the runtime evidence and the release lifecycle policy showed at the evaluation time for the " +
        "listed scope only. Update state and end of support are not vulnerability statements, and nothing here says that an " +
        "installation is secure. Unknown, stale, conflicting and missing evidence is reported as such and never counted as current.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { WriteIndented = true };

    private Guid Tenant => db.CurrentTenantId;

    public Task<List<FleetReportSchedule>> SchedulesAsync(CancellationToken ct) =>
        db.FleetReportSchedules.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(ct);

    public Task<FleetReportSchedule?> ScheduleAsync(Guid id, CancellationToken ct) =>
        db.FleetReportSchedules.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct);

    public async Task<ScheduleOutcome> CreateScheduleAsync(FleetReportScheduleInput input, Guid? actor, CancellationToken ct)
    {
        if (await ValidateAsync(input, ct) is { } invalid)
        {
            return invalid;
        }

        if (await db.FleetReportSchedules.CountAsync(ct) >= MaxSchedules)
        {
            return new ScheduleOutcome.Invalid("name", $"At most {MaxSchedules} schedules per organisation.");
        }

        var now = clock.UtcNow;
        var schedule = new FleetReportSchedule
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Name = input.Name.Trim(),
            TimeZone = input.TimeZone,
            Revision = 1,
            CreatedAt = now,
            CreatedBy = actor,
        };
        Apply(schedule, input, now);
        db.FleetReportSchedules.Add(schedule);
        audit.Add("fleet_report_schedule.created", Tenant, objectType: "fleet_report_schedule", objectId: schedule.Id.ToString(),
            details: Describe(schedule));
        await db.SaveChangesAsync(ct);
        return new ScheduleOutcome.Saved(schedule);
    }

    public async Task<ScheduleOutcome> UpdateScheduleAsync(Guid id, int expectedRevision, FleetReportScheduleInput input, CancellationToken ct)
    {
        if (await db.FleetReportSchedules.SingleOrDefaultAsync(s => s.Id == id, ct) is not { } schedule)
        {
            return new ScheduleOutcome.NotFound();
        }

        if (schedule.Revision != expectedRevision)
        {
            return new ScheduleOutcome.Stale(schedule.Revision);
        }

        if (await ValidateAsync(input, ct) is { } invalid)
        {
            return invalid;
        }

        var before = Describe(schedule);
        Apply(schedule, input, clock.UtcNow);
        schedule.Revision++;
        audit.Add("fleet_report_schedule.changed", Tenant, objectType: "fleet_report_schedule", objectId: schedule.Id.ToString(),
            details: new { revision = schedule.Revision, before, after = Describe(schedule) });
        await db.SaveChangesAsync(ct);
        return new ScheduleOutcome.Saved(schedule);
    }

    /// <summary>Makes a snapshot of the scope now. <paramref name="schedule"/> and <paramref name="scheduledFor"/> come together.</summary>
    public async Task<FleetReport> CreateAsync(Guid? productId, Guid? customerId, FleetReportSchedule? schedule, DateTimeOffset? scheduledFor, Guid? actor,
        CancellationToken ct)
    {
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7();
        var summary = await fleet.SummaryAsync(new FleetFilter(productId, customerId), ct);
        var document = await BuildAsync(id, summary, productId, customerId, schedule, scheduledFor, actor, now, ct);
        var content = JsonSerializer.Serialize(document, Json);
        var report = new FleetReport
        {
            Id = id,
            TenantId = Tenant,
            ScheduleId = schedule?.Id,
            ScheduledFor = scheduledFor,
            ProductId = productId,
            CustomerId = customerId,
            Trigger = document.Trigger,
            Installations = summary.Installations,
            Truncated = summary.Truncated,
            NodesInScope = summary.NodesInScope,
            NodesFresh = summary.NodesFresh,
            NotFresh = summary.Installations - summary.Freshness.GetValueOrDefault("fresh"),
            UpdateOverdue = summary.Update.GetValueOrDefault("overdue"),
            UpdateDue = summary.Update.GetValueOrDefault("update_due"),
            UpdateUnknown = summary.Update.GetValueOrDefault("unknown"),
            SupportEol = summary.Support.GetValueOrDefault("eol"),
            Divergent = summary.Consistency.GetValueOrDefault("divergent"),
            EvidencePolicyRevision = summary.EvidencePolicyRevision,
            EvaluatedAt = summary.EvaluatedAt,
            Content = content,
            ContentSha256 = CampaignReports.Sha256(content),
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.FleetReports.Add(report);
        audit.Add("fleet_report.created", Tenant, objectType: "fleet_report", objectId: id.ToString(),
            details: new { report.Trigger, scheduleId = schedule?.Id, scheduledFor, productId, customerId, sha256 = report.ContentSha256, report.Installations });
        await notifier.QueueAsync(Domain.Notifications.WebhookTopic.Reports, new Domain.Notifications.WebhookEvent("report.created", now,
            new Dictionary<string, object?> { ["kind"] = "fleet_report", ["reportId"] = id, ["scheduleId"] = schedule?.Id, ["trigger"] = schedule is null ? "manual" : "scheduled" },
            "/fleet/reports"), ct);
        await db.SaveChangesAsync(ct);
        return report;
    }

    public Task<List<FleetReport>> ListAsync(Guid? scheduleId, int limit, CancellationToken ct)
    {
        var query = db.FleetReports.AsNoTracking();
        if (scheduleId is { } s)
        {
            query = query.Where(r => r.ScheduleId == s);
        }

        return query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(limit).ToListAsync(ct);
    }

    public Task<FleetReport?> FindAsync(Guid id, CancellationToken ct) => db.FleetReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);

    /// <summary>Renders a stored snapshot after checking its bytes against the SHA-256; every export is audited.</summary>
    public async Task<ReportFile?> ExportAsync(FleetReport report, ReportFormat format, CancellationToken ct)
    {
        var wire = SnakeEnumPublic.ToWire(format);
        if (!string.Equals(CampaignReports.Sha256(report.Content), report.ContentSha256, StringComparison.Ordinal))
        {
            audit.Add("fleet_report.exported", Tenant, AuditOutcome.Failed, "fleet_report", report.Id.ToString(),
                new { format = wire, reason = "integrity_check_failed" });
            await db.SaveChangesAsync(ct);
            return null;
        }

        var d = JsonSerializer.Deserialize<FleetReportDocument>(report.Content, Json) ?? throw new InvalidOperationException("Stored report is empty.");
        var name = $"aftory-fleet-{report.CreatedAt.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}-{report.ContentSha256[..8]}";
        var file = format switch
        {
            ReportFormat.Json => new ReportFile(Encoding.UTF8.GetBytes(report.Content), "application/json; charset=utf-8", name + ".json"),
            ReportFormat.Csv => new ReportFile(Encoding.UTF8.GetBytes(Csv(d, report.ContentSha256)), "text/csv; charset=utf-8", name + ".csv"),
            _ => new ReportFile(Encoding.UTF8.GetBytes(Html(d, report.ContentSha256)), "text/html; charset=utf-8", name + ".html"),
        };
        audit.Add("fleet_report.exported", Tenant, objectType: "fleet_report", objectId: report.Id.ToString(),
            details: new { format = wire, sha256 = report.ContentSha256 });
        await db.SaveChangesAsync(ct);
        return file;
    }

    private async Task<ScheduleOutcome.Invalid?> ValidateAsync(FleetReportScheduleInput input, CancellationToken ct)
    {
        if (ReportCadenceRules.Validate(input.Name, input.Cadence, input.DayOfWeek, input.DayOfMonth, input.TimeZone) is var (field, message))
        {
            return new(field, message);
        }

        if (input.ProductId is { } p && !await db.Products.AnyAsync(x => x.Id == p, ct))
        {
            return new("productId", "No such product.");
        }

        return input.CustomerId is { } c && !await db.Customers.AnyAsync(x => x.Id == c, ct) ? new("customerId", "No such customer.") : null;
    }

    private static void Apply(FleetReportSchedule s, FleetReportScheduleInput input, DateTimeOffset now)
    {
        s.Name = input.Name.Trim();
        s.ProductId = input.ProductId;
        s.CustomerId = input.CustomerId;
        s.Cadence = input.Cadence;
        s.TimeOfDay = new TimeOnly(input.TimeOfDay.Hour, input.TimeOfDay.Minute);
        s.DayOfWeek = input.DayOfWeek;
        s.DayOfMonth = input.DayOfMonth;
        s.TimeZone = input.TimeZone;
        s.Active = input.Active;
        s.UpdatedAt = now;
        s.NextRunAt = input.Active
            ? ReportCadenceRules.NextRun(s.Cadence, s.TimeOfDay, s.DayOfWeek, s.DayOfMonth, ReportCadenceRules.FindZone(s.TimeZone)!, now)
            : null;
    }

    private static object Describe(FleetReportSchedule s) => new
    {
        s.Name,
        s.ProductId,
        s.CustomerId,
        cadence = SnakeEnumPublic.ToWire(s.Cadence),
        timeOfDay = s.TimeOfDay.ToString("HH:mm", CultureInfo.InvariantCulture),
        s.DayOfWeek,
        s.DayOfMonth,
        s.TimeZone,
        s.Active,
    };

    private async Task<FleetReportDocument> BuildAsync(Guid id, FleetSummary summary, Guid? productId, Guid? customerId, FleetReportSchedule? schedule,
        DateTimeOffset? scheduledFor, Guid? actor, DateTimeOffset now, CancellationToken ct)
    {
        var installationIds = summary.Items.Select(i => i.InstallationId).ToList();
        var installations = await db.Installations.AsNoTracking().Where(i => installationIds.Contains(i.Id))
            .Join(db.Customers, i => i.CustomerId, c => c.Id, (i, c) => new { i.Id, i.ExternalId, Customer = c.Name })
            .ToDictionaryAsync(x => x.Id, ct);
        var productIds = summary.Items.Select(i => (Guid?)i.ProductId).Append(productId).OfType<Guid>().Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var releaseIds = summary.Adoption.SelectMany(a => a.Releases.Select(r => (Guid?)r.ReleaseId).Append(a.RecommendedReleaseId))
            .Concat(summary.Items.Select(i => FleetRollup.RecommendedRelease(i.Result))).OfType<Guid>().Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => $"{r.ExternalId} ({r.VersionLabel})", ct);
        string? Release(Guid? rid) => rid is { } v ? releases.GetValueOrDefault(v) : null;
        var customerName = customerId is { } cid ? await db.Customers.AsNoTracking().Where(c => c.Id == cid).Select(c => c.Name).SingleOrDefaultAsync(ct) : null;

        var rows = summary.Items.Select(i =>
        {
            var r = i.Result;
            var n = installations[i.InstallationId];
            return (Item: i, Row: new FleetReportRow(i.InstallationId, n.ExternalId, n.Customer, products.GetValueOrDefault(i.ProductId, ""), i.Channel, W(r.Freshness),
                W(r.Consistency), W(r.Support), W(r.Update), r.Reasons, r.NodesInScope, r.NodesFresh, r.ValidUntil, FleetRollup.UpdateDeadline(r),
                FleetRollup.SupportUntil(r), Release(FleetRollup.RecommendedRelease(r)), i.LifecyclePolicyRevision));
        }).ToList();
        var gaps = rows.Where(x => x.Item.Result.Freshness != Freshness.Fresh).ToList();
        var gapReasons = gaps.SelectMany(x => x.Row.Reasons).Where(FleetReasons.IsGap).GroupBy(r => r).OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count());

        return new FleetReportDocument(
            SchemaVersion, id, now, actor, schedule is null ? "manual" : "schedule",
            schedule is null || scheduledFor is null
                ? null
                : new FleetReportScheduleRef(schedule.Id, schedule.Name, W(schedule.Cadence), schedule.TimeZone, scheduledFor.Value),
            new FleetReportScope(productId is { } p ? new(p, products.GetValueOrDefault(p, "")) : null,
                customerId is { } c && customerName is not null ? new(c, customerName) : null),
            new FleetReportBasis(summary.EvaluatedAt, FleetRules.Algorithm, summary.EvidencePolicyRevision,
                [.. summary.Items.GroupBy(i => i.ProductId).Select(g => new FleetReportPolicy(g.Key, products.GetValueOrDefault(g.Key, ""), g.First().LifecyclePolicyRevision))
                    .OrderBy(x => x.Product, StringComparer.Ordinal)],
                summary.Truncated, FleetEvaluator.MaxInstallations),
            Statement,
            new FleetReportTotals(summary.Installations, summary.NodesInScope, summary.NodesFresh, summary.Freshness, summary.Consistency, summary.Support,
                summary.Update),
            new FleetReportUncertainty(gaps.Count, summary.NodesInScope - summary.NodesFresh, summary.Update.GetValueOrDefault("unknown"),
                summary.Support.GetValueOrDefault("unknown"), gapReasons),
            [.. summary.Adoption.Select(a => new FleetReportAdoption(products.GetValueOrDefault(a.ProductId, ""), a.Channel, a.Installations, a.NodesInScope,
                    a.NodesKnown, Release(a.RecommendedReleaseId), a.UpdateDeadline, a.LifecyclePolicyRevision,
                    [.. a.Releases.Select(r => new FleetReportAdoptionRelease(Release(r.ReleaseId) ?? r.ReleaseId.ToString(), r.Nodes, r.Installations, W(r.Support),
                        r.SupportUntil, r.Recommended))]))
                .OrderBy(a => a.Product, StringComparer.Ordinal).ThenBy(a => a.Channel, StringComparer.Ordinal)],
            [.. rows.Where(x => FleetRollup.InBacklog(x.Item.Result)).OrderBy(x => FleetRollup.Urgency(x.Item.Result)).Select(x => x.Row)],
            [.. gaps.Select(x => x.Row)],
            [.. rows.Select(x => x.Row)]);
    }

    public static readonly string[] CsvColumns =
    [
        "report_id", "report_sha256", "evaluated_at", "installation_id", "installation", "customer", "product", "channel", "update_state", "support_state",
        "freshness", "consistency", "nodes_fresh", "nodes_in_scope", "reasons", "update_deadline", "support_until", "recommended_release",
        "lifecycle_policy_revision", "evidence_policy_revision", "valid_until",
    ];

    /// <summary>One row per installation in scope. Every cell goes through the formula guard (T-SEC-05).</summary>
    public static string Csv(FleetReportDocument d, string sha256)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(',', CsvColumns)).Append("\r\n");
        foreach (var i in d.Installations)
        {
            string[] cells =
            [
                d.ReportId.ToString(), sha256, Time(d.Basis.EvaluatedAt), i.InstallationId.ToString(), i.ExternalId, i.Customer, i.Product, i.Channel ?? "",
                i.Update, i.Support, i.Freshness, i.Consistency, N(i.NodesFresh), N(i.NodesInScope), string.Join(' ', i.Reasons), Time(i.UpdateDeadline),
                Time(i.SupportUntil), i.RecommendedRelease ?? "", i.LifecyclePolicyRevision is { } r ? N(r) : "", N(d.Basis.EvidencePolicyRevision),
                Time(i.ValidUntil),
            ];
            csv.Append(string.Join(',', cells.Select(ImpactView.Cell))).Append("\r\n");
        }

        return csv.ToString();
    }

    /// <summary>A printable page with no script, no external resource and every value HTML-encoded (T-SEC-05).</summary>
    public static string Html(FleetReportDocument d, string sha256)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var h = new StringBuilder();
        var scope = $"{d.Scope.Product?.Name ?? "All products"} · {d.Scope.Customer?.Name ?? "all customers"}";
        h.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        h.Append("<title>").Append(E($"Aftory fleet report · {scope}")).Append("</title><style>");
        h.Append(":root{color-scheme:light;--ink:#0b1a3a;--muted:#4a5878;--line:#d5ddef;--accent:#1d4ed8;--soft:#eef3ff}");
        h.Append("body{font:14px/1.5 system-ui,-apple-system,'Segoe UI',sans-serif;color:var(--ink);margin:32px auto;max-width:1100px;padding:0 16px}");
        h.Append("h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:28px 0 8px;border-bottom:2px solid var(--accent);padding-bottom:4px}");
        h.Append("table{border-collapse:collapse;width:100%;margin:8px 0}th,td{border:1px solid var(--line);padding:4px 6px;text-align:left;vertical-align:top}");
        h.Append("th{background:var(--soft)}.muted{color:var(--muted)}.mono{font-family:ui-monospace,Consolas,monospace;font-size:12px;word-break:break-all}");
        h.Append(".statement{border-left:4px solid var(--accent);background:var(--soft);padding:8px 12px}dl{display:grid;grid-template-columns:max-content 1fr;gap:2px 16px}");
        h.Append("dt{color:var(--muted)}dd{margin:0}@media print{body{margin:0}h2{break-after:avoid}tr{break-inside:avoid}}</style></head><body>");
        h.Append("<h1>Fleet report</h1><p class=\"muted\">").Append(E(scope)).Append("</p>");
        h.Append("<p class=\"statement\">").Append(E(d.Statement)).Append("</p><dl>");
        void Fact(string label, string? value, bool mono = false) =>
            h.Append("<dt>").Append(E(label)).Append("</dt><dd").Append(mono ? " class=\"mono\"" : "").Append('>').Append(E(value)).Append("</dd>");
        Fact("Evidence evaluated at", Time(d.Basis.EvaluatedAt));
        Fact("Report generated at", Time(d.GeneratedAt));
        Fact("Trigger", d.Schedule is { } s ? $"schedule \"{s.Name}\" ({s.Cadence}, {s.TimeZone}), due {Time(s.ScheduledFor)}" : d.Trigger);
        Fact("Evidence policy revision", N(d.Basis.EvidencePolicyRevision));
        Fact("Lifecycle policy revisions", d.Basis.LifecyclePolicies.Count == 0
            ? "—"
            : string.Join(", ", d.Basis.LifecyclePolicies.Select(p => $"{p.Product}: {(p.Revision is { } r ? N(r) : "none")}")));
        Fact("Algorithm", d.Basis.Algorithm);
        Fact("Scope", d.Basis.Truncated ? $"first {N(d.Basis.MaxInstallations)} installations only (truncated)" : "complete");
        Fact("Report id", d.ReportId.ToString(), true);
        Fact("SHA-256 of the JSON report", sha256, true);
        h.Append("</dl>");

        h.Append("<h2>Totals</h2><p>").Append(N(d.Totals.Installations)).Append(" installation(s) in scope; ").Append(N(d.Totals.NodesFresh))
            .Append(" of ").Append(N(d.Totals.NodesInScope)).Append(" node(s) with current verified evidence.</p>");
        foreach (var (title, counts) in new[]
                 {
                     ("Update state", d.Totals.Update), ("Support", d.Totals.Support), ("Evidence freshness", d.Totals.Freshness),
                     ("Node consistency", d.Totals.Consistency),
                 })
        {
            h.Append("<table><tr><th>").Append(E(title)).Append("</th>");
            foreach (var k in counts.Keys)
            {
                h.Append("<th>").Append(E(k)).Append("</th>");
            }

            h.Append("</tr><tr><td class=\"muted\">installations</td>");
            foreach (var v in counts.Values)
            {
                h.Append("<td>").Append(N(v)).Append("</td>");
            }

            h.Append("</tr></table>");
        }

        h.Append("<h2>Uncertainty</h2><p>").Append(N(d.Uncertainty.InstallationsWithoutCurrentEvidence))
            .Append(" installation(s) without current evidence on every node, ").Append(N(d.Uncertainty.NodesUnknown)).Append(" node(s) unknown, ")
            .Append(N(d.Uncertainty.UpdateUnknown)).Append(" installation(s) with unknown update state, ").Append(N(d.Uncertainty.SupportUnknown))
            .Append(" with unknown support.</p>");
        if (d.Uncertainty.GapReasons.Count > 0)
        {
            h.Append("<table><tr><th>Gap reason</th><th>Installations</th></tr>");
            foreach (var (reason, count) in d.Uncertainty.GapReasons)
            {
                h.Append("<tr><td>").Append(E(reason)).Append("</td><td>").Append(N(count)).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        h.Append("<h2>Release adoption</h2>");
        if (d.Adoption.Count == 0)
        {
            h.Append("<p class=\"muted\">No installations in scope.</p>");
        }

        foreach (var a in d.Adoption)
        {
            h.Append("<p><strong>").Append(E(a.Product)).Append("</strong> · ").Append(E(a.Channel is null ? "no lifecycle policy" : "channel " + a.Channel))
                .Append(" · ").Append(N(a.NodesKnown)).Append(" of ").Append(N(a.NodesInScope)).Append(" nodes known")
                .Append(a.UpdateDeadline is { } dl ? " · deadline " + E(Time(dl)) : "").Append("</p>");
            h.Append("<table><tr><th>Release</th><th>Nodes</th><th>Installations</th><th>Support</th><th>Recommended</th></tr>");
            foreach (var r in a.Releases)
            {
                h.Append("<tr><td>").Append(E(r.Release)).Append("</td><td>").Append(N(r.Nodes)).Append("</td><td>").Append(N(r.Installations))
                    .Append("</td><td>").Append(E(r.Support)).Append(r.SupportUntil is { } su ? " (" + E(Time(su)) + ")" : "").Append("</td><td>")
                    .Append(r.Recommended ? "yes" : "").Append("</td></tr>");
            }

            h.Append("<tr><td class=\"muted\">not known</td><td>").Append(N(a.NodesInScope - a.NodesKnown)).Append("</td><td></td><td></td><td></td></tr></table>");
        }

        Rows(h, "Update backlog", d.Backlog, "Nothing has to move under the policy in force.");
        Rows(h, "Evidence gaps", d.Gaps, "Every node in scope has current verified evidence.");
        Rows(h, "All installations in scope", d.Installations, "No installations in scope.");
        h.Append("</body></html>");
        return h.ToString();
    }

    private static void Rows(StringBuilder h, string title, IReadOnlyList<FleetReportRow> rows, string empty)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        h.Append("<h2>").Append(E(title)).Append("</h2>");
        if (rows.Count == 0)
        {
            h.Append("<p class=\"muted\">").Append(E(empty)).Append("</p>");
            return;
        }

        h.Append("<table><tr><th>Installation</th><th>Customer · product</th><th>Update</th><th>Support</th><th>Evidence</th><th>Nodes</th>")
            .Append("<th>Deadline</th><th>Target</th><th>Reasons</th></tr>");
        foreach (var r in rows)
        {
            h.Append("<tr><td>").Append(E(r.ExternalId)).Append("</td><td>").Append(E(r.Customer)).Append(" · ").Append(E(r.Product))
                .Append(r.Channel is null ? "" : " · " + E(r.Channel)).Append("</td><td>").Append(E(r.Update)).Append("</td><td>").Append(E(r.Support))
                .Append("</td><td>").Append(E(r.Freshness)).Append(" (").Append(N(r.NodesFresh)).Append('/').Append(N(r.NodesInScope)).Append(")</td><td>")
                .Append(E(r.Consistency)).Append("</td><td>").Append(E(Time(r.UpdateDeadline))).Append("</td><td>").Append(E(r.RecommendedRelease ?? "—"))
                .Append("</td><td>").Append(E(string.Join(", ", r.Reasons))).Append("</td></tr>");
        }

        h.Append("</table>");
    }

    private static string W<T>(T value) where T : struct, Enum => SnakeEnumPublic.ToWire(value);

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset? t) => t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? "";
}

/// <summary>
/// Turns due schedules into jobs (FR-029). The job key names the run, so two workers, or a tick that comes again before the
/// job ran, never make two reports for one run. A worker that was down makes one report for the missed run, late, and
/// moves on; it does not back-fill every missed period with today's data.
/// </summary>
public sealed class FleetReportScheduler(IServiceScopeFactory scopes, IClock clock)
{
    public const string JobType = "fleet_report.scheduled";

    public async Task<int> EnqueueDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        List<(Guid Tenant, Guid Id)> due;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            due = [.. (await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().FleetReportSchedules.IgnoreQueryFilters()
                    .Where(s => s.Active && s.NextRunAt <= now).Select(s => new { s.TenantId, s.Id }).ToListAsync(ct))
                .Select(s => (s.TenantId, s.Id))];
        }

        foreach (var group in due.GroupBy(d => d.Tenant))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(group.Key);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "scheduler:fleet-report", null);
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var jobs = scope.ServiceProvider.GetRequiredService<JobScheduler>();
            foreach (var (_, id) in group)
            {
                var schedule = await db.FleetReportSchedules.SingleAsync(s => s.Id == id, ct);
                if (schedule.NextRunAt is not { } runAt || !schedule.Active)
                {
                    continue;
                }

                await jobs.EnqueueAsync(group.Key, JobType, new { scheduleId = id, scheduledFor = runAt },
                    $"fleet-report:{id:N}:{runAt.UtcTicks.ToString(CultureInfo.InvariantCulture)}", ct: ct);
                schedule.NextRunAt = ReportCadenceRules.NextRun(schedule.Cadence, schedule.TimeOfDay, schedule.DayOfWeek, schedule.DayOfMonth,
                    ReportCadenceRules.FindZone(schedule.TimeZone) ?? TimeZoneInfo.Utc, now);
            }

            await db.SaveChangesAsync(ct);
        }

        return due.Count;
    }
}

/// <summary>Makes the snapshot of one scheduled run; a run that already has its report is not made twice.</summary>
public sealed class FleetReportJobHandler(AftoryDbContext db, FleetReports reports) : IJobHandler
{
    public string Type => FleetReportScheduler.JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(job.Payload).RootElement;
        var scheduleId = payload.GetProperty("scheduleId").GetGuid();
        var scheduledFor = payload.GetProperty("scheduledFor").GetDateTimeOffset();
        if (await db.FleetReportSchedules.AsNoTracking().SingleOrDefaultAsync(s => s.Id == scheduleId, ct) is not { } schedule
            || await db.FleetReports.AnyAsync(r => r.ScheduleId == scheduleId && r.ScheduledFor == scheduledFor, ct))
        {
            return;
        }

        await reports.CreateAsync(schedule.ProductId, schedule.CustomerId, schedule, scheduledFor, null, ct);
    }
}
