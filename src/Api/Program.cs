// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization.Metadata;
using Aftory.Api.Auth;
using Aftory.Api.Commands;
using Aftory.Api.Endpoints;
using Aftory.Api.Http;
using Aftory.Infrastructure;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;

if (args.Length > 0 && args[0] == "healthcheck")
{
    return await ContainerHealthCheck.RunAsync(Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080");
}

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
});
if (args is ["create-tenant" or "password-link" or "domain-check" or "purge-tenant" or "purge-tenant-files" or "verify" or "operations", ..])
{
    // An operator reads what these commands print; their log lines would hide it. Warnings and errors still show.
    builder.Logging.AddFilter(level => level >= LogLevel.Warning);
}

builder.Services.AddAftoryInfrastructure(builder.Configuration);
builder.Services.AddAftoryAuthentication(builder.Configuration);
builder.Services.AddSingleton<Aftory.Api.Endpoints.IngestRateLimiter>();
builder.Services.AddSingleton<Aftory.Api.Endpoints.PublicFormLimiter>();
builder.Services.AddSingleton<Aftory.Api.Endpoints.PasswordAttemptLimiter>();
builder.Services.AddSingleton<Aftory.Api.Endpoints.AssistantLimiter>();
builder.Services.AddScoped<Aftory.Api.Endpoints.CampaignDetails>();
builder.Services.AddHostedService<DeniedAccessWriter>();
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = ctx => ctx.ProblemDetails.Extensions["correlationId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<RefusedByDatabase>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolver =
    (options.SerializerOptions.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(NoEmptyEntries.Apply));
builder.Services.AddOpenApi("v1");
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AftoryDbContext>("database", tags: ["ready"])
    .AddCheck<DatabaseRoleHealthCheck>("database_role", tags: ["ready"]);

var app = builder.Build();
ProductionGuards.CheckStartup(app.Environment, app.Configuration);

if (args.Length > 0 && args[0] == "migrate")
{
    return await DatabaseMigrator.MigrateAsync(app.Services);
}

if (args.Length > 0 && args[0] == "verify")
{
    return await VerifyCommand.RunAsync(app.Services, Console.Out);
}

if (args.Length > 0 && args[0] == "operations")
{
    return await OperationsCommand.RunAsync(app.Services, Console.Out);
}

if (args.Length > 0 && args[0] == "create-tenant")
{
    return await CreateTenantCommand.RunAsync(app.Services, args, Console.Out);
}

if (args.Length > 0 && args[0] == "password-link")
{
    return await PasswordLinkCommand.RunAsync(app.Services, args, Console.Out);
}

if (args.Length > 0 && args[0] == "domain-check")
{
    return await DomainCheckCommand.RunAsync(app.Services, Console.Out);
}

if (args.Length > 0 && args[0] == "purge-tenant")
{
    return await PurgeTenantCommand.RunAsync(app.Services, args, Console.Out);
}

if (args.Length > 0 && args[0] == "purge-tenant-files")
{
    return await PurgeTenantCommand.RunFilesAsync(app.Services, args, Console.Out);
}

// Behind the bundled nginx (Compose) the scheme and client address come from the proxy, so the
// OIDC redirect URI is built with the public origin. Only enabled where a proxy is guaranteed.
if (app.Configuration.GetValue<bool>("Aftory:TrustForwardedHeaders"))
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseMiddleware<AuditContextMiddleware>();
app.UseMiddleware<CsrfMiddleware>();
app.UseMiddleware<ApiTokenGuardMiddleware>();
app.UseAuthorization();

// Liveness never touches dependencies; readiness requires the database.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
// Queues, workers, syncs and ingest for monitoring (NFR-08, docs/48): 200 when nothing needs attention, 503 otherwise.
// Instance-wide numbers only; the bundled nginx does not publish it.
app.MapGet("/health/operations", async (Aftory.Infrastructure.Platform.OperationsMonitor monitor, CancellationToken ct) =>
{
    var snapshot = await monitor.SnapshotAsync(ct);
    return Results.Json(snapshot, OperationsCommand.Json, statusCode: snapshot.Status == "ok" ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
}).ExcludeFromDescription();

if (app.Environment.IsDevelopment())
{
    // Draft document only; versioned contracts arrive with PSCP-004.
    app.MapOpenApi("/openapi/{documentName}.json");
}

app.MapSystemEndpoints();
app.MapReleaseNotesEndpoints();
app.MapLicenseEndpoints();
app.MapAuthEndpoints();
app.MapLocalAccountEndpoints();
app.MapMailboxEndpoints();
app.MapMembershipEndpoints();
app.MapIdpMappingEndpoints();
app.MapPlatformEndpoints();
app.MapProductEndpoints();
app.MapLifecycleEndpoints();
app.MapFleetEndpoints();
app.MapSearchEndpoints();
app.MapFleetReportEndpoints();
app.MapSbomEndpoints();
app.MapInstalledBaseEndpoints();
app.MapInstallationImportEndpoints();
app.MapFindingEndpoints();
app.MapExploitDataEndpoints();
app.MapAdvisoryEndpoints();
app.MapAlertEndpoints();
app.MapTeamEndpoints();
app.MapFlowEndpoints();
app.MapNoticeEndpoints();
app.MapPublicAdvisoryEndpoints();
app.MapTechnicalFileEndpoints();
app.MapAiEndpoints();
app.MapDataQuestionEndpoints();
app.MapAssistantEndpoints();
app.MapReportingEndpoints();
app.MapVexEndpoints();
app.MapAssessmentEndpoints();
app.MapKnownIssueEndpoints();
app.MapEnvironmentEndpoints();
app.MapUpgradeEndpoints();
app.MapPatchStrategyEndpoints();
app.MapSourceEndpoints();
app.MapMeasurementToolEndpoints();
app.MapIngestEndpoints();
app.MapOfflineReportEndpoints();
app.MapNodeEvidenceEndpoints();
app.MapExposureEndpoints();
app.MapVulnerabilityListEndpoints();
app.MapVulnerabilityIdentityEndpoints();
app.MapCampaignEndpoints();
app.MapPlanningEndpoints();
app.MapPlanEndpoints();
app.MapCampaignClosureEndpoints();
app.MapReportEndpoints();
app.MapEvidencePackEndpoints();
app.MapCraEndpoints();
app.MapVulnerabilityReportEndpoints();
app.MapPublicReportFormEndpoints();
app.MapDependencyTrackEndpoints();
app.MapJiraEndpoints();
app.MapWebhookEndpoints();
app.MapApiTokenEndpoints();
app.MapCustomerViewEndpoints();
app.MapCustomerScanEndpoints();
app.MapPipelineEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;
