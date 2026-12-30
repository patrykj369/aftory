// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.CustomerScans;
using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Products;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.CustomerScans;

/// <summary>A release as the customer knows it: the product and its version.</summary>
public sealed record ScanRelease(Guid Id, Guid ProductId, string Product, string Version)
{
    public string Name => $"{Product} {Version}";
}

public sealed record ScanInstallation(Guid Id, string ExternalId);

/// <summary>
/// The answer to one row, for the organisation (reason, assessment, links) and in the words the customer reads.
/// <c>Vulnerability</c> is the record the answer rests on; <c>AssessmentReason</c> is internal and never handed out by itself.
/// <c>Substance</c> is what the answer says apart from its words: a measurement that has gone out of date, or came back, is no
/// news for the customer as long as the version and the answer stay.
/// </summary>
public sealed record RowAnswer(ScanRow Row, ScanAnswerKind Kind, string? Reason, bool Confirmed, string En, string Pl, string? Vulnerability, string? KnownAs,
    IReadOnlyList<ScanRelease> Releases, IReadOnlyList<ScanRelease> Targets, IReadOnlyList<ScanInstallation> Installations, string? AssessmentReason, string? Note, string Substance);

/// <summary>One update and how many of the affected rows it settles.</summary>
public sealed record SuggestedUpdate(ScanRelease Release, int Closes, int Affected);

public sealed record AnsweredScan(IReadOnlyList<RowAnswer> Rows, IReadOnlyList<SuggestedUpdate> Updates, int Installations, DateTimeOffset AsOf);

/// <summary>
/// Answers a customer's list from what the organisation already knows (PSCP-169, docs/112): approved assessments, the
/// versions measured at this customer, the SBOMs and the releases with a fix. Computed when read and never stored by itself,
/// so an assessment approved a minute ago already counts. It changes no state, and nothing here is guessed or generated.
/// </summary>
public sealed class ScanAnswers(AftoryDbContext db, Exposure exposure, JoinedVulnerabilities joined, IClock clock)
{
    public const int MaxInstallations = 2000;

    /// <summary>How many installations a row carries: enough to start from, while thousands of rows times all of them would be a file of its own.</summary>
    public const int NamedInstallations = 20;

    private sealed record Site(InstallationExposure Exposure, IReadOnlyList<Guid>? OnRecord, string? Unclear)
    {
        /// <summary>Whether what is on record was also measured now.</summary>
        public bool MeasuredNow { get; } = Exposure.Nodes.All(n => n.Evidence.Result.State is NodeEvidenceState.VerifiedObservation or NodeEvidenceState.Decommissioned);

        /// <summary>All that a verdict about an unknown vulnerability depends on.</summary>
        public string Shape => _shape ??= $"{Unclear}|{MeasuredNow}|{string.Join(',', OnRecord ?? [])}";

        private string? _shape;
    }

    /// <summary>The libraries of the releases, and those that resemble a scanned name: asked once per name and release.</summary>
    private sealed class Shipped(Dictionary<Guid, List<(IReadOnlyList<string> Words, string? Version)>> listed)
    {
        private readonly Dictionary<(Guid Release, string Component), List<string?>> _similar = [];

        public bool Knows(Guid release) => listed.TryGetValue(release, out var components) && components.Count > 0;

        /// <summary>The versions of the listed libraries that may be the scanned one.</summary>
        public List<string?> Similar(Guid release, string component)
        {
            if (!_similar.TryGetValue((release, component), out var versions))
            {
                var words = ScanAnswerRules.Words(component);
                _similar[(release, component)] = versions = [.. listed[release].Where(c => ScanAnswerRules.MayInclude(words, c.Words)).Select(c => c.Version)];
            }

            return versions;
        }
    }

    /// <summary><c>Reported</c>: the releases for which a scanner of ours, or a match of a public advisory, already names it.</summary>
    private sealed record Found(IReadOnlyList<Guid> Primaries, string? Name, string? KnownAs, IReadOnlySet<Guid> Reported);

