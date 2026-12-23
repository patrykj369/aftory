// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure;
using Aftory.Worker;

// "healthcheck": the container probe (docs/49). Healthy while the main loop has touched its file recently.
if (args.Length > 0 && args[0] == "healthcheck")
{
    return WorkerAlive.Check(new ConfigurationBuilder().AddEnvironmentVariables().Build(), DateTimeOffset.UtcNow) ? 0 : 1;
}

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
});

builder.Services.AddAftoryInfrastructure(builder.Configuration);
Aftory.Infrastructure.Persistence.ProductionGuards.CheckStartup(builder.Environment, builder.Configuration);
builder.Services.AddHostedService<HeartbeatService>();
builder.Services.AddHostedService<PlatformWorker>();
builder.Services.AddHostedService<AdvisoryWorker>();
builder.Services.AddHostedService<AiWorker>();
builder.Services.AddHostedService<CustomerPortalWorker>();
builder.Services.AddHostedService<LicenseWorker>();

await builder.Build().RunAsync();
return 0;
