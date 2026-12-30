// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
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
    IReadOnlyList<ReportTask> Tasks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReportVoices? Voices = null);

/// <summary>For a known issue: where a release without the fault runs, and, apart from it, what the customers said (FR-112).</summary>
public sealed record ReportVoices(int Installations, int WithoutFault, int Confirmed, int StillOccurs);

public sealed record ReportCampaign(Guid Id, string Title, string Status, string ProductExternalId, string ProductName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VulnerabilityId,
    string OwnerRef, DateTimeOffset? DueAt, string? TargetRelease, DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReportIssue? KnownIssue = null)
{
    /// <summary>What the report is about, whichever of the two it is. A report about a vulnerability reads as it always did.</summary>
    [JsonIgnore]
    public string Identifier => VulnerabilityId ?? KnownIssue!.ExternalId;
}

/// <summary>The known issue a report is about, in the words it had when the report was made.</summary>
public sealed record ReportIssue(Guid Id, string ExternalId, string Title);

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
public sealed class CampaignReports(AftoryDbContext db, CampaignClosure closure, KnownIssueStatements statements, Notifications.WebhookNotifier notifier,
    AuditLog audit, IClock clock)
{
    public const int SchemaVersion = 1;

    public const string Statement =
        "This report states what the evidence showed at the evaluation time for one vulnerability and the listed installations " +
        "only. It is not a statement that any installation is secure in general. Results that are unknown, out of date, " +
        "conflicting, awaiting a measurement or without a confirmed server list are reported as such and are not counted as fixed.";

    /// <summary>The same for a campaign about a known issue: what is proved is which release runs, not that the customer has no trouble.</summary>
    public const string IssueStatement =
        "This report states what the evidence showed at the evaluation time for one known issue and the listed installations only. " +
        "\"Fixed\" means that a release with the fix runs there. It does not mean that the customer confirmed the solution. Results " +
        "that are unknown, out of date, conflicting, awaiting a measurement or without a confirmed server list are reported as such " +
        "and are not counted as fixed.";

    public const string IssueStatementPl =
        "Ten raport mówi, co dowody pokazywały w chwili oceny dla jednego znanego problemu i tylko dla wymienionych instalacji. " +
        "„Działa wydanie z poprawką” mówi o wydaniu, a nie o tym, że klient potwierdził rozwiązanie. Wyniki nieznane, nieaktualne, " +
        "sprzeczne, czekające na pomiar albo bez potwierdzonej listy serwerów są pokazane jako takie i nie liczą się jako naprawione.";

    /// <summary>The Polish wording of <see cref="Statement"/> for a printed report; the stored document keeps the English one.</summary>
    public const string StatementPl =
        "Ten raport mówi, co dowody pokazywały w chwili oceny dla jednej podatności i tylko dla wymienionych instalacji. Nie jest " +
        "stwierdzeniem, że jakakolwiek instalacja jest ogólnie bezpieczna. Wyniki nieznane, nieaktualne, sprzeczne, " +
        "czekające na pomiar i bez potwierdzonej listy serwerów są pokazane jako takie i nie są liczone jako naprawione.";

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
                VulnerabilityId = view.Campaign.VulnerabilityId,
                KnownIssueId = view.Campaign.KnownIssueId,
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
    public async Task<ReportFile?> ExportAsync(CampaignReport report, ReportFormat format, string language, CancellationToken ct)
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
        var name = $"aftory-report-{FileSafe(document.Campaign.Identifier)}-{report.CreatedAt.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}-{report.ContentSha256[..8]}";
        var file = format switch
        {
            ReportFormat.Json => new ReportFile(Encoding.UTF8.GetBytes(report.Content), "application/json; charset=utf-8", name + ".json"),
            ReportFormat.Csv => new ReportFile(Encoding.UTF8.GetBytes(Csv(document, report.ContentSha256)), "text/csv; charset=utf-8", name + ".csv"),
            _ => new ReportFile(Encoding.UTF8.GetBytes(Html(document, report.ContentSha256, language)), "text/html; charset=utf-8", $"{name}-{language}.html"),
        };
        audit.Add("campaign.report_exported", Tenant, objectType: "campaign_report", objectId: report.Id.ToString(),
            details: new { format = SnakeEnumPublic.ToWire(format), language = format == ReportFormat.Html ? language : null, sha256 = report.ContentSha256, report.CampaignId });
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
        ReportVoices? voices = null;
        if (c.KnownIssueId is { } issueId)
        {
            var said = await statements.CountsAsync(issueId, [.. installations.Select(i => i.InstallationId)], ct);
            voices = new(installations.Count, installations.Count - unresolved, said.Confirmed, said.StillOccurs);
        }

        return new ReportDocument(
            SchemaVersion, id, now, actor,
            new ReportCampaign(c.Id, c.Title, SnakeEnumPublic.ToWire(c.Status), product, view.ProductName,
                view.Subject.VulnerabilityId, c.OwnerRef,
                c.DueAt, view.TargetRelease is { } t ? $"{t.ExternalId} ({t.VersionLabel})" : null, c.CreatedAt,
                view.Subject.Kind == SubjectKind.KnownIssue ? new(view.Subject.Id, view.Subject.Identifier, view.Subject.Title!) : null),
            new ReportBasis(check.EvaluatedAt, check.PolicyRevision, c.ScopeRevision, NodeEngine.Algorithm),
            view.Subject.Kind == SubjectKind.KnownIssue ? IssueStatement : Statement,
            ImpactView.Totals(view.Exposure),
            new ReportUncertainty(unresolved, installations.Sum(i => i.Gaps.Count), fresh.Count, gapReasons),
            new ReportClosure(check.Result is { } r ? SnakeEnumPublic.ToWire(r) : null, check.Units.Count(u => u.Verdict == ClosureVerdicts.Verified),
                check.Units.Count(u => u.Verdict == ClosureVerdicts.Exception), check.Units.Count(u => u.Verdict == ClosureVerdicts.Blocking)),
            installations, excluded, fresh, evidenceList,
            [.. exceptions.Select(e => new ReportWaiver(e.Id, NameOf(e.InstallationId), e.Reason, e.GrantedAt, e.ExpiresAt, e.RevokedAt, e.InForceAt(now)))],
            [.. communications.Select(m => new ReportCommunication(NameOf(m.InstallationId), SnakeEnumPublic.ToWire(m.Channel), m.OccurredAt, m.Outcome))],
            tasks, voices);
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
                d.ReportId.ToString(), sha256, d.Campaign.Identifier, d.Campaign.ProductExternalId, d.Campaign.Status, i.ExternalId, i.CustomerName,
                i.Environment, i.State, i.Reason, Time(i.ValidUntil), i.Verdict, i.ExceptionId?.ToString() ?? "", i.Topology,
                string.Join(' ', i.Nodes.Select(n => $"{n.ExternalId}:{n.State}")), string.Join(' ', i.Gaps.Select(g => g.Reason)),
                string.Join(' ', i.EvidenceIds), d.Basis.PolicyRevision.ToString(CultureInfo.InvariantCulture),
                d.Basis.ScopeRevision.ToString(CultureInfo.InvariantCulture), Time(d.Basis.EvaluatedAt),
            ];
            csv.Append(string.Join(',', cells.Select(ImpactView.Cell))).Append("\r\n");
        }

        return csv.ToString();
    }

    /// <summary>A printable page (T-SEC-05) in the reader's language. Served with a sandboxing content security policy as well.</summary>
    public static string Html(ReportDocument d, string sha256, string language = ReportWords.DefaultLanguage)
    {
        var w = new ReportWords(language);
        var c = new ReportPage(w, $"{w.T("Aftory report", "Raport Aftory")} {d.Campaign.Identifier} · {d.Campaign.ProductName}");
        c.Title(d.Campaign.Title);
        c.Muted($"{d.Campaign.Identifier} · {d.Campaign.ProductName} ({d.Campaign.ProductExternalId})");
        // The states of a known issue are about the release that runs, so they have their own words.
        var issue = d.Campaign.KnownIssue;
        string State(string code) => issue is not null && w.Code("issue_state", code) is { } own && own != code ? own : w.Code("state", code);
        string Reason(string code) => issue is not null && w.Code("issue_reason", code) is { } own && own != code ? own : w.Code("reason", code);
        if (issue is not null)
        {
            c.Muted(w.T("Known issue: ", "Znany problem: ") + issue.Title);
        }

        c.Statement(w.T(d.Statement, issue is null ? StatementPl : IssueStatementPl));
        c.Facts(
        [
            (w.T("Campaign status", "Status kampanii"), w.Code("campaign", d.Campaign.Status)),
            (w.T("Evidence evaluated at", "Stan dowodów na"), ReportWords.Time(d.Basis.EvaluatedAt)),
            (w.T("Report generated at", "Raport wygenerowano"), ReportWords.Time(d.GeneratedAt)),
            (w.T("Policy revision", "Wersja polityki"), N(d.Basis.PolicyRevision)),
            (w.T("Scope revision", "Wersja zakresu"), N(d.Basis.ScopeRevision)),
            (w.T("Algorithm", "Algorytm"), d.Basis.Algorithm),
            (w.T("Lead", "Prowadzący"), d.Campaign.OwnerRef),
            (w.T("Target release", "Docelowe wydanie"), d.Campaign.TargetRelease ?? "—"),
            (w.T("Can be closed now", "Można teraz zamknąć"), d.Closure.Result is { } r ? w.T("yes: ", "tak: ") + w.Code("campaign", r) : w.T("no", "nie")),
            (w.T("Report id", "Identyfikator raportu"), d.ReportId.ToString()),
            (w.T("SHA-256 of the JSON report", "SHA-256 raportu JSON"), sha256),
        ]);

        c.Heading(w.T("Totals", "Liczby"));
        c.Table([.. d.Totals.Keys.Select(k => State(k))], [], [[.. d.Totals.Values.Select(N)]]);

        if (d.Voices is { } v)
        {
            c.Text(w.T($"A release without the fault runs: {N(v.WithoutFault)} of {N(v.Installations)}. The customer confirmed the solution: {N(v.Confirmed)} of {N(v.Installations)}.",
                $"Działa wydanie bez błędu: {N(v.WithoutFault)} z {N(v.Installations)}. Klient potwierdził rozwiązanie: {N(v.Confirmed)} z {N(v.Installations)}.")
                + (v.StillOccurs == 0 ? "" : w.T($" The customer says it still occurs: {N(v.StillOccurs)}.", $" Klient mówi, że problem nadal występuje: {N(v.StillOccurs)}.")));
        }

        c.Heading(w.T("Uncertainty", "Czego nie wiadomo"));
        c.Text((issue is null
                ? w.T($"Installations without a fixed or not-affected result: {N(d.Uncertainty.Unresolved)}. ",
                    $"Instalacje bez wyniku „naprawiona” albo „niepodatna”: {N(d.Uncertainty.Unresolved)}. ")
                : w.T($"Installations where a release without the fault is not confirmed: {N(d.Uncertainty.Unresolved)}. ",
                    $"Instalacje bez potwierdzonego wydania bez błędu: {N(d.Uncertainty.Unresolved)}. ")) +
            w.T($"Missing data: {N(d.Uncertainty.Gaps)}. " +
                $"New installations not yet decided for this campaign: {N(d.Uncertainty.NewInstallations)}.",
            $"Brakujące dane: {N(d.Uncertainty.Gaps)}. " +
                $"Nowe instalacje bez decyzji w tej kampanii: {N(d.Uncertainty.NewInstallations)}."));
        if (d.Uncertainty.GapReasons.Count > 0)
        {
            c.Table([w.T("Missing data", "Brakujące dane"), w.T("Count", "Liczba")], [], [.. d.Uncertainty.GapReasons.Select(g => new[] { w.Code("gap", g.Key), N(g.Value) })]);
        }

        c.Heading(w.T("Installations in scope", "Instalacje w zakresie"));
        c.Table([w.T("Installation", "Instalacja"), w.T("Customer", "Klient"), w.T("State", "Stan"), w.T("Reason", "Powód"), w.T("Valid until", "Ważne do"),
                w.T("Closure", "Zamknięcie"), w.T("Servers", "Serwery"), w.T("Missing data", "Brakujące dane")], [],
            [.. d.Installations.Select(i => new[]
            {
                $"{i.ExternalId}\n{w.Code("environment", i.Environment)}", i.CustomerName, State(i.State), Reason(i.Reason),
                ReportWords.Time(i.ValidUntil), w.Code("verdict", i.Verdict),
                string.Join("\n", i.Nodes.Select(n => $"{n.ExternalId}: {State(n.State)}{(n.Release is null ? "" : " · " + n.Release)}")),
                string.Join("\n", i.Gaps.Select(g => w.Gap(g.NodeExternalId, g.Reason))),
            })]);
        Entries(c, w, w.T("New installations not yet decided", "Nowe instalacje bez decyzji"), d.NewInstallations);
        Entries(c, w, w.T("Excluded from scope", "Wykluczone z zakresu"), d.Excluded);

        c.Heading(w.T("Evidence", "Dowody"));
        if (d.Evidence.Count == 0)
        {
            c.Muted(w.T("No measurement stands behind these results.", "Za tymi wynikami nie stoi żaden pomiar."));
        }
        else
        {
            c.Table([w.T("Observed", "Zaobserwowano"), w.T("Kind", "Rodzaj"), w.T("Source", "Źródło"), w.T("Server", "Serwer"),
                    w.T("Release claimed", "Zgłoszone wydanie"), w.T("Validation", "Walidacja"), w.T("Id", "Identyfikator")], [],
                [.. d.Evidence.Select(o => new[]
                {
                    ReportWords.Time(o.ObservedAt), w.Code("kind", o.Kind), $"{o.SourceName}\n{w.Code("source", o.SourceType)}", o.NodeExternalId,
                    o.ClaimedRelease ?? "—", w.Code("validation", o.Validation), o.Id.ToString(),
                })]);
        }

        c.Heading(w.T("Exceptions", "Wyjątki"));
        if (d.Exceptions.Count == 0)
        {
            c.Muted(w.None);
        }
        else
        {
            c.Table([w.T("Installation", "Instalacja"), w.T("Reason", "Powód"), w.T("Granted", "Przyznany"), w.T("Expires", "Wygasa"), w.T("Status", "Status")], [],
                [.. d.Exceptions.Select(x => new[]
                {
                    x.InstallationExternalId, x.Reason, ReportWords.Time(x.GrantedAt), ReportWords.Time(x.ExpiresAt),
                    x.InForce ? w.T("in force", "obowiązuje")
                        : x.RevokedAt is null ? w.T("expired", "wygasł") : w.T("revoked ", "cofnięty ") + ReportWords.Time(x.RevokedAt),
                })]);
        }

        c.Heading(w.T("Communication", "Komunikacja"));
        c.Muted(w.T("A record of contact. It does not confirm any update; only evidence does.",
            "Zapis kontaktu. Nie potwierdza żadnej aktualizacji; potwierdza ją tylko dowód."));
        if (d.Communications.Count > 0)
        {
            c.Table([w.T("When", "Kiedy"), w.T("Installation", "Instalacja"), w.T("Channel", "Kanał"), w.T("Outcome", "Wynik")], [],
                [.. d.Communications.Select(m => new[]
                {
                    ReportWords.Time(m.OccurredAt), m.InstallationExternalId, w.Code("channel", m.Channel), m.Outcome,
                })]);
        }

        if (d.Tasks.Count > 0)
        {
            c.Heading(w.T("Tasks", "Zadania"));
            c.Table([w.T("Task", "Zadanie"), w.T("Type", "Rodzaj"), w.T("Status", "Status"), w.T("Installation", "Instalacja"), w.T("Due", "Termin")], [],
                [.. d.Tasks.Select(t => new[]
                {
                    t.Title, w.Code("task", t.Type), w.Code("task_status", t.Status), t.InstallationExternalId ?? "—", ReportWords.Time(t.DueAt),
                })]);
        }

        c.Footer(w.Footer);
        return c.ToHtml();
    }

    private static void Entries(ReportPage c, ReportWords w, string title, IReadOnlyList<ReportScopeEntry> entries)
    {
        c.Heading(title);
        if (entries.Count == 0)
        {
            c.Muted(w.None);
            return;
        }

        c.Table([w.T("Installation", "Instalacja"), w.T("Customer", "Klient"), w.T("Reason", "Powód")], [],
            [.. entries.Select(e => new[] { e.ExternalId, e.CustomerName, e.Reason ?? "—" })]);
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string FileSafe(string s) => new([.. s.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' ? ch : '_')]);

    private static string Time(DateTimeOffset? t) =>
        t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? "";
}
