// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;

namespace Aftory.Emitter;

/// <summary>Command line of aftory-emit, separate from Main so tests run it with their own client and output.</summary>
public static class Cli
{
    public const string Usage = """
        usage:
          aftory-emit manifest   --release <id> --version <label> --publish-dir <dir> [--kind dotnet|jvm] [--published-at <utc>] [--out <file>]
          aftory-emit release    --product <externalId> --manifest <file>
          aftory-emit sbom       --product <externalId> --release <id> --file <sbom>
                                 [--format cyclonedx-json|cyclonedx-xml|spdx-json|spdx-tag-value]  (default from the file name:
                                 *.spdx.json, *.spdx, *.xml, otherwise CycloneDX JSON)
          aftory-emit deployment --installation <externalId> --node <externalId> --release <id> --run <runId>
                                 [--attempt <n>] [--result succeeded|failed|canceled] [--system <name>] [--at <utc>]
          aftory-emit event      --file <event.json> [--dry-run]   (an ingest event, e.g. written by aftory-measure)
        --dry-run asks what Aftory would do with the event and stores nothing; it also works before the source is activated.
        environment: AFTORY_URL (https://aftory.example), AFTORY_TOKEN (source credential; never on the command line)
        exit codes: 0 stored or already known (dry run: would be accepted), 1 refused by Aftory (dry run: would be refused
                    or quarantined), 2 usage, 3 Aftory unavailable
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, Func<string, string?> environment, HttpClient? http,
        CancellationToken ct)
    {
        var dryRun = args.Length > 0 && args[0] == "event" && args.Contains("--dry-run");
        if (dryRun)
        {
            args = [.. args.Where(a => a != "--dry-run")];
        }

        if (args.Length == 0 || !TryOptions(args[1..], out var o))
        {
            await error.WriteLineAsync(Usage);
            return 2;
        }

        try
        {
            if (args[0] == "manifest")
            {
                var kind = o.TryGetValue("kind", out var k) ? k : "dotnet";
                if (kind is not ("dotnet" or "jvm"))
                {
                    await error.WriteLineAsync(Usage);
                    return 2;
                }

                var manifest = kind == "jvm"
                    ? ReleaseManifestBuilder.BuildJvm(Need(o, "release"), Need(o, "version"), Need(o, "publish-dir"), Time(o, "published-at"))
                    : ReleaseManifestBuilder.Build(Need(o, "release"), Need(o, "version"), Need(o, "publish-dir"), Time(o, "published-at"));
                var text = manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n";
                if (o.TryGetValue("out", out var file))
                {
                    await File.WriteAllTextAsync(file, text, ct);
                    await output.WriteLineAsync($"{manifest["artifacts"]!.AsArray().Count} {(kind == "jvm" ? "JARs" : "assemblies")} -> {file}");
                }
                else
                {
                    await output.WriteAsync(text);
                }

                return 0;
            }

            if (args[0] is not ("release" or "sbom" or "deployment" or "event")
                || (args[0] == "sbom" && o.TryGetValue("format", out var f) && !AftoryClient.SbomMediaTypes.ContainsKey(f)))
            {
                await error.WriteLineAsync(Usage);
                return 2;
            }

            var token = environment("AFTORY_TOKEN");
            if (string.IsNullOrWhiteSpace(token))
            {
                await error.WriteLineAsync("AFTORY_TOKEN is not set: give the pipeline a source credential as a secret variable.");
                return 2;
            }

            HttpClient? owned = null;
            if (http is null)
            {
                var url = environment("AFTORY_URL");
                if (!Uri.TryCreate(url, UriKind.Absolute, out var baseUri) || (baseUri.Scheme != "https" && !baseUri.IsLoopback))
                {
                    await error.WriteLineAsync("AFTORY_URL must be an absolute https URL (http only for localhost).");
                    return 2;
                }

                owned = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(60) };
            }

            using (owned)
            {
                var client = new AftoryClient(http ?? owned!, token.Trim());
                if (dryRun)
                {
                    return await DryRunAsync(await client.EventDryRunAsync(await File.ReadAllTextAsync(Need(o, "file"), ct), ct), output, error);
                }

                var result = args[0] switch
                {
                    "release" => await client.RegisterReleaseAsync(Need(o, "product"), await File.ReadAllTextAsync(Need(o, "manifest"), ct), ct),
                    "sbom" => await client.ImportSbomAsync(Need(o, "product"), Need(o, "release"), await File.ReadAllTextAsync(Need(o, "file"), ct),
                        o.GetValueOrDefault("format") ?? AftoryClient.SbomFormatOf(Need(o, "file")), ct),
                    "event" => await client.EventAsync(await File.ReadAllTextAsync(Need(o, "file"), ct), ct),
                    _ => await client.DeploymentAsync(new Deployment(Need(o, "installation"), Need(o, "node"), Need(o, "release"), Need(o, "run"),
                        Result(o.GetValueOrDefault("result", "succeeded")), Time(o, "at") ?? DateTimeOffset.UtcNow, o.GetValueOrDefault("system", "azure-devops"),
                        int.Parse(o.GetValueOrDefault("attempt", "1"), NumberStyles.None, CultureInfo.InvariantCulture)), ct),
                };
                var line = $"{args[0]}: {result.Outcome} ({result.Status?.ToString(CultureInfo.InvariantCulture) ?? "no answer"}){Validation(result)}";
                await (result.ExitCode == 0 ? output : error).WriteLineAsync(line);
                if (result.ExitCode != 0 && result.Body.Length > 0)
                {
                    await error.WriteLineAsync(result.Body.Length <= 2000 ? result.Body : result.Body[..2000]);
                }

                return result.ExitCode;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or IOException or InvalidOperationException
            or UnauthorizedAccessException)
        {
            await error.WriteLineAsync(ex.Message);
            return 2;
        }
    }

    /// <summary>One line saying what would happen; the exit code lets a pipeline stop before the real send.</summary>
    private static async Task<int> DryRunAsync(EmitResult result, TextWriter output, TextWriter error)
    {
        if (result.Outcome != EmitOutcome.AlreadyKnown)
        {
            await error.WriteLineAsync($"dry run: {result.Outcome} ({result.Status?.ToString(CultureInfo.InvariantCulture) ?? "no answer"})");
            if (result.Body.Length > 0)
            {
                await error.WriteLineAsync(result.Body.Length <= 2000 ? result.Body : result.Body[..2000]);
            }

            return result.ExitCode == 0 ? 1 : result.ExitCode;
        }

        using var doc = System.Text.Json.JsonDocument.Parse(result.Body);
        var root = doc.RootElement;
        string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        var reasons = root.TryGetProperty("validationReasons", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Array
            ? string.Join(", ", r.EnumerateArray().Select(x => x.GetString()))
            : "";
        var refusal = Text("refusal");
        var validation = Text("validation");
        // A source that is not active yet is the normal case while onboarding: say what happens once it is.
        var pending = refusal == "source_not_active" && validation is not null;
        var parts = new List<string>
        {
            pending ? $"would be {validation} once the source is activated" : refusal is null ? $"would be {validation}" : $"would be refused: {refusal}",
        };
        if ((refusal is null || pending) && reasons.Length > 0)
        {
            parts[0] += $" ({reasons})";
        }

        parts.Add($"node {Text("node")}");
        if (root.TryGetProperty("recognition", out var rec) && rec.ValueKind == System.Text.Json.JsonValueKind.Object
            && rec.TryGetProperty("status", out var status))
        {
            parts.Add($"release {status.GetString()}");
        }

        if (Text("alreadyReceived") is { } already)
        {
            parts.Add(already == "same" ? "already received" : "event id already used for a different event");
        }

        var ok = (refusal is null || pending) && validation == "accepted";
        await (ok ? output : error).WriteLineAsync($"dry run: {string.Join("; ", parts)}; nothing stored");
        return ok ? 0 : 1;
    }

    /// <summary>An event is stored even when Aftory cannot use it yet (unknown node, outside scope); the step log says so.</summary>
    private static string Validation(EmitResult result)
    {
        if (result.ExitCode != 0 || result.Body.Length == 0)
        {
            return "";
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(result.Body);
            if (!doc.RootElement.TryGetProperty("validation", out var v) || v.GetString() is not { } validation || validation == "accepted")
            {
                return "";
            }

            var reasons = doc.RootElement.TryGetProperty("validationReasons", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Array
                ? string.Join(", ", r.EnumerateArray().Select(x => x.GetString()))
                : "";
            return $" {validation}: {reasons}";
        }
        catch (System.Text.Json.JsonException)
        {
            return "";
        }
    }

    /// <summary>
    /// Accepts the contract's values, Azure DevOps' Agent.JobStatus (Succeeded, SucceededWithIssues, Failed, Canceled) and
    /// GitHub Actions' job.status (success, failure, cancelled), so a step can pass the platform's own value (docs/38, docs/61).
    /// </summary>
    public static string Result(string value) => value.ToLowerInvariant() switch
    {
        "succeeded" or "succeededwithissues" or "success" => "succeeded",
        "failed" or "failure" => "failed",
        "canceled" or "cancelled" => "canceled",
        _ => throw new ArgumentException("--result must be succeeded, failed or canceled."),
    };

    private static bool TryOptions(string[] args, out Dictionary<string, string> options)
    {
        options = new(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || args[i] == "--token")
            {
                return false;
            }

            options[args[i][2..]] = args[i + 1];
        }

        return true;
    }

    private static string Need(Dictionary<string, string> o, string name) =>
        o.TryGetValue(name, out var v) && v.Length > 0 ? v : throw new ArgumentException($"--{name} is required.");

    private static DateTimeOffset? Time(Dictionary<string, string> o, string name) =>
        o.TryGetValue(name, out var v) ? DateTimeOffset.Parse(v, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal) : null;
}
