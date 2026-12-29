// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using static Aftory.Api.Endpoints.NodeEvidenceEndpoints;

namespace Aftory.Api.Endpoints;

/// <summary>The state of one vulnerability per installation and node, and the atomic gaps (FR-033, FR-050, PSCP-024).</summary>
internal static class ExposureEndpoints
{
    /// <summary>Installations evaluated by one gap listing; the rest is reported as truncated.</summary>
    private const int GapInstallationLimit = 500;

    public sealed record TopologyRef(string State, IReadOnlyList<string> MissingNodeExternalIds);

    public sealed record NodeExposureDto(Guid NodeId, string ExternalId, string EvidenceState, ReleaseRef? Release, string State, string Reason,
        AssessmentRef? Assessment, DateTimeOffset? ValidUntil, IReadOnlyList<Guid> InputObservationIds, LibraryUseDto? LibraryUse);

    /// <summary>Whether the vulnerable library was seen loaded (docs/108). Orders work; it never changes the state.</summary>
    public sealed record LibraryUseDto(string State, string Reason, int WatchedDays, DateTimeOffset? SeenAt, Guid? ObservationId);

    /// <summary>The same over the installations of the concerned products that may still be affected.</summary>
    public sealed record LibraryUseSummaryDto(IReadOnlyList<string> Libraries, IReadOnlyDictionary<string, int> Totals, int LoadedCustomers, int EnoughDays,
        string Algorithm);

    public sealed record GapDto(Guid Id, Guid InstallationId, string InstallationExternalId, Guid? NodeId, string? NodeExternalId, string Reason,
        string Resolution, ReleaseRef? Release);

    public sealed record InstallationExposureDto(Guid InstallationId, string InstallationExternalId, string VulnerabilityId, string State, string Reason,
        DateTimeOffset? ValidUntil, TopologyRef Topology, IReadOnlyList<NodeExposureDto> Nodes, IReadOnlyList<GapDto> Gaps,
        IReadOnlyList<Guid> InputObservationIds, string Algorithm, int PolicyRevision, DateTimeOffset EvaluatedAt,
        LibraryUseDto? LibraryUse, IReadOnlyList<string> Libraries);

    public sealed record GapListDto(string VulnerabilityId, int Installations, bool Truncated, IReadOnlyList<GapDto> Items);

    public sealed record NamedRef(Guid Id, string Name);

    public sealed record ExposureRowDto(Guid InstallationId, string InstallationExternalId, NamedRef Customer, NamedRef Product, string Environment,
        string State, string Reason, DateTimeOffset? ValidUntil, int NodesInScope, int Gaps, string TopologyState, IReadOnlyList<Guid> InputObservationIds,
        LibraryUseDto? LibraryUse = null);

    public sealed record PageInfo(int Total, string? NextCursor);

    /// <summary>A part of the scope with its own totals, and the products its installations are of.</summary>
    public sealed record ExposurePartDto(int Scope, IReadOnlyDictionary<string, int> Totals, IReadOnlyList<NamedRef> Products);

    public sealed record ExposurePageDto(string VulnerabilityId, int Scope, bool Truncated, IReadOnlyDictionary<string, int> Totals,
        ExposurePartDto Concerned, ExposurePartDto Others, IReadOnlyList<ExposureRowDto> Items, PageInfo Page, string Algorithm, int PolicyRevision, DateTimeOffset EvaluatedAt,
        ExploitDataEndpoints.ExploitationDto? Exploitation, ExploitDataEndpoints.ExploitSourcesDto ExploitSources,
        IReadOnlyList<VulnerabilityListEndpoints.LinkedVulnerabilityDto> Linked, LibraryUseSummaryDto LibraryUse);

    /// <summary>Installations evaluated by one impact list or export; the rest is reported as truncated.</summary>
    private const int ImpactInstallationLimit = 2000;

