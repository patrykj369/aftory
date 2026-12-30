// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>Continuous fleet evaluation: freshness, consistency, rollout and rollback (FR-026/028, PSCP-047, docs/43).</summary>
internal static class FleetEndpoints
{
    public sealed record ReleaseRefDto(Guid Id, string ReleaseExternalId, string VersionLabel);

    public sealed record ReleaseCountDto(ReleaseRefDto Release, int Nodes);

    public sealed record FleetNodeDto(Guid NodeId, string NodeExternalId, string Freshness, ReleaseRefDto? Release, string SupportState, string UpdateState);

    public sealed record ChangeDto(Guid NodeId, string NodeExternalId, ReleaseRefDto From, ReleaseRefDto To, string Kind, DateTimeOffset At);

    public sealed record RecordedDto(Guid Id, string Freshness, string Consistency, string SupportState, string UpdateState, IReadOnlyList<string> Reasons,
        int NodesInScope, int NodesFresh, int? LifecyclePolicyRevision, string Trigger, DateTimeOffset EvaluatedAt);

    public sealed record InstallationFleetDto(Guid InstallationId, string Freshness, string Consistency, string SupportState, string UpdateState,
        IReadOnlyList<string> Reasons, int NodesInScope, int NodesFresh, IReadOnlyList<ReleaseCountDto> Releases, DateTimeOffset? ValidUntil,
        IReadOnlyList<FleetNodeDto> Nodes, IReadOnlyList<ChangeDto> Changes, IReadOnlyList<RecordedDto> History, string Algorithm,
        int EvidencePolicyRevision, int? LifecyclePolicyRevision, DateTimeOffset EvaluatedAt, StandingDto? Vulnerabilities);

    /// <summary>Known vulnerabilities at one installation (PSCP-172, docs/113).</summary>
    public sealed record StandingDto(string State, IReadOnlyList<string> Affected, IReadOnlyList<string> Undecided, int ToAssess);

    public sealed record StandingTotalsDto(IReadOnlyDictionary<string, int> Installations, IReadOnlyDictionary<string, int> Customers, int Considered, int More);

    public sealed record NamedRef(Guid Id, string Name);

    public sealed record FleetRowDto(Guid InstallationId, string InstallationExternalId, NamedRef Customer, NamedRef Product, string? Channel,
        string Freshness, string Consistency, string SupportState, string UpdateState, IReadOnlyList<string> Reasons, int NodesInScope, int NodesFresh,
        DateTimeOffset? ValidUntil, int? LifecyclePolicyRevision, DateTimeOffset? UpdateDeadline, DateTimeOffset? SupportUntil,
        ReleaseRefDto? RecommendedRelease, string Environment, IReadOnlyList<ReleaseCountDto> Releases, StandingDto? Vulnerabilities);

    public sealed record AdoptionReleaseDto(ReleaseRefDto Release, int Nodes, int Installations, string SupportState, DateTimeOffset? SupportUntil,
        bool Recommended);

    public sealed record AdoptionDto(NamedRef Product, string? Channel, int Installations, int NodesInScope, int NodesKnown,
        ReleaseRefDto? RecommendedRelease, DateTimeOffset? UpdateDeadline, int? LifecyclePolicyRevision, IReadOnlyList<AdoptionReleaseDto> Releases);

    public sealed record FleetDto(int Installations, bool Truncated, int NodesInScope, int NodesFresh, IReadOnlyDictionary<string, int> Freshness,
        IReadOnlyDictionary<string, int> Consistency, IReadOnlyDictionary<string, int> SupportState, IReadOnlyDictionary<string, int> UpdateState,
        IReadOnlyList<AdoptionDto> Adoption, int Backlog, int Matching, IReadOnlyList<FleetRowDto> Items, string? NextCursor, string Algorithm,
        int EvidencePolicyRevision, DateTimeOffset EvaluatedAt, StandingTotalsDto? Vulnerabilities);

