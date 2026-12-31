// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Environments;

namespace Aftory.Domain.Upgrades;

/// <summary>Where an installation stands on the way to a release, from the one that needs the most attention (docs/115 §6.4).</summary>
public enum UpgradeOutcome
{
    /// <summary>The producer allowed no way there.</summary>
    NoConfirmedPath = 1,
    InsufficientData,
    EnvironmentFirst,
    ViaIntermediate,
    Direct,
    AtTarget,
}

public enum NoPathReason
{
    None = 1,
    /// <summary>Every way that anybody wrote down goes through a transition the producer forbade.</summary>
    Forbidden,
    /// <summary>Nobody wrote down a way. That is work for the producer, not for the customer.</summary>
    NotDescribed,
}

public enum NeedStatus
{
    Met = 1,
    Unmet,
    Undecided,
}

/// <summary>What the answer stands on: only confirmed data, or also something a person or a file said.</summary>
public enum PathBasis
{
    Confirmed = 1,
    Declared,
}

/// <summary>When to change the environment so that nothing that runs now stops (docs/115 §6.5).</summary>
public enum WorkTiming
{
    /// <summary>A version suits the present release and the next one.</summary>
    Before = 1,
    /// <summary>No version suits both: the change and the upgrade go together.</summary>
    Together,
    /// <summary>Nobody described what the present release needs: check first.</summary>
    Check,
}

public sealed record UpgradeNode(Guid Id, string? Role, Guid? ReleaseId);

/// <summary>What is known about a component on a server, or on the whole installation (null).</summary>
public sealed record UpgradeFact(Guid? NodeId, Guid ComponentId, EnvironmentReading Reading);

/// <summary>An installation of another product that this one uses, with the releases confirmed there; not all confirmed: null.</summary>
public sealed record UpgradeDependency(Guid ProductId, Guid InstallationId, IReadOnlyList<Guid>? ReleaseIds);

/// <summary>
/// A policy read once for many installations: its steps and needs by release, the components it asks about and its checksum.
/// A policy with fifty releases is asked thousands of times for one screen, so nothing of it is worked out twice.
/// </summary>
public sealed class UpgradeRules
{
    public UpgradeRules(UpgradePolicy? policy)
    {
        var transitions = (policy?.Transitions ?? []).OrderBy(t => t.ToReleaseId).ToList();
        Allowed = transitions.Where(t => t.Rule == TransitionRule.Allowed).ToLookup(t => t.FromReleaseId);
        Written = transitions.ToLookup(t => t.FromReleaseId);
        Requirements = (policy?.Releases ?? []).ToDictionary(r => r.ReleaseId);
        Products = Requirements.Values.SelectMany(r => r.Products).Select(p => p.ProductId).ToHashSet();
        Components = [.. Requirements.Values.SelectMany(r => r.Needs).SelectMany(n => n.AnyOf).Select(a => a.ComponentId).Distinct().Order()];
        static string Range(ComponentRange r) => $"{r.ComponentId}[{r.From}|{r.Below}|{string.Join('|', (r.Versions ?? []).Order(StringComparer.Ordinal))}]";
        var lines = new List<string>();
        foreach (var r in Requirements.Values)
        {
            lines.Add($"release {r.ReleaseId} {r.Complete}");
            lines.AddRange(r.Needs.Select(n => $"need {r.ReleaseId} {n.Role} {string.Join(" or ", n.AnyOf.Select(Range).Order(StringComparer.Ordinal))}"));
            lines.AddRange(r.Products.Select(p => $"product {r.ReleaseId} {p.ProductId} {string.Join(' ', p.ReleaseIds.Order())}"));
        }

        lines.AddRange(transitions.Select(t => $"transition {t.FromReleaseId} {t.ToReleaseId} {t.Rule} {t.Schema} {t.Reversible} {t.Note}"));
        Sha256 = UpgradePaths.Sha(lines);
    }

