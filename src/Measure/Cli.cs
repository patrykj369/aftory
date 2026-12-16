// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Aftory.Observation;

namespace Aftory.Measure;

/// <summary>Command line of aftory-measure, separate from Main so tests run it with their own reader, clock and output.</summary>
public static class Cli
{
    public const string Usage = """
        usage:
          aftory-measure --installation <externalId> --node <externalId> (--pid <id> | --process <name>)
                         [--app-dir <dir>] [--claimed-release <id>] [--out <file>]
                         [--sign-key <private.pem> --key-id <id>]
          aftory-measure keygen --out-private <file> --out-public <file>
          aftory-measure sign --in <event.json> --key <private.pem> --key-id <id> --out <report.json>
        Reads which assemblies a running .NET process has loaded, once, and writes a runtime event for Aftory.
        Nothing is installed, nothing keeps running, nothing is sent: send the file with `aftory-emit event --file <file>`.
        With --sign-key the event is an offline-runtime event signed with that key (docs/60): upload it in Aftory when the
        server cannot reach Aftory. keygen makes the key pair (an Administrator registers the public key for the source and
        gets the key id); sign signs an offline-runtime event file as it is.
        exit codes: 0 done, 2 usage, 3 not measured or not written (Aftory keeps what it knew)
        """;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, IProcessReader reader, Func<DateTimeOffset> clock,
        CancellationToken ct)
    {
        if (args.Length > 0 && args[0] is "keygen" or "sign")
        {
            return await KeysAsync(args, output, error);
        }

        if (!TryOptions(args, out var o) || !o.TryGetValue("installation", out var installation) || !o.TryGetValue("node", out var node)
            || o.ContainsKey("pid") == o.ContainsKey("process") || o.ContainsKey("sign-key") != o.ContainsKey("key-id")
            || (o.TryGetValue("key-id", out var kid) && !Guid.TryParseExact(kid, "D", out _)))
        {
            await error.WriteLineAsync(Usage);
            return 2;
        }

        int pid;
        try
        {
            pid = o.TryGetValue("pid", out var p) ? int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture) : ByName(o["process"]);
        }
        catch (FormatException)
        {
            await error.WriteLineAsync("--pid must be a process id.");
            return 2;
        }
        catch (MeasurementException ex)
        {
            await error.WriteLineAsync($"not measured: {ex.Message}");
            return 3;
        }

        var target = new MeasurementTarget(installation, node, o.GetValueOrDefault("app-dir"), o.GetValueOrDefault("claimed-release"));
        try
        {
            var snapshot = reader.Read(pid);
            var observedAt = clock();
            var artifacts = RuntimeMeasurement.Artifacts(snapshot, target.ApplicationDirectory);
            if (!artifacts.Any(a => a.Loaded))
            {
                throw new MeasurementException($"Process {pid} has loaded no assembly from its application directory; check --app-dir.");
            }

            var signKey = o.TryGetValue("sign-key", out var keyFile) ? await File.ReadAllTextAsync(keyFile, ct) : null;
            var evt = signKey is null ? RuntimeMeasurement.Event(snapshot, target, artifacts, observedAt)
                : RuntimeMeasurement.OfflineEvent(snapshot, target, artifacts, observedAt);
            var text = evt.ToJsonString(Indented) + "\n";
            if (signKey is not null)
            {
                text = OfflineSigning.Sign(Encoding.UTF8.GetBytes(text), signKey, Guid.ParseExact(o["key-id"], "D"));
            }

            var changed = artifacts.Count(a => a.DiskChangedSinceStartup == true);
            var summary = string.Create(CultureInfo.InvariantCulture,
                $"process {pid} ({snapshot.Runtime}), started {snapshot.StartedAt:u}: {artifacts.Count(a => a.Loaded)} loaded, " +
                $"{artifacts.Count(a => !a.Loaded)} not loaded yet, {changed} replaced on disk since start-up");
            if (snapshot.InMemoryModules > 0)
            {
                summary += string.Create(CultureInfo.InvariantCulture, $", {snapshot.InMemoryModules} in-memory modules not attributable to a file");
            }

            if (o.TryGetValue("out", out var file))
            {
                await File.WriteAllTextAsync(file, text, ct);
                await output.WriteLineAsync($"{summary} -> {file}");
            }
            else
            {
                await output.WriteAsync(text);
                await error.WriteLineAsync(summary);
            }

            return 0;
        }
        catch (MeasurementException ex)
        {
            await error.WriteLineAsync($"not measured: {ex.Message}");
            return 3;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"not written: {ex.Message}");
            return 3;
        }
    }

    /// <summary>
    /// Exactly one process of that name, or nothing: on IIS several w3wp run, and `appcmd list wp` names the pid of each
    /// application pool. Guessing one would measure the wrong application.
    /// </summary>
    private static int ByName(string name)
    {
        var processes = Process.GetProcessesByName(name);
        try
        {
            return processes.Length switch
            {
                1 => processes[0].Id,
                0 => throw new MeasurementException($"No process named '{name}' is running."),
                _ => throw new MeasurementException(
                    $"{processes.Length} processes are named '{name}' ({string.Join(", ", processes.Select(p => p.Id).Order())}); pass --pid."),
            };
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>keygen and sign: they touch only the files named, never a process and never the network.</summary>
    private static async Task<int> KeysAsync(string[] args, TextWriter output, TextWriter error)
    {
        var keygen = args[0] == "keygen";
        string[] known = keygen ? ["out-private", "out-public"] : ["in", "key", "key-id", "out"];
        if (!TryOptions(args, 1, known, out var o) || known.Any(k => !o.ContainsKey(k))
            || (!keygen && !Guid.TryParseExact(o["key-id"], "D", out _)))
        {
            await error.WriteLineAsync(Usage);
            return 2;
        }

        try
        {
            if (keygen)
            {
                if (File.Exists(o["out-public"]))
                {
                    throw new IOException($"{o["out-public"]} exists; a key file is never overwritten.");
                }

                var (privatePem, publicPem) = OfflineSigning.NewKeyPair();
                OfflineSigning.WriteNew(o["out-private"], privatePem + "\n", secret: true);
                OfflineSigning.WriteNew(o["out-public"], publicPem + "\n", secret: false);
                await output.WriteLineAsync(
                    $"private key -> {o["out-private"]} (keep it on this machine), public key -> {o["out-public"]} (register it for the source in Aftory)");
                return 0;
            }

            var payload = await File.ReadAllBytesAsync(o["in"]);
            var report = OfflineSigning.Sign(payload, await File.ReadAllTextAsync(o["key"]), Guid.ParseExact(o["key-id"], "D"));
            OfflineSigning.WriteNew(o["out"], report, secret: false);
            await output.WriteLineAsync($"signed {o["in"]} -> {o["out"]}");
            return 0;
        }
        catch (MeasurementException ex)
        {
            await error.WriteLineAsync($"not signed: {ex.Message}");
            return 3;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync($"not written: {ex.Message}");
            return 3;
        }
    }

    private static bool TryOptions(string[] args, out Dictionary<string, string> options)
    {
        string[] known = ["installation", "node", "pid", "process", "app-dir", "claimed-release", "out", "sign-key", "key-id"];
        return TryOptions(args, 0, known, out options);
    }

    private static bool TryOptions(string[] args, int start, string[] known, out Dictionary<string, string> options)
    {
        options = new(StringComparer.Ordinal);
        for (var i = start; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || !known.Contains(args[i][2..]) || args[i + 1].Length == 0)
            {
                return false;
            }

            options[args[i][2..]] = args[i + 1];
        }

        return true;
    }
}
