// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Cra;
using Aftory.Domain.Findings;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Cra;

public enum CraOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
}

public sealed record CraResult<T>(CraOutcome Outcome, T? Value, string? Field = null, string? Detail = null);

public sealed record OpenCaseInput(string VulnerabilityId, Guid? ProductId, DateTimeOffset AwareAt, AwarenessSource Source, string? Note);

public sealed record OpenIncidentInput(string Title, IncidentCriterion Criterion, bool? MaliciousSuspected, Guid? ProductId, DateTimeOffset AwareAt,
    AwarenessSource Source, string? Note);

public sealed record StepInput(CraStepType Type, DateTimeOffset OccurredAt, string? Reference, IReadOnlyList<string> MemberStates, Guid? ReleaseId,
    CraClosure? Closure, string? Note);

/// <summary>A case as it is now; <see cref="VulnerabilityId"/> is null for an incident.</summary>
public sealed record CraCaseView(CraCase Case, string? VulnerabilityId, string? ProductName, ExploitSignal? Exploit, CraClock Clock,
    IReadOnlyList<CraStep> Steps);

/// <summary>A vulnerability of this organisation that the loaded KEV catalogue lists and that has no CRA case yet.</summary>
public sealed record CraCandidate(string VulnerabilityId, ExploitSignal Signal);

public sealed record CraCandidates(IReadOnlyList<CraCandidate> Items, ExploitDataImport? Kev, bool Truncated);

/// <summary>
/// CRA reporting clock for actively exploited vulnerabilities (PSCP-085) and severe incidents (PSCP-101, docs/54): a trail
/// of when the manufacturer became aware and what it did when. Aftory computes the deadlines and keeps the trail; it sends nothing to ENISA or a
/// CSIRT and states nothing about compliance.
/// </summary>
public sealed class CraCases(AftoryDbContext db, ExploitDataService exploits, JoinedVulnerabilities joined, AuditLog audit, IClock clock)
{
    public const int MaxCandidates = 200;
    private static readonly TimeSpan Skew = TimeSpan.FromMinutes(5);

    private Guid Tenant => db.CurrentTenantId;

    public async Task<List<CraCaseView>> ListAsync(bool? open, CancellationToken ct)
    {
        var cases = await db.CraCases.AsNoTracking().OrderByDescending(c => c.OpenedAt).ThenByDescending(c => c.Id).Take(500).ToListAsync(ct);
        var views = await ViewsAsync(cases, ct);
        return [.. views.Where(v => open is null || v.Clock.IsOpen == open)
            .OrderBy(v => v.Clock.IsOpen ? 0 : 1).ThenBy(v => v.Clock.NextDueAt ?? DateTimeOffset.MaxValue).ThenByDescending(v => v.Case.OpenedAt)];
    }

    public async Task<CraCaseView?> FindAsync(Guid caseId, CancellationToken ct) =>
        await db.CraCases.AsNoTracking().SingleOrDefaultAsync(c => c.Id == caseId, ct) is { } c ? (await ViewsAsync([c], ct)).Single() : null;

