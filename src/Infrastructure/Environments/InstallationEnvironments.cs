// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;
using Aftory.Domain.Environments;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Environments;

public sealed record FactInput(string? ComponentKey, Guid? NodeId, string? Value, bool? Absent, DateTimeOffset? ObservedAt);

/// <summary>One fact of a source, which names records by their external ids.</summary>
public sealed record SourceFactInput(string? InstallationExternalId, string? NodeExternalId, string? ComponentKey, string? Value, bool? Absent, DateTimeOffset? ObservedAt);

/// <summary>What the database keeps: the moment in UTC, to a microsecond. The same fact sent again is then recognised.</summary>
internal static class FactTime
{
    public static DateTimeOffset? Stored(DateTimeOffset? at) => at is { } t ? new DateTimeOffset(t.UtcTicks - (t.UtcTicks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero) : null;
}

public sealed record IngestedFacts(int Recorded, int Unchanged);

/// <summary>What is known about one component of an installation (NodeId null) or of one of its servers.</summary>
public sealed record EnvironmentRow(EnvironmentComponent Component, Guid? NodeId, EnvironmentReading Reading);

/// <summary>Everything about one installation: what counts now, and what was recorded, newest first.</summary>
public sealed record InstallationEnvironmentView(EnvironmentSettings Settings, IReadOnlyList<EnvironmentRow> Rows, IReadOnlyList<EnvironmentComponent> Unknown,
    IReadOnlyList<EnvironmentFact> History, IReadOnlyDictionary<Guid, EnvironmentComponent> Components, IReadOnlyDictionary<Guid, string> Nodes,
    IReadOnlyDictionary<Guid, string> Sources, IReadOnlyDictionary<Guid, string> People)
{
    /// <summary>Components known only for some of the servers in use, with the servers nothing is known about.</summary>
    public IReadOnlyList<(EnvironmentComponent Component, IReadOnlyList<string> Servers)> Incomplete { get; init; } = [];
}

/// <summary>
/// The readings of many installations at once, for conditions and upgrade paths. What was never recorded reads as unknown,
/// and so does everything about a component that was taken off the dictionary.
/// </summary>
public sealed class EnvironmentIndex(IReadOnlyDictionary<Guid, EnvironmentComponent> components, IReadOnlyDictionary<(Guid Installation, Guid? Node, Guid Component), EnvironmentReading> readings)
{
    /// <summary>The components on the dictionary, by id.</summary>
    public IReadOnlyDictionary<Guid, EnvironmentComponent> Components => components;

    /// <summary>The server's own fact comes before the one of the whole installation.</summary>
    public EnvironmentReading Read(Guid installationId, Guid? nodeId, Guid componentId) =>
        !components.ContainsKey(componentId) ? EnvironmentReading.Unknown
        : nodeId is not null && readings.TryGetValue((installationId, nodeId, componentId), out var own) ? own
        : readings.GetValueOrDefault((installationId, null, componentId)) ?? EnvironmentReading.Unknown;

    public bool HasNodeFact(Guid installationId, Guid nodeId, Guid componentId) => readings.ContainsKey((installationId, nodeId, componentId));
}

/// <summary>
/// Facts about the environment of installations (FR-113, PSCP-182, docs/115 §4): entered, imported or sent by an approved
/// source. They feed conditions of known issues and upgrade paths. They are no evidence of a running release: nothing here
/// touches the state of a vulnerability, the fleet or the end of a campaign.
/// </summary>
public sealed partial class InstallationEnvironments(AftoryDbContext db, ITenantScope scope, EnvironmentComponents dictionary, AuditLog audit, Outbox outbox, IClock clock)
{
    public const int MaxItems = 100;
    public const int MaxIngestItems = 500;
    public const int MaxHistory = 200;
    public const string Changed = "installation.environment_changed";

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Installation environments used outside a tenant scope.");

