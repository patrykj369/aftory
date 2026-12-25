// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Cra;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Cra;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Products;
using Aftory.Infrastructure.Questions;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Reporting;

public static class CraDraftStages
{
    public const string EarlyWarning = "early_warning";
    public const string Notification = "notification";
    public const string FinalReport = "final_report";

    public static readonly string[] All = [EarlyWarning, Notification, FinalReport];
}

public static class CraFieldStates
{
    /// <summary>Aftory has it: the values and the record they come from.</summary>
    public const string Recorded = "recorded";

    /// <summary>Aftory has a place for it, and it is empty.</summary>
    public const string Missing = "missing";

    /// <summary>Aftory does not keep it; a person writes it.</summary>
    public const string ByPerson = "by_person";
}

/// <summary>
/// One field of the reporting platform and what Aftory's records hold for it. <c>ToCheck</c> names releases that may belong
/// there but have no approved decision yet, so a list is not taken for a complete one, or for the corrective measure the
/// release no approved decision calls fixed (PSCP-122).
/// </summary>
public sealed record CraDraftField(string Key, string State, IReadOnlyList<string> Values, DataRecord? Record = null, IReadOnlyList<string>? ToCheck = null);

/// <summary>Another identifier a source links with the case's vulnerability (PSCP-120), with the assessed releases of the case's scope.</summary>
public sealed record CraDraftLink(string VulnerabilityId, int AssessedReleases);

/// <summary>
/// The material for one report of a CRA case (PSCP-098, FR-099, docs/76 §5): the platform's fields for that stage with what
/// Aftory knows and what is missing. It does not say whether a report is due, sends nothing and declares no compliance.
/// </summary>
public sealed record CraDraft(Guid CaseId, string Stage, string? VulnerabilityId, IReadOnlyList<CraDraftField> Fields, string Guide, DateTimeOffset AsOf,
    string Kind = CraDraftKinds.Vulnerability, IReadOnlyList<CraDraftLink>? Linked = null);

public static class CraDraftKinds
{
    public const string Vulnerability = "vulnerability";
    public const string SevereIncident = "severe_incident";
}

/// <summary>
/// Reads the fields under the caller's tenant scope. For a vulnerability the list follows the field guide ENISA published
/// for its Single Reporting Platform (version 1.1, 2026-09-05), for a severe incident the points of CRA art. 14(4)
/// (PSCP-101); a person checks it against the platform itself.
/// </summary>
public sealed class CraDrafts(AftoryDbContext db, CraCases cases, VulnerabilityLinks links, JoinedVulnerabilities joined)
{
    public const string Guide = "ENISA Single Reporting Platform field guide 1.1 (2026-09-05)";
    public const string IncidentGuide = "Regulation (EU) 2024/2847 (CRA), art. 14(4)";
    public const int MaxVersions = 20;

