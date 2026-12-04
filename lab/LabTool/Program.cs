// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Lab helper (not product code):
//   release-manifest <buildId> <versionLabel> <publishDir> <out.json>
//       Identity of a build: every assembly with its MVID and SHA-256, as published.
//   observe <url> <out.json>
//       Reads a node's runtime manifest and writes an ingest event in the docs/06 §4 shape.
//   match <releaseManifestsDir> <eventsDir> <out.md>
//       Spike of release recognition (FR-042): a node runs release R only if every assembly of R is
//       loaded with the same MVID. The version label is never used to decide.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

var json = new JsonSerializerOptions { WriteIndented = true };

return args switch
{
    ["release-manifest", var buildId, var label, var dir, var output] => ReleaseManifest(buildId, label, dir, output),
    ["observe", var url, var output] => await Observe(url, output),
    ["match", var releasesDir, var eventsDir, var output] => Match(releasesDir, eventsDir, output),
    _ => Usage(),
};

int Usage()
{
    Console.Error.WriteLine("usage: release-manifest <buildId> <label> <publishDir> <out> | observe <url> <out> | match <releasesDir> <eventsDir> <out>");
    return 2;
}

int ReleaseManifest(string buildId, string label, string dir, string output)
{
    var artifacts = new JsonArray();
    foreach (var file in Directory.EnumerateFiles(dir, "*.dll").OrderBy(f => f, StringComparer.Ordinal))
    {
        using var stream = File.OpenRead(file);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) continue;
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly) continue;
        var mvid = md.GetGuid(md.GetModuleDefinition().Mvid);
        stream.Position = 0;
        artifacts.Add(new JsonObject
        {
            ["name"] = Path.GetFileName(file),
            ["mvid"] = mvid.ToString(),
            ["algorithm"] = "sha256",
            ["digest"] = Convert.ToHexStringLower(SHA256.HashData(stream)),
        });
    }

    var doc = new JsonObject
    {
        ["schemaVersion"] = 1,
        ["releaseExternalId"] = buildId,
        ["versionLabel"] = label,
        ["identity"] = "every listed assembly loaded with the listed MVID",
        ["artifacts"] = artifacts,
    };
    File.WriteAllText(output, doc.ToJsonString(json) + "\n");
    Console.WriteLine($"{buildId}: {artifacts.Count} assemblies -> {output}");
    return 0;
}

async Task<int> Observe(string url, string output)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    HttpResponseMessage response;
    try
    {
        response = await http.GetAsync(new Uri(new Uri(url), "/.well-known/aftory/runtime-manifest"));
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        Console.WriteLine($"{url}: unreachable ({ex.GetType().Name}); no event written, state stays unknown");
        return 3;
    }

    if (!response.IsSuccessStatusCode)
    {
        Console.WriteLine($"{url}: HTTP {(int)response.StatusCode}; no event written, state stays unknown");
        return 3;
    }

    var m = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    var node = m["nodeExternalId"]!.GetValue<string>();
    var started = m["processStartedAt"]!.GetValue<DateTimeOffset>();
    var artifacts = new JsonArray(m["artifacts"]!.AsArray().Select(a => (JsonNode)new JsonObject
    {
        ["name"] = a!["name"]!.GetValue<string>(),
        ["mvid"] = a["mvid"]!.GetValue<string>(),
        ["algorithm"] = "sha256",
        ["digest"] = a["digestAtStartup"]?.GetValue<string>(),
        ["diskChangedSinceStartup"] = a["diskChangedSinceStartup"]!.GetValue<bool>(),
    }).ToArray());

    // One id per observation: node + process start + observation time. A first draft used only
    // node + process start; re-observing the same process after a file swap then produced the same
    // id with different content, which docs/06 §4 treats as a 409 conflict (finding for PSCP-004).
    var observedAt = m["observedAt"]!.GetValue<DateTimeOffset>();
    var eventId = $"lab-{node}-{started.UtcTicks}-{observedAt.UtcTicks}";
    var evt = new JsonObject
    {
        ["schemaVersion"] = 1,
        ["eventId"] = eventId,
        ["kind"] = "runtime",
        ["installationExternalId"] = m["installationExternalId"]!.GetValue<string>(),
        ["nodeExternalId"] = node,
        ["observedAt"] = m["observedAt"]!.GetValue<DateTimeOffset>(),
        ["processStartedAt"] = started,
        ["method"] = m["method"]!.GetValue<string>(),
        ["runtime"] = m["runtime"]!.GetValue<string>(),
        ["artifacts"] = artifacts,
    };
    File.WriteAllText(output, evt.ToJsonString(json) + "\n");
    Console.WriteLine($"{url}: {artifacts.Count} loaded assemblies -> {output}");
    return 0;
}

int Match(string releasesDir, string eventsDir, string output)
{
    var releases = Directory.EnumerateFiles(releasesDir, "*.json").OrderBy(f => f, StringComparer.Ordinal)
        .Select(f => JsonNode.Parse(File.ReadAllText(f))!).ToList();
    var sb = new StringBuilder();
    sb.AppendLine("| Installation | Node | Observed | Recognised release | Label of that release | Reason |");
    sb.AppendLine("|---|---|---|---|---|---|");

    foreach (var file in Directory.EnumerateFiles(eventsDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
    {
        var evt = JsonNode.Parse(File.ReadAllText(file))!;
        var loaded = evt["artifacts"]!.AsArray().ToDictionary(a => a!["name"]!.GetValue<string>(), a => a!["mvid"]!.GetValue<string>());
        var swapped = evt["artifacts"]!.AsArray().Where(a => a!["diskChangedSinceStartup"]?.GetValue<bool>() == true).Select(a => a!["name"]!.GetValue<string>()).ToList();

        var candidates = releases.Where(r => r["artifacts"]!.AsArray().All(a =>
            loaded.TryGetValue(a!["name"]!.GetValue<string>(), out var mvid) && mvid == a["mvid"]!.GetValue<string>())).ToList();

        string release, label, reason;
        if (candidates.Count == 1)
        {
            release = candidates[0]["releaseExternalId"]!.GetValue<string>();
            label = candidates[0]["versionLabel"]!.GetValue<string>();
            reason = swapped.Count == 0 ? "all assemblies match by MVID" : $"loaded assemblies match; files changed on disk without restart: {string.Join(", ", swapped)} (needs review)";
        }
        else
        {
            release = "unknown";
            label = "-";
            reason = candidates.Count == 0 ? "no registered release matches every loaded assembly" : "ambiguous: several releases match";
        }

        sb.AppendLine($"| {evt["installationExternalId"]} | {evt["nodeExternalId"]} | {evt["observedAt"]} | {release} | {label} | {reason} |");
    }

    foreach (var file in Directory.EnumerateFiles(eventsDir, "*.missing").OrderBy(f => f, StringComparer.Ordinal))
    {
        var parts = File.ReadAllText(file).Trim().Split('|', 2);
        sb.AppendLine($"| {parts[0]} | {Path.GetFileNameWithoutExtension(file)} | - | unknown | - | {parts.ElementAtOrDefault(1)} |");
    }

    File.WriteAllText(output, sb.ToString());
    Console.Write(sb.ToString());
    return 0;
}
