// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using Aftory.Domain.Environments;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Domain.Upgrades;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Upgrades;

/// <summary>
/// Reads what <see cref="UpgradePaths"/> needs and puts names on its answer (PSCP-185, PSCP-186, docs/115 §6 and §8): what runs
/// comes from the evidence engine, support from the release lifecycle, the rest from the upgrade policy and the facts about
/// the environment. Everything is worked out when somebody asks; nothing is stored and nothing is executed.
/// </summary>
public sealed class UpgradeEvaluator(AftoryDbContext db, UpgradePolicies policies, InstallationEnvironments environments, InstalledBaseRegistry registry, NodeEvaluator evaluator, ITenantScope scope, AuditLog audit, IClock clock)
{
    public const int MaxInstallations = 2000;
    public const int MaxObstacles = 20;
    public const string TargetUnsupported = "target_support_ended";

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Upgrade evaluation used outside a tenant scope.");

    /// <summary>The path of one installation. The target has to be a release of its product; one after its end of support has to be meant.</summary>
    public async Task<Change<(UpgradeAnswer Answer, InstallationUpgrade Installation)>> InstallationAsync(Guid installationId, Guid targetReleaseId, bool allowUnsupported, CancellationToken ct)
    {
        if (await db.Installations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == installationId, ct) is not { } installation)
        {
            return Change.NotFound<(UpgradeAnswer, InstallationUpgrade)>();
        }

        var (context, refusal) = await ContextAsync(installation.ProductId, targetReleaseId, allowUnsupported, ct);
        if (context is null)
        {
            return refusal!.As<UpgradeReadiness, (UpgradeAnswer, InstallationUpgrade)>();
        }

