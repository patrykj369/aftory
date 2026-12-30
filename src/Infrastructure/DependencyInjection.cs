// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Time;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Aftory";

    /// <summary>
    /// Registers the database, tenant scope, identity services and clock. Fails fast when the connection string is missing:
    /// there is deliberately no default with credentials in appsettings (no secrets in the repo).
    /// </summary>
    public static IServiceCollection AddAftoryInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // The migrate step is given only the owner connection (AftoryMigrations); everything else runs with the runtime
        // role in ConnectionStrings:Aftory, and readiness refuses an owner connection in Production (docs/17 §2a).
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = configuration.GetConnectionString(Persistence.DatabaseMigrator.MigrationsConnectionStringName);
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not configured. " +
                "Set ConnectionStrings__Aftory in the environment (see infra/compose/.env.example).");
        }

        services.AddDbContext<AftoryDbContext>(options => options.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsHistoryTable("__ef_migrations_history", AftoryDbContext.Schema))
            .AddInterceptors(TenantSessionInterceptor.Instance));

        // Data-protection keys live in PostgreSQL so the API (session cookies, stored integration keys) and the worker
        // (which decrypts those keys to synchronise) share them, encrypted with a secret kept outside the database
        // (KeyEncryptionKeys, docs/17 §2). Production refuses to start without that secret (ProductionGuards).
        var keyEncryption = KeyEncryptionKeys.From(configuration);
        services.AddSingleton(keyEncryption);
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("aftory")
            .PersistKeysToDbContext<AftoryDbContext>();
        if (keyEncryption.Configured)
        {
            dataProtection.AddKeyManagementOptions(o => o.XmlEncryptor = new SecretXmlEncryptor(keyEncryption));
        }

        services.AddScoped<TenantScope>();
        services.AddScoped<ITenantScope>(sp => sp.GetRequiredService<TenantScope>());
        services.AddScoped<IdentityService>();
        services.AddScoped<IdpRoleMappingService>();
        services.AddSingleton(LocalAccountOptions.From(configuration));
        services.AddSingleton<PasswordHashing>();
        services.AddSingleton(DomainOptions.From(configuration));
        services.AddSingleton<DomainDirectory>();
        services.AddScoped<LocalAccountService>();
        services.AddScoped<AccountMail>();
        services.AddScoped<ApiTokenService>();

        services.AddSingleton(configuration.GetSection("Jobs").Get<JobOptions>() ?? new JobOptions());
        services.AddSingleton(configuration.GetSection("Outbox").Get<OutboxOptions>() ?? new OutboxOptions());
        services.AddSingleton(configuration.GetSection("Operations").Get<OperationsOptions>() ?? new OperationsOptions());
        services.AddScoped<OperationsMonitor>();
        services.AddSingleton(configuration.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions());
        services.AddSingleton(configuration.GetSection("Ingest").Get<Evidence.IngestOptions>() ?? new Evidence.IngestOptions());
        services.AddScoped<AuditContext>();
        services.AddScoped<AuditLog>();
        services.AddScoped<AuditObjects>();
        services.AddScoped<Outbox>();
        services.AddScoped<JobScheduler>();
        services.AddScoped<IdempotencyService>();
        services.AddScoped<Products.ProductRegistry>();
        services.AddScoped<Products.ReleaseDiscovery>();
        services.AddScoped<Products.ReleaseLifecycle>();
        services.AddScoped<Products.SbomImports>();
        services.AddSingleton(Licensing.LicenseTrust.ThisBuild);
        services.AddSingleton<Licensing.LicenseTransport>();
        services.AddSingleton<Licensing.LicenseRenewal>();
        services.AddScoped<Licensing.Licenses>();
        services.AddScoped<InstalledBase.InstalledBaseRegistry>();
        services.AddScoped<InstalledBase.DeclaredVersions>();
        services.AddScoped<InstalledBase.InstallationImports>();
        services.AddScoped<IJobHandler, InstalledBase.InstallationImportHandler>();
        services.AddSingleton<Products.CycloneDxValidator>();
        services.AddSingleton<Products.CycloneDxXmlValidator>();
        services.AddSingleton<Products.SpdxValidator>();
        services.AddSingleton<Products.SbomValidator>();
        services.AddScoped<IJobHandler, Products.SbomImportHandler>();
        services.AddScoped<Findings.FindingImports>();
        services.AddScoped<Findings.ExploitDataService>();
        services.AddScoped<Findings.VulnerabilityList>();
        services.AddScoped<Findings.VulnerabilityLinks>();
        services.AddScoped<Search.RecordSearch>();
        services.AddScoped<Findings.VexService>();
        services.AddScoped<Cra.CraCases>();
        services.AddSingleton(configuration.GetSection("Intake").Get<Intake.IntakeOptions>() ?? new Intake.IntakeOptions());
        services.AddScoped<Intake.IntakeDesk>();
        services.AddScoped<Intake.VulnerabilityReports>();
        services.AddSingleton((configuration.GetSection("CustomerPortal").Get<CustomerAccess.CustomerPortalOptions>() ?? new CustomerAccess.CustomerPortalOptions()).Validated());
        services.AddSingleton<CustomerAccess.CustomerPortalTransport>();
        services.AddSingleton<CustomerAccess.CustomerPortalClient>();
        services.AddSingleton<CustomerAccess.CustomerPortalSync>();
        services.AddScoped<CustomerAccess.CustomerSnapshots>();
        services.AddScoped<CustomerAccess.CustomerAccessService>();
        services.AddScoped<CustomerAccess.CustomerViews>();
        services.AddScoped<CustomerScans.ScanAnswers>();
        services.AddScoped<CustomerScans.CustomerScanService>();
        services.AddSingleton(configuration.GetSection("Webhooks").Get<Notifications.WebhookOptions>() ?? new Notifications.WebhookOptions());
        services.AddSingleton<Notifications.WebhookTransport>();
        services.AddScoped<Notifications.WebhookNotifier>();
        services.AddScoped<Notifications.WebhookService>();
        services.AddScoped<IJobHandler, Notifications.WebhookDeliveryHandler>();
        services.AddScoped<Notifications.WebhookSignalEvaluator>();
        services.AddSingleton<Notifications.WebhookSweep>();
        services.AddSingleton<Findings.FindingReportValidator>();
        services.AddScoped<IJobHandler, Findings.FindingImportHandler>();
        services.AddScoped<Findings.ReleaseAssessments>();
        services.AddScoped<Findings.JoinedVulnerabilities>();
        services.AddScoped<Findings.VulnerabilityIdentities>();
        services.AddScoped<KnownIssues.KnownIssueRegistry>();
        services.AddScoped<KnownIssues.KnownIssueAssessments>();
        services.AddScoped<KnownIssues.IssueConditionEvaluator>();
        services.AddScoped<KnownIssues.KnownIssueImpact>();
        services.AddScoped<Campaigns.IssueCampaignScope>();
        services.AddScoped<KnownIssues.KnownIssueStatements>();
        services.AddScoped<Environments.EnvironmentComponents>();
        services.AddScoped<Environments.InstallationEnvironments>();
        services.AddScoped<Upgrades.UpgradePolicies>();
        services.AddScoped<Upgrades.UpgradeEvaluator>();
        services.AddScoped<Campaigns.CampaignTaskDrafts>();
        services.AddScoped<Upgrades.UpgradePlans>();
        services.AddScoped<Strategies.PatchStrategyService>();
        services.AddScoped<Upgrades.InstallationLinkService>();
        services.AddScoped<IOutboxHandler, Findings.ReviewOnSbomRevision>();
        services.AddScoped<IOutboxHandler, Findings.ReviewOnFindingNotReported>();
        services.AddScoped<Evidence.SourceRegistry>();
        services.AddSingleton<Platform.DeniedAccess>();
        services.AddScoped<Evidence.SourceAuthenticator>();
        services.AddScoped<Evidence.SourceDirectory>();
        services.AddScoped<Evidence.EvidencePolicies>();
        services.AddScoped<Evidence.EventIngest>();
        services.AddScoped<Evidence.OfflineReports>();
        services.AddScoped<Evidence.IntegrationHealth>();
        services.AddScoped<Evidence.NodeEvaluator>();
        services.AddScoped<Evidence.FleetEvaluator>();
        services.AddSingleton<Evidence.FleetSweep>();
        services.AddSingleton(configuration.GetSection("Retention").Get<Evidence.RetentionOptions>() ?? new Evidence.RetentionOptions());
        services.AddScoped<Evidence.RetentionCompaction>();
        services.AddSingleton<Evidence.RetentionSweep>();
        services.AddScoped<Evidence.FleetReports>();
        services.AddSingleton<Evidence.FleetReportScheduler>();
        services.AddScoped<IJobHandler, Evidence.FleetReportJobHandler>();
        foreach (var type in new[] { "node.evaluated", "lifecycle_policy.changed", "installation.scope_changed" })
        {
            services.AddScoped<IOutboxHandler>(sp => new Evidence.ReevaluateFleet(sp.GetRequiredService<AftoryDbContext>(),
                sp.GetRequiredService<Evidence.FleetEvaluator>(), type));
        }
        services.AddScoped<Evidence.Exposure>();
        services.AddScoped<Evidence.VulnerabilityStandings>();
        services.AddScoped<Evidence.LibraryUses>();
        services.AddScoped<IOutboxHandler, Evidence.RecordLoadedFiles>();
        services.AddScoped<Questions.DataQuestions>();
        services.AddScoped<Assistant.AssistantAccessService>();
        services.AddScoped<Assistant.AssistantTools>();
        services.AddScoped<Reporting.ReportBriefs>();
        services.AddScoped<Reporting.RemediationAdvisor>();
        services.AddScoped<Reporting.CraDrafts>();
        services.AddScoped<Campaigns.CampaignService>();
        services.AddScoped<Campaigns.CampaignClosure>();
        services.AddScoped<Campaigns.CampaignReports>();
        services.AddScoped<Campaigns.EvidencePacks>();
        services.AddSingleton(configuration.GetSection("DependencyTrack").Get<Integrations.DependencyTrackOptions>() ?? new Integrations.DependencyTrackOptions());
        services.AddSingleton<Integrations.DependencyTrackTransport>();
        services.AddSingleton<Integrations.DependencyTrackClient>();
        services.AddScoped<Integrations.DependencyTrackService>();
        services.AddScoped<IJobHandler, Integrations.DependencyTrackSyncHandler>();
        services.AddSingleton<Integrations.DependencyTrackScheduler>();
        services.AddSingleton(configuration.GetSection("Jira").Get<Integrations.JiraOptions>() ?? new Integrations.JiraOptions());
        services.AddSingleton<Integrations.JiraTransport>();
        services.AddSingleton<Integrations.JiraClient>();
        services.AddScoped<Integrations.JiraService>();
        services.AddScoped<IJobHandler, Integrations.JiraSyncHandler>();
        services.AddSingleton<Integrations.JiraScheduler>();
        services.AddSingleton(configuration.GetSection("Advisories").Get<Advisories.AdvisoryOptions>() ?? new Advisories.AdvisoryOptions());
        services.AddSingleton<Advisories.AdvisoryTransport>();
        services.AddSingleton<Advisories.AdvisorySync>();
        services.AddScoped<Advisories.SbomPlatforms>();
        services.AddScoped<Advisories.AdvisoryCorrelator>();
        services.AddScoped<Advisories.AdvisoryMonitoring>();
        services.AddScoped<IJobHandler, Advisories.AdvisoryCorrelationHandler>();
        services.AddSingleton<Advisories.AdvisoryCorrelationScheduler>();
        services.AddSingleton(configuration.GetSection("Alerts").Get<Alerts.AlertOptions>() ?? new Alerts.AlertOptions());
        services.AddSingleton(configuration.GetSection("Mail").Get<Notifications.MailOptions>() ?? new Notifications.MailOptions());
        services.AddScoped<Notifications.OrganisationMail>();
        services.AddSingleton<Alerts.AlertTransport>();
        services.AddScoped<Alerts.AlertSender>();
        services.AddScoped<Alerts.AlertTrigger>();
        services.AddScoped<Alerts.AlertRouter>();
        services.AddScoped<Alerts.TeamService>();
        services.AddScoped<Alerts.AlertEvaluator>();
        services.AddScoped<Alerts.AlertHandOver>();
        services.AddScoped<Alerts.FlowService>();
        services.AddScoped<IJobHandler, Alerts.FlowRunHandler>();
        services.AddScoped<Alerts.AlertDeadlineService>();
        services.AddScoped<Alerts.AlertDeadlineMonitor>();
        services.AddSingleton<Alerts.AlertDeadlineSweep>();
        services.AddScoped<Alerts.AlertService>();
        services.AddScoped<IJobHandler, Alerts.AlertEvaluationHandler>();
        services.AddScoped<IJobHandler, Alerts.AlertEscalationHandler>();
        services.AddScoped<IJobHandler, Alerts.AlertDeliveryHandler>();
        services.AddSingleton(configuration.GetSection("Communications").Get<Communications.CommunicationOptions>() ?? new Communications.CommunicationOptions());
        services.AddScoped<Communications.NoticeMailer>();
        services.AddScoped<Communications.CustomerContacts>();
        services.AddScoped<Communications.CommunicationService>();
        services.AddSingleton(_ => new PublicAdvisories.CsafSchema());
        services.AddScoped<PublicAdvisories.PublicAdvisoryService>();
        services.AddScoped<TechnicalFiles.TechnicalFileService>();
        services.AddScoped<IJobHandler, Communications.NoticeProposalHandler>();
        services.AddScoped<IJobHandler, Communications.NoticeDeliveryHandler>();
        Ai.AiRegistration.AddAftoryAi(services, configuration.GetSection("Ai").Get<Ai.AiOptions>() ?? new Ai.AiOptions());
        services.AddScoped<Campaigns.Overview>();
        services.AddScoped<Reporting.WaitingCounts>();
        services.AddSingleton<Campaigns.CampaignReviewSweep>();
        foreach (var type in new[] { Environments.InstallationEnvironments.Changed, "environment.dictionary_changed", "source.trust_changed", "known_issue.approved" })
        {
            services.AddScoped<IOutboxHandler>(sp => new Campaigns.ReturnConditionedInstallations(sp.GetRequiredService<Campaigns.IssueCampaignScope>(),
                sp.GetRequiredService<Campaigns.CampaignClosure>(), type));
        }

        foreach (var type in new[] { "node.evaluated", "assessment.approved", "assessment.review_required", "installation.scope_changed", "policy.changed",
            "source.trust_changed", "campaign.exception_revoked", "vulnerability.identity_changed", "known_issue.approved", "known_issue.assessments_changed" })
        {
            services.AddScoped<IOutboxHandler>(sp => new Campaigns.ReviewClosedCampaigns(sp.GetRequiredService<AftoryDbContext>(),
                sp.GetRequiredService<Campaigns.CampaignClosure>(), type));
        }
        services.AddScoped<Planning.ActionCatalog>();
        services.AddScoped<Planning.PlanService>();
        services.AddScoped<Planning.CompanyPlanner>();
        services.AddScoped<Planning.Drills>();
        services.AddScoped<IJobHandler, Planning.PlanComputeHandler>();
        foreach (var type in new[] { "evidence.received", "source.trust_changed", "installation.scope_changed", "policy.changed" })
        {
            services.AddScoped<IOutboxHandler>(sp => new Evidence.ReevaluateNodes(
                sp.GetRequiredService<AftoryDbContext>(), sp.GetRequiredService<Evidence.NodeEvaluator>(), type));
        }

        services.AddSingleton<Evidence.IngestEventValidator>();
        services.AddScoped<RawDocumentStore>();
        services.AddSingleton<JobRunner>();
        services.AddSingleton<OutboxDispatcher>();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        return services;
    }
}
