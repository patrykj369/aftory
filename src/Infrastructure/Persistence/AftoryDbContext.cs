// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Linq.Expressions;
using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Products;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Single PostgreSQL database for the modular monolith (ADR-006). Each module owns its tables
/// inside the "aftory" schema.
/// </summary>
/// <remarks>
/// Every <see cref="ITenantOwned"/> entity gets a global query filter on the current tenant
/// scope. Without a scope the filter matches nothing, so a forgotten tenant check fails closed
/// instead of returning another tenant's rows (T-SEC-01). The few deliberate cross-tenant reads
/// (resolving a user's own memberships) call <c>IgnoreQueryFilters()</c> explicitly. A second filter holds a member's
/// limit to chosen products (docs/104).
/// </remarks>
public sealed class AftoryDbContext(DbContextOptions<AftoryDbContext> options, ITenantScope? tenantScope = null)
    : DbContext(options), IDataProtectionKeyContext
{
    public const string Schema = "aftory";

    private const string TenantFilter = "tenant";
    private const string ProductFilter = "products";

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();
    public DbSet<LocalAccount> LocalAccounts => Set<LocalAccount>();
    public DbSet<Domain.Notifications.OrganisationMailbox> OrganisationMailboxes => Set<Domain.Notifications.OrganisationMailbox>();
    public DbSet<Domain.Ai.AssistantAccess> AssistantAccesses => Set<Domain.Ai.AssistantAccess>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<MemberProduct> MemberProducts => Set<MemberProduct>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<IdpRoleMapping> IdpRoleMappings => Set<IdpRoleMapping>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<WorkerHeartbeat> WorkerHeartbeats => Set<WorkerHeartbeat>();
    public DbSet<InstanceVersion> InstanceVersions => Set<InstanceVersion>();
    public DbSet<Domain.Licensing.StoredLicenseKey> LicenseKeys => Set<Domain.Licensing.StoredLicenseKey>();
    public DbSet<Domain.Licensing.LicenseState> LicenseStates => Set<Domain.Licensing.LicenseState>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<RawDocument> RawDocuments => Set<RawDocument>();

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Release> Releases => Set<Release>();
    public DbSet<ReleaseArtifact> ReleaseArtifacts => Set<ReleaseArtifact>();
    public DbSet<ReleaseLifecyclePolicy> ReleaseLifecyclePolicies => Set<ReleaseLifecyclePolicy>();
    public DbSet<SbomImport> SbomImports => Set<SbomImport>();
    public DbSet<SbomRevision> SbomRevisions => Set<SbomRevision>();
    public DbSet<SbomComponent> SbomComponents => Set<SbomComponent>();

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Installation> Installations => Set<Installation>();
    public DbSet<Node> Nodes => Set<Node>();
    public DbSet<TopologyObservation> TopologyObservations => Set<TopologyObservation>();
    public DbSet<TopologyObservationNode> TopologyObservationNodes => Set<TopologyObservationNode>();
    public DbSet<InstalledBaseEvent> InstalledBaseEvents => Set<InstalledBaseEvent>();
    public DbSet<InstallationImport> InstallationImports => Set<InstallationImport>();

    public DbSet<Vulnerability> Vulnerabilities => Set<Vulnerability>();
    public DbSet<FindingImport> FindingImports => Set<FindingImport>();
    public DbSet<Finding> Findings => Set<Finding>();
    public DbSet<FindingObservation> FindingObservations => Set<FindingObservation>();
    public DbSet<ExploitDataImport> ExploitDataImports => Set<ExploitDataImport>();
    public DbSet<VexImport> VexImports => Set<VexImport>();
    public DbSet<KevEntry> KevEntries => Set<KevEntry>();
    public DbSet<EpssScore> EpssScores => Set<EpssScore>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<VulnerabilityIdentity> VulnerabilityIdentities => Set<VulnerabilityIdentity>();
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<SourceScopeEntry> SourceScope => Set<SourceScopeEntry>();
    public DbSet<SourceNodeIdentity> SourceNodeIdentities => Set<SourceNodeIdentity>();
    public DbSet<SourceCredential> SourceCredentials => Set<SourceCredential>();
    public DbSet<OfflineReportKey> OfflineReportKeys => Set<OfflineReportKey>();
    public DbSet<EvidencePolicy> EvidencePolicies => Set<EvidencePolicy>();
    public DbSet<Observation> Observations => Set<Observation>();
    public DbSet<ProcessWatch> ProcessWatches => Set<ProcessWatch>();
    public DbSet<LoadedFile> LoadedFiles => Set<LoadedFile>();
    public DbSet<ObservationRecognition> ObservationRecognitions => Set<ObservationRecognition>();
    public DbSet<NodeEvaluation> NodeEvaluations => Set<NodeEvaluation>();
    public DbSet<Domain.InstalledBase.FleetEvaluation> FleetEvaluations => Set<Domain.InstalledBase.FleetEvaluation>();
    public DbSet<Domain.InstalledBase.FleetReportSchedule> FleetReportSchedules => Set<Domain.InstalledBase.FleetReportSchedule>();
    public DbSet<Domain.InstalledBase.FleetReport> FleetReports => Set<Domain.InstalledBase.FleetReport>();
    public DbSet<Domain.Campaigns.Campaign> Campaigns => Set<Domain.Campaigns.Campaign>();
    public DbSet<Domain.Campaigns.CampaignInstallation> CampaignInstallations => Set<Domain.Campaigns.CampaignInstallation>();
    public DbSet<Domain.Campaigns.CampaignScopeEvent> CampaignScopeEvents => Set<Domain.Campaigns.CampaignScopeEvent>();
    public DbSet<Domain.Campaigns.CampaignTask> CampaignTasks => Set<Domain.Campaigns.CampaignTask>();
    public DbSet<Domain.Campaigns.CampaignCommunication> CampaignCommunications => Set<Domain.Campaigns.CampaignCommunication>();
    public DbSet<Domain.Campaigns.CampaignWaiver> CampaignExceptions => Set<Domain.Campaigns.CampaignWaiver>();
    public DbSet<Domain.Campaigns.CampaignStatusEvent> CampaignStatusEvents => Set<Domain.Campaigns.CampaignStatusEvent>();
    public DbSet<Domain.Campaigns.CampaignReport> CampaignReports => Set<Domain.Campaigns.CampaignReport>();
    public DbSet<Domain.Campaigns.CustomerEvidencePack> CustomerEvidencePacks => Set<Domain.Campaigns.CustomerEvidencePack>();
    public DbSet<Domain.Campaigns.ReportEvaluation> ReportEvaluations => Set<Domain.Campaigns.ReportEvaluation>();
    public DbSet<Domain.Integrations.DependencyTrackConnection> DependencyTrackConnections => Set<Domain.Integrations.DependencyTrackConnection>();
    public DbSet<Domain.Integrations.DependencyTrackMapping> DependencyTrackMappings => Set<Domain.Integrations.DependencyTrackMapping>();
    public DbSet<Domain.Integrations.DependencyTrackSync> DependencyTrackSyncs => Set<Domain.Integrations.DependencyTrackSync>();
    public DbSet<Domain.Integrations.JiraConnection> JiraConnections => Set<Domain.Integrations.JiraConnection>();
    public DbSet<Domain.Integrations.JiraLink> JiraLinks => Set<Domain.Integrations.JiraLink>();
    public DbSet<Domain.Integrations.JiraIssueObservation> JiraIssueObservations => Set<Domain.Integrations.JiraIssueObservation>();
    public DbSet<Domain.Planning.CatalogAction> CatalogActions => Set<Domain.Planning.CatalogAction>();
    public DbSet<Domain.Planning.CatalogActionRevision> CatalogActionRevisions => Set<Domain.Planning.CatalogActionRevision>();
    public DbSet<Domain.Planning.PlanningConstraint> PlanningConstraints => Set<Domain.Planning.PlanningConstraint>();
    public DbSet<Domain.Planning.CampaignPlan> CampaignPlans => Set<Domain.Planning.CampaignPlan>();
    public DbSet<Domain.Planning.CompanyPlan> CompanyPlans => Set<Domain.Planning.CompanyPlan>();
    public DbSet<Domain.Cra.CraCase> CraCases => Set<Domain.Cra.CraCase>();
    public DbSet<Domain.Cra.CraStep> CraSteps => Set<Domain.Cra.CraStep>();
    public DbSet<Domain.Intake.VulnerabilityReport> VulnerabilityReports => Set<Domain.Intake.VulnerabilityReport>();
    public DbSet<Domain.Intake.ReporterContact> ReporterContacts => Set<Domain.Intake.ReporterContact>();
    public DbSet<Domain.Intake.ReportStep> ReportSteps => Set<Domain.Intake.ReportStep>();
    public DbSet<Domain.Intake.IntakeSettings> IntakeSettings => Set<Domain.Intake.IntakeSettings>();
    public DbSet<Domain.PublicAdvisories.PublicAdvisorySettings> PublicAdvisorySettings => Set<Domain.PublicAdvisories.PublicAdvisorySettings>();
    public DbSet<Domain.PublicAdvisories.PublicAdvisory> PublicAdvisories => Set<Domain.PublicAdvisories.PublicAdvisory>();
    public DbSet<Domain.PublicAdvisories.PublicAdvisoryVersion> PublicAdvisoryVersions => Set<Domain.PublicAdvisories.PublicAdvisoryVersion>();
    public DbSet<Domain.TechnicalFiles.TechnicalDocument> TechnicalDocuments => Set<Domain.TechnicalFiles.TechnicalDocument>();
    public DbSet<Domain.TechnicalFiles.TechnicalFile> TechnicalFiles => Set<Domain.TechnicalFiles.TechnicalFile>();
    public DbSet<Domain.CustomerAccess.CustomerAccessLink> CustomerAccessLinks => Set<Domain.CustomerAccess.CustomerAccessLink>();
    public DbSet<Domain.CustomerScans.CustomerScan> CustomerScans => Set<Domain.CustomerScans.CustomerScan>();
    public DbSet<Domain.CustomerScans.CustomerScanReply> CustomerScanReplies => Set<Domain.CustomerScans.CustomerScanReply>();
    public DbSet<Domain.Notifications.WebhookEndpoint> WebhookEndpoints => Set<Domain.Notifications.WebhookEndpoint>();
    public DbSet<Domain.Notifications.WebhookDelivery> WebhookDeliveries => Set<Domain.Notifications.WebhookDelivery>();
    public DbSet<Domain.Notifications.WebhookSignal> WebhookSignals => Set<Domain.Notifications.WebhookSignal>();

    // PSCP-090: the public advisory cache (no tenant) and each organisation's matches.
    public DbSet<Domain.Advisories.AdvisorySource> AdvisorySources => Set<Domain.Advisories.AdvisorySource>();
    public DbSet<Domain.Advisories.AdvisorySyncRun> AdvisorySyncRuns => Set<Domain.Advisories.AdvisorySyncRun>();
    public DbSet<Domain.Advisories.Advisory> Advisories => Set<Domain.Advisories.Advisory>();
    public DbSet<Domain.Advisories.AdvisoryRevision> AdvisoryRevisions => Set<Domain.Advisories.AdvisoryRevision>();
    public DbSet<Domain.Advisories.AdvisoryPackage> AdvisoryPackages => Set<Domain.Advisories.AdvisoryPackage>();
    public DbSet<Domain.Advisories.SbomPlatformComponent> SbomPlatformComponents => Set<Domain.Advisories.SbomPlatformComponent>();
    public DbSet<Domain.Advisories.SbomPlatformRead> SbomPlatformReads => Set<Domain.Advisories.SbomPlatformRead>();
    public DbSet<Domain.Advisories.AdvisoryMatch> AdvisoryMatches => Set<Domain.Advisories.AdvisoryMatch>();
    public DbSet<Domain.Advisories.AdvisoryMatchEvent> AdvisoryMatchEvents => Set<Domain.Advisories.AdvisoryMatchEvent>();
    public DbSet<Domain.Advisories.AdvisoryCorrelationState> AdvisoryCorrelationStates => Set<Domain.Advisories.AdvisoryCorrelationState>();
    public DbSet<Domain.Alerts.AlertFlow> AlertFlows => Set<Domain.Alerts.AlertFlow>();
    public DbSet<Domain.Alerts.FlowRun> FlowRuns => Set<Domain.Alerts.FlowRun>();
    public DbSet<Domain.Alerts.ResponseTargets> ResponseTargets => Set<Domain.Alerts.ResponseTargets>();
    public DbSet<Domain.Alerts.AlertRule> AlertRules => Set<Domain.Alerts.AlertRule>();
    public DbSet<Domain.Alerts.Team> Teams => Set<Domain.Alerts.Team>();
    public DbSet<Domain.Alerts.TeamSubstitute> TeamSubstitutes => Set<Domain.Alerts.TeamSubstitute>();
    public DbSet<Domain.Alerts.SecurityAlert> SecurityAlerts => Set<Domain.Alerts.SecurityAlert>();
    public DbSet<Domain.Alerts.SecurityAlertEvent> SecurityAlertEvents => Set<Domain.Alerts.SecurityAlertEvent>();
    public DbSet<Domain.Alerts.AlertDelivery> AlertDeliveries => Set<Domain.Alerts.AlertDelivery>();
    public DbSet<Domain.Alerts.AlertPreference> AlertPreferences => Set<Domain.Alerts.AlertPreference>();
    public DbSet<Domain.Alerts.AlertContact> AlertContacts => Set<Domain.Alerts.AlertContact>();
    public DbSet<Domain.Communications.CustomerSecurityContact> CustomerSecurityContacts => Set<Domain.Communications.CustomerSecurityContact>();
    public DbSet<Domain.Communications.CustomerCommunication> CustomerCommunications => Set<Domain.Communications.CustomerCommunication>();
    public DbSet<Domain.Communications.CommunicationRevision> CommunicationRevisions => Set<Domain.Communications.CommunicationRevision>();
    public DbSet<Domain.Communications.CommunicationEvent> CommunicationEvents => Set<Domain.Communications.CommunicationEvent>();
    public DbSet<Domain.Communications.CommunicationDelivery> CommunicationDeliveries => Set<Domain.Communications.CommunicationDelivery>();
    public DbSet<Domain.Communications.CommunicationSettings> CommunicationSettings => Set<Domain.Communications.CommunicationSettings>();
    public DbSet<Domain.KnownIssues.KnownIssue> KnownIssues => Set<Domain.KnownIssues.KnownIssue>();
    public DbSet<Domain.KnownIssues.KnownIssueRevision> KnownIssueRevisions => Set<Domain.KnownIssues.KnownIssueRevision>();
    public DbSet<Domain.KnownIssues.KnownIssueAssessment> KnownIssueAssessments => Set<Domain.KnownIssues.KnownIssueAssessment>();
    public DbSet<Domain.KnownIssues.KnownIssueStatement> KnownIssueStatements => Set<Domain.KnownIssues.KnownIssueStatement>();

    public DbSet<Domain.Environments.EnvironmentComponent> EnvironmentComponents => Set<Domain.Environments.EnvironmentComponent>();

    public DbSet<Domain.Environments.EnvironmentSettings> EnvironmentSettings => Set<Domain.Environments.EnvironmentSettings>();

    public DbSet<Domain.Environments.EnvironmentFact> EnvironmentFacts => Set<Domain.Environments.EnvironmentFact>();

    public DbSet<Domain.Upgrades.UpgradePolicy> UpgradePolicies => Set<Domain.Upgrades.UpgradePolicy>();

    public DbSet<Domain.Upgrades.InstallationLink> InstallationLinks => Set<Domain.Upgrades.InstallationLink>();

    public DbSet<Domain.Upgrades.UpgradePlan> UpgradePlans => Set<Domain.Upgrades.UpgradePlan>();

    public DbSet<Domain.Strategies.PatchComparison> PatchComparisons => Set<Domain.Strategies.PatchComparison>();

    public DbSet<Domain.Strategies.PatchDecision> PatchDecisions => Set<Domain.Strategies.PatchDecision>();
    public DbSet<Domain.KnownIssues.KnownIssueReference> KnownIssueReferences => Set<Domain.KnownIssues.KnownIssueReference>();
    public DbSet<Domain.Ai.AiSettings> AiSettings => Set<Domain.Ai.AiSettings>();
    public DbSet<Domain.Ai.AiTask> AiTasks => Set<Domain.Ai.AiTask>();
    public DbSet<Domain.Ai.AiProfile> AiProfiles => Set<Domain.Ai.AiProfile>();
    public DbSet<Domain.Ai.AiUsage> AiUsage => Set<Domain.Ai.AiUsage>();

    /// <summary>
    /// ASP.NET Core data-protection keys (they encrypt session cookies). Kept in the database so
    /// sessions survive an API restart and every API instance can read them.
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Read by the query filters on every query; EF parameterises it per execution.</summary>
    internal Guid CurrentTenantId => tenantScope?.TenantId ?? Guid.Empty;

    /// <summary>The tenant the database session runs as (row-level security, <see cref="TenantSession"/>).</summary>
    internal Guid? SessionTenantId => tenantScope?.TenantId;

    /// <summary>The member's product limit for the database session; null: all products.</summary>
    internal IReadOnlyList<Guid>? SessionProducts => tenantScope?.Products;

    /// <summary>Read by the product filters on every query, like <see cref="CurrentTenantId"/>.</summary>
    internal bool AllProducts => tenantScope?.Products is null;

    internal Guid[] VisibleProducts => tenantScope?.Products is { } products ? [.. products] : [];

    internal bool SessionCrossTenant => tenantScope?.IsCrossTenant ?? false;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AftoryDbContext).Assembly);
        modelBuilder.HasDbFunction(typeof(SqlPattern).GetMethod(nameof(SqlPattern.Plain))!).HasTranslation(args => new SqlFunctionExpression("translate",
            [args[0], new SqlConstantExpression(SqlPattern.Accented, args[0].TypeMapping), new SqlConstantExpression(SqlPattern.Unaccented, args[0].TypeMapping)],
            nullable: true, argumentsPropagateNullability: [true, false, false], typeof(string), args[0].TypeMapping));

        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => typeof(ITenantOwned).IsAssignableFrom(e.ClrType)))
        {
            var parameter = Expression.Parameter(entity.ClrType, "e");
            var body = Expression.Equal(
                Expression.Property(parameter, nameof(ITenantOwned.TenantId)),
                Expression.Property(Expression.Constant(this), nameof(CurrentTenantId)));
            modelBuilder.Entity(entity.ClrType).HasQueryFilter(TenantFilter, Expression.Lambda(body, parameter));
            LimitToProducts(modelBuilder, entity, parameter);
        }

        base.OnModelCreating(modelBuilder);
    }

    /// <summary>
    /// The member's product limit (PSCP-149) on every table that carries a product, its own or an inherited one. Tables
    /// where visibility follows other rows have no filter here; the database's policy alone answers for them.
    /// </summary>
    private void LimitToProducts(ModelBuilder modelBuilder, IMutableEntityType entity, ParameterExpression parameter)
    {
        if (ProductScopes.Of(entity.GetTableName()) is not { Kind: ProductScopeKind.Product or ProductScopeKind.Inherited } table)
        {
            return;
        }

        Expression product;
        if (table.Kind == ProductScopeKind.Inherited)
        {
            // Written by the database only: whatever EF sends with a new row, the trigger puts the parent's product in its place.
            modelBuilder.Entity(entity.ClrType).Property<Guid?>(ProductScopes.InheritedProperty).HasColumnName(ProductScopes.Column);
            product = Expression.Call(typeof(EF), nameof(EF.Property), [typeof(Guid?)], parameter, Expression.Constant(ProductScopes.InheritedProperty));
        }
        else
        {
            product = Expression.Property(parameter, entity.ClrType == typeof(Product) ? nameof(Product.Id) : "ProductId");
        }

        if (product.Type == typeof(Guid?))
        {
            product = Expression.Property(product, nameof(Nullable<Guid>.Value));
        }

        var visible = Expression.OrElse(
            Expression.Property(Expression.Constant(this), nameof(AllProducts)),
            Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)],
                Expression.Property(Expression.Constant(this), nameof(VisibleProducts)), product));
        modelBuilder.Entity(entity.ClrType).HasQueryFilter(ProductFilter, Expression.Lambda(visible, parameter));
    }
}
