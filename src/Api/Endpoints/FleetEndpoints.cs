// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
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
        int EvidencePolicyRevision, int? LifecyclePolicyRevision, DateTimeOffset EvaluatedAt);

    public sealed record NamedRef(Guid Id, string Name);

    public sealed record FleetRowDto(Guid InstallationId, string InstallationExternalId, NamedRef Customer, NamedRef Product, string? Channel,
        string Freshness, string Consistency, string SupportState, string UpdateState, IReadOnlyList<string> Reasons, int NodesInScope, int NodesFresh,
        DateTimeOffset? ValidUntil, int? LifecyclePolicyRevision);

    public sealed record FleetDto(int Installations, bool Truncated, IReadOnlyDictionary<string, int> Freshness, IReadOnlyDictionary<string, int> Consistency,
        IReadOnlyDictionary<string, int> SupportState, IReadOnlyDictionary<string, int> UpdateState, IReadOnlyList<FleetRowDto> Items, string Algorithm,
        int EvidencePolicyRevision, DateTimeOffset EvaluatedAt);

    public static IEndpointRouteBuilder MapFleetEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/installations/{installationId:guid}/fleet", async (Guid installationId, FleetEvaluator fleet, AftoryDbContext db,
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
                    FleetRules.Algorithm, view.EvidencePolicyRevision, view.LifecyclePolicyRevision, view.EvaluatedAt));
            })
            .WithName("GetInstallationFleet").WithTags("Fleet").RequireTenant(Roles.All);

        app.MapGet("/api/v1/fleet", async (Guid? productId, Guid? customerId, FleetEvaluator fleet, AftoryDbContext db, CancellationToken ct) =>
            {
                var summary = await fleet.SummaryAsync(new FleetFilter(productId, customerId), ct);
                var ids = summary.Items.Select(i => i.InstallationId).ToList();
                var names = await db.Installations.AsNoTracking().Where(i => ids.Contains(i.Id))
                    .Join(db.Customers, i => i.CustomerId, c => c.Id, (i, c) => new { i.Id, i.ExternalId, i.CustomerId, CustomerName = c.Name, i.ProductId })
                    .Join(db.Products, x => x.ProductId, p => p.Id, (x, p) => new { x.Id, x.ExternalId, x.CustomerId, x.CustomerName, x.ProductId, ProductName = p.Name })
                    .ToDictionaryAsync(x => x.Id, ct);
                return TypedResults.Ok(new FleetDto(summary.Installations, summary.Truncated, summary.Freshness, summary.Consistency, summary.Support,
                    summary.Update,
                    [.. summary.Items.Select(i =>
                    {
                        var n = names[i.InstallationId];
                        var r = i.Result;
                        return new FleetRowDto(i.InstallationId, n.ExternalId, new NamedRef(n.CustomerId, n.CustomerName), new NamedRef(n.ProductId, n.ProductName),
                            i.Channel, W(r.Freshness), W(r.Consistency), W(r.Support), W(r.Update), r.Reasons, r.NodesInScope, r.NodesFresh, r.ValidUntil,
                            i.LifecyclePolicyRevision);
                    })],
                    FleetRules.Algorithm, summary.EvidencePolicyRevision, summary.EvaluatedAt));
            })
            .WithName("GetFleet").WithTags("Fleet").RequireTenant(Roles.All);

        return app;
    }

    private static string W<T>(T value) where T : struct, Enum => SnakeEnumPublic.ToWire(value);
}
