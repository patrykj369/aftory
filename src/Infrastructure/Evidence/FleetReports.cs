// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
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
using Aftory.Infrastructure.Reports;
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
        "installation is secure. Unknown, out of date, conflicting and missing evidence is reported as such and never counted as current.";

    /// <summary>The Polish wording of <see cref="Statement"/> for a printed report; the stored document keeps the English one.</summary>
    public const string StatementPl =
        "Ten raport mówi, co dowody z działającego oprogramowania i polityka cyklu życia wydań pokazywały w chwili oceny, tylko dla podanego " +
        "zakresu. Stan aktualizacji i koniec wsparcia nie są informacją o podatnościach i nic tu nie mówi, że instalacja jest bezpieczna. " +
        "Dowody nieznane, nieaktualne, sprzeczne i brakujące są pokazane jako takie i nigdy nie są liczone jako aktualne.";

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
    public async Task<ReportFile?> ExportAsync(FleetReport report, ReportFormat format, string language, CancellationToken ct)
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
            _ => new ReportFile(Encoding.UTF8.GetBytes(Html(d, report.ContentSha256, language)), "text/html; charset=utf-8", $"{name}-{language}.html"),
        };
        audit.Add("fleet_report.exported", Tenant, objectType: "fleet_report", objectId: report.Id.ToString(),
            details: new { format = wire, language = format == ReportFormat.Html ? language : null, sha256 = report.ContentSha256 });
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

    /// <summary>
    /// A printable page (T-SEC-05) in the reader's language: a cover, a summary, the states, the releases in use, what has to be
    /// updated, what is not known, every installation, and the basis of the report. A scope without installations says that it
    /// confirms nothing; it never prints empty sections that could be read as good news.
    /// </summary>
    public static string Html(FleetReportDocument d, string sha256, string language = ReportWords.DefaultLanguage)
    {
        var w = new ReportWords(language);
        var scope = $"{d.Scope.Product?.Name ?? w.T("All products", "Wszystkie produkty")} · {d.Scope.Customer?.Name ?? w.T("all customers", "wszyscy klienci")}";
        var c = new ReportPage(w, $"{w.T("Aftory installation report", "Raport Aftory o instalacjach")} · {scope}");
        c.Title(w.T("Installation report", "Raport o instalacjach"));
        c.Muted(scope);
        c.CoverFacts(
        [
            (w.T("Evidence evaluated at", "Stan dowodów na"), ReportWords.Time(d.Basis.EvaluatedAt)),
            (w.T("Report generated at", "Raport wygenerowano"), ReportWords.Time(d.GeneratedAt)),
            (w.T("Origin", "Pochodzenie"), w.Code("trigger", d.Trigger) + (d.Schedule is { } named ? $": {named.Name}" : "")),
        ]);

        c.Heading(w.T("Summary", "Podsumowanie"));
        if (d.Totals.Installations == 0)
        {
            c.Lead(w.T("There are no installations in this scope, so the report confirms nothing.",
                "W tym zakresie nie ma żadnej instalacji, więc raport niczego nie potwierdza."));
            c.Text(w.T("Add installations in Aftory or choose a wider scope, then make the report again.",
                "Dodaj instalacje w Aftory albo wybierz szerszy zakres i utwórz raport ponownie."));
        }
        else
        {
            Summary(c, w, d);
            States(c, w, d.Totals);
            Adoption(c, w, d.Adoption);
            Backlog(c, w, d);
            Unknowns(c, w, d);
            c.Heading(w.T("All installations in scope", "Wszystkie instalacje w zakresie"));
            Rows(c, w, d.Installations);
        }

        Basis(c, w, d, sha256);
        c.Footer(w.Footer);
        return c.ToHtml();
    }

    private static void Summary(ReportPage c, ReportWords w, FleetReportDocument d)
    {
        var t = d.Totals;
        var unknown = d.Uncertainty.UpdateUnknown;
        c.Lead(w.T($"The report covers {Installations(w, t.Installations)} and {Servers(w, t.NodesInScope)}.",
                $"Raport obejmuje {Installations(w, t.Installations)} i {Servers(w, t.NodesInScope)}.")
            + (unknown == 0 ? "" : " " + w.T($"Whether an update is needed is not known for {N(unknown)} of them.",
                $"Dla {N(unknown)} instalacji nie wiadomo, czy wymagają aktualizacji."))
            + (d.Basis.Truncated
                ? " " + w.T($"The scope is larger: only the first {N(d.Basis.MaxInstallations)} installations were evaluated.",
                    $"Zakres jest większy: oceniono tylko pierwsze {N(d.Basis.MaxInstallations)} instalacji.")
                : ""));
        var of = w.T($"of {N(t.Installations)}", $"z {N(t.Installations)}");
        ReportFigure Figure(string label, int count, ReportTone tone = ReportTone.None) => new(label, N(count), of, count > 0 ? tone : ReportTone.None);
        c.Figures(
        [
            Figure(w.Code("update", "overdue"), t.Update.GetValueOrDefault("overdue"), ReportTone.Critical),
            Figure(w.Code("support", "eol"), t.Support.GetValueOrDefault("eol"), ReportTone.Critical),
            Figure(w.Code("update", "update_due"), t.Update.GetValueOrDefault("update_due")),
            Figure(w.T("Without current evidence on every server", "Bez aktualnego dowodu na każdym serwerze"), d.Uncertainty.InstallationsWithoutCurrentEvidence),
            new(w.T("Servers with current verified evidence", "Serwery z aktualnym zweryfikowanym dowodem"), N(t.NodesFresh),
                w.T($"of {N(t.NodesInScope)}", $"z {N(t.NodesInScope)}")),
        ]);
        c.Statement(w.T(d.Statement, StatementPl));
    }

    private static void States(ReportPage c, ReportWords w, FleetReportTotals totals)
    {
        c.Heading(w.T("State of the installations", "Stan instalacji"));
        (string, IReadOnlyList<ReportShare>) Group(string title, string group, IReadOnlyDictionary<string, int> counts) =>
            (title, [.. counts.Select(x => new ReportShare(w.Code(group, x.Key), x.Value, Tone(group, x.Key)))]);
        c.Shares(
        [
            Group(w.T("Update", "Aktualizacja"), "update", totals.Update), Group(w.T("Evidence", "Dowody"), "freshness", totals.Freshness),
            Group(w.T("Version consistency", "Spójność wersji"), "consistency", totals.Consistency), Group(w.T("Support", "Wsparcie"), "support", totals.Support),
        ]);
    }

    private static void Adoption(ReportPage c, ReportWords w, IReadOnlyList<FleetReportAdoption> adoption)
    {
        c.Heading(w.T("Versions in use", "Wersje w użyciu"));
        foreach (var a in adoption)
        {
            c.Subheading(a.Product);
            c.Muted(string.Join(" · ", new[]
            {
                a.Channel is null ? w.T("no lifecycle policy", "bez polityki cyklu życia") : w.T("channel ", "kanał ") + a.Channel,
                w.T($"known servers: {N(a.NodesKnown)} of {N(a.NodesInScope)}", $"znane serwery: {N(a.NodesKnown)} z {N(a.NodesInScope)}"),
                a.RecommendedRelease is { } target ? w.T("recommended release: ", "zalecane wydanie: ") + target : "",
                a.UpdateDeadline is { } deadline ? w.T("deadline ", "termin ") + ReportWords.Time(deadline) : "",
            }.Where(x => x.Length > 0)));
            var unknown = a.NodesInScope - a.NodesKnown;
            c.Table([new(w.T("Release", "Wydanie")), new(w.T("Support", "Wsparcie")), new(w.T("Installations", "Instalacje"), Number: true),
                    new(w.T("Servers", "Serwery"), Number: true), new(w.T("Share of servers", "Udział serwerów"), Number: true)],
            [
                .. a.Releases.Select(r => new ReportCell[]
                {
                    new(r.Release, r.Recommended ? w.T("Recommended", "Zalecane") : null, Strong: true), Support(w, r.Support, r.SupportUntil), new(N(r.Installations)),
                    new(N(r.Nodes)), new(ReportPage.Percent(r.Nodes, a.NodesInScope)),
                }),
                [new(w.T("Not known", "Nieznane")), new(""), new(""), new(N(unknown)), new(ReportPage.Percent(unknown, a.NodesInScope))],
            ]);
        }
    }

    private static void Backlog(ReportPage c, ReportWords w, FleetReportDocument d)
    {
        c.Heading(w.T("Due for an update", "Do aktualizacji"));
        if (d.Backlog.Count > 0)
        {
            c.Muted(w.T("Overdue updates, releases past their end of support and updates with a deadline ahead, the most urgent first.",
                "Aktualizacje po terminie, wydania po końcu wsparcia i aktualizacje przed terminem, od najpilniejszych."));
            Rows(c, w, d.Backlog);
            return;
        }

        var unknown = d.Uncertainty.UpdateUnknown;
        c.Text(unknown == 0
            ? w.T("Nothing has to move under the policy in force.", "Według obowiązującej polityki nic nie wymaga aktualizacji.")
            : unknown == d.Totals.Installations
                ? w.T("The update state of every installation is unknown, so nothing can be said about updates.",
                    "Stan aktualizacji wszystkich instalacji jest nieznany, więc nie da się powiedzieć, czy coś wymaga aktualizacji.")
                : w.T($"No installation with a known state has to move. The state of {N(unknown)} is unknown.",
                    $"Żadna instalacja o znanym stanie nie wymaga aktualizacji. Stan nieznany: {N(unknown)}."));
    }

    private static void Unknowns(ReportPage c, ReportWords w, FleetReportDocument d)
    {
        var u = d.Uncertainty;
        c.Heading(w.T("What is not known", "Czego nie wiadomo"));
        c.Facts(
        [
            (w.T("Installations without current evidence on every server", "Instalacje bez aktualnego dowodu na każdym serwerze"), N(u.InstallationsWithoutCurrentEvidence)),
            (w.T("Unknown servers", "Nieznane serwery"), N(u.NodesUnknown)),
            (w.T("Installations with an unknown update state", "Instalacje z nieznanym stanem aktualizacji"), N(u.UpdateUnknown)),
            (w.T("Installations with unknown support", "Instalacje z nieznanym wsparciem"), N(u.SupportUnknown)),
        ]);
        if (d.Gaps.Count == 0)
        {
            c.Text(w.T("Every server in scope has current verified evidence.", "Każdy serwer w zakresie ma aktualny zweryfikowany dowód."));
            return;
        }

        if (u.GapReasons.Count > 0)
        {
            c.Table([new(w.T("Missing data", "Brakujące dane")), new(w.T("Installations", "Instalacje"), Number: true)],
                [.. u.GapReasons.OrderByDescending(g => g.Value).Select(g => new ReportCell[] { new(w.Code("fleet", g.Key)), new(N(g.Value)) })]);
        }

        c.Subheading(w.T("Installations with missing data", "Instalacje z brakującymi danymi"));
        c.Table([new(w.T("Installation", "Instalacja")), new(w.T("Product", "Produkt")), new(w.T("Evidence", "Dowody")), new(w.T("Missing data", "Brakujące dane"))],
            [.. d.Gaps.Select(r => new[] { Name(r), Product(r, w), Evidence(r, w), Reasons(w, r.Reasons.Where(FleetReasons.IsGap)) })]);
    }

    private static void Basis(ReportPage c, ReportWords w, FleetReportDocument d, string sha256)
    {
        c.Heading(w.T("Basis of the report", "Podstawa raportu"));
        if (d.Totals.Installations == 0)
        {
            c.Statement(w.T(d.Statement, StatementPl));
        }

        c.Facts(
        [
            (w.T("Scope", "Zakres"), d.Basis.Truncated
                ? w.T($"cut to the first {N(d.Basis.MaxInstallations)} installations", $"ucięty do pierwszych {N(d.Basis.MaxInstallations)} instalacji")
                : w.T("complete", "pełny")),
            (w.T("Origin", "Pochodzenie"), d.Schedule is { } s
                ? $"{w.Code("trigger", d.Trigger)}: {s.Name} ({w.Code("cadence", s.Cadence)}, {s.TimeZone}), {w.T("due", "termin")} {ReportWords.Time(s.ScheduledFor)}"
                : w.Code("trigger", d.Trigger)),
            (w.T("Evidence policy revision", "Wersja polityki dowodów"), N(d.Basis.EvidencePolicyRevision)),
            (w.T("Lifecycle policy revisions", "Wersje polityki cyklu życia"), d.Basis.LifecyclePolicies.Count == 0
                ? "—"
                : string.Join(", ", d.Basis.LifecyclePolicies.Select(p => $"{p.Product}: {(p.Revision is { } r ? N(r) : w.None)}"))),
            (w.T("Algorithm", "Algorytm"), d.Basis.Algorithm),
            (w.T("Report id", "Identyfikator raportu"), d.ReportId.ToString()),
            (w.T("SHA-256 of the JSON report", "SHA-256 raportu JSON"), sha256),
        ]);
    }

    private static void Rows(ReportPage c, ReportWords w, IReadOnlyList<FleetReportRow> rows) =>
        c.Table([new(w.T("Installation", "Instalacja")), new(w.T("Product", "Produkt")), new(w.T("Update", "Aktualizacja")), new(w.T("Support", "Wsparcie")),
                new(w.T("Evidence", "Dowody")), new(w.T("Version consistency", "Spójność wersji")), new(w.T("Target release", "Docelowe wydanie")),
                new(w.T("Reasons", "Powody"))],
            [.. rows.Select(r => new[]
            {
                Name(r), Product(r, w),
                new(w.Code("update", r.Update), r.UpdateDeadline is { } deadline ? w.T("deadline ", "termin ") + ReportWords.Day(deadline) : null, Tone("update", r.Update)),
                Support(w, r.Support, r.SupportUntil), Evidence(r, w),
                new(w.Code("consistency", r.Consistency), Tone: Tone("consistency", r.Consistency)), new(r.RecommendedRelease ?? "—"),
                Reasons(w, r.Reasons.Where(x => !Quiet.Contains(x))),
            })]);

    /// <summary>Reasons that only repeat a state in other words, left out of the page as in the application; the JSON and the CSV have them all.</summary>
    private static readonly string[] Quiet =
        ["all_nodes_fresh", "single_release", "recommended_release", "allowed_release", "no_support_end_announced"];

    private static ReportCell Name(FleetReportRow r) => new(r.ExternalId, r.Customer, Strong: true);

    private static ReportCell Product(FleetReportRow r, ReportWords w) => new(r.Product, r.Channel is null ? null : w.T("channel ", "kanał ") + r.Channel);

    private static ReportCell Evidence(FleetReportRow r, ReportWords w) => new(w.Code("freshness", r.Freshness),
        w.T($"servers: {N(r.NodesFresh)} of {N(r.NodesInScope)}", $"serwery: {N(r.NodesFresh)} z {N(r.NodesInScope)}"), Tone("freshness", r.Freshness));

    private static ReportCell Support(ReportWords w, string state, DateTimeOffset? until) =>
        new(w.Code("support", state), until is { } at ? w.T("until ", "do ") + ReportWords.Day(at) : null, Tone("support", state));

    private static ReportCell Reasons(ReportWords w, IEnumerable<string> reasons) => new(string.Join("\n", reasons.Select(x => w.Code("fleet", x))));

    private static string Installations(ReportWords w, int n) => w.Count(n, ("installation", "installations"), ("instalację", "instalacje", "instalacji"));

    private static string Servers(ReportWords w, int n) => w.Count(n, ("server", "servers"), ("serwer", "serwery", "serwerów"));

    /// <summary>The same meaning of colours as in the application (docs/63 §13): red only for overdue and past the end of support.</summary>
    private static ReportTone Tone(string group, string state) => (group, state) switch
    {
        ("update", "overdue") or ("support", "eol") => ReportTone.Critical,
        ("update", "current" or "allowed") or ("support", "supported") or ("freshness", "fresh") or ("consistency", "consistent") => ReportTone.Good,
        ("update", "excepted" or "update_due") or ("freshness", "stale" or "conflict" or "unverified") or ("consistency", "rollout" or "divergent") => ReportTone.Review,
        _ => ReportTone.Unknown,
    };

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
