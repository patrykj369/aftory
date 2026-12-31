// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Persistence;

/// <summary>What a member limited to chosen products (PSCP-149, docs/104) may see of a table.</summary>
public enum ProductScopeKind
{
    /// <summary>The table names the product itself. A row without one belongs to the whole organisation and stays hidden.</summary>
    Product = 1,

    /// <summary>The product comes from the parent row: a trigger copies it into <c>product_id</c>, so no policy joins tables.</summary>
    Inherited = 2,

    /// <summary>Visible as far as something visible refers to it, such as a customer with an installation of the member's product.</summary>
    Related = 3,

    /// <summary>Only for members without a limit.</summary>
    Unrestricted = 4,

    /// <summary>The same for everybody, with the reason.</summary>
    Shared = 5,
}

/// <param name="Table">The table, in the schema aftory.</param>
/// <param name="Kind">The rule.</param>
/// <param name="Parent">Inherited: the table the product comes from.</param>
/// <param name="Key">Inherited: the column that names the parent row.</param>
/// <param name="Reason">Related: the rule in words. Shared: why everybody may read it.</param>
public sealed record TableScope(string Table, ProductScopeKind Kind, string? Parent = null, string? Key = null, string? Reason = null);

/// <summary>
/// Every table of an organisation and what a limited member sees of it. The policies are in the database (migration
/// ProductScope); a test compares both with each other and with the schema, so a new table without a line here fails.
/// </summary>
public static class ProductScopes
{
    /// <summary>The column that carries the product, also where the row inherits it.</summary>
    public const string Column = "product_id";

    /// <summary>The EF property of an inherited product; the entities themselves do not know it.</summary>
    public const string InheritedProperty = "ScopeProductId";