    public async Task<InstallationEnvironmentView?> GetAsync(Guid installationId, CancellationToken ct)
    {
        if (!await db.Installations.AnyAsync(i => i.Id == installationId, ct))
        {
            return null;
        }

        var settings = await dictionary.SettingsAsync(ct);
        var components = await db.EnvironmentComponents.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var nodes = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId).ToDictionaryAsync(n => n.Id, n => n.ExternalId, ct);
        var readings = await ReadingsAsync([installationId], components, settings, ct);
        var history = await db.EnvironmentFacts.AsNoTracking().Where(f => f.InstallationId == installationId)
            .OrderByDescending(f => f.RecordedAt).ThenByDescending(f => f.Id).Take(MaxHistory).ToListAsync(ct);
        var rows = readings.Where(r => components[r.Key.Component].RemovedAt is null)
            .Select(r => new EnvironmentRow(components[r.Key.Component], r.Key.Node, r.Value))
            .OrderBy(r => r.NodeId is null ? "" : nodes.GetValueOrDefault(r.NodeId.Value), StringComparer.Ordinal)
            .ThenBy(r => r.Component.Kind).ThenBy(r => r.Component.Name, StringComparer.Ordinal).ThenBy(r => r.Component.Id).ToList();
        var known = rows.Select(r => r.Component.Id).ToHashSet();
        var used = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId && n.Status != UnitStatus.Decommissioned).Select(n => n.Id).ToListAsync(ct);
        var incomplete = rows.GroupBy(r => r.Component.Id).Where(g => g.All(r => r.NodeId is not null))
            .Select(g => (g.First().Component, Servers: (IReadOnlyList<string>)[.. used.Where(n => g.All(r => r.NodeId != n)).Select(n => nodes[n]).Order(StringComparer.Ordinal)]))
            .Where(x => x.Servers.Count > 0).OrderBy(x => x.Component.Name, StringComparer.Ordinal).ToList();
        var facts = rows.SelectMany(r => r.Reading.Others.Append(r.Reading.Fact!)).Concat(history).ToList();
        var sourceIds = facts.Where(f => f.SourceId is not null).Select(f => f.SourceId!.Value).Distinct().ToList();
        return new(settings, rows,
            [.. components.Values.Where(c => c.RemovedAt is null && !known.Contains(c.Id)).OrderBy(c => c.Kind).ThenBy(c => c.Name, StringComparer.Ordinal)],
            history, components, nodes,
            await db.Sources.AsNoTracking().Where(s => sourceIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct),
            await db.NamesAsync(facts.Select(f => f.RecordedBy), ct))
        { Incomplete = incomplete };
    }

    public async Task<EnvironmentIndex> IndexAsync(IReadOnlyCollection<Guid> installationIds, CancellationToken ct)
    {
        var components = await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null).ToDictionaryAsync(c => c.Id, ct);
        return new(components, components.Count == 0 ? new Dictionary<(Guid, Guid?, Guid), EnvironmentReading>()
            : await ReadingsAsync(installationIds, components, await dictionary.SettingsAsync(ct), ct));
    }

    private async Task<Dictionary<(Guid Installation, Guid? Node, Guid Component), EnvironmentReading>> ReadingsAsync(IReadOnlyCollection<Guid> installationIds,
        Dictionary<Guid, EnvironmentComponent> components, EnvironmentSettings settings, CancellationToken ct)
    {
        var ids = installationIds.Distinct().ToArray();
        // A source that reports every night leaves a long history; only its newest word per component is read. The two
        // orders are those of EnvironmentRules.Read.
        var facts = await db.EnvironmentFacts.FromSql($"""
            SELECT * FROM (
            (SELECT DISTINCT ON (installation_id, node_id, component_id, source_id) * FROM aftory.environment_facts
                WHERE tenant_id = {Tenant} AND installation_id = ANY ({ids}) AND source_id IS NOT NULL
                ORDER BY installation_id, node_id, component_id, source_id, coalesce(observed_at, recorded_at) DESC, recorded_at DESC, id DESC)
            UNION ALL
            (SELECT DISTINCT ON (installation_id, node_id, component_id) * FROM aftory.environment_facts
                WHERE tenant_id = {Tenant} AND installation_id = ANY ({ids}) AND source_id IS NULL
                ORDER BY installation_id, node_id, component_id, recorded_at DESC, id DESC)) AS newest
            """).AsNoTracking().ToListAsync(ct);
        var sourceIds = facts.Where(f => f.SourceId is not null).Select(f => f.SourceId!.Value).Distinct().ToList();
        var active = (await db.Sources.AsNoTracking().Where(s => sourceIds.Contains(s.Id)).ToListAsync(ct))
            .Where(s => SourceDirectory.Permits(s, EvidenceKinds.Environment)).Select(s => s.Id).ToHashSet();
        var entries = (await db.SourceScope.AsNoTracking().Where(e => sourceIds.Contains(e.SourceId) && ids.Contains(e.InstallationId))
            .Select(e => new { e.SourceId, e.InstallationId, e.NodeId }).ToListAsync(ct)).Select(e => (e.SourceId, e.InstallationId, e.NodeId)).ToHashSet();
        bool Trusted(EnvironmentFact f) => f.SourceId is { } s && active.Contains(s)
            && (entries.Contains((s, f.InstallationId, null)) || (f.NodeId is not null && entries.Contains((s, f.InstallationId, f.NodeId))));

        var now = clock.UtcNow;
        return facts.Where(f => components.ContainsKey(f.ComponentId)).GroupBy(f => (f.InstallationId, f.NodeId, f.ComponentId))
            .ToDictionary(g => g.Key, g => EnvironmentRules.Read(g, components[g.Key.ComponentId].Comparison, settings, Trusted, now));
    }

    /// <summary>Facts a person enters for one installation: all of them or none.</summary>
    public async Task<Change<InstallationEnvironmentView>> AddAsync(Guid installationId, IReadOnlyList<FactInput>? items, Guid? actor, CancellationToken ct)
    {
        if (await db.Installations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == installationId, ct) is not { } installation)
        {
            return Change.NotFound<InstallationEnvironmentView>();
        }

        if (installation.Status == UnitStatus.Decommissioned)
        {
            return Change.Conflict<InstallationEnvironmentView>("The installation is decommissioned; nothing more is recorded about its environment.");
        }

        if (items is not { Count: >= 1 and <= MaxItems })
        {
            return Change.Invalid<InstallationEnvironmentView>("items", $"Between 1 and {MaxItems} facts.");
        }

        var now = clock.UtcNow;
        var keys = items.Select(i => i.ComponentKey?.Trim()).Where(k => k is not null).Distinct().ToList();
        var components = await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null && keys.Contains(c.Key)).ToDictionaryAsync(c => c.Key, c => c.Id, ct);
        var nodes = (await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId).Select(n => n.Id).ToListAsync(ct)).ToHashSet();
        var errors = new Dictionary<string, string>();
        var seen = new HashSet<(Guid?, string)>();
        foreach (var (item, i) in items.Select((item, i) => (item, i)))
        {
            Check(errors, $"items[{i}].", item.ComponentKey, components.ContainsKey(item.ComponentKey?.Trim() ?? ""), item.Value, item.Absent, item.ObservedAt, now);
            if (item.NodeId is { } node && !nodes.Contains(node))
            {
                errors[$"items[{i}].nodeId"] = "Not a server of this installation.";
            }

            if (item.ComponentKey is not null && !seen.Add((item.NodeId, item.ComponentKey.Trim())))
            {
                errors[$"items[{i}].componentKey"] = "The same component appears twice.";
            }
        }

        if (errors.Count > 0)
        {
            return Change.Invalid<InstallationEnvironmentView>(errors);
        }

        foreach (var item in items)
        {
            db.EnvironmentFacts.Add(new EnvironmentFact
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                InstallationId = installationId,
                NodeId = item.NodeId,
                ComponentId = components[item.ComponentKey!.Trim()],
                Value = item.Absent == true ? null : item.Value!.Trim(),
                Origin = FactOrigin.Manual,
                ObservedAt = FactTime.Stored(item.ObservedAt),
                RecordedAt = now,
                RecordedBy = actor,
            });
        }

        audit.Add("installation_environment.recorded", Tenant, objectType: "installation", objectId: installationId.ToString(), details: new { facts = items.Count, origin = "manual" });
        outbox.Add(Changed, Tenant, new { installationIds = new[] { installationId } });
        await db.SaveChangesAsync(ct);
        return Change.Done((await GetAsync(installationId, ct))!);
    }

    /// <summary>
    /// Facts of a source, all or none: only an active source with the kind "environment", only installations and servers in
    /// its scope, and always with the time of observation. The same fact sent again changes nothing.
    /// </summary>
    public async Task<Change<IngestedFacts>> IngestAsync(Source source, IReadOnlyList<SourceFactInput>? items, CancellationToken ct)
    {
        if (items is not { Count: >= 1 and <= MaxIngestItems })
        {
            return Change.Invalid<IngestedFacts>("items", $"Between 1 and {MaxIngestItems} facts.");
        }

        var now = clock.UtcNow;
        var keys = items.Select(i => i.ComponentKey?.Trim()).Where(k => k is not null).Distinct().ToList();
        var components = await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null && keys.Contains(c.Key)).ToDictionaryAsync(c => c.Key, c => c.Id, ct);
        var names = items.Select(i => i.InstallationExternalId).Where(n => n is not null).Distinct().ToList();
        // What is outside the scope reads the same as what does not exist: a source learns nothing about other installations.
        var entries = await (from e in db.SourceScope.AsNoTracking()
                             where e.SourceId == source.Id
                             join i in db.Installations.AsNoTracking() on e.InstallationId equals i.Id
                             where names.Contains(i.ExternalId) && i.Status != UnitStatus.Decommissioned
                             select new { i.Id, i.ExternalId, e.NodeId }).ToListAsync(ct);
        var installations = entries.GroupBy(e => e.ExternalId).ToDictionary(g => g.Key, g => (g.First().Id, Whole: g.Any(e => e.NodeId is null), Nodes: g.Select(e => e.NodeId).ToHashSet()), StringComparer.Ordinal);
        var ids = installations.Values.Select(i => i.Id).ToList();
        var nodes = (await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId)).Select(n => new { n.Id, n.InstallationId, n.ExternalId }).ToListAsync(ct))
            .ToDictionary(n => (n.InstallationId, n.ExternalId), n => n.Id);
        var mapped = (await (from m in db.SourceNodeIdentities.AsNoTracking()
                             where m.SourceId == source.Id && m.RemovedAt == null
                             join n in db.Nodes.AsNoTracking() on m.NodeId equals n.Id
                             where ids.Contains(n.InstallationId)
                             select new { m.ExternalRef, n.Id, n.InstallationId }).ToListAsync(ct)).ToDictionary(m => (m.InstallationId, m.ExternalRef), m => m.Id);

        var errors = new Dictionary<string, string>();
        var facts = new List<EnvironmentFact>();
        foreach (var (item, i) in items.Select((item, i) => (item, i)))
        {
            Check(errors, $"items[{i}].", item.ComponentKey, components.ContainsKey(item.ComponentKey?.Trim() ?? ""), item.Value, item.Absent, item.ObservedAt, now);
            if (item.ObservedAt is null)
            {
                errors[$"items[{i}].observedAt"] = "Required: a source says when it saw this.";
            }

            if (!installations.TryGetValue(item.InstallationExternalId ?? "", out var installation) || (item.NodeExternalId is null && !installation.Whole))
            {
                errors[$"items[{i}].installationExternalId"] = "Not in the scope of this source.";
                continue;
            }

            Guid? node = null;
            if (item.NodeExternalId is { } name)
            {
                node = mapped.TryGetValue((installation.Id, name), out var own) ? own : nodes.TryGetValue((installation.Id, name), out var listed) ? listed : null;
                if (node is null || (!installation.Whole && !installation.Nodes.Contains(node)))
                {
                    errors[$"items[{i}].nodeExternalId"] = "Not in the scope of this source.";
                    continue;
                }
            }

            if (errors.Count == 0)
            {
                facts.Add(new EnvironmentFact
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = Tenant,
                    InstallationId = installation.Id,
                    NodeId = node,
                    ComponentId = components[item.ComponentKey!.Trim()],
                    Value = item.Absent == true ? null : item.Value!.Trim(),
                    Origin = FactOrigin.Source,
                    SourceId = source.Id,
                    ObservedAt = FactTime.Stored(item.ObservedAt),
                    RecordedAt = now,
                });
            }
        }

        if (errors.Count > 0)
        {
            return Change.Invalid<IngestedFacts>(errors);
        }

        // One batch of a source at a time, so that the same batch sent twice at once is still recorded once.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"environment:" + source.Id}, 0))", ct);
        var times = facts.Select(f => f.ObservedAt).Distinct().ToList();
        var there = (await db.EnvironmentFacts.AsNoTracking().Where(f => f.SourceId == source.Id && ids.Contains(f.InstallationId) && times.Contains(f.ObservedAt))
                .Select(f => new { f.InstallationId, f.NodeId, f.ComponentId, f.Value, f.ObservedAt }).ToListAsync(ct))
            .Select(f => (f.InstallationId, f.NodeId, f.ComponentId, f.Value, f.ObservedAt)).ToHashSet();
        var fresh = facts.Where(f => there.Add((f.InstallationId, f.NodeId, f.ComponentId, f.Value, f.ObservedAt))).ToList();
        if (fresh.Count > 0)
        {
            db.EnvironmentFacts.AddRange(fresh);
            outbox.Add(Changed, Tenant, new { installationIds = fresh.Select(f => f.InstallationId).Distinct() });
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return Change.Done(new IngestedFacts(fresh.Count, facts.Count - fresh.Count));
    }

    private static void Check(Dictionary<string, string> errors, string at, string? key, bool known, string? value, bool? absent, DateTimeOffset? observedAt, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(key) || !known)
        {
            errors[at + "componentKey"] = "Not on the dictionary of environment components.";
        }

        if (absent == true ? value is not null : string.IsNullOrWhiteSpace(value))
        {
            errors[at + "value"] = "Give the version, or say that the component is absent, not both.";
        }
        else if (value is not null && !IsVersion(value.Trim()))
        {
            errors[at + "value"] = "A version has 1–100 characters: letters, digits, spaces and . _ + ~ ( ) -. No addresses, names of machines or connection settings.";
        }

        if (observedAt > now + InstalledBaseRegistry.ClockSkew)
        {
            errors[at + "observedAt"] = "Cannot be in the future.";
        }
    }

    /// <summary>Characters of versions only: an address, a path or a connection string does not pass.</summary>
    public static bool IsVersion(string value) => VersionPattern().IsMatch(value);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 ._+~()\-]{0,99}$")]
    private static partial Regex VersionPattern();
}