    public static IEndpointRouteBuilder MapFleetEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/installations/{installationId:guid}/fleet", async (Guid installationId, FleetEvaluator fleet,
                VulnerabilityStandings standings, AftoryDbContext db,
                CancellationToken ct) =>
            {
                var current = await fleet.CurrentAsync([installationId], ct);
                if (!current.TryGetValue(installationId, out var view))
                {
                    return Problems.NotFound();
                }

                var r = view.Result;
                var changes = await fleet.ChangesAsync(installationId, 50, ct);
                var history = await fleet.HistoryAsync(installationId, 50, ct);
                var nodeNames = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId).ToDictionaryAsync(n => n.Id, n => n.ExternalId, ct);
                var releaseIds = r.Releases.Keys.Concat(changes.SelectMany(c => new[] { c.FromReleaseId, c.ToReleaseId })).Distinct().ToList();
                var releases = await db.Releases.AsNoTracking().Where(x => releaseIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => new ReleaseRefDto(x.Id, x.ExternalId, x.VersionLabel), ct);
                return TypedResults.Ok(new InstallationFleetDto(installationId, W(r.Freshness), W(r.Consistency), W(r.Support), W(r.Update), r.Reasons,
                    r.NodesInScope, r.NodesFresh,
                    [.. r.Releases.OrderByDescending(x => x.Value).Select(x => new ReleaseCountDto(releases[x.Key], x.Value))], r.ValidUntil,
                    [.. r.Nodes.Select(n => new FleetNodeDto(n.NodeId, nodeNames.GetValueOrDefault(n.NodeId, ""), W(n.Freshness),
                        n.ReleaseId is { } id ? releases.GetValueOrDefault(id) : null, W(n.Lifecycle.Support), W(n.Lifecycle.Update)))
                        .OrderBy(n => n.NodeExternalId, StringComparer.Ordinal)],
                    [.. changes.Select(c => new ChangeDto(c.NodeId, nodeNames.GetValueOrDefault(c.NodeId, ""), releases[c.FromReleaseId], releases[c.ToReleaseId],
                        W(c.Kind), c.At))],
                    [.. history.Select(h => new RecordedDto(h.Id, W(h.Freshness), W(h.Consistency), W(h.Support), W(h.Update), h.Reasons, h.NodesInScope,
                        h.NodesFresh, h.LifecyclePolicyRevision, h.Trigger, h.EvaluatedAt))],
                    FleetRules.Algorithm, view.EvidencePolicyRevision, view.LifecyclePolicyRevision, view.EvaluatedAt,
                    ToDto((await standings.ForAsync([installationId], ct)).Installations.GetValueOrDefault(installationId))));
            })
            .WithName("GetInstallationFleet").WithTags("Fleet").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/fleet", async (Guid? productId, Guid? customerId, string? freshness, string? consistency, string? support, string? update,
                string? environment, bool? backlog, string? q, string? sort, bool? desc, string? cursor, int? limit, bool? vulnerabilities, string? vulnerability,
                FleetEvaluator fleet, VulnerabilityStandings standings, AftoryDbContext db, CancellationToken ct) =>
            {
                var bad = Invalid<Freshness>(freshness) ?? Invalid<Consistency>(consistency) ?? Invalid<SupportState>(support)
                    ?? Invalid<UpdateState>(update) ?? Invalid<InstallationEnvironment>(environment)
                    ?? Invalid<VulnerabilityStanding>(vulnerability);
                if (bad is not null)
                {
                    return Problems.BadRequest($"Unknown state '{bad}'.");
                }

                if (q is { Length: > 100 })
                {
                    return Problems.Validation("q", "At most 100 characters.");
                }

                if (sort is not (null or "urgency" or "name" or "customer" or "product"))
                {
                    return Problems.Validation("sort", "One of urgency, name, customer, product.");
                }

                var take = limit ?? 50;
                if (take is < 1 or > 200)
                {
                    return Problems.BadRequest("limit must be between 1 and 200.");
                }

                var offset = 0;
                if (cursor is not null && (Cursor.Decode(cursor, 1) is not [var o] || !int.TryParse(o, out offset) || offset < 0))
                {
                    return Problems.BadRequest("Invalid cursor.");
                }

                var summary = await fleet.SummaryAsync(new FleetFilter(productId, customerId), ct);

                var scope = summary.Items.Select(i => i.InstallationId).ToList();
                // Asked for on its own: it evaluates every known vulnerability, which the other columns do not need.
                var standing = vulnerabilities is true || vulnerability is not null ? await standings.ForAsync(scope, ct) : null;
                var names = await db.Installations.AsNoTracking().Where(i => scope.Contains(i.Id))
                    .Join(db.Customers, i => i.CustomerId, c => c.Id, (i, c) => new { i.Id, i.ExternalId, i.Environment, i.CustomerId, CustomerName = c.Name, CustomerExternalId = c.ExternalId })
                    .ToDictionaryAsync(x => x.Id, ct);
                var productIds = summary.Items.Select(i => i.ProductId).Distinct().ToList();
                var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
                var wanted = q?.Trim() ?? "";
                bool Holds(string text) => text.Contains(wanted, StringComparison.OrdinalIgnoreCase);

                // Totals always cover the whole scope; the filters only narrow the list (docs/04: a gap never hides in a filter).
                var matching = summary.Items.Where(i =>
                    (freshness is null || W(i.Result.Freshness) == freshness) && (consistency is null || W(i.Result.Consistency) == consistency)
                    && (support is null || W(i.Result.Support) == support) && (update is null || W(i.Result.Update) == update)
                    && (environment is null || W(names[i.InstallationId].Environment) == environment)
                    && (vulnerability is null || (standing!.Installations.TryGetValue(i.InstallationId, out var known) && W(known.State) == vulnerability))
                    && (backlog is not true || FleetRollup.InBacklog(i.Result))
                    && (wanted.Length == 0 || Holds(names[i.InstallationId].ExternalId) || Holds(names[i.InstallationId].CustomerName)
                        || Holds(names[i.InstallationId].CustomerExternalId) || Holds(products[i.ProductId]))).ToList();

                // The items come by identifier and the sort is stable, so equal rows keep that order and pages never overlap.
                var text = StringComparer.InvariantCultureIgnoreCase;
                matching = (sort ?? (backlog is true ? "urgency" : "name"), desc is true) switch
                {
                    ("urgency", false) => [.. matching.OrderBy(i => FleetRollup.Urgency(i.Result))],
                    ("urgency", true) => [.. matching.OrderByDescending(i => FleetRollup.Urgency(i.Result))],
                    ("customer", false) => [.. matching.OrderBy(i => names[i.InstallationId].CustomerName, text)],
                    ("customer", true) => [.. matching.OrderByDescending(i => names[i.InstallationId].CustomerName, text)],
                    ("product", false) => [.. matching.OrderBy(i => products[i.ProductId], text)],
                    ("product", true) => [.. matching.OrderByDescending(i => products[i.ProductId], text)],
                    (_, true) => [.. Enumerable.Reverse(matching)],
                    _ => matching,
                };

                var page = matching.Skip(offset).Take(take).ToList();
                var releaseIds = summary.Adoption.SelectMany(a => a.Releases.Select(r => (Guid?)r.ReleaseId).Append(a.RecommendedReleaseId))
                    .Concat(page.Select(i => FleetRollup.RecommendedRelease(i.Result)))
                    .Concat(page.SelectMany(i => i.Result.Releases.Keys.Select(r => (Guid?)r))).OfType<Guid>().Distinct().ToList();
                var releases = await db.Releases.AsNoTracking().Where(x => releaseIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => new ReleaseRefDto(x.Id, x.ExternalId, x.VersionLabel), ct);
                ReleaseRefDto? Ref(Guid? id) => id is { } v ? releases.GetValueOrDefault(v) : null;

                return TypedResults.Ok(new FleetDto(summary.Installations, summary.Truncated, summary.NodesInScope, summary.NodesFresh, summary.Freshness,
                    summary.Consistency, summary.Support, summary.Update,
                    [.. summary.Adoption.Select(a => new AdoptionDto(new NamedRef(a.ProductId, products.GetValueOrDefault(a.ProductId, "")), a.Channel,
                            a.Installations, a.NodesInScope, a.NodesKnown, Ref(a.RecommendedReleaseId), a.UpdateDeadline, a.LifecyclePolicyRevision,
                            [.. a.Releases.Select(r => new AdoptionReleaseDto(releases[r.ReleaseId], r.Nodes, r.Installations, W(r.Support), r.SupportUntil,
                                r.Recommended))]))
                        .OrderBy(a => a.Product.Name, StringComparer.Ordinal).ThenBy(a => a.Channel, StringComparer.Ordinal)],
                    summary.Items.Count(i => FleetRollup.InBacklog(i.Result)), matching.Count,
                    [.. page.Select(i =>
                    {
                        var n = names[i.InstallationId];
                        var r = i.Result;
                        return new FleetRowDto(i.InstallationId, n.ExternalId, new NamedRef(n.CustomerId, n.CustomerName),
                            new NamedRef(i.ProductId, products.GetValueOrDefault(i.ProductId, "")), i.Channel, W(r.Freshness), W(r.Consistency),
                            W(r.Support), W(r.Update), r.Reasons, r.NodesInScope, r.NodesFresh, r.ValidUntil, i.LifecyclePolicyRevision,
                            FleetRollup.UpdateDeadline(r), FleetRollup.SupportUntil(r), Ref(FleetRollup.RecommendedRelease(r)),
                            W(n.Environment), [.. r.Releases.OrderByDescending(x => x.Value).Select(x => new ReleaseCountDto(releases[x.Key], x.Value))],
                            ToDto(standing?.Installations.GetValueOrDefault(i.InstallationId)));
                    })],
                    offset + take < matching.Count ? Cursor.Encode((offset + take).ToString(CultureInfo.InvariantCulture)) : null,
                    FleetRules.Algorithm, summary.EvidencePolicyRevision, summary.EvaluatedAt,
                    standing is null ? null : new StandingTotalsDto(States(standing.InstallationsIn), States(standing.CustomersIn), standing.Considered, standing.More)));
            })
            .WithName("GetFleet").WithTags("Fleet").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static Dictionary<string, int> States(Func<VulnerabilityStanding, int> count) => Enum.GetValues<VulnerabilityStanding>().ToDictionary(W, count);

    private static StandingDto? ToDto(InstallationStanding? s) => s is null ? null : new(W(s.State), s.Affected, s.Undecided, s.ToAssess);

    private static string? Invalid<T>(string? value) where T : struct, Enum =>
        value is null || Enum.GetValues<T>().Any(v => W(v) == value) ? null : value;

    private static string W<T>(T value) where T : struct, Enum => SnakeEnumPublic.ToWire(value);
}