    public async Task<AnsweredScan> AnswerAsync(Guid customerId, Guid? productId, IReadOnlyList<ScanRow> rows, IReadOnlyDictionary<int, string> notes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(notes);
        var ids = await exposure.InstallationsInScopeAsync(productId, customerId, MaxInstallations + 1, ct);
        var more = ids.Count > MaxInstallations;
        ids = [.. ids.Take(MaxInstallations)];
        // One reading of the evidence serves every row: the engine is asked about a vulnerability nobody has assessed.
        var measured = await exposure.EvaluateSupposedAsync(Guid.Empty, new Dictionary<Guid, EffectiveAssessment>(), ids, ct);
        var sites = await SitesAsync(measured, ct);
        var onRecord = sites.SelectMany(s => s.OnRecord ?? []).Distinct().ToList();
        var found = await FindAsync(rows, onRecord, ct);
        var primaries = found.Values.SelectMany(f => f.Primaries).Distinct().ToList();
        var assessments = await joined.AssessmentsAsync(primaries, null, ct);
        var releases = await ReleasesAsync(sites, assessments.Keys.Select(k => k.ReleaseId), ct);
        var shipped = await ShippedAsync(onRecord, ct);

        var answers = rows.ToDictionary(r => r.Number, r => ScanAnswerRules.Combine(Verdicts(sites, r, found[r.Number], assessments, shipped), more));
        var (targets, updates) = Targets(rows, answers, found, assessments, releases);
        return new([.. rows.Select(r => Describe(r, answers[r.Number], found[r.Number], targets.GetValueOrDefault(r.Number) ?? [], assessments, releases,
            notes.GetValueOrDefault(r.Number)))], updates, ids.Count, measured.Count > 0 ? measured[0].EvaluatedAt : clock.UtcNow);
    }

    /// <summary>
    /// The releases each installation has on record: measured now, or measured last, or entered by hand (PSCP-163). Only the
    /// first is evidence; an answer that needs the others says so. A change after the last measurement, or a measurement that
    /// contradicts itself, leaves nothing to rely on.
    /// </summary>
    private async Task<List<Site>> SitesAsync(IReadOnlyList<InstallationExposure> measured, CancellationToken ct)
    {
        var nodeIds = measured.SelectMany(e => e.Nodes).Select(n => n.NodeId).ToList();
        var declared = await db.Nodes.AsNoTracking().Where(n => nodeIds.Contains(n.Id) && n.DeclaredReleaseId != null && n.DeclaredAt != null)
            .ToDictionaryAsync(n => n.Id, n => (Release: n.DeclaredReleaseId!.Value, At: n.DeclaredAt!.Value), ct);
        return [.. measured.Select(e =>
        {
            var nodes = e.Nodes.Where(n => n.Verdict.State != OperationalState.OutOfScope).ToList();
            var onRecord = new List<Guid>();
            foreach (var node in nodes)
            {
                var result = node.Evidence.Result;
                Guid? byHand = declared.TryGetValue(node.NodeId, out var d) ? d.Release : null;
                var release = result.State switch
                {
                    NodeEvidenceState.VerifiedObservation => result.ReleaseId,
                    NodeEvidenceState.Stale => byHand is not null && (result.ReleaseId is null || d.At > result.ValidUntil) ? byHand : result.ReleaseId,
                    NodeEvidenceState.Missing => byHand,
                    _ => null,
                };
                if (release is null)
                {
                    var unclear = result.State is NodeEvidenceState.Conflict or NodeEvidenceState.ReviewRequired or NodeEvidenceState.Unverified;
                    return new Site(e, null, unclear ? ScanCheckReasons.MeasurementUnclear : ScanCheckReasons.VersionUnknown);
                }

                onRecord.Add(release.Value);
            }

            return onRecord.Count == 0 ? new Site(e, null, ScanCheckReasons.VersionUnknown) : new Site(e, [.. onRecord.Distinct()], null);
        })];
    }

