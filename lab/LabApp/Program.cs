// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Reflection;
using Aftory.Lab.LabApp;
using Newtonsoft.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var installationId = app.Configuration["LAB_INSTALLATION_ID"] ?? "lab-unknown";
var nodeId = app.Configuration["LAB_NODE_ID"] ?? "node-unknown";
var exposeManifest = string.Equals(app.Configuration["LAB_RUNTIME_MANIFEST"], "true", StringComparison.OrdinalIgnoreCase);
var manifest = new RuntimeManifest();

var version = typeof(RuntimeManifest).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
var variant = typeof(RuntimeManifest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "LabVariant")?.Value;

// The JSON library is used on every request, so it is really loaded in the process.
app.MapGet("/", () => Results.Content(
    JsonConvert.SerializeObject(new { app = "Aftory Lab App", version, variant, installation = installationId, node = nodeId, notice = Greeting() }),
    "application/json"));

if (exposeManifest)
{
    // Read-only, no commands. In the real product this data is pushed by the optional Collector SDK
    // (FR-076–079) or an authorised operator measurement; the lab exposes it only on the lab network.
    app.MapGet("/.well-known/aftory/runtime-manifest", () => Results.Ok(manifest.Snapshot(installationId, nodeId)));
}

app.Run();

static string Greeting()
{
#if LAB_HOTFIX
    return "Synthetic lab data. Hotfix build.";
#else
    return "Synthetic lab data.";
#endif
}
