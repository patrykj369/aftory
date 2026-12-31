// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;

namespace Aftory.Infrastructure.InstalledBase;

/// <summary>What the database holds for the identifiers named in an import.</summary>
public sealed record ImportSnapshot(
    IReadOnlyDictionary<string, SnapCustomer> Customers,
    IReadOnlyDictionary<string, SnapProduct> Products,
    IReadOnlyDictionary<string, SnapInstallation> Installations,
    IReadOnlyDictionary<(string Installation, string Node), SnapNode> Nodes)
{
    /// <summary>Keys of the components on the dictionary.</summary>
    public IReadOnlySet<string> Components { get; init; } = new HashSet<string>();

    /// <summary>The last fact a person entered or imported, per installation, server ("" for the whole installation) and component.</summary>
    public IReadOnlyDictionary<(string Installation, string Node, string Component), SnapFact> Facts { get; init; } = new Dictionary<(string, string, string), SnapFact>();
}

public sealed record SnapFact(string? Value, DateTimeOffset? ObservedAt);

public sealed record SnapCustomer(Guid Id, string ExternalId, string Name, string? CrmRef, bool Archived);

public sealed record SnapProduct(Guid Id, string ExternalId, bool Archived);

public sealed record SnapTopology(TopologySource Source, DateTimeOffset ConfirmedAt, DateTimeOffset? ValidUntil, string? Note, IReadOnlySet<string> NodeExternalIds);

public sealed record SnapInstallation(Guid Id, string ExternalId, string CustomerExternalId, string ProductExternalId, InstallationEnvironment Environment,
    string? ProcessOwnerRef, UnitStatus Status, SnapTopology? Topology);

public sealed record SnapNode(Guid Id, string InstallationExternalId, string ExternalId, NodeType Type, string? Role, UnitStatus Status);

public enum RowKind
{
    New,
    Changed,
    Unchanged,
}

public enum NodeTransition
{
    None,
    /// <summary>CSV says decommissioned: without evidence this is only a withdrawal request (FR-024).</summary>
    RequestWithdrawal,
    Reinstate,
}

public sealed record FieldChange(object? From, object? To);

public sealed record CustomerAction(int Row, string ExternalId, RowKind Kind, string Name, string? CrmRef, IReadOnlyDictionary<string, FieldChange> Changes);

public sealed record TopologyAction(TopologySource Source, DateTimeOffset ConfirmedAt, IReadOnlyList<string> NodeExternalIds);

public sealed record InstallationAction(int Row, string ExternalId, RowKind Kind, string CustomerExternalId, string ProductExternalId,
    InstallationEnvironment Environment, string? ProcessOwnerRef, IReadOnlyDictionary<string, FieldChange> Changes, TopologyAction? Topology);

public sealed record NodeAction(int Row, string InstallationExternalId, string ExternalId, RowKind Kind, NodeType Type, string? Role,
    NodeTransition Transition, IReadOnlyDictionary<string, FieldChange> Changes);

// Value null: the component is not there.
public sealed record EnvironmentAction(int Row, string InstallationExternalId, string? NodeExternalId, string ComponentKey, RowKind Kind, string? Value,
    DateTimeOffset? ObservedAt, IReadOnlyDictionary<string, FieldChange> Changes);

public sealed record ImportCounts(int New, int Unchanged, int Changed, int Rejected);

public sealed record ImportPlan(IReadOnlyList<CsvError> Errors, IReadOnlyList<CustomerAction> Customers, IReadOnlyList<InstallationAction> Installations,
    IReadOnlyList<NodeAction> Nodes, IReadOnlyList<EnvironmentAction> Environment, ImportCounts Counts);