    public static IReadOnlyList<TableScope> Tables { get; } =
    [
        new("advisory_correlation_states", ProductScopeKind.Shared, Reason: "when the monitoring last ran, without a product"),
        new("advisory_match_events", ProductScopeKind.Inherited, "advisory_matches", "match_id"),
        new("advisory_matches", ProductScopeKind.Inherited, "releases", "release_id"),
        new("ai_profiles", ProductScopeKind.Shared, Reason: "settings of the AI connections; only whole-organisation paths show them"),
        new("ai_settings", ProductScopeKind.Shared, Reason: "which AI features are on; no record of a product"),
        new("ai_tasks", ProductScopeKind.Shared, Reason: "a person reads only their own; the answer is withheld when it was made with a wider limit than they have now"),
        new("ai_usage", ProductScopeKind.Shared, Reason: "one number of calls and tokens per month"),
        new("alert_deliveries", ProductScopeKind.Inherited, "security_alerts", "alert_id"),
        new("alert_flow_runs", ProductScopeKind.Inherited, "security_alerts", "alert_id"),
        new("alert_flows", ProductScopeKind.Shared, Reason: "settings that background work reads; only whole-organisation paths show them"),
        new("alert_preferences", ProductScopeKind.Shared, Reason: "a person's own channels"),
        new("alert_rules", ProductScopeKind.Shared, Reason: "settings that background work reads; only whole-organisation paths show them"),
        new("api_tokens", ProductScopeKind.Shared, Reason: "a person's own tokens"),
        new("assessments", ProductScopeKind.Inherited, "releases", "release_id"),
        new("assistant_access", ProductScopeKind.Shared, Reason: "whether an AI assistant may read; no record of a product"),
        new("audit_events", ProductScopeKind.Unrestricted),
        new("campaign_communications", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_exceptions", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_installations", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_plans", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_reports", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_scope_events", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_status_events", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaign_tasks", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("campaigns", ProductScopeKind.Product),
        new("catalog_action_revisions", ProductScopeKind.Related, Reason: "the action"),
        new("catalog_actions", ProductScopeKind.Related, Reason: "a visible product, or none named; the customer it names must be visible too"),
        new("communication_deliveries", ProductScopeKind.Inherited, "customer_communications", "communication_id"),
        new("communication_events", ProductScopeKind.Inherited, "customer_communications", "communication_id"),
        new("communication_revisions", ProductScopeKind.Inherited, "customer_communications", "communication_id"),
        new("communication_settings", ProductScopeKind.Shared, Reason: "how notices are sent; no record of a product"),
        new("company_plans", ProductScopeKind.Unrestricted),
        new("cra_cases", ProductScopeKind.Product),
        new("cra_steps", ProductScopeKind.Inherited, "cra_cases", "case_id"),
        new("customer_access_links", ProductScopeKind.Unrestricted),
        new("customer_communications", ProductScopeKind.Product),
        new("customer_evidence_packs", ProductScopeKind.Unrestricted),
        new("customer_scan_replies", ProductScopeKind.Unrestricted),
        new("customer_scans", ProductScopeKind.Unrestricted),
        new("customer_security_contacts", ProductScopeKind.Related, Reason: "the customer"),
        new("customers", ProductScopeKind.Related, Reason: "an installation of a visible product"),
        new("dependency_track_connections", ProductScopeKind.Shared, Reason: "the address of the server; only whole-organisation paths show it"),
        new("dependency_track_mappings", ProductScopeKind.Inherited, "releases", "release_id"),
        new("dependency_track_syncs", ProductScopeKind.Inherited, "dependency_track_mappings", "mapping_id"),
        new("environment_components", ProductScopeKind.Shared, Reason: "names of databases, systems and runtimes; no record of a product"),
        new("environment_facts", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("environment_settings", ProductScopeKind.Shared, Reason: "how long facts count; no record of a product"),
        new("epss_scores", ProductScopeKind.Shared, Reason: "public data"),
        new("evidence_policies", ProductScopeKind.Shared, Reason: "one rule of evidence for the whole organisation"),
        new("exploit_data_imports", ProductScopeKind.Shared, Reason: "public data"),
        new("finding_imports", ProductScopeKind.Inherited, "releases", "release_id"),
        new("finding_observations", ProductScopeKind.Inherited, "findings", "finding_id"),
        new("findings", ProductScopeKind.Inherited, "releases", "release_id"),
        new("fleet_evaluations", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("fleet_report_schedules", ProductScopeKind.Product),
        new("fleet_reports", ProductScopeKind.Product),
        new("idempotency_records", ProductScopeKind.Shared, Reason: "answers to integrations, never to people"),
        new("idp_role_mappings", ProductScopeKind.Unrestricted),
        new("installation_links", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("installation_imports", ProductScopeKind.Unrestricted),
        new("installations", ProductScopeKind.Product),
        new("installed_base_events", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("intake_settings", ProductScopeKind.Shared, Reason: "how reports are taken in; only whole-organisation paths show them"),
        new("invitations", ProductScopeKind.Unrestricted),
        new("jira_connections", ProductScopeKind.Shared, Reason: "the address and project of the Jira server"),
        new("jira_issue_observations", ProductScopeKind.Inherited, "jira_links", "link_id"),
        new("jira_links", ProductScopeKind.Inherited, "campaigns", "campaign_id"),
        new("jobs", ProductScopeKind.Shared, Reason: "work in the queue; a restricted member asks only through the record it belongs to"),
        new("kev_entries", ProductScopeKind.Shared, Reason: "public data"),
        new("known_issue_assessments", ProductScopeKind.Inherited, "known_issues", "issue_id"),
        new("known_issue_references", ProductScopeKind.Inherited, "known_issues", "issue_id"),
        new("known_issue_revisions", ProductScopeKind.Inherited, "known_issues", "issue_id"),
        new("known_issue_statements", ProductScopeKind.Inherited, "known_issues", "issue_id"),
        new("known_issues", ProductScopeKind.Product),
        new("loaded_files", ProductScopeKind.Inherited, "nodes", "node_id"),
        new("member_products", ProductScopeKind.Shared, Reason: "the limits themselves: an alert must know that a person may not see it; only administrators read them"),
        new("memberships", ProductScopeKind.Shared, Reason: "the people of the organisation"),
        new("node_evaluations", ProductScopeKind.Inherited, "nodes", "node_id"),
        new("nodes", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("observation_recognitions", ProductScopeKind.Inherited, "observations", "observation_id"),
        new("observations", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("offline_report_keys", ProductScopeKind.Shared, Reason: "keys of the sources; only whole-organisation paths show them"),
        new("organisation_mailboxes", ProductScopeKind.Shared, Reason: "the mail server of the organisation; only administrators see it"),
        new("outbox_messages", ProductScopeKind.Shared, Reason: "work in the queue, never shown"),
        new("patch_comparisons", ProductScopeKind.Product),
        new("patch_decisions", ProductScopeKind.Product),
        new("planning_constraints", ProductScopeKind.Related, Reason: "the installation, customer and action it names"),
        new("process_watches", ProductScopeKind.Inherited, "nodes", "node_id"),
        new("products", ProductScopeKind.Product),
        new("public_advisories", ProductScopeKind.Product),
        new("public_advisory_settings", ProductScopeKind.Shared, Reason: "the publisher of the advisories; no record of a product"),
        new("public_advisory_versions", ProductScopeKind.Inherited, "public_advisories", "advisory_id"),
        new("raw_documents", ProductScopeKind.Shared, Reason: "checksums and sizes; the content is given out only with the record it belongs to"),
        new("release_artifacts", ProductScopeKind.Inherited, "releases", "release_id"),
        new("release_lifecycle_policies", ProductScopeKind.Product),
        new("releases", ProductScopeKind.Product),
        new("report_evaluations", ProductScopeKind.Inherited, "campaign_reports", "report_id"),
        new("response_targets", ProductScopeKind.Shared, Reason: "one set of response times for the whole organisation"),
        new("sbom_components", ProductScopeKind.Inherited, "sbom_revisions", "revision_id"),
        new("sbom_imports", ProductScopeKind.Inherited, "releases", "release_id"),
        new("sbom_platform_components", ProductScopeKind.Inherited, "sbom_revisions", "revision_id"),
        new("sbom_platform_reads", ProductScopeKind.Inherited, "sbom_revisions", "revision_id"),
        new("sbom_revisions", ProductScopeKind.Inherited, "releases", "release_id"),
        new("security_alert_events", ProductScopeKind.Inherited, "security_alerts", "alert_id"),
        new("security_alerts", ProductScopeKind.Product),
        new("source_credentials", ProductScopeKind.Shared, Reason: "never shown"),
        new("source_node_identities", ProductScopeKind.Inherited, "nodes", "node_id"),
        new("source_scope", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("sources", ProductScopeKind.Shared, Reason: "names of integrations, needed beside the evidence they sent; only whole-organisation paths list them"),
        new("team_substitutes", ProductScopeKind.Shared, Reason: "who stands in for whom"),
        new("teams", ProductScopeKind.Shared, Reason: "who answers for alerts; a restricted member sees only their own products in a team"),
        new("technical_documents", ProductScopeKind.Product),
        new("technical_files", ProductScopeKind.Inherited, "releases", "release_id"),
        new("topology_observation_nodes", ProductScopeKind.Inherited, "topology_observations", "observation_id"),
        new("topology_observations", ProductScopeKind.Inherited, "installations", "installation_id"),
        new("upgrade_plans", ProductScopeKind.Product),
        new("upgrade_policies", ProductScopeKind.Product),
        new("vex_imports", ProductScopeKind.Inherited, "releases", "release_id"),
        new("vulnerabilities", ProductScopeKind.Related, Reason: "a finding, assessment, campaign, notice, advisory or CRA case of a visible product, or one joined with such a vulnerability"),
        new("vulnerability_identities", ProductScopeKind.Related, Reason: "the vulnerability"),
        new("vulnerability_report_steps", ProductScopeKind.Unrestricted),
        new("vulnerability_reporter_contacts", ProductScopeKind.Unrestricted),
        new("vulnerability_reports", ProductScopeKind.Unrestricted),
        new("webhook_deliveries", ProductScopeKind.Shared, Reason: "messages to the organisation's own systems; only administrators see them"),
        new("webhook_endpoints", ProductScopeKind.Shared, Reason: "messages to the organisation's own systems; only administrators see them"),
        new("webhook_signals", ProductScopeKind.Shared, Reason: "messages to the organisation's own systems, never shown"),
    ];

    private static readonly Dictionary<string, TableScope> ByName = Tables.ToDictionary(t => t.Table, StringComparer.Ordinal);

    public static TableScope? Of(string? table) => table is null ? null : ByName.GetValueOrDefault(table);
}
