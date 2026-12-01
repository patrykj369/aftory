// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Endpoints;
using Aftory.Api.Http;
using Aftory.Infrastructure;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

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

builder.Services.AddAftoryInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = ctx => ctx.ProblemDetails.Extensions["correlationId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddOpenApi("v1");
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AftoryDbContext>("database", tags: ["ready"]);

var app = builder.Build();

if (args.Length > 0 && args[0] == "migrate")
{
    return await DatabaseMigrator.MigrateAsync(app.Services);
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

// Liveness never touches dependencies; readiness requires the database.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

if (app.Environment.IsDevelopment())
{
    // Draft document only; versioned contracts arrive with PSCP-004.
    app.MapOpenApi("/openapi/{documentName}.json");
}

app.MapSystemEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;