/// <summary>
/// Decides, without writing anything, what an import would do (FR-023). Records are matched only
/// by external id within the tenant (docs/06 §5), never by name, so the same file twice changes
/// nothing. Used for the preview and again, against fresh data, when the commit runs.
/// </summary>
public static class ImportPlanner
{
    public static ImportPlan Plan(IReadOnlyDictionary<string, CsvFileResult> files, ImportSnapshot db, DateTimeOffset now, bool mayAdd = true)
    {
        var errors = files.Values.SelectMany(f => f.Errors).ToList();
        void Add(string file, int row, string column, string code) => errors.Add(new(file, row, column, code, CsvTemplates.Message(code)));

        var customerRows = files.GetValueOrDefault("customers")?.Records ?? [];
        var installationRows = files.GetValueOrDefault("installations")?.Records ?? [];
        var nodeRows = files.GetValueOrDefault("nodes")?.Records ?? [];
        // Rows with cell errors still count as present for references; their own errors block the commit.
        var fileCustomers = customerRows.Select(r => r["customer_external_id"]).ToHashSet(StringComparer.Ordinal);
        var fileInstallations = installationRows.Select(r => r["installation_external_id"]).ToHashSet(StringComparer.Ordinal);

        var customers = new List<CustomerAction>();
        foreach (var r in customerRows.Where(r => r.Valid))
        {
            var id = r["customer_external_id"];
            var name = r["customer_name"];
            var crm = Opt(r["crm_ref"]);
            if (!db.Customers.TryGetValue(id, out var existing))
            {
                customers.Add(new(r.Row, id, RowKind.New, name, crm, new Dictionary<string, FieldChange>()));
                continue;
            }

            var changes = new Dictionary<string, FieldChange>();
            if (existing.Name != name)
            {
                changes["name"] = new(existing.Name, name);
            }

            if (existing.CrmRef != crm)
            {
                changes["crmRef"] = new(existing.CrmRef, crm);
            }

            customers.Add(new(r.Row, id, changes.Count > 0 ? RowKind.Changed : RowKind.Unchanged, name, crm, changes));
        }

        // Nodes first per installation, so a topology confirmation can name the nodes the file confirms.
        var nodes = new List<NodeAction>();
        var nodesByInstallation = new Dictionary<string, List<(string Node, bool Active)>>(StringComparer.Ordinal);
        foreach (var r in nodeRows)
        {
            var inst = r["installation_external_id"];
            var id = r["node_external_id"];
            if (inst.Length > 0 && !fileInstallations.Contains(inst) && !db.Installations.ContainsKey(inst))
            {
                Add("nodes", r.Row, "installation_external_id", "unknown_reference");
                continue;
            }

            if (!r.Valid)
            {
                continue;
            }

            var type = Wire<NodeType>(r["node_type"]);
            var role = Opt(r["role"]);
            var active = r["status"] == "active";

            if (db.Installations.TryGetValue(inst, out var dbInst) && dbInst.Status == UnitStatus.Decommissioned)
            {
                if (!db.Nodes.TryGetValue((inst, id), out var same) || same.Type != type || same.Role != role || (same.Status == UnitStatus.Active) != active)
                {
                    Add("nodes", r.Row, "installation_external_id", "installation_decommissioned");
                    continue;
                }
            }

            (nodesByInstallation.TryGetValue(inst, out var list) ? list : nodesByInstallation[inst] = []).Add((id, active));
            if (!db.Nodes.TryGetValue((inst, id), out var node))
            {
                nodes.Add(new(r.Row, inst, id, RowKind.New, type, role, active ? NodeTransition.None : NodeTransition.RequestWithdrawal, new Dictionary<string, FieldChange>()));
                continue;
            }

            var changes = new Dictionary<string, FieldChange>();
            if (node.Type != type)
            {
                changes["nodeType"] = new(Wire(node.Type), Wire(type));
            }

            if (node.Role != role)
            {
                changes["role"] = new(node.Role, role);
            }

            var transition = NodeTransition.None;
            if (active && node.Status == UnitStatus.Decommissioned)
            {
                Add("nodes", r.Row, "status", "decommissioned_in_aftory");
                continue;
            }

            if (active && node.Status == UnitStatus.WithdrawalPending)
            {
                transition = NodeTransition.Reinstate;
                changes["status"] = new(Wire(node.Status), Wire(UnitStatus.Active));
            }
            else if (!active && node.Status == UnitStatus.Active)
            {
                transition = NodeTransition.RequestWithdrawal;
                changes["status"] = new(Wire(node.Status), Wire(UnitStatus.WithdrawalPending));
            }

            nodes.Add(new(r.Row, inst, id, changes.Count > 0 ? RowKind.Changed : RowKind.Unchanged, type, role, transition, changes));
        }

        var installations = new List<InstallationAction>();
        foreach (var r in installationRows)
        {
            var id = r["installation_external_id"];
            var customerId = r["customer_external_id"];
            var productId = r["product_external_id"];
            var rowErrors = errors.Count;
            db.Installations.TryGetValue(id, out var existing);

            if (customerId.Length == 0 || productId.Length == 0)
            {
                continue; // "required" already reported
            }

            if (!fileCustomers.Contains(customerId) && !db.Customers.ContainsKey(customerId))
            {
                Add("installations", r.Row, "customer_external_id", "unknown_reference");
            }
            else if (existing is null && !fileCustomers.Contains(customerId) && db.Customers[customerId].Archived)
            {
                Add("installations", r.Row, "customer_external_id", "customer_archived");
            }

            if (!db.Products.TryGetValue(productId, out var product))
            {
                Add("installations", r.Row, "product_external_id", "unknown_reference");
            }
            else if (existing is null && product.Archived)
            {
                Add("installations", r.Row, "product_external_id", "product_archived");
            }

            if (existing is not null && (existing.CustomerExternalId != customerId || existing.ProductExternalId != productId))
            {
                Add("installations", r.Row, existing.CustomerExternalId != customerId ? "customer_external_id" : "product_external_id", "immutable_changed");
            }

            if (!r.Valid)
            {
                continue;
            }

            var env = Wire<InstallationEnvironment>(r["environment"]);
            var owner = Opt(r["process_owner_ref"]);
            TopologyAction? topology = null;
            var topologyChanged = false;
            if (r["topology_confirmed_at"].Length > 0)
            {
                var confirmedAt = CsvTemplates.ParseTimestamp(r["topology_confirmed_at"])!.Value;
                var source = Source(r["topology_source"]);
                var confirmed = nodesByInstallation.TryGetValue(id, out var listed)
                    ? listed.Where(n => n.Active).Select(n => n.Node).ToList()
                    : db.Nodes.Values.Where(n => n.InstallationExternalId == id && n.Status != UnitStatus.Decommissioned).Select(n => n.ExternalId).ToList();
                confirmed.Sort(StringComparer.Ordinal);
                if (confirmedAt > now + InstalledBaseRegistry.ClockSkew)
                {
                    Add("installations", r.Row, "topology_confirmed_at", "future_timestamp");
                }
                else if (confirmed.Count == 0)
                {
                    Add("installations", r.Row, "topology_confirmed_at", "no_nodes_to_confirm");
                }
                else if (existing?.Status == UnitStatus.Decommissioned)
                {
                    Add("installations", r.Row, "topology_confirmed_at", "installation_decommissioned");
                }
                else
                {
                    topology = new(source, confirmedAt, confirmed);
                    var latest = existing?.Topology;
                    topologyChanged = latest is null || latest.Source != source || latest.ConfirmedAt != confirmedAt || latest.ValidUntil is not null
                        || latest.Note is not null || !latest.NodeExternalIds.SetEquals(confirmed);
                }
            }

            // Over the licence limit for too long: the file says so row by row, and without these rows it goes through (docs/91 §3).
            if (existing is null && !mayAdd && env == InstallationEnvironment.Production)
            {
                Add("installations", r.Row, "environment", "license_limit");
            }

            if (errors.Count > rowErrors)
            {
                continue;
            }

            if (existing is null)
            {
                installations.Add(new(r.Row, id, RowKind.New, customerId, productId, env, owner, new Dictionary<string, FieldChange>(), topology));
                continue;
            }

            var changes = new Dictionary<string, FieldChange>();
            if (existing.Environment != env)
            {
                changes["environment"] = new(Wire(existing.Environment), Wire(env));
            }

            if (existing.ProcessOwnerRef != owner)
            {
                changes["processOwnerRef"] = new(existing.ProcessOwnerRef, owner);
            }

            if (topologyChanged)
            {
                changes["topology"] = new(existing.Topology?.ConfirmedAt, topology!.ConfirmedAt);
            }

            installations.Add(new(r.Row, id, changes.Count > 0 ? RowKind.Changed : RowKind.Unchanged, customerId, productId, env, owner, changes,
                topologyChanged ? topology : null));
        }

        var environment = Environment(files.GetValueOrDefault("environment")?.Records ?? [], db, fileInstallations,
            nodeRows.Select(r => (r["installation_external_id"], r["node_external_id"])).ToHashSet(), now, Add);

        var rejected = errors.Where(e => e.Row > 1).Select(e => (e.File, e.Row)).ToHashSet();
        var all = customers.Select(c => c.Kind).Concat(installations.Select(i => i.Kind)).Concat(nodes.Select(n => n.Kind))
            .Concat(environment.Select(e => e.Kind)).ToList();
        var counts = new ImportCounts(all.Count(k => k == RowKind.New), all.Count(k => k == RowKind.Unchanged), all.Count(k => k == RowKind.Changed), rejected.Count);
        return new(errors.OrderBy(e => Array.IndexOf(CsvSpec.FileNames, e.File)).ThenBy(e => e.Row).ToList(), customers, installations, nodes, environment, counts);
    }