    public ILookup<Guid, ReleaseTransition> Allowed { get; }
    public ILookup<Guid, ReleaseTransition> Written { get; }
    public IReadOnlyDictionary<Guid, ReleaseRequirements> Requirements { get; }
    /// <summary>The components some release asks about; facts about others change nothing.</summary>
    public IReadOnlyList<Guid> Components { get; }
    /// <summary>The products some release needs; links to others change nothing.</summary>
    public IReadOnlySet<Guid> Products { get; }
    public string Sha256 { get; }
}

/// <summary>Everything a path depends on. The order of the lists does not matter.</summary>
public sealed record UpgradeInput(Guid InstallationId, Guid TargetReleaseId, UpgradeRules Rules, IReadOnlyList<UpgradeNode> Nodes,
    IReadOnlyDictionary<Guid, EnvironmentComponent> Components, IReadOnlyList<UpgradeFact> Facts, IReadOnlyList<UpgradeDependency> Dependencies)
{
    /// <summary>
    /// False when nobody confirmed the list of servers, the confirmation ended or a server is missing from it: another server
    /// may run anything, so the start is not known (FR-022, docs/29).
    /// </summary>
    public bool ServersConfirmed { get; init; } = true;

    /// <summary>Products the reader may not see. Their need stays open and names nothing, so the answer gives nothing away.</summary>
    public IReadOnlySet<Guid> HiddenProducts { get; init; } = new HashSet<Guid>();
}

/// <summary>One alternative of a need with what was found: the versions there ("" for an absent component) and why it is not decided.</summary>
public sealed record AlternativeFinding(ComponentRange Range, NeedStatus Status, EnvironmentGap Gap, IReadOnlyList<string> Values);

/// <summary>A need compared with the installation. <c>Need</c> or <c>Product</c> is set; neither when the list itself is not complete.</summary>
public sealed record NeedFinding(ReleaseNeed? Need, ProductNeed? Product, NeedStatus Status, EnvironmentGap Gap, PathBasis Basis, IReadOnlyList<AlternativeFinding> Alternatives)
{
    /// <summary>The servers that keep the need open or do not meet it; empty when that is every server it asks about.</summary>
    public IReadOnlyList<Guid> Nodes { get; init; } = [];
}

/// <summary>What to change in the environment, and when. One of the options is enough.</summary>
public sealed record EnvironmentWork(ReleaseNeed Need, IReadOnlyList<WorkOption> Options);

/// <summary>A version to change to: for "before" it is the part that suits both releases.</summary>
public sealed record WorkOption(ComponentRange Range, WorkTiming Timing, IReadOnlyList<string> Values);

public sealed record UpgradeStep(Guid FromReleaseId, Guid ToReleaseId, ReleaseTransition Transition, NeedStatus Status, IReadOnlyList<NeedFinding> Needs, IReadOnlyList<EnvironmentWork> Work);

/// <summary>The way from one release that runs there.</summary>
public sealed record UpgradePath(Guid FromReleaseId, UpgradeOutcome Outcome, NoPathReason NoPath, PathBasis Basis, IReadOnlyList<UpgradeStep> Steps);

public sealed record UpgradeResult(UpgradeOutcome Outcome, NoPathReason NoPath, PathBasis Basis, bool StartUnknown, IReadOnlyList<UpgradePath> Paths, string InputSha256);

/// <summary>
/// Finds the way of one installation to a release (FR-116, FR-117, PSCP-185, docs/115 §6). A pure function: the same input
/// gives the same answer and the same checksum, whatever the order of the records. It walks only transitions a person
/// allowed, reads nothing from version numbers, and executes nothing.
/// </summary>
public static class UpgradePaths
{
    public const string Algorithm = "upgrade-path-v1";

    public static UpgradeResult Evaluate(UpgradeInput input) => Evaluate(input, [input.TargetReleaseId])[input.TargetReleaseId];

