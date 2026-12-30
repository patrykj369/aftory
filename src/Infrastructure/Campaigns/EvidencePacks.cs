// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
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
        "installations only. It is not a statement that any installation is secure in general. Results that are unknown, out of " +
        "date, conflicting, awaiting a measurement or without a confirmed server list are reported as such and are not counted as verified. Installations that no campaign reached were " +
        "not evaluated for any vulnerability here.";

    /// <summary>The Polish wording of <see cref="Statement"/> for a printed pack; the stored document keeps the English one.</summary>
    public const string StatementPl =
        "Ten pakiet mówi, co dowody pokazywały w chwili oceny dla wymienionych podatności i tylko dla instalacji tego klienta. Nie jest " +
        "stwierdzeniem, że jakakolwiek instalacja jest ogólnie bezpieczna. Wyniki nieznane, nieaktualne, sprzeczne, " +
        "czekające na pomiar i bez potwierdzonej listy serwerów są pokazane jako takie i nie są liczone jako zweryfikowane. Instalacji, których nie objęła żadna kampania, nie oceniono tu pod " +
        "kątem żadnej podatności.";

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
        // A pack is about security: a campaign for a known issue is not in it and is not counted as reached (ADR-047).
        var scope = await db.CampaignInstallations.AsNoTracking()
            .Where(s => ids.Contains(s.InstallationId) && db.Campaigns.Any(c => c.Id == s.CampaignId && c.VulnerabilityId != null))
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
    public async Task<ReportFile?> ExportAsync(CustomerEvidencePack pack, PackFormat format, string language, CancellationToken ct)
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
            PackFormat.Html => new ReportFile(Encoding.UTF8.GetBytes(Html(d, pack.ContentSha256, language)), "text/html; charset=utf-8", $"{name}-{language}.html"),
            _ => new ReportFile(Pdf(d, pack.ContentSha256, language), "application/pdf", $"{name}-{language}.pdf"),
        };
        audit.Add("customer.evidence_pack_exported", Tenant, objectType: "customer_evidence_pack", objectId: pack.Id.ToString(),
            details: new { format = SnakeEnumPublic.ToWire(format), language = format is PackFormat.Html or PackFormat.Pdf ? language : null, sha256 = pack.ContentSha256, pack.CustomerId });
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
                Row(d.PackId.ToString(), sha256, d.Customer.Name, c.Campaign.Identifier, c.Campaign.ProductExternalId, c.Campaign.Status, r.ExternalId,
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

    /// <summary>A printable page (T-SEC-05) in the reader's language (docs/53 §3).</summary>
    public static string Html(PackDocument d, string sha256, string language = ReportWords.DefaultLanguage)
    {
        var w = new ReportWords(language);
        var page = new ReportPage(w, PageTitle(d, w));
        Write(page, d, sha256, w);
        return page.ToHtml();
    }

    /// <summary>The same content as the HTML page, as a PDF written without third-party libraries (docs/53).</summary>
    public static byte[] Pdf(PackDocument d, string sha256, string language = ReportWords.DefaultLanguage)
    {
        var w = new ReportWords(language);
        var pdf = new PdfReport(PageTitle(d, w), w.Language);
        Write(pdf, d, sha256, w);
        return pdf.ToBytes();
    }

    private static string PageTitle(PackDocument d, ReportWords w) => $"{w.T("Aftory evidence pack", "Pakiet dowodowy Aftory")} · {d.Customer.Name}";

    private static void Write(IReportCanvas c, PackDocument d, string sha256, ReportWords w)
    {
        c.Title(w.T("Evidence pack: ", "Pakiet dowodowy: ") + d.Customer.Name);
        c.Muted(d.Customer.ExternalId);
        c.Statement(w.T(d.Statement, StatementPl));
        c.Facts(
        [
            (w.T("Generated at", "Wygenerowano"), ReportWords.Time(d.GeneratedAt)),
            (w.T("Installations of the customer", "Instalacje klienta"), N(d.Denominator.Installations)),
            (w.T("Reached by a campaign", "Objęte kampanią"), N(d.Denominator.InCampaigns)),
            (w.T("Not evaluated (no campaign)", "Nieocenione (bez kampanii)"), N(d.Denominator.NotInAnyCampaign)),
            (w.T("Campaigns", "Kampanie"), N(d.Denominator.Campaigns) + (d.Denominator.CampaignsLeftOut > 0
                ? w.T($" (older ones left out: {N(d.Denominator.CampaignsLeftOut)})", $" (pominięte starsze: {N(d.Denominator.CampaignsLeftOut)})")
                : "")),
            (w.T("Pack id", "Identyfikator pakietu"), d.PackId.ToString()),
            (w.T("SHA-256 of the JSON pack", "SHA-256 pakietu JSON"), sha256),
        ]);

        c.Heading(w.T("Summary", "Podsumowanie"));
        if (d.Campaigns.Count == 0)
        {
            c.Muted(w.T("No campaign reaches this customer's installations.", "Żadna kampania nie obejmuje instalacji tego klienta."));
        }
        else
        {
            c.Table([w.T("Vulnerability", "Podatność"), w.T("Product", "Produkt"), w.T("Campaign", "Kampania"), w.T("In scope", "W zakresie"),
                    w.T("Verified", "Zweryfikowane"), w.T("Not verified", "Niezweryfikowane"), w.T("Evaluated at", "Stan na")],
                [3, 2.6, 2.2, 1.2, 1.7, 1.9, 2.4],
                [.. d.Campaigns.Select(x => new[]
                {
                    x.Campaign.Identifier, x.Campaign.ProductName, w.Code("campaign", x.Campaign.Status), N(x.InScope), N(x.Verified), N(x.Unresolved),
                    ReportWords.Time(x.Basis.EvaluatedAt),
                })]);
            c.Muted(w.T("Verified means fixed or not affected, backed by evidence that is valid at the evaluation time.",
                "Zweryfikowane znaczy naprawione albo niepodatne, z dowodem ważnym w chwili oceny."));
        }

        foreach (var x in d.Campaigns)
        {
            c.Heading($"{x.Campaign.Identifier} · {x.Campaign.ProductName}");
            c.Muted(string.Join(" · ", x.Campaign.Title, w.T("campaign: ", "kampania: ") + w.Code("campaign", x.Campaign.Status),
                w.T("policy revision ", "wersja polityki ") + N(x.Basis.PolicyRevision), w.T("evaluated at ", "stan na ") + ReportWords.Time(x.Basis.EvaluatedAt)));
            c.Table([w.T("Installation", "Instalacja"), w.T("In scope since", "W zakresie od"), w.T("State", "Stan"), w.T("Reason", "Powód"),
                    w.T("Valid until", "Ważne do"), w.T("Latest evidence", "Ostatni dowód"), w.T("Closure", "Zamknięcie"), w.T("Missing data", "Brakujące dane")],
                [2.2, 1.7, 1.6, 3.2, 1.7, 1.7, 1.8, 2.7],
                [.. x.Results.Select(r => new[]
                {
                    $"{r.ExternalId}\n{w.Code("environment", r.Environment)}", ReportWords.Time(r.InScopeSince), w.Code("state", r.State), w.Code("reason", r.Reason),
                    ReportWords.Time(r.ValidUntil), ReportWords.Time(r.LatestEvidenceAt), w.Code("verdict", r.Verdict),
                    string.Join("\n", r.Gaps.Select(g => w.Gap(g.NodeExternalId, g.Reason))),
                })]);
            if (x.NewInstallations.Count > 0)
            {
                c.Text(w.T("Not yet decided for this campaign: ", "Bez decyzji w tej kampanii: ") + string.Join(", ", x.NewInstallations.Select(n => n.ExternalId)));
            }

            if (x.Excluded.Count > 0)
            {
                c.Text(w.T("Excluded from scope: ", "Wykluczone z zakresu: ") + string.Join("; ", x.Excluded.Select(n => $"{n.ExternalId} ({n.Reason})")));
            }

            foreach (var e in x.Exceptions)
            {
                var status = e.InForce ? w.T("in force until ", "obowiązuje do ") + ReportWords.Time(e.ExpiresAt)
                    : e.RevokedAt is null ? w.T("expired", "wygasł") : w.T("revoked", "cofnięty");
                c.Text($"{w.T("Exception for ", "Wyjątek dla ")}{e.InstallationExternalId}: {e.Reason} ({status})");
            }
        }

        c.Heading(w.T("Installations not evaluated", "Instalacje nieocenione"));
        var untouched = d.Installations.Where(i => i.Campaigns == 0).ToList();
        if (untouched.Count == 0)
        {
            c.Muted(w.None);
        }
        else
        {
            c.Table([w.T("Installation", "Instalacja"), w.T("Product", "Produkt"), w.T("Environment", "Środowisko"), w.T("Status", "Status")], [3, 3, 2, 2],
                [.. untouched.Select(i => new[] { i.ExternalId, i.Product, w.Code("environment", i.Environment), w.Code("unit", i.Status) })]);
        }

        c.Heading(w.T("Evidence", "Dowody"));
        if (d.Evidence.Count == 0)
        {
            c.Muted(w.T("No measurement stands behind these results.", "Za tymi wynikami nie stoi żaden pomiar."));
        }
        else
        {
            c.Table([w.T("Observed", "Zaobserwowano"), w.T("Kind", "Rodzaj"), w.T("Source", "Źródło"), w.T("Server", "Serwer"),
                    w.T("Release claimed", "Zgłoszone wydanie"), w.T("Validation", "Walidacja"), w.T("Content SHA-256", "SHA-256 treści")],
                [2.2, 1.8, 2.2, 1.6, 1.8, 1.4, 4],
                [.. d.Evidence.Select(o => new[]
                {
                    ReportWords.Time(o.ObservedAt), w.Code("kind", o.Kind), $"{o.SourceName}\n{w.Code("source", o.SourceType)}", o.NodeExternalId,
                    o.ClaimedRelease ?? "—", w.Code("validation", o.Validation), o.ContentSha256,
                })]);
        }

        c.Footer(w.Footer);
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string FileSafe(string s) => new([.. s.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' ? ch : '_')]);

    private static string Time(DateTimeOffset? t) =>
        t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? "";
}