    public async Task<CraResult<CraCaseView>> OpenAsync(OpenCaseInput input, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var vulnerability = await db.Vulnerabilities.AsNoTracking().SingleOrDefaultAsync(v => v.Identifier == input.VulnerabilityId, ct);
        if (vulnerability is null)
        {
            return new(CraOutcome.Invalid, null, "vulnerabilityId", "Not a vulnerability known to this organisation.");
        }

        if (await ProblemAsync(input.ProductId, input.AwareAt, now, ct) is { } problem)
        {
            return problem;
        }

        // One reporting clock per vulnerability, whatever identifier it was opened under (ADR-038).
        var identifiers = (await joined.GroupAsync(vulnerability.Id, ct)).Ids;
        var same = await db.CraCases.AsNoTracking()
            .Where(c => c.VulnerabilityId != null && identifiers.Contains(c.VulnerabilityId.Value) && c.ProductId == input.ProductId).ToListAsync(ct);
        if (same.Count > 0 && (await ViewsAsync(same, ct)).Any(v => v.Clock.IsOpen))
        {
            return new(CraOutcome.Conflict, null, Detail: "An open case for this vulnerability and product already exists.");
        }

        var record = new CraCase
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            VulnerabilityId = vulnerability.Id,
            ProductId = input.ProductId,
            AwareAt = input.AwareAt.ToUniversalTime(),
            AwarenessSource = input.Source,
            AwarenessNote = Clean(input.Note),
            OpenedAt = now,
            OpenedBy = actor,
        };
        db.CraCases.Add(record);
        audit.Add("cra.case_opened", Tenant, objectType: "cra_case", objectId: record.Id.ToString(),
            details: new { vulnerabilityId = vulnerability.Identifier, record.ProductId, record.AwareAt, source = SnakeEnumPublic.ToWire(record.AwarenessSource) });
        await db.SaveChangesAsync(ct);
        return new(CraOutcome.Ok, (await ViewsAsync([record], ct)).Single());
    }

    /// <summary>A person states that a severe incident affects the product's security and since when it is known (CRA art. 14(3)).</summary>
    public async Task<CraResult<CraCaseView>> OpenIncidentAsync(OpenIncidentInput input, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        if (input.Source == AwarenessSource.KevCatalogue)
        {
            return new(CraOutcome.Invalid, null, "awarenessSource", "The KEV catalogue lists vulnerabilities, not incidents.");
        }

        if (await ProblemAsync(input.ProductId, input.AwareAt, now, ct) is { } problem)
        {
            return problem;
        }

        var title = input.Title.Trim();
        var same = (await db.CraCases.AsNoTracking().Where(c => c.Kind == CraCaseKind.SevereIncident && c.ProductId == input.ProductId).ToListAsync(ct))
            .Where(c => string.Equals(c.Title, title, StringComparison.OrdinalIgnoreCase)).ToList();
        if (same.Count > 0 && (await ViewsAsync(same, ct)).Any(v => v.Clock.IsOpen))
        {
            return new(CraOutcome.Conflict, null, Detail: "An open case for an incident with this name and product already exists.");
        }

        var record = new CraCase
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Kind = CraCaseKind.SevereIncident,
            Title = title,
            Criterion = input.Criterion,
            MaliciousSuspected = input.MaliciousSuspected,
            ProductId = input.ProductId,
            AwareAt = input.AwareAt.ToUniversalTime(),
            AwarenessSource = input.Source,
            AwarenessNote = Clean(input.Note),
            OpenedAt = now,
            OpenedBy = actor,
        };
        db.CraCases.Add(record);
        // The name a person typed stays in the case; the audit log carries only the codes.
        audit.Add("cra.case_opened", Tenant, objectType: "cra_case", objectId: record.Id.ToString(),
            details: new
            {
                kind = SnakeEnumPublic.ToWire(record.Kind),
                criterion = SnakeEnumPublic.ToWire(input.Criterion),
                record.ProductId,
                record.AwareAt,
                source = SnakeEnumPublic.ToWire(record.AwarenessSource),
            });
        await db.SaveChangesAsync(ct);
        return new(CraOutcome.Ok, (await ViewsAsync([record], ct)).Single());
    }

    private async Task<CraResult<CraCaseView>?> ProblemAsync(Guid? product, DateTimeOffset awareAt, DateTimeOffset now, CancellationToken ct)
    {
        if (product is { } productId && !await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return new(CraOutcome.Invalid, null, "productId", "Not a product of this organisation.");
        }

        return awareAt > now + Skew
            ? new(CraOutcome.Invalid, null, "awareAt", "When the manufacturer became aware: a time that has passed.")
            : null;
    }

    public async Task<CraResult<CraCaseView>> RecordAsync(Guid caseId, StepInput input, Guid? actor, CancellationToken ct)
    {
        if (await FindAsync(caseId, ct) is not { } view)
        {
            return new(CraOutcome.NotFound, null);
        }

        var now = clock.UtcNow;
        if (!view.Clock.IsOpen)
        {
            return new(CraOutcome.Conflict, null, Detail: "The case is closed; its trail is final.");
        }

        if (input.OccurredAt > now + Skew)
        {
            return new(CraOutcome.Invalid, null, "occurredAt", "Record what already happened, not a plan.");
        }

        var note = Clean(input.Note);
        var incident = view.Case.Kind == CraCaseKind.SevereIncident;
        var problem = input.Type switch
        {
            CraStepType.FinalReportSent when incident && view.Clock.Notification.DoneAt is null =>
                ("type", "Record the incident notification first: the final report follows it."),
            CraStepType.FinalReportSent when !incident && view.Clock.CorrectiveAt is null =>
                ("type", "Record the corrective or mitigating measure first: the final report follows it."),
            CraStepType.AwarenessCorrected or CraStepType.Note when note is null => ("note", "Say why, 1–2000 characters."),
            CraStepType.Closed when input.Closure is null || input.Closure == (incident ? CraClosure.NotActivelyExploited : CraClosure.NotSevere) =>
                ("closure", $"One of completed, {(incident ? "not_severe" : "not_actively_exploited")}."),
            CraStepType.Closed when input.Closure == CraClosure.Completed && view.Clock.FinalReport.DoneAt is null =>
                ("closure", $"A case is completed once the final report is submitted; otherwise close it as {(incident ? "not_severe" : "not_actively_exploited")}."),
            CraStepType.Closed when input.Closure == CraClosure.NotActivelyExploited && note is null =>
                ("note", "Say what showed that it was not actively exploited."),
            CraStepType.Closed when input.Closure == CraClosure.NotSevere && note is null =>
                ("note", "Say what showed that the incident was not severe."),
            not CraStepType.Closed when input.Closure is not null => ("closure", "Only for closing the case."),
            not CraStepType.EarlyWarningSent when input.MemberStates.Count > 0 => ("memberStates", "Only for the early warning."),
            not CraStepType.CorrectiveMeasureAvailable when input.ReleaseId is not null => ("releaseId", "Only for the corrective measure."),
            _ => default((string, string)?),
        };
        if (problem is { } p)
        {
            return new(CraOutcome.Invalid, null, p.Item1, p.Item2);
        }

        var states = input.MemberStates.Select(s => s.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (states.FirstOrDefault(s => !CraDeadlines.MemberStates.Contains(s)) is { } unknown)
        {
            return new(CraOutcome.Invalid, null, "memberStates", $"Not an EU Member State code: {unknown}.");
        }

        if (input.ReleaseId is { } releaseId && !await db.Releases.AnyAsync(r => r.Id == releaseId && (view.Case.ProductId == null || r.ProductId == view.Case.ProductId), ct))
        {
            return new(CraOutcome.Invalid, null, "releaseId", "Not a release of this organisation's product in the case.");
        }

        var step = new CraStep
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CaseId = caseId,
            Type = input.Type,
            OccurredAt = input.OccurredAt.ToUniversalTime(),
            Reference = Clean(input.Reference),
            MemberStates = states,
            ReleaseId = input.ReleaseId,
            Closure = input.Closure,
            Note = note,
            RecordedAt = now,
            RecordedBy = actor,
        };
        db.CraSteps.Add(step);
        audit.Add("cra.step_recorded", Tenant, objectType: "cra_case", objectId: caseId.ToString(),
            details: new { stepId = step.Id, type = SnakeEnumPublic.ToWire(step.Type), step.OccurredAt });
        await db.SaveChangesAsync(ct);
        return new(CraOutcome.Ok, await FindAsync(caseId, ct));
    }

    /// <summary>
    /// KEV-listed vulnerabilities without a case, as a prompt only: a KEV entry is a public sign of exploitation, not the
    /// manufacturer's awareness, which a person states when opening a case.
    /// </summary>
    public async Task<CraCandidates> CandidatesAsync(CancellationToken ct)
    {
        var (kev, _) = await exploits.SourcesAsync(ct);
        if (kev is null)
        {
            return new([], null, false);
        }

        var tenant = Tenant;
        var ids = await db.Database.SqlQuery<Guid>($"""
            SELECT v.id AS "Value" FROM aftory.vulnerabilities v
             WHERE v.tenant_id = {tenant}
               AND NOT EXISTS (SELECT 1 FROM aftory.cra_cases c WHERE c.tenant_id = v.tenant_id AND c.vulnerability_id = v.id)
               AND NOT EXISTS (SELECT 1 FROM aftory.vulnerability_identities i WHERE i.tenant_id = v.tenant_id AND i.vulnerability_id = v.id AND i.revoked_at IS NULL)
               AND NOT EXISTS (SELECT 1 FROM aftory.vulnerability_identities i
                                 JOIN aftory.cra_cases c ON c.tenant_id = i.tenant_id AND c.vulnerability_id = i.vulnerability_id
                                WHERE i.tenant_id = v.tenant_id AND i.primary_id = v.id AND i.revoked_at IS NULL)
               AND (EXISTS (SELECT 1 FROM aftory.kev_entries x WHERE x.tenant_id = v.tenant_id AND x.cve = v.identifier)
                 OR EXISTS (SELECT 1 FROM aftory.findings f CROSS JOIN LATERAL unnest(f.aliases) AS a(alias)
                             JOIN aftory.kev_entries x ON x.tenant_id = f.tenant_id AND x.cve = a.alias
                            WHERE f.tenant_id = v.tenant_id AND f.vulnerability_id = v.id))
             ORDER BY v.identifier
             LIMIT {MaxCandidates + 1}
            """).ToListAsync(ct);
        var signals = await exploits.SignalsAsync(ids, ct);
        var names = await db.Vulnerabilities.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        var items = ids.Take(MaxCandidates).Where(id => signals.TryGetValue(id, out var s) && s.Kev is not null)
            .Select(id => new CraCandidate(names[id], signals[id]))
            .OrderByDescending(c => c.Signal.Kev!.DateAdded).ThenBy(c => c.VulnerabilityId, StringComparer.Ordinal).ToList();
        return new(items, kev, ids.Count > MaxCandidates);
    }

    private async Task<List<CraCaseView>> ViewsAsync(List<CraCase> cases, CancellationToken ct)
    {
        if (cases.Count == 0)
        {
            return [];
        }

        var ids = cases.Select(c => c.Id).ToList();
        var steps = (await db.CraSteps.AsNoTracking().Where(s => ids.Contains(s.CaseId)).ToListAsync(ct)).ToLookup(s => s.CaseId);
        var vulnerabilityIds = cases.Select(c => c.VulnerabilityId).OfType<Guid>().Distinct().ToList();
        var vulnerabilities = await db.Vulnerabilities.AsNoTracking().Where(v => vulnerabilityIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        var productIds = cases.Where(c => c.ProductId != null).Select(c => c.ProductId!.Value).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var signals = await exploits.SignalsAsync(vulnerabilityIds, ct);
        var now = clock.UtcNow;
        return [.. cases.Select(c =>
        {
            var trail = steps[c.Id].OrderBy(s => s.OccurredAt).ThenBy(s => s.RecordedAt).ThenBy(s => s.Id).ToList();
            return new CraCaseView(c, c.VulnerabilityId is { } v ? vulnerabilities[v] : null, c.ProductId is { } p ? products.GetValueOrDefault(p) : null,
                c.VulnerabilityId is { } s ? signals.GetValueOrDefault(s) : null, CraDeadlines.Compute(c, trail, now), trail);
        })];
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