    public async Task<CraDraft?> ReadAsync(Guid caseId, string stage, CancellationToken ct)
    {
        if (await cases.FindAsync(caseId, ct) is not { } view)
        {
            return null;
        }

        var warned = view.Steps.Where(s => s.Type == CraStepType.EarlyWarningSent).OrderBy(s => s.RecordedAt).LastOrDefault();
        var corrective = view.Steps.Where(s => s.Type == CraStepType.CorrectiveMeasureAvailable).OrderBy(s => s.OccurredAt).FirstOrDefault();
        var release = corrective?.ReleaseId is { } rid
            ? await db.Releases.AsNoTracking().Where(r => r.Id == rid).Select(r => new FixedRelease(r.Id, r.ExternalId, r.VersionLabel)).SingleOrDefaultAsync(ct)
            : null;
        var product = view.Case.ProductId is { } pid && view.ProductName is { } name ? new DataRecord("product", pid.ToString(), name) : null;
        var measure = Field("corrective_measure", release is null ? null : new DataRecord("release", release.Id.ToString(), release.ExternalId),
            corrective is null ? null : Time(corrective.OccurredAt), release is null ? null : (await ReleaseLabels.ReadAsync(db, [release.Id], ct))[release.Id]);
        var newest = view.Steps.Select(s => s.RecordedAt).Append(view.Case.OpenedAt).Max();
        if (view.VulnerabilityId is not { } id)
        {
            return new(caseId, stage, null, Incident(view, stage, product, warned, measure), IncidentGuide, newest, CraDraftKinds.SevereIncident);
        }

        var scope = await db.Releases.AsNoTracking().Where(r => view.Case.ProductId == null || r.ProductId == view.Case.ProductId)
            .OrderBy(r => r.VersionLabel).ThenBy(r => r.ExternalId).Select(r => r.Id).ToListAsync(ct);
        var linked = await links.ForAsync(id, scope, ct);
        var identities = linked.Select(l => l.Id).Append(view.Case.VulnerabilityId!.Value).ToArray();
        var decided = await db.Assessments.AsNoTracking()
            .Where(a => identities.Contains(a.VulnerabilityId) && a.Status == AssessmentStatus.Approved && a.Outcome != AssessmentOutcome.Unknown)
            .Select(a => new { a.ReleaseId, a.Outcome }).ToListAsync(ct);
        var own = (await joined.AssessmentsAsync(view.Case.VulnerabilityId.Value, scope, ct)).Where(a => a.Value.Decided)
            .ToDictionary(a => a.Key, a => a.Value.Outcome!.Value);
        var affected = scope.Where(r => own.GetValueOrDefault(r) == AssessmentOutcome.Affected).ToList();
        // Reported here or under a linked identifier, or decided as affected under one, but not decided for this one.
        var suspected = (await db.Findings.AsNoTracking().Where(f => identities.Contains(f.VulnerabilityId)).Select(f => f.ReleaseId).Distinct().ToListAsync(ct))
            .Concat(decided.Where(a => a.Outcome == AssessmentOutcome.Affected).Select(a => a.ReleaseId)).ToHashSet();
        var toCheck = scope.Where(r => suspected.Contains(r) && !own.ContainsKey(r)).ToList();
        var labels = await ReleaseLabels.ReadAsync(db, [.. affected.Concat(toCheck)], ct);
        var advisory = await db.Advisories.AsNoTracking().Where(a => (a.Identifier == id || a.Aliases.Contains(id)) && a.WithdrawnAt == null)
            .OrderByDescending(a => a.CvssScore != null).ThenBy(a => a.Identifier).FirstOrDefaultAsync(ct);
        var source = advisory is null ? null : new DataRecord("advisory", advisory.Identifier, advisory.Identifier);
        var fields = new List<CraDraftField>
        {
            Field("vulnerability", new DataRecord("vulnerability", id, id), id),
            Field("product", product, view.ProductName),
            Field("versions", null, [.. affected.Select(r => labels[r]).Distinct(StringComparer.Ordinal).Take(MaxVersions)]) with
            {
                ToCheck = [.. toCheck.Select(r => labels[r]).Distinct(StringComparer.Ordinal).Take(MaxVersions)],
            },
            Field("member_states", null, warned?.MemberStates ?? []),
            Field("aware_at", null, Time(view.Clock.AwareAt)),
        };
        // Not being in the catalogue is no gap in the record, so the field shows only when it is there.
        if (view.Exploit?.Kev is { } kev)
        {
            fields.Add(Field("known_exploited", null, kev.DateAdded.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }

        if (stage is CraDraftStages.Notification or CraDraftStages.FinalReport)
        {
            fields.Add(Field("description", source, advisory?.Summary));
            fields.Add(Field("severity", source, advisory is null ? null : SnakeEnumPublic.ToWire(advisory.Severity),
                advisory?.CvssScore is { } score ? $"CVSS {score.ToString("0.0", CultureInfo.InvariantCulture)}" : null));
            // A measure can be a release nobody approved as fixed, or a mitigation in an affected one; the reader is told.
            fields.Add(release is null || own.GetValueOrDefault(release.Id) == AssessmentOutcome.Fixed ? measure : measure with { ToCheck = [measure.Values[^1]] });
            fields.Add(Person("user_measures"));
            fields.Add(Person("sensitivity"));
        }

        if (stage == CraDraftStages.FinalReport)
        {
            fields.Add(Field("users_informed", null, view.Clock.UsersInformedAt is { } informed ? Time(informed) : null));
            fields.Add(Person("impact"));
            fields.Add(Person("actor"));
        }

        return new(caseId, stage, id, fields, Guide, advisory is not null && advisory.UpdatedAt > newest ? advisory.UpdatedAt : newest,
            Linked: [.. linked.Select(l => new CraDraftLink(l.Identifier, l.AssessedReleases))]);
    }

    /// <summary>What art. 14(4) asks of an incident at each stage. Aftory has the case's facts; what happened and why a person writes.</summary>
    private static List<CraDraftField> Incident(CraCaseView view, string stage, DataRecord? product, CraStep? warned, CraDraftField measure)
    {
        var fields = new List<CraDraftField>
        {
            Field("incident", null, view.Case.Title),
            Field("product", product, view.ProductName),
            // Not known at opening is an answer a person still has to give; the case itself cannot change.
            view.Case.MaliciousSuspected is { } suspected ? Field("malicious_suspected", null, suspected ? "suspected" : "not_suspected") : Person("malicious_suspected"),
            Field("member_states", null, warned?.MemberStates ?? []),
            Field("aware_at", null, Time(view.Clock.AwareAt)),
        };
        if (stage == CraDraftStages.EarlyWarning)
        {
            return fields;
        }

        fields.Add(Field("incident_criterion", null, view.Case.Criterion is { } criterion ? SnakeEnumPublic.ToWire(criterion) : null));
        if (stage == CraDraftStages.Notification)
        {
            fields.AddRange([Person("incident_nature"), Person("initial_assessment"), measure, Person("user_measures"), Person("sensitivity")]);
            return fields;
        }

        fields.AddRange([Person("incident_description"), Person("impact"), Person("root_cause"), measure, Person("ongoing_mitigation"),
            Field("users_informed", null, view.Clock.UsersInformedAt is { } informed ? Time(informed) : null)]);
        return fields;
    }

    private static CraDraftField Field(string key, DataRecord? record, params string?[] values)
    {
        var own = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToList();
        return new(key, own.Count > 0 ? CraFieldStates.Recorded : CraFieldStates.Missing, own, own.Count > 0 ? record : null);
    }

    private static CraDraftField Person(string key) => new(key, CraFieldStates.ByPerson, []);

    private sealed record FixedRelease(Guid Id, string ExternalId, string VersionLabel);

    private static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