    /// <summary>Rows of the fourth file (PSCP-182, docs/115 §4). A row that says what was entered last changes nothing.</summary>
    private static List<EnvironmentAction> Environment(IReadOnlyList<CsvRecord> rows, ImportSnapshot db, HashSet<string> fileInstallations,
        HashSet<(string Installation, string Node)> fileNodes, DateTimeOffset now, Action<string, int, string, string> add)
    {
        var actions = new List<EnvironmentAction>();
        var seen = new HashSet<(string, string, string)>();
        foreach (var r in rows)
        {
            var (inst, node, component) = (r["installation_external_id"], r["node_external_id"], r["component_key"]);
            var ok = r.Valid;
            void Refuse(string column, string code)
            {
                add("environment", r.Row, column, code);
                ok = false;
            }

            if (inst.Length > 0 && !fileInstallations.Contains(inst) && !db.Installations.ContainsKey(inst))
            {
                Refuse("installation_external_id", "unknown_reference");
            }
            else if (node.Length > 0 && !fileNodes.Contains((inst, node)) && !db.Nodes.ContainsKey((inst, node)))
            {
                Refuse("node_external_id", "unknown_reference");
            }

            if (component.Length > 0 && !db.Components.Contains(component))
            {
                Refuse("component_key", "unknown_component");
            }

            var absent = r["presence"] == "absent";
            var version = r["version"].Trim();
            if (absent == (version.Length > 0))
            {
                Refuse("version", "version_or_absent");
            }
            else if (!absent && !Environments.InstallationEnvironments.IsVersion(version))
            {
                Refuse("version", "invalid_version");
            }

            var observedAt = CsvTemplates.ParseTimestamp(r["observed_at"]);
            if (observedAt > now + InstalledBaseRegistry.ClockSkew)
            {
                Refuse("observed_at", "future_timestamp");
            }

            if (!seen.Add((inst, node, component)))
            {
                Refuse("component_key", "duplicate");
            }

            if (!ok)
            {
                continue;
            }

            var value = absent ? null : version;
            var latest = db.Facts.GetValueOrDefault((inst, node, component));
            var changes = new Dictionary<string, FieldChange>();
            if (latest is not null && latest.Value != value)
            {
                changes["version"] = new(latest.Value, value);
            }

            if (latest is not null && latest.ObservedAt != observedAt)
            {
                changes["observedAt"] = new(latest.ObservedAt, observedAt);
            }

            var kind = latest is null ? RowKind.New : changes.Count > 0 ? RowKind.Changed : RowKind.Unchanged;
            if (kind != RowKind.Unchanged && db.Installations.GetValueOrDefault(inst)?.Status == UnitStatus.Decommissioned)
            {
                add("environment", r.Row, "installation_external_id", "installation_decommissioned");
                continue;
            }

            actions.Add(new(r.Row, inst, Opt(node), component, kind, value, observedAt, changes));
        }

        return actions;
    }

    private static string? Opt(string value) => value.Length == 0 ? null : value;

    public static string Wire<T>(T value) where T : struct, Enum => Persistence.Configurations.SnakeEnumPublic.ToWire(value);

    private static T Wire<T>(string wire) where T : struct, Enum => Enum.GetValues<T>().Single(v => Wire(v) == wire);

    private static TopologySource Source(string wire) => Enum.GetValues<TopologySource>().Single(s => Wire(s).Replace('_', '-') == wire);
}
