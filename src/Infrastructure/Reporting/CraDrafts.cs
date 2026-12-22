// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Cra;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Cra;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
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

/// <summary>One field of the reporting platform and what Aftory's records hold for it.</summary>
public sealed record CraDraftField(string Key, string State, IReadOnlyList<string> Values, DataRecord? Record = null);

/// <summary>
/// The material for one report of a CRA case (PSCP-098, FR-099, docs/76 §5): the platform's fields for that stage with what
/// Aftory knows and what is missing. It does not say whether a report is due, sends nothing and declares no compliance.
/// </summary>
public sealed record CraDraft(Guid CaseId, string Stage, string VulnerabilityId, IReadOnlyList<CraDraftField> Fields, string Guide, DateTimeOffset AsOf);

/// <summary>
/// Reads the fields under the caller's tenant scope. The list follows the field guide ENISA published for its Single
/// Reporting Platform (version 1.1, 2026-09-05); a person checks it against the platform itself.
/// </summary>
public sealed class CraDrafts(AftoryDbContext db, CraCases cases)
{
    public const string Guide = "ENISA Single Reporting Platform field guide 1.1 (2026-09-05)";
    public const int MaxVersions = 20;

    public async Task<CraDraft?> ReadAsync(Guid caseId, string stage, CancellationToken ct)
    {
        if (await cases.FindAsync(caseId, ct) is not { } view)
        {
            return null;
        }

        var id = view.VulnerabilityId;
        var affected = await db.Assessments.AsNoTracking()
            .Where(a => a.VulnerabilityId == view.Case.VulnerabilityId && a.Status == AssessmentStatus.Approved && a.Outcome == AssessmentOutcome.Affected)
            .Join(db.Releases, a => a.ReleaseId, r => r.Id, (a, r) => new { r.ProductId, r.VersionLabel })
            .Where(r => view.Case.ProductId == null || r.ProductId == view.Case.ProductId).OrderBy(r => r.VersionLabel).ToListAsync(ct);
        var advisory = await db.Advisories.AsNoTracking().Where(a => (a.Identifier == id || a.Aliases.Contains(id)) && a.WithdrawnAt == null)
            .OrderByDescending(a => a.CvssScore != null).ThenBy(a => a.Identifier).FirstOrDefaultAsync(ct);
        var warned = view.Steps.Where(s => s.Type == CraStepType.EarlyWarningSent).OrderBy(s => s.RecordedAt).LastOrDefault();
        var corrective = view.Steps.Where(s => s.Type == CraStepType.CorrectiveMeasureAvailable).OrderBy(s => s.OccurredAt).FirstOrDefault();
        var release = corrective?.ReleaseId is { } rid
            ? await db.Releases.AsNoTracking().Where(r => r.Id == rid).Select(r => new { r.Id, r.ExternalId, r.VersionLabel }).SingleOrDefaultAsync(ct)
            : null;
        var source = advisory is null ? null : new DataRecord("advisory", advisory.Identifier, advisory.Identifier);

        static CraDraftField Field(string key, DataRecord? record, params string?[] values)
        {
            var own = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!).ToList();
            return new(key, own.Count > 0 ? CraFieldStates.Recorded : CraFieldStates.Missing, own, own.Count > 0 ? record : null);
        }

        static CraDraftField Person(string key) => new(key, CraFieldStates.ByPerson, []);
        var product = view.Case.ProductId is { } pid && view.ProductName is { } name ? new DataRecord("product", pid.ToString(), name) : null;
        var fields = new List<CraDraftField>
        {
            Field("vulnerability", new DataRecord("vulnerability", id, id), id),
            Field("product", product, view.ProductName),
            Field("versions", null, [.. affected.Select(a => a.VersionLabel).Distinct(StringComparer.Ordinal).Take(MaxVersions)]),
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
            fields.Add(Field("corrective_measure", release is null ? null : new DataRecord("release", release.Id.ToString(), release.ExternalId),
                corrective is null ? null : Time(corrective.OccurredAt), release?.VersionLabel));
            fields.Add(Person("user_measures"));
            fields.Add(Person("sensitivity"));
        }

        if (stage == CraDraftStages.FinalReport)
        {
            fields.Add(Field("users_informed", null, view.Clock.UsersInformedAt is { } informed ? Time(informed) : null));
            fields.Add(Person("impact"));
            fields.Add(Person("actor"));
        }

        var newest = view.Steps.Select(s => s.RecordedAt).Append(view.Case.OpenedAt).Max();
        return new(caseId, stage, id, fields, Guide, advisory is not null && advisory.UpdatedAt > newest ? advisory.UpdatedAt : newest);
    }

    private static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