    public static IEndpointRouteBuilder MapExposureEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/installations/{installationId:guid}/exposure", async (Guid installationId, string? vulnerabilityId, Exposure exposure,
                LibraryUses libraryUses, AftoryDbContext db, CancellationToken ct) =>
            {
                if (!await db.Installations.AnyAsync(i => i.Id == installationId, ct))
                {
                    return Problems.NotFound();
                }

                var vulnerability = await VulnerabilityAsync(db, vulnerabilityId, ct);
                if (vulnerability is null)
                {
                    return Problems.Validation("vulnerabilityId", "Not a vulnerability known to this organisation.");
                }

                var result = await exposure.EvaluateAsync(vulnerability.Value.Id, [installationId], ct);
                var releases = await ReleasesAsync(db, result, ct);
                var use = await libraryUses.ForAsync(vulnerability.Value.Id, result, ct);
                return TypedResults.Ok(ToDto(result[0], vulnerability.Value.Identifier, releases, use));
            })
            .WithName("GetInstallationExposure").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/gaps", async (string? vulnerabilityId, Guid? productId, Exposure exposure, AftoryDbContext db, CancellationToken ct) =>
            {
                var vulnerability = await VulnerabilityAsync(db, vulnerabilityId, ct);
                if (vulnerability is null)
                {
                    return Problems.Validation("vulnerabilityId", "Not a vulnerability known to this organisation.");
                }

                var ids = await exposure.InstallationsInScopeAsync(productId, null, GapInstallationLimit + 1, ct);
                var truncated = ids.Count > GapInstallationLimit;
                var result = await exposure.EvaluateAsync(vulnerability.Value.Id, [.. ids.Take(GapInstallationLimit)], ct);
                var releases = await ReleasesAsync(db, result, ct);
                var gaps = result.SelectMany(r => Gaps(r, releases)).ToList();
                return TypedResults.Ok(new GapListDto(vulnerability.Value.Identifier, result.Count, truncated, gaps));
            })
            .WithName("ListGaps").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/exposures", async (string? vulnerabilityId, Guid? productId, Guid? customerId, string? state, DateTimeOffset? expiresBefore,
                bool? concerned, string? libraryUse, string? cursor, int? limit, Exposure exposure, LibraryUses libraryUses, EvidencePolicies policies, IClock clock, AftoryDbContext db, ExploitDataService exploitData,
                VulnerabilityLinks links, JoinedVulnerabilities joined, CancellationToken ct) =>
            {
                var offset = 0;
                if (cursor is not null && (Cursor.Decode(cursor, 1) is not [var o] || !int.TryParse(o, out offset) || offset < 0))
                {
                    return Problems.Validation("cursor", "Not a cursor from this list.");
                }

                var impact = await ImpactAsync(db, exposure, libraryUses, joined, vulnerabilityId, productId, customerId, state, libraryUse, expiresBefore, ct);
                if (impact.Error is { } error)
                {
                    return error;
                }

                var (v, scope, truncated, all, filtered, products, use) = impact.Value;
                bool Concerned(InstallationExposure r) => products.Contains(r.Installation.Installation.ProductId);
                ExposurePartDto Part(IReadOnlyCollection<InstallationExposure> rows) => new(rows.Count, ImpactView.Totals(rows),
                    [.. rows.Select(r => new NamedRef(r.Installation.Installation.ProductId, r.Installation.ProductName)).Distinct().OrderBy(p => p.Name, StringComparer.Ordinal)]);
                if (concerned is { } part)
                {
                    filtered = [.. filtered.Where(r => Concerned(r) == part)];
                }

                var take = Math.Clamp(limit ?? 50, 1, 200);
                var page = filtered.Skip(offset).Take(take).ToList();
                var next = offset + take < filtered.Count ? Cursor.Encode((offset + take).ToString(System.Globalization.CultureInfo.InvariantCulture)) : null;
                var policy = await policies.CurrentAsync(ct);
                var evaluatedAt = all.Count > 0 ? all[0].EvaluatedAt : clock.UtcNow;
                return TypedResults.Ok(new ExposurePageDto(v.Identifier, scope, truncated, ImpactView.Totals(all),
                    Part([.. all.Where(Concerned)]), Part([.. all.Where(r => !Concerned(r))]), [.. page.Select(r => Row(r, use.Installations.GetValueOrDefault(r.Installation.Installation.Id)))],
                    new PageInfo(filtered.Count, next), InstallationAggregator.Algorithm, policy.Revision, evaluatedAt,
                    ExploitDataEndpoints.ToDto((await exploitData.SignalsAsync([v.Id], ct)).GetValueOrDefault(v.Id)),
                    await ExploitDataEndpoints.SourcesAsync(exploitData, ct),
                    VulnerabilityListEndpoints.ToDto((await links.ForAsync([v.Id], null, ct))[v.Id]), Summary(use, all)));
            })
            .WithName("ListExposures").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/exposures/export", async (string? vulnerabilityId, Guid? productId, Guid? customerId, string? state,
                string? libraryUse, DateTimeOffset? expiresBefore, Exposure exposure, LibraryUses libraryUses, JoinedVulnerabilities joined, AftoryDbContext db,
                CancellationToken ct) =>
            {
                var impact = await ImpactAsync(db, exposure, libraryUses, joined, vulnerabilityId, productId, customerId, state, libraryUse, expiresBefore, ct);
                if (impact.Error is { } error)
                {
                    return error;
                }

                var (v, _, _, _, filtered, _, use) = impact.Value;
                var name = $"exposure-{new string([.. v.Identifier.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_')])}";
                return TypedResults.File(Encoding.UTF8.GetBytes(ImpactView.Csv(v.Identifier, filtered, use.Installations)), "text/csv; charset=utf-8", $"{name}.csv");
            })
            .WithName("ExportExposures").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private sealed record Impact((Guid Id, string Identifier) Vulnerability, int Scope, bool Truncated, List<InstallationExposure> All,
        List<InstallationExposure> Filtered, IReadOnlySet<Guid> Products, LibraryUseOverview Use);

    /// <summary>
    /// Evaluates the scope (installations in scope of the product and customer filters) and applies the state and time
    /// filters afterwards, so the totals always describe the whole scope (FR-034) and the list and export agree.
    /// </summary>
    private static async Task<(Impact Value, IResult? Error)> ImpactAsync(AftoryDbContext db, Exposure exposure, LibraryUses libraryUses,
        JoinedVulnerabilities joined, string? vulnerabilityId, Guid? productId, Guid? customerId, string? state, string? libraryUse,
        DateTimeOffset? expiresBefore, CancellationToken ct)
    {
        var vulnerability = await VulnerabilityAsync(db, vulnerabilityId, ct);
        if (vulnerability is null)
        {
            return (null!, Problems.Validation("vulnerabilityId", "Not a vulnerability known to this organisation."));
        }

        InstallationState? wanted = null;
        if (state is not null)
        {
            wanted = ImpactView.Order.Cast<InstallationState?>().FirstOrDefault(s => SnakeEnumPublic.ToWire(s!.Value) == state);
            if (wanted is null)
            {
                return (null!, Problems.Validation("state", "Not an installation state."));
            }
        }

        LibraryUseState? wantedUse = null;
        if (libraryUse is not null)
        {
            wantedUse = Enum.GetValues<LibraryUseState>().Cast<LibraryUseState?>().FirstOrDefault(s => SnakeEnumPublic.ToWire(s!.Value) == libraryUse);
            if (wantedUse is null)
            {
                return (null!, Problems.Validation("libraryUse", $"One of {string.Join(", ", Enum.GetValues<LibraryUseState>().Select(SnakeEnumPublic.ToWire))}."));
            }
        }

        var ids = await exposure.InstallationsInScopeAsync(productId, customerId, ImpactInstallationLimit + 1, ct);
        var truncated = ids.Count > ImpactInstallationLimit;
        var evaluated = await exposure.EvaluateAsync(vulnerability.Value.Id, [.. ids.Take(ImpactInstallationLimit)], ct);
        var products = await joined.ProductsAsync(vulnerability.Value.Id, ct);
        // Nothing is recorded for the other products, so there is no library to look for.
        var use = await libraryUses.ForAsync(vulnerability.Value.Id, [.. evaluated.Where(e => products.Contains(e.Installation.Installation.ProductId))], ct);
        var all = ImpactView.Sort(evaluated, use.Installations);
        var filtered = all.Where(r => (wanted is null || r.Result.State == wanted)
            && (wantedUse is null || use.Installations.GetValueOrDefault(r.Installation.Installation.Id)?.State == wantedUse)
            && (expiresBefore is null || (r.Result.ValidUntil is { } until && until < expiresBefore))).ToList();
        return (new Impact(vulnerability.Value, all.Count, truncated, all, filtered, products, use), null);
    }

    private static LibraryUseSummaryDto Summary(LibraryUseOverview use, IEnumerable<InstallationExposure> all) => new(use.Libraries,
        Enum.GetValues<LibraryUseState>().ToDictionary(SnakeEnumPublic.ToWire, s => use.Installations.Values.Count(u => u.State == s)),
        all.Where(r => use.Installations.GetValueOrDefault(r.Installation.Installation.Id)?.State == LibraryUseState.Loaded)
            .Select(r => r.Installation.Installation.CustomerId).Distinct().Count(),
        (int)LibraryUse.EnoughTime.TotalDays, LibraryUse.Algorithm);

    /// <summary>Whole days, rounded down: "7 days" is never said before the seventh one has passed.</summary>
    internal static LibraryUseDto? ToDto(LibraryUseResult? use) =>
        use is null ? null : new(SnakeEnumPublic.ToWire(use.State), use.Reason, (int)use.WatchedFor.TotalDays, use.SeenAt, use.ObservationId);

    internal static ExposureRowDto Row(InstallationExposure r) => Row(r, null);

    internal static ExposureRowDto Row(InstallationExposure r, LibraryUseResult? use)
    {
        var i = r.Installation;
        return new ExposureRowDto(i.Installation.Id, i.Installation.ExternalId, new NamedRef(i.Installation.CustomerId, i.CustomerName),
            new NamedRef(i.Installation.ProductId, i.ProductName), SnakeEnumPublic.ToWire(i.Installation.Environment), SnakeEnumPublic.ToWire(r.Result.State),
            r.Result.Reason, r.Result.ValidUntil, r.Nodes.Count(n => n.Verdict.State != OperationalState.OutOfScope), r.Result.Gaps.Count,
            SnakeEnumPublic.ToWire(i.Topology.State), r.Result.Inputs, ToDto(use));
    }

    private static async Task<(Guid Id, string Identifier)?> VulnerabilityAsync(AftoryDbContext db, string? identifier, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return null;
        }

        var v = await db.Vulnerabilities.AsNoTracking().Where(x => x.Identifier == identifier.Trim()).Select(x => new { x.Id, x.Identifier })
            .SingleOrDefaultAsync(ct);
        return v is null ? null : (v.Id, v.Identifier);
    }

    private static Task<Dictionary<Guid, ReleaseRef>> ReleasesAsync(AftoryDbContext db, IEnumerable<InstallationExposure> result, CancellationToken ct)
    {
        var ids = result.SelectMany(r => r.Nodes.Select(n => n.Evidence.Result.ReleaseId).Concat(r.Result.Gaps.Select(g => g.ReleaseId)))
            .OfType<Guid>().Distinct().ToList();
        return db.Releases.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new ReleaseRef(r.Id, r.ExternalId, r.VersionLabel))
            .ToDictionaryAsync(r => r.Id, ct);
    }

    private static IEnumerable<GapDto> Gaps(InstallationExposure e, Dictionary<Guid, ReleaseRef> releases)
    {
        var names = e.Nodes.ToDictionary(n => n.NodeId, n => n.ExternalId);
        return e.Result.Gaps.Select(g => new GapDto(g.Id, g.InstallationId, e.Installation.Installation.ExternalId, g.NodeId,
            g.NodeId is { } n ? names.GetValueOrDefault(n) : null, g.Reason, g.Resolution, g.ReleaseId is { } r ? releases.GetValueOrDefault(r) : null));
    }

    private static InstallationExposureDto ToDto(InstallationExposure e, string vulnerabilityId, Dictionary<Guid, ReleaseRef> releases,
        LibraryUseOverview use) =>
        new(e.Installation.Installation.Id, e.Installation.Installation.ExternalId, vulnerabilityId, SnakeEnumPublic.ToWire(e.Result.State),
            e.Result.Reason, e.Result.ValidUntil,
            new TopologyRef(SnakeEnumPublic.ToWire(e.Installation.Topology.State), e.Installation.MissingNodeExternalIds),
            [.. e.Nodes.Select(n => new NodeExposureDto(n.NodeId, n.ExternalId, SnakeEnumPublic.ToWire(n.Evidence.Result.State),
                n.Evidence.Result.ReleaseId is { } r ? releases.GetValueOrDefault(r) : null, SnakeEnumPublic.ToWire(n.Verdict.State), n.Verdict.Reason,
                n.Assessment is null ? null : new AssessmentRef(n.Assessment.Id, n.Assessment.Revision, SnakeEnumPublic.ToWire(n.Assessment.Outcome)),
                n.Evidence.Result.ValidUntil, n.Evidence.Result.Inputs, ToDto(use.Nodes.GetValueOrDefault(n.NodeId))))],
            [.. Gaps(e, releases)], e.Result.Inputs, InstallationAggregator.Algorithm, e.PolicyRevision, e.EvaluatedAt,
            ToDto(use.Installations.GetValueOrDefault(e.Installation.Installation.Id)), use.Libraries);
}