    /// <summary>The records behind each row's identifiers, and when there is none, one that a scanner of ours lists the identifier for.</summary>
    private async Task<Dictionary<int, Found>> FindAsync(IReadOnlyList<ScanRow> rows, List<Guid> releases, CancellationToken ct)
    {
        var names = rows.SelectMany(r => r.Ids).Distinct().ToList();
        var known = await db.Vulnerabilities.AsNoTracking().Where(v => names.Contains(v.Identifier)).ToDictionaryAsync(v => v.Identifier, v => v.Id, ct);
        var groups = await joined.GroupsAsync(known.Values, ct);
        var primaries = groups.Values.Select(g => g.PrimaryId).Distinct().ToList();
        var primaryNames = await db.Vulnerabilities.AsNoTracking().Where(v => primaries.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        var missing = rows.Where(r => !r.Ids.Any(known.ContainsKey)).SelectMany(r => r.Ids).Distinct().ToList();
        var aliases = missing.Count == 0 ? [] : (await db.Findings.AsNoTracking().Where(f => f.Aliases.Any(a => missing.Contains(a)))
                .Join(db.Vulnerabilities, f => f.VulnerabilityId, v => v.Id, (f, v) => new { v.Identifier, f.Aliases }).ToListAsync(ct))
            .SelectMany(x => x.Aliases.Select(a => (Alias: a, x.Identifier))).GroupBy(x => x.Alias).ToDictionary(g => g.Key, g => g.Min(x => x.Identifier)!, StringComparer.Ordinal);
        // By the number, whatever the library is called: a name the SBOM writes another way must not turn a known finding into "not ours".
        var records = groups.Values.SelectMany(g => g.Ids).Distinct().ToList();
        var primaryOf = groups.Values.SelectMany(g => g.Ids.Select(id => (Id: id, g.PrimaryId))).Distinct().ToDictionary(x => x.Id, x => x.PrimaryId);
        var reported = (await db.Findings.AsNoTracking().Where(f => releases.Contains(f.ReleaseId) && records.Contains(f.VulnerabilityId))
                .Select(f => new { f.VulnerabilityId, f.ReleaseId }).Distinct().ToListAsync(ct))
            .ToLookup(f => primaryOf[f.VulnerabilityId], f => f.ReleaseId);
        var matched = (await (from m in db.AdvisoryMatches.AsNoTracking()
                              where releases.Contains(m.ReleaseId) && m.State != AdvisoryMatchState.Dismissed && m.State != AdvisoryMatchState.Resolved
                              join a in db.Advisories on m.AdvisoryId equals a.Id
                              where names.Contains(a.Identifier) || a.Aliases.Any(x => names.Contains(x))
                              select new { m.ReleaseId, a.Identifier, a.Aliases }).ToListAsync(ct))
            .SelectMany(m => m.Aliases.Append(m.Identifier).Select(i => (Id: i, m.ReleaseId))).ToLookup(x => x.Id, x => x.ReleaseId, StringComparer.Ordinal);
        return rows.ToDictionary(r => r.Number, r =>
        {
            var own = r.Ids.Where(known.ContainsKey).Select(i => groups[known[i]].PrimaryId).Distinct().ToList();
            return new Found(own, own.Count > 0 ? primaryNames[own[0]] : null, own.Count > 0 ? null : r.Ids.Select(i => aliases.GetValueOrDefault(i)).FirstOrDefault(a => a is not null),
                own.SelectMany(p => reported[p]).Concat(r.Ids.SelectMany(i => matched[i])).ToHashSet());
        });
    }

    private async Task<Dictionary<Guid, (ScanRelease Release, DateTimeOffset At)>> ReleasesAsync(List<Site> sites, IEnumerable<Guid> assessed, CancellationToken ct)
    {
        var measured = sites.SelectMany(s => s.Exposure.Nodes).Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>();
        var ids = sites.SelectMany(s => s.OnRecord ?? []).Concat(measured).Concat(assessed).Distinct().ToList();
        var labels = await ReleaseLabels.ReadAsync(db, ids, ct);
        return (await db.Releases.AsNoTracking().Where(r => ids.Contains(r.Id))
                .Join(db.Products, r => r.ProductId, p => p.Id, (r, p) => new { r.Id, r.ProductId, p.Name, At = r.PublishedAt ?? r.RegisteredAt }).ToListAsync(ct))
            .ToDictionary(r => r.Id, r => (new ScanRelease(r.Id, r.ProductId, r.Name, labels[r.Id]), r.At));
    }

    /// <summary>Names and versions in the newest SBOM of each release; a release without one is not in the answer.</summary>
    private async Task<Shipped> ShippedAsync(List<Guid> releaseIds, CancellationToken ct)
    {
        var revisions = (await db.SbomRevisions.AsNoTracking().Where(r => releaseIds.Contains(r.ReleaseId)).Select(r => new { r.Id, r.ReleaseId, r.Revision }).ToListAsync(ct))
            .GroupBy(r => r.ReleaseId).ToDictionary(g => g.MaxBy(r => r.Revision)!.Id, g => g.Key);
        var ids = revisions.Keys.ToList();
        var listed = (await db.SbomComponents.AsNoTracking().Where(c => ids.Contains(c.RevisionId)).Select(c => new { c.RevisionId, c.Name, c.Version, c.Group, c.Purl }).ToListAsync(ct))
            .Concat(await db.SbomPlatformComponents.AsNoTracking().Where(c => ids.Contains(c.RevisionId)).Select(c => new { c.RevisionId, c.Name, c.Version, Group = (string?)null, Purl = (string?)null }).ToListAsync(ct))
            .ToLookup(c => c.RevisionId);
        return new(revisions.ToDictionary(r => r.Value, r => listed[r.Key].Select(c => (ScanAnswerRules.Words(c.Name, c.Group, c.Purl), c.Version)).ToList()));
    }

    /// <summary>
    /// The verdict of every installation. A row nobody has a record for depends only on what is on record at an installation, and
    /// most rows are such: installations with the same versions then share one verdict, so a large customer does not wait.
    /// </summary>
    private static List<SiteVerdict> Verdicts(List<Site> sites, ScanRow row, Found found,
        IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment> assessments, Shipped shipped)
    {
        if (found.Primaries.Count > 0)
        {
            return [.. sites.Select(s => Verdict(s, row, found, assessments, shipped))];
        }

        var same = new Dictionary<string, SiteVerdict>(StringComparer.Ordinal);
        return [.. sites.Select(s =>
        {
            if (!same.TryGetValue(s.Shape, out var verdict))
            {
                same[s.Shape] = verdict = Verdict(s, row, found, assessments, shipped);
            }

            var installation = s.Exposure.Installation.Installation;
            return verdict with { InstallationId = installation.Id, InstallationExternalId = installation.ExternalId, ProductId = installation.ProductId };
        })];
    }

    private static SiteVerdict Verdict(Site site, ScanRow row, Found found, IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment> assessments,
        Shipped shipped)
    {
        var view = site.Exposure.Installation;
        SiteVerdict Say(ScanAnswerKind kind, IReadOnlyList<Guid> versions, bool confirmed, string? reason = null) =>
            new(view.Installation.Id, view.Installation.ExternalId, view.Installation.ProductId, kind, versions, confirmed, reason);

        // Measured now: the same engine and the same rules as every other screen. A fix must hold under each identifier of the row.
        var results = found.Primaries.Select(primary =>
        {
            var verdicts = site.Exposure.Nodes.Select(n =>
            {
                var effective = n.Evidence.Result.ReleaseId is { } release ? assessments.GetValueOrDefault((primary, release)) : null;
                var (state, reason) = NodeEngine.Operational(n.Evidence.Result, effective);
                return new NodeVerdict(n.NodeId, n.Evidence.Result, state, reason, effective?.Basis?.Id);
            }).ToList();
            return (InstallationAggregator.Aggregate(primary, view.Installation.Id, false, view.Topology, view.LatestTopology?.ValidUntil, verdicts).State, Verdicts: verdicts);
        }).ToList();
        if (results.Any(r => r.State == InstallationState.Affected))
        {
            return Say(ScanAnswerKind.Affected, [.. results.SelectMany(r => r.Verdicts).Where(v => v.State == OperationalState.Affected)
                .Select(v => v.Evidence.ReleaseId).OfType<Guid>().Distinct()], true);
        }

        if (site.OnRecord is not { } versions)
        {
            return Say(ScanAnswerKind.Checking, [], false, site.Unclear);
        }

        if (results.Count > 0 && results.All(r => r.State is InstallationState.Fixed or InstallationState.NotAffected))
        {
            return Say(results.Any(r => r.State == InstallationState.Fixed) ? ScanAnswerKind.Fixed : ScanAnswerKind.NotAffected, versions, true);
        }

        // Otherwise the versions on record, which the answer names as such.
        var known = versions.SelectMany(v => found.Primaries.Select(p => (Version: v, Assessment: assessments.GetValueOrDefault((p, v)) ?? EffectiveAssessment.None))).ToList();
        if (known.Where(k => k.Assessment.Outcome == AssessmentOutcome.Affected).Select(k => k.Version).Distinct().ToList() is { Count: > 0 } affected)
        {
            return Say(ScanAnswerKind.Affected, affected, false);
        }

        if (known.Count > 0 && known.All(k => k.Assessment.Decided))
        {
            return Say(known.Any(k => k.Assessment.Outcome == AssessmentOutcome.Fixed) ? ScanAnswerKind.Fixed : ScanAnswerKind.NotAffected, versions, false);
        }

        if (known.Any(k => k.Assessment.ReviewRequired))
        {
            return Say(ScanAnswerKind.Checking, versions, false, ScanCheckReasons.ReviewRequired);
        }

        if (known.Any(k => k.Assessment.Outcome is not null))
        {
            return Say(ScanAnswerKind.Checking, versions, false, ScanCheckReasons.AssessmentUnknown);
        }

        if (found.KnownAs is not null)
        {
            return Say(ScanAnswerKind.Checking, versions, false, ScanCheckReasons.IdentifierNotConfirmed);
        }

        if (versions.Any(found.Reported.Contains))
        {
            return Say(ScanAnswerKind.Checking, versions, false, ScanCheckReasons.NotAssessed);
        }

        // Nobody has assessed it. What can still be told is whether the library is in the product at all.
        if (row.Component is { } component && versions.All(shipped.Knows))
        {
            var similar = versions.SelectMany(v => shipped.Similar(v, component)).ToList();
            if (similar.Count == 0)
            {
                return Say(ScanAnswerKind.NotIncluded, versions, site.MeasuredNow);
            }

            if (row.Version is not null && similar.Count > 0 && similar.All(v => v is not null && v != row.Version))
            {
                return Say(ScanAnswerKind.Checking, versions, false, ScanCheckReasons.OtherLibraryVersion);
            }
        }

        return Say(ScanAnswerKind.Checking, versions, false, ScanCheckReasons.NotAssessed);
    }

    /// <summary>Per affected row, the release to move each affected product to; empty when one of them has none.</summary>
    private static (Dictionary<int, List<Guid>> Targets, List<SuggestedUpdate> Updates) Targets(IReadOnlyList<ScanRow> rows, Dictionary<int, ScanAnswer> answers,
        Dictionary<int, Found> found, IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment> assessments,
        Dictionary<Guid, (ScanRelease Release, DateTimeOffset At)> releases)
    {
        var affected = rows.Where(r => answers[r.Number].Kind == ScanAnswerKind.Affected).ToList();
        var assessed = assessments.Keys.Select(k => k.ReleaseId).ToHashSet();
        var chosen = new Dictionary<int, Dictionary<Guid, Guid>>();
        var updates = new List<SuggestedUpdate>();
        foreach (var product in affected.SelectMany(r => answers[r.Number].Sites).Select(s => s.ProductId).Distinct())
        {
            var mine = affected.Where(r => answers[r.Number].Sites.Any(s => s.ProductId == product)).ToList();
            var running = mine.SelectMany(r => answers[r.Number].Sites).Where(s => s.ProductId == product).SelectMany(s => s.Versions).Max(v => releases[v].At);
            var candidates = releases.Values.Where(r => r.Release.ProductId == product && assessed.Contains(r.Release.Id) && r.At > running)
                .Select(r => new UpdateCandidate(r.Release.Id, r.At, mine.Where(row => found[row.Number].Primaries.All(p =>
                    assessments.GetValueOrDefault((p, r.Release.Id))?.Outcome is AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected)).Select(row => row.Number).ToHashSet()))
                .Where(c => c.Closes.Count > 0).ToList();
            var targets = ScanAnswerRules.ChooseTargets(candidates, [.. mine.Select(r => r.Number)]);
            foreach (var (row, release) in targets)
            {
                if (!chosen.TryGetValue(row, out var byProduct))
                {
                    chosen[row] = byProduct = [];
                }

                byProduct[product] = release;
            }

            updates.AddRange(targets.Values.GroupBy(r => r).Select(g => new SuggestedUpdate(releases[g.Key].Release, g.Count(), mine.Count)));
        }

        return (affected.Where(r => answers[r.Number].Sites.All(s => chosen.GetValueOrDefault(r.Number)?.ContainsKey(s.ProductId) == true))
            .ToDictionary(r => r.Number, r => chosen[r.Number].Values.ToList()), [.. updates.OrderByDescending(u => u.Closes).ThenBy(u => u.Release.Name, StringComparer.Ordinal)]);
    }

    private static RowAnswer Describe(ScanRow row, ScanAnswer answer, Found found, List<Guid> targets,
        IReadOnlyDictionary<(Guid VulnerabilityId, Guid ReleaseId), EffectiveAssessment> assessments, Dictionary<Guid, (ScanRelease Release, DateTimeOffset At)> releases, string? note)
    {
        var kind = answer.Kind == ScanAnswerKind.Affected && targets.Count > 0 ? ScanAnswerKind.UpdateAvailable : answer.Kind;
        List<ScanRelease> Named(IEnumerable<Guid> ids) =>
            [.. ids.Distinct().Select(id => releases[id].Release).OrderBy(r => r.Name, StringComparer.Ordinal)];
        var versions = Named(answer.Sites.SelectMany(s => s.Versions));
        var to = Named(targets);
        var basis = answer.Kind == ScanAnswerKind.Checking ? null : versions.SelectMany(v => found.Primaries.Select(p => assessments.GetValueOrDefault((p, v.Id))?.Basis?.Reason))
            .FirstOrDefault(r => r is not null);
        string Words(string language) => ScanAnswerWords.Say(new ReportWords(language), kind, row.Component, answer, [.. versions.Select(v => v.Name)], [.. to.Select(v => v.Name)]);
        var substance = kind == ScanAnswerKind.Checking ? "" : string.Join('|', string.Join(',', versions.Select(v => v.Name)), string.Join(',', to.Select(v => v.Name)),
            answer.Partial ? string.Join(',', answer.Sites.Select(s => s.InstallationExternalId).Order(StringComparer.Ordinal)) : "", answer.OthersOpen ? "open" : "");
        return new(row, kind, answer.Reason, answer.Confirmed, Words("en"), Words("pl"), found.Name, found.KnownAs, versions, to,
            [.. answer.Sites.Take(NamedInstallations).Select(s => new ScanInstallation(s.InstallationId, s.InstallationExternalId))], basis, note, substance);
    }
}

/// <summary>The sentences a customer reads. The same ones stand on the screen, so a person sees what goes out.</summary>
public static class ScanAnswerWords
{
    public static string Name(ReportWords w, ScanAnswerKind kind)
    {
        ArgumentNullException.ThrowIfNull(w);
        return kind switch
        {
            ScanAnswerKind.UpdateAvailable => w.T("Update needed", "Wymaga aktualizacji"),
            ScanAnswerKind.Affected => w.T("Affected, no fix yet", "Podatna, bez poprawki"),
            ScanAnswerKind.Checking => w.T("Being checked", "Sprawdzamy"),
            ScanAnswerKind.Fixed => w.T("Fixed", "Naprawiona"),
            ScanAnswerKind.NotAffected => w.T("Not affected", "Niepodatna"),
            _ => w.T("Not part of the product", "Nie ma jej w produkcie"),
        };
    }