    /// <summary>The ways to several releases; what the installation has is compared with each release once.</summary>
    public static IReadOnlyDictionary<Guid, UpgradeResult> Evaluate(UpgradeInput input, IReadOnlyCollection<Guid> targets)
    {
        var data = Checksum(input);
        var walker = new Walker(input);
        return targets.Distinct().ToDictionary(t => t, t => Evaluate(input, walker, t, Sha([Algorithm, data, $"target {t}"])));
    }

    private static UpgradeResult Evaluate(UpgradeInput input, Walker walker, Guid target, string sha)
    {
        // Without a confirmed release on every server of a confirmed list the start is not known, even when some servers are at the target.
        var unknown = !input.ServersConfirmed || input.Nodes.Count == 0 || input.Nodes.Any(n => n.ReleaseId is null);
        var starts = input.Nodes.Select(n => n.ReleaseId).OfType<Guid>().Distinct().Order().ToList();
        var paths = starts.Select(s => walker.From(s, target)).ToList();
        if (unknown)
        {
            return new(UpgradeOutcome.InsufficientData, NoPathReason.None, PathBasis.Confirmed, true, paths, sha);
        }

        var worst = paths.OrderBy(p => p.Outcome).ThenBy(p => p.NoPath).First();
        return new(worst.Outcome, worst.NoPath, paths.Any(p => p.Basis == PathBasis.Declared) ? PathBasis.Declared : PathBasis.Confirmed, false, paths, sha);
    }

