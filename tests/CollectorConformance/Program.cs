// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Collector;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// The application the conformance kit talks to (PSCP-105, docs/85 §4): the collector is added as docs/41 tells a vendor to.
var builder = Host.CreateApplicationBuilder();
builder.Configuration.AddJsonFile(Path.GetFullPath(args[0]));
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddAftoryCollector(builder.Configuration.GetSection("Aftory:Collector"));
using var host = builder.Build();
await host.StartAsync();

var collector = host.Services.GetRequiredService<AftoryCollector>();
Say(new { ready = true });
while (await Console.In.ReadLineAsync() is { } command && command != "stop")
{
    if (command == "status")
    {
        Say(new { status = collector.Status });
    }
}

await host.StopAsync();

static void Say(object message)
{
    Console.Out.WriteLine(JsonSerializer.Serialize(message, JsonSerializerOptions.Web));
    Console.Out.Flush();
}
