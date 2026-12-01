// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure;
using Aftory.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
});

builder.Services.AddAftoryInfrastructure(builder.Configuration);
builder.Services.AddHostedService<HeartbeatService>();
builder.Services.AddHostedService<PlatformWorker>();

await builder.Build().RunAsync();