    internal static string Sha(IEnumerable<string> lines) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines.Order(StringComparer.Ordinal)))));

    /// <summary>SHA-256 of the sorted input without the target: what was decided, what runs, and only the facts the policy asks about.</summary>
    private static string Checksum(UpgradeInput input)
    {
        var lines = new List<string> { $"installation {input.InstallationId}", $"servers {(input.ServersConfirmed ? "confirmed" : "unconfirmed")}", $"policy {input.Rules.Sha256}" };
        var asked = input.Rules.Components.ToHashSet();
        lines.AddRange(input.Nodes.Select(n => $"server {n.Id} {n.Role} {n.ReleaseId}"));
        lines.AddRange(asked.Select(c => $"component {c} {(input.Components.TryGetValue(c, out var x) ? x.Comparison.ToString() : "removed")}"));
        lines.AddRange(input.Facts.Where(f => asked.Contains(f.ComponentId)).Select(f => $"fact {f.NodeId} {f.ComponentId} {f.Reading.Class} {(f.Reading.Usable ? "" : f.Reading.Reason)} {(f.Reading.Fact is { } x ? x.Value ?? "(absent)" : "")}"));
        lines.AddRange(input.Dependencies.Where(d => input.Rules.Products.Contains(d.ProductId)).Select(d => $"uses {d.ProductId} {d.InstallationId} {(d.ReleaseIds is { } ids ? string.Join(' ', ids.Order()) : "unconfirmed")}"));
        lines.AddRange(input.HiddenProducts.Select(p => $"hidden {p}"));
        return Sha(lines);
    }

    private sealed class Walker(UpgradeInput input)
    {
        private readonly Dictionary<(Guid?, Guid), EnvironmentReading> _facts = input.Facts.ToDictionary(f => (f.NodeId, f.ComponentId), f => f.Reading);
        private readonly List<UpgradeNode> _nodes = [.. input.Nodes.OrderBy(n => n.Id)];
        private readonly Dictionary<Guid, (NeedStatus Status, IReadOnlyList<NeedFinding> Needs)> _checked = [];

        public UpgradePath From(Guid start, Guid target)
        {
            if (start == target)
            {
                return new(start, UpgradeOutcome.AtTarget, NoPathReason.None, PathBasis.Confirmed, []);
            }

            // First only steps whose needs are met, then also those the environment does not suit yet, then the open ones.
            foreach (var worst in new[] { NeedStatus.Met, NeedStatus.Unmet, NeedStatus.Undecided })
            {
                if (Shortest(start, target, input.Rules.Allowed, t => Check(t.ToReleaseId).Status <= worst) is not { } way)
                {
                    continue;
                }

                var steps = Steps(way);
                return new(start, worst switch
                {
                    NeedStatus.Met => steps.Count == 1 ? UpgradeOutcome.Direct : UpgradeOutcome.ViaIntermediate,
                    NeedStatus.Unmet => UpgradeOutcome.EnvironmentFirst,
                    _ => UpgradeOutcome.InsufficientData,
                }, NoPathReason.None, steps.SelectMany(s => s.Needs).Any(n => n.Basis == PathBasis.Declared) ? PathBasis.Declared : PathBasis.Confirmed, steps);
            }

            return new(start, UpgradeOutcome.NoConfirmedPath, Shortest(start, target, input.Rules.Written, _ => true) is null ? NoPathReason.NotDescribed : NoPathReason.Forbidden, PathBasis.Confirmed, []);
        }

        /// <summary>Breadth first over sorted neighbours: the fewest steps, and among equals the one with the lowest ids.</summary>
        private static List<ReleaseTransition>? Shortest(Guid start, Guid target, ILookup<Guid, ReleaseTransition> edges, Func<ReleaseTransition, bool> passable)
        {
            var reached = new Dictionary<Guid, ReleaseTransition?> { [start] = null };
            var queue = new Queue<Guid>([start]);
            while (queue.TryDequeue(out var at))
            {
                foreach (var t in edges[at])
                {
                    if (reached.ContainsKey(t.ToReleaseId) || !passable(t))
                    {
                        continue;
                    }

                    reached[t.ToReleaseId] = t;
                    if (t.ToReleaseId == target)
                    {
                        var way = new List<ReleaseTransition>();
                        for (var step = t; step is not null; step = reached[step.FromReleaseId])
                        {
                            way.Add(step);
                        }

                        way.Reverse();
                        return way;
                    }

                    queue.Enqueue(t.ToReleaseId);
                }
            }

            return null;
        }

        private List<UpgradeStep> Steps(List<ReleaseTransition> way)
        {
            var steps = new List<UpgradeStep>();
            var planned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in way)
            {
                var (status, needs) = Check(t.ToReleaseId);
                var work = new List<EnvironmentWork>();
                foreach (var need in needs.Where(n => n is { Need: not null, Status: NeedStatus.Unmet }))
                {
                    // What an earlier step already asks for is not asked for twice.
                    var same = $"{need.Need!.Role}|{string.Join('|', need.Need.AnyOf.Select(a => a.ComponentId + a.Range().ToString()).Order(StringComparer.Ordinal))}";
                    if (planned.Add(same))
                    {
                        work.Add(new(need.Need, [.. need.Alternatives.Select(a => Option(t.FromReleaseId, need.Need, a))]));
                    }
                }

                steps.Add(new(t.FromReleaseId, t.ToReleaseId, t, status, needs, work));
            }

            return steps;
        }

        /// <summary>Compares what the next release needs with what the present one needs, so that a change does not stop what runs now.</summary>
        private WorkOption Option(Guid present, ReleaseNeed asked, AlternativeFinding wanted)
        {
            var (next, role) = (wanted.Range, asked.Role);
            if (!input.Rules.Requirements.TryGetValue(present, out var described) || !described.Complete || !input.Components.TryGetValue(next.ComponentId, out var component))
            {
                return new(next, WorkTiming.Check, wanted.Values);
            }

            var there = described.Needs.Where(n => n.Role is null || role is null || string.Equals(n.Role, role, StringComparison.OrdinalIgnoreCase)).ToList();
            // The present release needs what this one would replace, and does not name the replacement: it may stop working.
            var replaced = asked.AnyOf.Select(a => a.ComponentId).Where(c => c != next.ComponentId).ToHashSet();
            if (there.Any(n => n.AnyOf.All(a => a.ComponentId != next.ComponentId) && n.AnyOf.Any(a => replaced.Contains(a.ComponentId))))
            {
                return new(next, WorkTiming.Check, wanted.Values);
            }

            // Needs of the present release about the same component; one of another component alone says nothing about this one.
            var now = there.Where(n => n.AnyOf.Any(a => a.ComponentId == next.ComponentId)).ToList();
            var both = next;
            foreach (var need in now)
            {
                var shared = need.AnyOf.Where(a => a.ComponentId == next.ComponentId).Select(a => Shared(component.Comparison, both, a)).ToList();
                if (shared.OfType<ComponentRange>().FirstOrDefault() is { } common)
                {
                    both = common;
                }
                else if (need.AnyOf.All(a => a.ComponentId == next.ComponentId))
                {
                    var open = need.AnyOf.Any(a => VersionRange.Overlap(component.Comparison, both.Range(), a.Range()) is null);
                    return new(next, open ? WorkTiming.Check : WorkTiming.Together, wanted.Values);
                }
                else
                {
                    // The present release may be running with the other alternative; a person has to look.
                    return new(next, WorkTiming.Check, wanted.Values);
                }
            }

            return new(both, WorkTiming.Before, wanted.Values);
        }

        private static ComponentRange? Shared(VersionComparison comparison, ComponentRange a, ComponentRange b)
        {
            if (VersionRange.Overlap(comparison, a.Range(), b.Range()) != true)
            {
                return null;
            }

            if (a.Versions is { Count: > 0 } || b.Versions is { Count: > 0 })
            {
                var (listed, other) = a.Versions is { Count: > 0 } ? (a, b) : (b, a);
                return a with { From = null, Below = null, Versions = [.. listed.Versions!.Where(v => other.Range().Holds(comparison, v) == true)] };
            }

            return a with
            {
                From = a.From is null ? b.From : b.From is null ? a.From : EnvironmentRules.Compare(comparison, a.From, b.From) >= 0 ? a.From : b.From,
                Below = a.Below is null ? b.Below : b.Below is null ? a.Below : EnvironmentRules.Compare(comparison, a.Below, b.Below) <= 0 ? a.Below : b.Below,
            };
        }

        private (NeedStatus Status, IReadOnlyList<NeedFinding> Needs) Check(Guid release)
        {
            if (_checked.TryGetValue(release, out var known))
            {
                return known;
            }

            var needs = new List<NeedFinding>();
            var described = input.Rules.Requirements.GetValueOrDefault(release);
            if (described is not null)
            {
                needs.AddRange(described.Needs.Select(Judge));
                needs.AddRange(described.Products.OrderBy(p => p.ProductId).Select(Judge));
            }

            if (described?.Complete != true)
            {
                needs.Add(new(null, null, NeedStatus.Undecided, EnvironmentGap.RequirementsIncomplete, PathBasis.Confirmed, []));
            }

            // One open question keeps the step open, also when something else is certainly not met.
            var status = needs.Count == 0 ? NeedStatus.Met : needs.Max(n => n.Status);
            return _checked[release] = (status, needs);
        }

        private NeedFinding Judge(ReleaseNeed need)
        {
            var asked = need.Role is null ? _nodes : [.. _nodes.Where(n => string.Equals(n.Role, need.Role, StringComparison.OrdinalIgnoreCase))];
            if (need.Role is not null && _nodes.Any(n => string.IsNullOrWhiteSpace(n.Role)))
            {
                return new(need, null, NeedStatus.Undecided, EnvironmentGap.RoleUnknown, PathBasis.Confirmed, []);
            }

            if (need.Role is not null && asked.Count == 0)
            {
                return new(need, null, NeedStatus.Met, EnvironmentGap.None, PathBasis.Confirmed, []); // no server in that role, nothing to ask of it
            }

            var judged = need.AnyOf.Select(a => Judge(a, asked)).ToList();
            var status = judged.Min(j => j.Finding.Status) == NeedStatus.Met ? NeedStatus.Met : judged.Max(j => j.Finding.Status);
            // The word a person gave matters only where the answer stands on it.
            var decisive = status == NeedStatus.Met ? judged.Where(j => j.Finding.Status == NeedStatus.Met) : judged;
            var basis = status == NeedStatus.Met ? (decisive.All(j => j.Declared) ? PathBasis.Declared : PathBasis.Confirmed) : decisive.Any(j => j.Declared) ? PathBasis.Declared : PathBasis.Confirmed;
            return new(need, null, status, status == NeedStatus.Undecided ? judged.First(j => j.Finding.Status == NeedStatus.Undecided).Finding.Gap : EnvironmentGap.None, basis, [.. judged.Select(j => j.Finding)])
            {
                Nodes = status == NeedStatus.Met ? [] : Behind(need, asked, status),
            };
        }

        /// <summary>The servers on which no alternative is met, when they are not all of them. Undecided: those with an open question.</summary>
        private List<Guid> Behind(ReleaseNeed need, List<UpgradeNode> asked, NeedStatus status)
        {
            List<bool?> Of(UpgradeNode n) => [.. need.AnyOf.Select(a => input.Components.TryGetValue(a.ComponentId, out var c) && Reading(n, a.ComponentId) is { Usable: true } r ? a.Range().Holds(c.Comparison, r.Fact!.Value) : null)];
            var behind = asked.Where(n => Of(n) is var of && !of.Contains(true) && (status == NeedStatus.Unmet || of.Contains(null))).Select(n => n.Id).ToList();
            return behind.Count == asked.Count ? [] : behind;
        }

        /// <summary>A server reads its own fact, or the one of the whole installation.</summary>
        private EnvironmentReading Reading(UpgradeNode node, Guid component) =>
            _facts.GetValueOrDefault((node.Id, component)) ?? _facts.GetValueOrDefault((null, component)) ?? EnvironmentReading.Unknown;

        private (AlternativeFinding Finding, bool Declared) Judge(ComponentRange range, IReadOnlyList<UpgradeNode> asked)
        {
            if (!input.Components.TryGetValue(range.ComponentId, out var component))
            {
                return (new(range, NeedStatus.Undecided, EnvironmentGap.ComponentRemoved, []), false);
            }

            var readings = asked.Select(n => Reading(n, range.ComponentId)).DefaultIfEmpty(_facts.GetValueOrDefault((null, range.ComponentId)) ?? EnvironmentReading.Unknown).Distinct().ToList();
            var values = readings.Where(r => r.Fact is not null).Select(r => r.Fact!.Value ?? "").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var inside = readings.Select(r => (Reading: r, Holds: r.Usable ? range.Range().Holds(component.Comparison, r.Fact!.Value) : null)).ToList();
            var open = inside.Where(i => i.Holds is null).Select(i => EnvironmentGaps.Of(i.Reading)).OrderBy(g => g).ToList();
            var declared = inside.Any(i => i.Reading.Class == FactClass.Declared);
            return open.Count > 0
                ? (new(range, NeedStatus.Undecided, open.FirstOrDefault(g => g != EnvironmentGap.None) is var gap and not 0 ? gap : EnvironmentGap.NotComparable, values), declared)
                : (new(range, inside.All(i => i.Holds == true) ? NeedStatus.Met : NeedStatus.Unmet, EnvironmentGap.None, values), declared);
        }

        private NeedFinding Judge(ProductNeed need)
        {
            var used = input.Dependencies.Where(d => d.ProductId == need.ProductId).ToList();
            var (status, gap) = input.HiddenProducts.Contains(need.ProductId) ? (NeedStatus.Undecided, EnvironmentGap.OutsideAccess)
                : used.Count == 0 ? (NeedStatus.Undecided, EnvironmentGap.NotLinked)
                : used.Any(d => d.ReleaseIds is null or { Count: 0 }) ? (NeedStatus.Undecided, EnvironmentGap.DependencyUnconfirmed)
                : used.All(d => d.ReleaseIds!.All(need.ReleaseIds.Contains)) ? (NeedStatus.Met, EnvironmentGap.None) : (NeedStatus.Unmet, EnvironmentGap.None);
            return new(null, need, status, gap, PathBasis.Confirmed, []);
        }
    }
}
