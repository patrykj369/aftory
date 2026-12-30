// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Domain.InstalledBase;
using Aftory.Infrastructure.InstalledBase;

namespace Aftory.UnitTests;

/// <summary>
/// CSV import rules (FR-023). The fixture expectations are the same as in contracts/test, so the
/// product import accepts and rejects exactly what the contract's reference validator does.
/// </summary>
public class CsvImportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
    private static readonly CsvSpec Spec = CsvSpec.V1;

    private static byte[] Fixture(string dir, string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static byte[] Csv(string text) => Encoding.UTF8.GetBytes(text);

    private static ImportSnapshot Empty(params SnapProduct[] products) =>
        new(new Dictionary<string, SnapCustomer>(), products.ToDictionary(p => p.ExternalId), new Dictionary<string, SnapInstallation>(),
            new Dictionary<(string, string), SnapNode>());

    private static readonly SnapProduct LabApp = new(Guid.NewGuid(), "lab-app", false);

    private static ImportPlan Plan(ImportSnapshot db, string? customers = null, string? installations = null, string? nodes = null)
    {
        var files = new Dictionary<string, CsvFileResult>();
        if (customers is not null)
        {
            files["customers"] = CsvTemplates.Validate(Spec, "customers", Csv(customers));
        }

        if (installations is not null)
        {
            files["installations"] = CsvTemplates.Validate(Spec, "installations", Csv(installations));
        }

        if (nodes is not null)
        {
            files["nodes"] = CsvTemplates.Validate(Spec, "nodes", Csv(nodes));
        }

        return ImportPlanner.Plan(files, db, Now);
    }

    private const string CustomersHeader = "customer_external_id,customer_name,crm_ref\n";
    private const string InstallationsHeader = "installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n";
    private const string NodesHeader = "node_external_id,installation_external_id,node_type,role,status\n";

    [Fact]
    public void The_contract_templates_are_valid_and_plan_as_new_records()
    {
        var files = CsvSpec.FileNames
            .ToDictionary(f => f, f => CsvTemplates.Validate(Spec, f, Fixture("csv", $"{f}.v1.csv")));

        var plan = ImportPlanner.Plan(files, Empty(LabApp) with { Components = new HashSet<string> { "database-engine", "operating-system", "message-broker" } }, Now);

        Assert.Empty(plan.Errors);
        Assert.Equal(new ImportCounts(New: 10, Unchanged: 0, Changed: 0, Rejected: 0), plan.Counts);
        var confirmed = Assert.Single(plan.Installations, i => i.Topology is not null);
        Assert.Equal(["a1"], confirmed.Topology!.NodeExternalIds);
    }

    [Theory]
    [InlineData("customers", "customers-formula.csv", new[] { "formula_prefix" })]
    [InlineData("customers", "customers-wrong-header-order.csv", new[] { "header_mismatch" })]
    [InlineData("installations", "installations-bad-enum-and-reference.csv", new[] { "invalid_value", "unknown_reference" })]
    [InlineData("installations", "installations-confirmed-without-source.csv", new[] { "invalid_timestamp", "required_with" })]
    [InlineData("nodes", "nodes-duplicate.csv", new[] { "duplicate" })]
    public void Invalid_contract_fixtures_give_the_same_codes_as_the_reference_validator(string file, string fixture, string[] codes)
    {
        var files = new Dictionary<string, CsvFileResult>
        {
            // References resolve against the valid templates, as in the contract test.
            ["customers"] = CsvTemplates.Validate(Spec, "customers", Fixture("csv", "customers.v1.csv")),
            ["installations"] = CsvTemplates.Validate(Spec, "installations", Fixture("csv", "installations.v1.csv")),
        };
        files[file] = CsvTemplates.Validate(Spec, file, Fixture("csv-invalid", fixture));

        var plan = ImportPlanner.Plan(files, Empty(LabApp), Now);

        // The reference validator checks one file at a time: compare the errors of that file.
        Assert.Equal(codes.Order(), plan.Errors.Where(e => e.File == file).Select(e => e.Code).Order());
    }

    [Fact]
    public void Quoted_cells_may_hold_commas_quotes_and_line_breaks()
    {
        var rows = CsvTemplates.Parse("﻿a,b\r\n\"x, y\",\"say \"\"hi\"\"\nthere\"\r\n");

        Assert.Equal([["a", "b"], ["x, y", "say \"hi\"\nthere"]], rows);
    }

    [Fact]
    public void A_file_that_is_not_utf8_is_refused_as_a_whole()
    {
        var result = CsvTemplates.Validate(Spec, "customers", [.. Csv(CustomersHeader), 0x63, 0xff, 0x2c, 0x41, 0x2c, 0x0a]);

        Assert.Equal("encoding", Assert.Single(result.Errors).Code);
    }

    [Theory]
    [InlineData("+48 600 000 000")]
    [InlineData("-1")]
    [InlineData("@SUM(A1)")]
    [InlineData("\tcmd")]
    public void Every_formula_prefix_is_refused(string cell)
    {
        var result = CsvTemplates.Validate(Spec, "customers", Csv($"{CustomersHeader}c1,\"{cell}\",\n"));

        Assert.Equal("formula_prefix", Assert.Single(result.Errors).Code);
    }

    [Fact]
    public void Too_many_rows_refuse_the_file()
    {
        var body = new StringBuilder(CustomersHeader);
        for (var i = 0; i <= Spec.Format.MaxRows; i++)
        {
            body.Append('c').Append(i).Append(",Name,\n");
        }

        Assert.Equal("too_many_rows", Assert.Single(CsvTemplates.Validate(Spec, "customers", Csv(body.ToString())).Errors).Code);
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("installations")]
    [InlineData("nodes")]
    [InlineData("environment")]
    public void A_file_separated_by_semicolons_reads_the_same(string file)
    {
        var commas = Encoding.UTF8.GetString(Fixture("csv", $"{file}.v1.csv"));

        var result = CsvTemplates.Validate(Spec, file, Csv(commas.Replace(',', ';')));

        Assert.Empty(result.Errors);
        Assert.Equal(CsvTemplates.Validate(Spec, file, Csv(commas)).Records.Select(r => r.Values), result.Records.Select(r => r.Values));
    }

    [Fact]
    public void Existing_records_are_matched_by_id_only_and_classified()
    {
        var customer = new SnapCustomer(Guid.NewGuid(), "c1", "Hospital North", null, false);
        var installation = new SnapInstallation(Guid.NewGuid(), "i1", "c1", "lab-app", InstallationEnvironment.Production, "ops", UnitStatus.Active, null);
        var db = new ImportSnapshot(
            new Dictionary<string, SnapCustomer> { ["c1"] = customer },
            new Dictionary<string, SnapProduct> { ["lab-app"] = LabApp },
            new Dictionary<string, SnapInstallation> { ["i1"] = installation },
            new Dictionary<(string, string), SnapNode>
            {
                [("i1", "n1")] = new(Guid.NewGuid(), "i1", "n1", NodeType.Server, "app", UnitStatus.Active),
                [("i1", "n2")] = new(Guid.NewGuid(), "i1", "n2", NodeType.Server, "app", UnitStatus.Active),
            });

        var plan = Plan(db,
            customers: CustomersHeader + "c1,Hospital North,\nc2,Hospital North,\n",
            installations: InstallationsHeader + "i1,c1,lab-app,staging,ops,,\n",
            nodes: NodesHeader + "n1,i1,server,app,active\nn2,i1,server,app,decommissioned\n");

        Assert.Empty(plan.Errors);
        // Same name, different id: a new customer, never merged by name.
        Assert.Equal(RowKind.New, plan.Customers.Single(c => c.ExternalId == "c2").Kind);
        Assert.Equal(RowKind.Unchanged, plan.Customers.Single(c => c.ExternalId == "c1").Kind);
        Assert.Equal(new FieldChange("production", "staging"), plan.Installations.Single().Changes["environment"]);
        Assert.Equal(RowKind.Unchanged, plan.Nodes.Single(n => n.ExternalId == "n1").Kind);
        // "decommissioned" in a file is not evidence: only a withdrawal request (FR-024).
        Assert.Equal(NodeTransition.RequestWithdrawal, plan.Nodes.Single(n => n.ExternalId == "n2").Transition);
        Assert.Equal(new ImportCounts(New: 1, Unchanged: 2, Changed: 2, Rejected: 0), plan.Counts);
    }

    [Fact]
    public void An_installation_cannot_move_to_another_customer_and_archived_parents_take_no_new_installations()
    {
        var archivedProduct = new SnapProduct(Guid.NewGuid(), "old-app", true);
        var db = new ImportSnapshot(
            new Dictionary<string, SnapCustomer>
            {
                ["c1"] = new(Guid.NewGuid(), "c1", "A", null, false),
                ["c2"] = new(Guid.NewGuid(), "c2", "B", null, false),
                ["gone"] = new(Guid.NewGuid(), "gone", "C", null, true),
            },
            new Dictionary<string, SnapProduct> { ["lab-app"] = LabApp, ["old-app"] = archivedProduct },
            new Dictionary<string, SnapInstallation> { ["i1"] = new(Guid.NewGuid(), "i1", "c1", "lab-app", InstallationEnvironment.Test, null, UnitStatus.Active, null) },
            new Dictionary<(string, string), SnapNode>());

        var plan = Plan(db, installations: InstallationsHeader + "i1,c2,lab-app,test,,,\ni2,c1,old-app,test,,,\ni3,gone,lab-app,test,,,\ni4,c1,no-such-app,test,,,\n");

        Assert.Equal(["immutable_changed", "product_archived", "customer_archived", "unknown_reference"], plan.Errors.Select(e => e.Code));
        Assert.Equal(4, plan.Counts.Rejected);
    }

    [Fact]
    public void A_node_decommissioned_with_evidence_is_not_revived_by_a_file()
    {
        var db = new ImportSnapshot(
            new Dictionary<string, SnapCustomer>(),
            new Dictionary<string, SnapProduct>(),
            new Dictionary<string, SnapInstallation> { ["i1"] = new(Guid.NewGuid(), "i1", "c1", "lab-app", InstallationEnvironment.Test, null, UnitStatus.Active, null) },
            new Dictionary<(string, string), SnapNode> { [("i1", "n1")] = new(Guid.NewGuid(), "i1", "n1", NodeType.Vm, null, UnitStatus.Decommissioned) });

        var plan = Plan(db, nodes: NodesHeader + "n1,i1,vm,,active\n");

        Assert.Equal("decommissioned_in_aftory", Assert.Single(plan.Errors).Code);
    }

    [Fact]
    public void A_topology_confirmation_names_the_active_nodes_of_the_file_and_is_unchanged_when_repeated()
    {
        var plan = Plan(Empty(LabApp),
            customers: CustomersHeader + "c1,A,\n",
            installations: InstallationsHeader + "i1,c1,lab-app,production,,2026-11-30T09:00:00+01:00,operator-inventory\n",
            nodes: NodesHeader + "n2,i1,vm,,active\nn1,i1,vm,,active\nn3,i1,vm,,decommissioned\n");

        var topology = plan.Installations.Single().Topology!;
        Assert.Equal(["n1", "n2"], topology.NodeExternalIds);
        Assert.Equal(TopologySource.OperatorInventory, topology.Source);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero), topology.ConfirmedAt);

        var db = new ImportSnapshot(
            new Dictionary<string, SnapCustomer> { ["c1"] = new(Guid.NewGuid(), "c1", "A", null, false) },
            new Dictionary<string, SnapProduct> { ["lab-app"] = LabApp },
            new Dictionary<string, SnapInstallation>
            {
                ["i1"] = new(Guid.NewGuid(), "i1", "c1", "lab-app", InstallationEnvironment.Production, null, UnitStatus.Active,
                    new SnapTopology(TopologySource.OperatorInventory, topology.ConfirmedAt, null, null, new HashSet<string> { "n1", "n2" })),
            },
            new Dictionary<(string, string), SnapNode>
            {
                [("i1", "n1")] = new(Guid.NewGuid(), "i1", "n1", NodeType.Vm, null, UnitStatus.Active),
                [("i1", "n2")] = new(Guid.NewGuid(), "i1", "n2", NodeType.Vm, null, UnitStatus.Active),
                [("i1", "n3")] = new(Guid.NewGuid(), "i1", "n3", NodeType.Vm, null, UnitStatus.WithdrawalPending),
            });
        var again = Plan(db,
            customers: CustomersHeader + "c1,A,\n",
            installations: InstallationsHeader + "i1,c1,lab-app,production,,2026-11-30T09:00:00+01:00,operator-inventory\n",
            nodes: NodesHeader + "n2,i1,vm,,active\nn1,i1,vm,,active\nn3,i1,vm,,decommissioned\n");

        Assert.Equal(new ImportCounts(0, 5, 0, 0), again.Counts);
        Assert.Null(again.Installations.Single().Topology);
    }

    [Fact]
    public void A_confirmation_in_the_future_or_without_nodes_is_refused()
    {
        var plan = Plan(Empty(LabApp),
            customers: CustomersHeader + "c1,A,\n",
            installations: InstallationsHeader + "i1,c1,lab-app,production,,2027-01-01T00:00:00Z,integration\ni2,c1,lab-app,production,,2026-11-01T00:00:00Z,integration\n");

        Assert.Equal(["future_timestamp", "no_nodes_to_confirm"], plan.Errors.Select(e => e.Code));
    }
}