        var data = await DataAsync(context, [installationId], ct);
        return Change.Done((context.Answer(), Evaluate(context, data, data.Installations.Single())));
    }

    /// <summary>The whole base of a product, or of one customer.</summary>
    public async Task<Change<UpgradeReadiness>> ReadinessAsync(Guid productId, Guid targetReleaseId, Guid? customerId, bool allowUnsupported, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return Change.NotFound<UpgradeReadiness>();
        }

        var (context, refusal) = await ContextAsync(productId, targetReleaseId, allowUnsupported, ct);
        if (context is null)
        {
            return refusal!;
        }

        var (ids, truncated) = await InstallationsAsync(productId, customerId, ct);
        return Change.Done(Readiness(context, await DataAsync(context, ids, ct), truncated));
    }

    /// <summary>
    /// What a policy that nobody saved would mean (FR-119, docs/115 §8). The two answers come from one reading of the data. Only
    /// the fact that somebody tried it goes to the audit, not what was tried.
    /// </summary>
    public async Task<Change<UpgradeSimulation>> SimulateAsync(Guid productId, Guid targetReleaseId, UpgradePolicyInput draft, bool allowUnsupported, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return Change.NotFound<UpgradeSimulation>();
        }

        var (context, refusal) = await ContextAsync(productId, targetReleaseId, allowUnsupported, ct);
        if (context is null)
        {
            return refusal!.As<UpgradeReadiness, UpgradeSimulation>();
        }

        var (policy, errors) = await policies.BuildAsync(productId, draft, context.Policy, null, ct);
        if (policy is null)
        {
            return Change.Invalid<UpgradeSimulation>(errors.ToDictionary(e => $"policy.{e.Key}", e => e.Value));
        }

        var after = context with { Policy = policy, Rules = new(policy), Products = await policies.VisibleAsync(ProductsOf(policy).Concat(ProductsOf(context.Policy)), ct) };
        var (ids, truncated) = await InstallationsAsync(productId, null, ct);
        var data = await DataAsync(after, ids, ct);
        var (was, now) = (Readiness(context with { Products = after.Products }, data, truncated), Readiness(after, data, truncated));
        var before = was.Rows.ToDictionary(r => r.InstallationId, r => r.Outcome);
        audit.Add("upgrade_policy.simulated", Tenant, objectType: "product", objectId: productId.ToString(), details: new { targetReleaseId });
        await db.SaveChangesAsync(ct);
        return Change.Done(new UpgradeSimulation(was, now, [.. now.Rows.Where(r => before[r.InstallationId] != r.Outcome)
            .Select(r => new GroupChange(r.InstallationId, r.InstallationExternalId, r.CustomerName, before[r.InstallationId], r.Outcome))]));
    }

    /// <summary>
    /// The bare answers for several targets, with a policy that may name releases nobody registered yet (PSCP-189). The
    /// evidence and the facts are read once.
    /// </summary>
    public async Task<(IReadOnlyDictionary<(Guid Installation, Guid Target), UpgradeResult> Results, bool HiddenProducts)> WaysAsync(Guid productId, UpgradePolicy? policy,
        IReadOnlyCollection<Guid> targets, IReadOnlyCollection<Guid> installationIds, CancellationToken ct)
    {
        var none = new UpgradeReleaseRef(Guid.Empty, "", "");
        var context = new Context(productId, policy, none, new Dictionary<Guid, UpgradeReleaseRef>(), new Dictionary<Guid, DateTimeOffset?>(), await policies.VisibleAsync(ProductsOf(policy), ct), clock.UtcNow);
        var data = await DataAsync(context, installationIds, ct);
        var results = new Dictionary<(Guid, Guid), UpgradeResult>();
        foreach (var row in data.Installations)
        {
            foreach (var (target, result) in UpgradePaths.Evaluate(Input(context, data, row), targets))
            {
                results[(row.Installation.Id, target)] = result;
            }
        }

        return (results, ProductsOf(policy).Any(p => !context.Products.ContainsKey(p)));
    }

    // ---- reading -----------------------------------------------------------------------------------------------------

    private sealed record Context(Guid ProductId, UpgradePolicy? Policy, UpgradeReleaseRef Target, IReadOnlyDictionary<Guid, UpgradeReleaseRef> Releases, IReadOnlyDictionary<Guid, DateTimeOffset?> Support,
        IReadOnlyDictionary<Guid, string> Products, DateTimeOffset At)
    {
        /// <summary>The policy read once for every installation; another policy needs its own.</summary>
        public UpgradeRules Rules { get; init; } = new(Policy);

        public bool SupportEnded(Guid release) => Support.TryGetValue(release, out var until) && until <= At;

        public UpgradeAnswer Answer() => new(Target, SupportEnded(Target.Id), Support.GetValueOrDefault(Target.Id), Policy?.Revision, UpgradePaths.Algorithm, At);
    }

    private sealed record Row(Installation Installation, string CustomerName, TopologyState Servers, IReadOnlyList<(Node Node, Guid? ReleaseId)> Nodes);

    private sealed record Data(IReadOnlyList<Row> Installations, EnvironmentIndex Environment, ILookup<Guid, UpgradeDependency> Dependencies, IReadOnlySet<Guid> InCycle,
        IReadOnlyDictionary<Guid, UpgradeReleaseRef> OtherReleases);

    private async Task<(Context? Context, Change<UpgradeReadiness>? Refusal)> ContextAsync(Guid productId, Guid targetReleaseId, bool allowUnsupported, CancellationToken ct)
    {
        var releases = await UpgradeReleaseRef.ReadAsync(db, db.Releases.Where(r => r.ProductId == productId), ct);
        if (!releases.TryGetValue(targetReleaseId, out var target))
        {
            return (null, Change.Invalid<UpgradeReadiness>("targetReleaseId", "A registered release of this product."));
        }

        var now = clock.UtcNow;
        var support = Support(LifecycleRules.InEffect(await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => p.ProductId == productId).ToListAsync(ct), now));
        if (support.TryGetValue(targetReleaseId, out var until) && until <= now && !allowUnsupported)
        {
            return (null, Change.Conflict<UpgradeReadiness>("Support of this release has ended. Choose a supported one, or say that you mean this one.", TargetUnsupported));
        }

        var policy = await policies.LatestAsync(productId, ct);
        return (new(productId, policy, target, releases, support, await policies.VisibleAsync(ProductsOf(policy), ct), now), null);
    }

    private static IEnumerable<Guid> ProductsOf(UpgradePolicy? policy) => (policy?.Releases ?? []).SelectMany(r => r.Products).Select(p => p.ProductId);

    /// <summary>Until when the producer supports each release: the last date of the channels that list it, null when one of them names no end.</summary>
    private static Dictionary<Guid, DateTimeOffset?> Support(ReleaseLifecyclePolicy? policy) =>
        (policy?.Channels ?? []).SelectMany(c => c.Releases).GroupBy(r => r.ReleaseId).ToDictionary(g => g.Key, g => g.Any(r => r.SupportUntil is null) ? null : g.Max(r => r.SupportUntil));

    private async Task<(IReadOnlyList<Guid> Ids, bool Truncated)> InstallationsAsync(Guid productId, Guid? customerId, CancellationToken ct)
    {
        var ids = await db.Installations.AsNoTracking().Where(i => i.ProductId == productId && i.Status != UnitStatus.Decommissioned && (customerId == null || i.CustomerId == customerId))
            .OrderBy(i => i.ExternalId).ThenBy(i => i.Id).Select(i => i.Id).Take(MaxInstallations + 1).ToListAsync(ct);
        return ([.. ids.Take(MaxInstallations)], ids.Count > MaxInstallations);
    }

    private async Task<Data> DataAsync(Context context, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        // The links of the whole base are read, because a circle can go through installations nobody asked about.
        var links = await db.InstallationLinks.AsNoTracking().Where(l => l.RemovedAt == null).Select(l => new { l.InstallationId, l.UsesInstallationId }).ToListAsync(ct);
        var used = links.Where(l => ids.Contains(l.InstallationId)).Select(l => l.UsesInstallationId).Distinct().ToList();
        var all = ids.Concat(used).Distinct().ToList();
        var installations = await registry.FindInstallationsAsync(all, ct);
        var nodes = await db.Nodes.AsNoTracking().Where(n => all.Contains(n.InstallationId) && n.Status != UnitStatus.Decommissioned).OrderBy(n => n.ExternalId).ToListAsync(ct);
        var evidence = await evaluator.CurrentAsync([.. nodes.Select(n => n.Id)], ct);
        Guid? Runs(Guid node) => evidence.TryGetValue(node, out var e) && e.Result.State == NodeEvidenceState.VerifiedObservation ? e.Result.ReleaseId : null;
        var byInstallation = nodes.ToLookup(n => n.InstallationId, n => (n, Runs(n.Id)));

        var other = installations.Where(x => used.Contains(x.Installation.Id)).ToDictionary(x => x.Installation.Id);
        var dependencies = links.Where(l => other.ContainsKey(l.UsesInstallationId) && other[l.UsesInstallationId].Installation.Status != UnitStatus.Decommissioned).ToLookup(l => l.InstallationId, l =>
        {
            var there = byInstallation[l.UsesInstallationId].Select(n => n.Item2).ToList();
            var view = other[l.UsesInstallationId];
            return new UpgradeDependency(view.Installation.ProductId, l.UsesInstallationId, view.Topology.BlocksFixConfirmation || there.Count == 0 || there.Contains(null) ? null : [.. there.OfType<Guid>().Distinct().Order()]);
        });
        var needed = ProductsOf(context.Policy).Distinct().ToList();
        return new([.. installations.Where(x => ids.Contains(x.Installation.Id)).OrderBy(x => x.CustomerName, StringComparer.Ordinal).ThenBy(x => x.Installation.ExternalId, StringComparer.Ordinal).ThenBy(x => x.Installation.Id)
                .Select(x => new Row(x.Installation, x.CustomerName, x.Topology.State, [.. byInstallation[x.Installation.Id]]))],
            await environments.IndexAsync(ids, ct), dependencies, InstallationLinks.InCycle(links.Select(l => (l.InstallationId, l.UsesInstallationId))),
            needed.Count == 0 ? new Dictionary<Guid, UpgradeReleaseRef>()
                : await UpgradeReleaseRef.ReadAsync(db, db.Releases.Where(r => needed.Contains(r.ProductId)), ct));
    }

    // ---- answering ---------------------------------------------------------------------------------------------------

    private static UpgradeInput Input(Context context, Data data, Row row)
    {
        var id = row.Installation.Id;
        var asked = context.Rules.Components;
        var facts = asked.Select(c => new UpgradeFact(null, c, data.Environment.Read(id, null, c)))
            .Concat(from n in row.Nodes from c in asked where data.Environment.HasNodeFact(id, n.Node.Id, c) select new UpgradeFact(n.Node.Id, c, data.Environment.Read(id, n.Node.Id, c))).ToList();
        return new UpgradeInput(id, context.Target.Id, context.Rules, [.. row.Nodes.Select(n => new UpgradeNode(n.Node.Id, n.Node.Role, n.ReleaseId))], data.Environment.Components, facts,
            [.. data.Dependencies[id]])
        {
            ServersConfirmed = row.Servers == TopologyState.Confirmed,
            HiddenProducts = ProductsOf(context.Policy).Where(p => !context.Products.ContainsKey(p)).ToHashSet(),
        };
    }

    private static InstallationUpgrade Evaluate(Context context, Data data, Row row)
    {
        var (id, input) = (row.Installation.Id, Input(context, data, row));
        var result = UpgradePaths.Evaluate(input);
        IReadOnlyList<PathView> indicative = [];
        if (result.StartUnknown && row.Nodes.Any(n => n.ReleaseId is null && n.Node.DeclaredReleaseId is not null))
        {
            var declared = UpgradePaths.Evaluate(input with { ServersConfirmed = true, Nodes = [.. row.Nodes.Select(n => new UpgradeNode(n.Node.Id, n.Node.Role, n.ReleaseId ?? n.Node.DeclaredReleaseId))] });
            indicative = declared.StartUnknown ? [] : [.. declared.Paths.Select(p => View(context, data, row, p))];
        }

        return new(id, row.Installation.ExternalId, row.Installation.CustomerId, row.CustomerName, SnakeEnumPublic.ToWire(row.Installation.Environment), SnakeEnumPublic.ToWire(result.Outcome),
            SnakeEnumPublic.ToWire(result.NoPath), SnakeEnumPublic.ToWire(result.Basis), result.StartUnknown, SnakeEnumPublic.ToWire(row.Servers), [.. row.Nodes.Where(n => n.ReleaseId is null).Select(n => n.Node.ExternalId)],
            data.InCycle.Contains(id), [.. result.Paths.Select(p => View(context, data, row, p))], indicative, result.InputSha256);
    }

    private static PathView View(Context context, Data data, Row row, UpgradePath path)
    {
        UpgradeReleaseRef Name(Guid id) => context.Releases.GetValueOrDefault(id) ?? new(id, "", "");
        static RangeView Range(ComponentRange r) => new(r.Key, r.Name, r.From, r.Below, r.Versions);
        DependencyView? Product(ProductNeed? need) => need is null ? null
            : context.Products.TryGetValue(need.ProductId, out var name)
                ? new(need.ProductId, name, [.. need.ReleaseIds.Select(r => data.OtherReleases.GetValueOrDefault(r)?.VersionLabel).OfType<string>().Order(StringComparer.Ordinal)])
                : new(null, null, []);
        NeedView Need(NeedFinding n) => new(n.Product is not null ? "product" : n.Need is not null ? "component" : "description", n.Need?.Role,
            n.Alternatives.Count > 0 ? [.. n.Alternatives.Select(a => new AlternativeView(Range(a.Range), SnakeEnumPublic.ToWire(a.Status), SnakeEnumPublic.ToWire(a.Gap), a.Values))]
                : [.. (n.Need?.AnyOf ?? []).Select(a => new AlternativeView(Range(a), SnakeEnumPublic.ToWire(n.Status), SnakeEnumPublic.ToWire(n.Gap), []))],
            Product(n.Product), SnakeEnumPublic.ToWire(n.Status), SnakeEnumPublic.ToWire(n.Gap), SnakeEnumPublic.ToWire(n.Basis))
        {
            Servers = [.. row.Nodes.Where(x => n.Nodes.Contains(x.Node.Id)).Select(x => x.Node.ExternalId)],
        };
        return new(Name(path.FromReleaseId), context.SupportEnded(path.FromReleaseId), context.Support.GetValueOrDefault(path.FromReleaseId), SnakeEnumPublic.ToWire(path.Outcome), SnakeEnumPublic.ToWire(path.NoPath), SnakeEnumPublic.ToWire(path.Basis),
            [.. path.Steps.Select(s => new StepView(Name(s.FromReleaseId), Name(s.ToReleaseId), SnakeEnumPublic.ToWire(s.Transition.Schema), SnakeEnumPublic.ToWire(s.Transition.Reversible),
                s.Transition.Note, SnakeEnumPublic.ToWire(s.Status), context.SupportEnded(s.ToReleaseId), [.. s.Needs.Select(Need)],
                [.. s.Work.Select(w => new WorkView(w.Need.Role, [.. w.Options.Select(o => new WorkOptionView(Range(o.Range), SnakeEnumPublic.ToWire(o.Timing), o.Values))]))]))]);
    }

    private static UpgradeReadiness Readiness(Context context, Data data, bool truncated)
    {
        var rows = data.Installations.Select(i => Evaluate(context, data, i)).ToList();
        var order = Enum.GetValues<UpgradeOutcome>().Select(SnakeEnumPublic.ToWire).ToList();
        Dictionary<string, int> Count(Func<InstallationUpgrade, bool> which) => order.ToDictionary(o => o, o => rows.Count(r => r.Outcome == o && which(r)));

        // Counted once per installation, whatever the number of its servers and steps.
        List<Obstacle> Gather(string status) => [.. rows.SelectMany(r => r.Paths.SelectMany(p => p.Steps).SelectMany(s => s.Needs.Select(n => (Need: n, Release: n.Kind == "description" ? s.To : null)))
                .Where(x => x.Need.Status == status).Select(x => (Key: $"{Key(x.Need)}|{x.Release?.Id}", x.Need, x.Release)).DistinctBy(x => x.Key))
            .GroupBy(x => x.Key).Select(g => (g.First().Need, g.First().Release, g.Key, Count: g.Count())).OrderByDescending(g => g.Count).ThenBy(g => g.Key, StringComparer.Ordinal).Take(MaxObstacles)
            .Select(g => new Obstacle(g.Need.Kind, g.Need.Role, [.. g.Need.AnyOf.Select(a => a.Range)], g.Need.Product, g.Need.Gap, g.Count, g.Release))];
        var gaps = Gather(SnakeEnumPublic.ToWire(NeedStatus.Undecided));
        // Two different things to find out: what runs on a known server, and whether these are all the servers.
        void Before(string kind, int count)
        {
            if (count > 0)
            {
                gaps.Insert(0, new(kind, null, [], null, SnakeEnumPublic.ToWire(EnvironmentGap.Missing), count));
            }
        }

        Before("server_list", rows.Count(r => r.ServerList != SnakeEnumPublic.ToWire(TopologyState.Confirmed)));
        Before("start", rows.Count(r => r.StartUnknown && (r.UnconfirmedNodes.Count > 0 || r.Paths.Count == 0)));

        return new(context.Answer(), Count(_ => true), Count(r => r.Basis == SnakeEnumPublic.ToWire(PathBasis.Declared)), rows.Count, truncated,
            Gather(SnakeEnumPublic.ToWire(NeedStatus.Unmet)), gaps, [.. rows.OrderBy(r => order.IndexOf(r.Outcome))])
        {
            HiddenProducts = ProductsOf(context.Policy).Any(p => !context.Products.ContainsKey(p)),
        };
    }

    private static string Key(NeedView n) =>
        $"{n.Kind}|{n.Role}|{n.Gap}|{n.Product?.ProductId}|{string.Join(',', n.Product?.Versions ?? [])}|{string.Join(';', n.AnyOf.Select(a => $"{a.Range.Key} {Text(a.Range)}").Order(StringComparer.Ordinal))}";

    public static string Text(RangeView r) => new VersionRange(r.From, r.Below, r.Versions).ToString();

    private static string About(NeedView n, StepView s) => n.Kind switch
    {
        "description" => s.To.VersionLabel,
        "product" => Product(n),
        _ => string.Join(" / ", n.AnyOf.Select(a => a.Range.Name)),
    };

    /// <summary>A product outside the reader's access is counted, never named.</summary>
    private static string Product(NeedView n) => n.Product?.ProductName ?? "product";

    private static string On(NeedView n) => n.Servers.Count == 0 ? "" : $" [{string.Join(' ', n.Servers)}]";

    // ---- export ------------------------------------------------------------------------------------------------------

    public static readonly string[] CsvColumns =
    [
        "installation_external_id", "customer", "environment", "outcome", "reason", "basis", "from_releases", "target", "steps", "environment_changes", "missing_data", "unconfirmed_servers", "server_list",
        "policy_revision", "input_sha256", "evaluated_at", "statement",
    ];

    /// <summary>One line per installation; a cell never starts a formula (T-SEC-05).</summary>
    public static string Csv(UpgradeReadiness readiness, IEnumerable<InstallationUpgrade> rows, ReportWords words)
    {
        var csv = new StringBuilder(string.Join(',', CsvColumns)).Append("\r\n");
        foreach (var r in rows)
        {
            var steps = r.Paths.SelectMany(p => p.Steps).ToList();
            string[] cells =
            [
                r.InstallationExternalId, r.CustomerName, r.Environment, r.Outcome, r.StartUnknown ? "start_unknown" : r.NoPath, r.Basis, string.Join(" ", r.Paths.Select(p => p.From.VersionLabel)),
                readiness.Answer.Target.VersionLabel,
                string.Join(" | ", r.Paths.Where(p => p.Steps.Count > 0).Select(p => string.Join(" > ", p.Steps.Select(s => s.From.VersionLabel).Append(p.Steps[^1].To.VersionLabel)))),
                string.Join("; ", steps.SelectMany(s => s.Work).Select(w => string.Join(" / ", w.Options.Select(o => $"{o.Range.Name} {Text(o.Range)} ({o.Timing})")))
                    .Concat(steps.SelectMany(s => s.Needs).Where(n => n is { Kind: "product", Status: "unmet" }).Select(n => $"{Product(n)} {string.Join(" / ", n.Product!.Versions)}")).Distinct()),
                string.Join("; ", steps.SelectMany(s => s.Needs.Where(n => n.Status == "undecided").Select(n => $"{About(n, s)} {n.Gap}{On(n)}")).Distinct()),
                string.Join(' ', r.UnconfirmedNodes), r.ServerList, readiness.Answer.PolicyRevision?.ToString(CultureInfo.InvariantCulture) ?? "", r.InputSha256, ImpactView.Time(readiness.Answer.EvaluatedAt), UpgradeWords.Statement(words),
            ];
            csv.Append(string.Join(',', cells.Select(ImpactView.Cell))).Append("\r\n");
        }

        return csv.ToString();
    }
}