    internal static string Say(ReportWords w, ScanAnswerKind kind, string? component, ScanAnswer answer, IReadOnlyList<string> versions, IReadOnlyList<string> targets)
    {
        var version = string.Join(", ", versions);
        var several = versions.Count > 1;
        // A version nobody has measured is named as what is on record, never as what runs.
        var having = answer.Confirmed
            ? w.T($"{version}, which you run", several ? $"{version}, których Państwo używają" : $"{version}, której Państwo używają")
            : w.T($"{version}, which we have on record for you", several ? $"{version}, które mamy zapisane dla Państwa instalacji" : $"{version}, którą mamy zapisaną dla Państwa instalacji");
        var inVersion = several ? w.T("versions", "wersjach") : w.T("version", "wersji");
        var ofVersion = several ? w.T("versions", "wersji") : w.T("version", "wersji");
        var where = answer.Partial ? w.T(" Installations: ", " Instalacje: ") + string.Join(", ", answer.Sites.Select(s => s.InstallationExternalId)) + "." : "";
        var rest = answer.OthersOpen ? w.T(" We are still checking your other installations.", " Pozostałe Państwa instalacje jeszcze sprawdzamy.") : "";
        var others = answer.Partial ? w.T(" It does not affect your other installations.", " Pozostałych Państwa instalacji nie dotyczy.") : "";
        return kind switch
        {
            ScanAnswerKind.UpdateAvailable => w.T($"This affects {ofVersion} {having}. It is fixed in {string.Join(", ", targets)}: please update.",
                $"Dotyczy {ofVersion} {having}. Poprawka jest w {string.Join(", ", targets)}: prosimy o aktualizację.") + where + rest,
            ScanAnswerKind.Affected => w.T($"This affects {ofVersion} {having}. There is no version with a fix yet.",
                $"Dotyczy {ofVersion} {having}. Wersji z poprawką jeszcze nie ma.") + where + rest,
            ScanAnswerKind.Fixed => w.T($"Fixed in {inVersion} {having}.", $"Naprawiona w {inVersion} {having}.") + others,
            ScanAnswerKind.NotAffected => w.T($"We assessed it: it does not affect {ofVersion} {having}.", $"Oceniliśmy ją: nie dotyczy {ofVersion} {having}.") + others,
            ScanAnswerKind.NotIncluded => w.T($"The list of components (SBOM) of {ofVersion} {having}, does not contain {component}. The finding probably comes from other software on the machine.",
                $"W wykazie składników (SBOM) {ofVersion} {having}, nie ma biblioteki {component}. Wynik pochodzi prawdopodobnie z innego oprogramowania na tej maszynie."),
            _ => w.T("We are checking this one and will come back to you with an answer.", "Sprawdzamy tę pozycję i wrócimy do Państwa z odpowiedzią."),
        };
    }
}
