// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Advisories;
using Aftory.Domain.Findings;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Planning;

/// <summary>
/// A component that releases ship, with the versions in their newest SBOMs. <c>Ranges</c>: the versions of its ecosystem can be
/// compared, so a drill may take a range.
/// </summary>
public sealed record DrillComponent(string Ecosystem, string Name, IReadOnlyList<string> Versions, int Releases, int Products, bool Ranges);

/// <summary>
/// The supposed vulnerability: a component and the versions it would touch, from <c>Introduced</c> (included) to
/// <c>Fixed</c> (not included). Without either every version counts.
/// </summary>
public sealed record DrillQuestion(string Ecosystem, string Name, string? Introduced, string? Fixed);

/// <summary><c>Verdict</c>: hit, clear, undecided (the versions cannot be compared or none is given), no_sbom.</summary>
public sealed record DrillRelease(Guid Id, string ExternalId, string VersionLabel, Guid ProductId, string ProductName, IReadOnlyList<string> ComponentVersions,
    string Verdict, int Installations);

public sealed record DrillInstallation(Guid Id, string ExternalId, string Environment, Guid CustomerId, string CustomerName, Guid ProductId, string ProductName,
    string State, string Reason);

public sealed record DrillView(DrillQuestion Question, IReadOnlyList<DrillRelease> Releases, IReadOnlyList<DrillInstallation> Installations,
    IReadOnlyDictionary<string, int> Totals, int AffectedCustomers, IReadOnlyList<CompanyGap> Gaps, IReadOnlyList<CompanyCheck> Checks,
    IReadOnlyList<CompanyPoint> Points, int StepMinutes, bool Truncated, long ElapsedMs, DateTimeOffset EvaluatedAt);

/// <summary>
/// A drill (PSCP-145, docs/100): what would happen if a vulnerability came out in a component today. The SBOMs, the evidence
/// from the installations, the engine and the planner are the real ones; only the vulnerability is supposed. A release
/// with the component in the range counts as affected, which a real assessment might deny. Nothing is stored: no
/// vulnerability, assessment, alert or task.
/// </summary>
public sealed class Drills(AftoryDbContext db, Exposure exposure, CompanyPlanner planner, IClock clock)
{
    public const int MaxInstallations = 2000;
    private const int MaxRows = 20_000;

    /// <summary>Components of the newest SBOMs whose name holds the text, the most used first.</summary>
    public async Task<IReadOnlyList<DrillComponent>> ComponentsAsync(string? text, int limit, CancellationToken ct)
    {
        var rows = await RowsAsync(string.IsNullOrWhiteSpace(text) ? null : text.Trim(), MaxRows, ct);
        return [.. rows.GroupBy(r => (r.Package.Ecosystem, r.Package.Name)).Select(g => new DrillComponent(g.Key.Ecosystem, g.First().Package.DisplayName,
                [.. g.Select(r => r.Package.Version).OfType<string>().Distinct().Order(StringComparer.OrdinalIgnoreCase)],
                g.Select(r => r.ReleaseId).Distinct().Count(), g.Select(r => r.ProductId).Distinct().Count(),
                PackageVersions.Compare("ECOSYSTEM", g.Key.Ecosystem, "1.0.0", "1.0.0") is not null))
            .OrderByDescending(c => c.Releases).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Take(limit)];
    }

    public async Task<DrillView> RunAsync(DrillQuestion question, bool allowContact, bool allowOffline, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var name = PackageUrl.NormalizeName(question.Ecosystem, question.Name);
        var shipped = (await RowsAsync(Narrowing(question.Ecosystem, name), null, ct)).Where(r => r.Package.Ecosystem == question.Ecosystem && r.Package.Name == name).ToLookup(r => r.ReleaseId, r => r.Package.Version);
        var described = (await db.SbomRevisions.AsNoTracking().Select(r => r.ReleaseId).Distinct().ToListAsync(ct)).ToHashSet();
        var releases = await (from r in db.Releases.AsNoTracking()
                              join p in db.Products.AsNoTracking() on r.ProductId equals p.Id
                              select new { r.Id, r.ExternalId, r.VersionLabel, r.ProductId, p.Name }).ToListAsync(ct);
        var verdicts = releases.ToDictionary(r => r.Id, r => !described.Contains(r.Id) ? "no_sbom" : Verdict(question, [.. shipped[r.Id]]));

        // Every installation of a product with a release that is hit, or that nobody can rule out.
        var products = releases.Where(r => verdicts[r.Id] is not "clear").Select(r => r.ProductId).ToHashSet();
        var ids = new List<Guid>();
        foreach (var product in products.Order())
        {
            ids.AddRange(await exposure.InstallationsInScopeAsync(product, null, MaxInstallations + 1 - ids.Count, ct));
            if (ids.Count > MaxInstallations)
            {
                break;
            }
        }

        var truncated = ids.Count > MaxInstallations;
        var supposedId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"drill|{db.CurrentTenantId}|{question.Ecosystem}|{name}")).AsSpan(0, 16));
        var supposed = verdicts.Where(v => v.Value is not "no_sbom").ToDictionary(v => v.Key, v => new EffectiveAssessment(v.Value switch
        {
            "hit" => AssessmentOutcome.Affected,
            "clear" => AssessmentOutcome.NotAffected,
            _ => AssessmentOutcome.Unknown,
        }, null, Disagree: false));
        var evaluated = await exposure.EvaluateSupposedAsync(supposedId, supposed, [.. ids.Take(MaxInstallations)], ct);
        var (gaps, checks, points, step) = await planner.PlanAsync([.. ActionCatalog.Sites(evaluated).Select(g => new CompanyPlanner.PlannedSite(g, supposedId))],
            allowContact, allowOffline, ct);

        var running = evaluated.SelectMany(e => e.Nodes.Select(n => (n.Evidence.Result.ReleaseId, e.Installation.Installation.Id))).Where(x => x.ReleaseId is not null)
            .Distinct().ToLookup(x => x.ReleaseId!.Value, x => x.Id);
        var installations = evaluated.Select(e => new DrillInstallation(e.Installation.Installation.Id, e.Installation.Installation.ExternalId,
                SnakeEnumPublic.ToWire(e.Installation.Installation.Environment), e.Installation.Installation.CustomerId, e.Installation.CustomerName,
                e.Installation.Installation.ProductId, e.Installation.ProductName, SnakeEnumPublic.ToWire(e.Result.State), e.Result.Reason))
            .OrderBy(i => Rank(i.State)).ThenBy(i => i.CustomerName, StringComparer.Ordinal).ThenBy(i => i.ExternalId, StringComparer.Ordinal).ToList();
        return new DrillView(question,
            [.. releases.Where(r => verdicts[r.Id] is not "clear" || products.Contains(r.ProductId))
                .Select(r => new DrillRelease(r.Id, r.ExternalId, r.VersionLabel, r.ProductId, r.Name,
                    [.. shipped[r.Id].OfType<string>().Distinct().Order(StringComparer.Ordinal)], verdicts[r.Id], running[r.Id].Count()))
                .OrderBy(r => r.Verdict switch { "hit" => 0, "undecided" => 1, "no_sbom" => 2, _ => 3 })
                .ThenBy(r => r.ProductName, StringComparer.Ordinal).ThenBy(r => r.ExternalId, StringComparer.Ordinal)],
            installations, installations.GroupBy(i => i.State).ToDictionary(g => g.Key, g => g.Count()),
            installations.Where(i => i.State == "affected").Select(i => i.CustomerId).Distinct().Count(), gaps, checks, points, step, truncated,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, evaluated.Count > 0 ? evaluated[0].EvaluatedAt : clock.UtcNow);
    }

    /// <summary>The same rules as for a real advisory (docs/68 §3): what cannot be compared is never called clear.</summary>
    internal static string Verdict(DrillQuestion question, IReadOnlyList<string?> versions)
    {
        if (versions.Count == 0)
        {
            return "clear";
        }

        if (question.Introduced is null && question.Fixed is null)
        {
            return "hit";
        }

        var events = new List<RangeEvent> { new("introduced", question.Introduced ?? "0") };
        if (question.Fixed is { } end)
        {
            events.Add(new("fixed", end));
        }

        var states = versions.Select(v => AdvisoryRules.Evaluate(question.Ecosystem, [new VersionRange("ECOSYSTEM", events)], [], v).State).ToList();
        return states.Contains(AdvisoryMatchState.Matched) ? "hit" : states.Contains(AdvisoryMatchState.Candidate) ? "undecided" : "clear";
    }

    /// <summary>
    /// Text every package URL of this package holds, so the database reads fewer rows. Null when the name may be written in
    /// another way there (encoded, or not normalised as PyPI names often are): then all are read, because a component left
    /// out would be called clear.
    /// </summary>
    private static string? Narrowing(string ecosystem, string name)
    {
        var last = name[(name.LastIndexOf('/') + 1)..];
        return ecosystem != "PyPI" && last.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') ? last : null;
    }

    private static int Rank(string state) => state switch { "affected" => 0, "conflict" => 1, "unknown" => 2, "stale" => 3, "pending" => 4, "partial" => 5, _ => 6 };

    private sealed record Row(Guid ReleaseId, Guid ProductId, PackageCoordinates Package);

    private async Task<List<Row>> RowsAsync(string? text, int? limit, CancellationToken ct)
    {
        var query = from r in db.SbomRevisions.AsNoTracking()
                    where r.Revision == db.SbomRevisions.Where(x => x.ReleaseId == r.ReleaseId).Max(x => x.Revision)
                    join c in db.SbomComponents.AsNoTracking() on r.Id equals c.RevisionId
                    join release in db.Releases.AsNoTracking() on r.ReleaseId equals release.Id
                    where c.Purl != null
                    select new { r.ReleaseId, release.ProductId, c.Name, Purl = c.Purl! };
        if (text is not null)
        {
            var pattern = SqlPattern.Holding(text);
            var plain = SqlPattern.Plain(pattern);
            query = query.Where(x => EF.Functions.ILike(SqlPattern.Plain(x.Name), plain, SqlPattern.Escape) || EF.Functions.ILike(x.Purl, pattern, SqlPattern.Escape));
        }

        var ordered = query.OrderBy(x => x.Name).ThenBy(x => x.ReleaseId).ThenBy(x => x.Purl);
        var rows = await (limit is { } most ? ordered.Take(most) : ordered).ToListAsync(ct);
        return [.. rows.Select(x => PackageUrl.Parse(x.Purl) is { } p ? new Row(x.ReleaseId, x.ProductId, p) : null).OfType<Row>()];
    }
}
