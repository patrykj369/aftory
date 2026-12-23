// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-109, T-SDK-01 for PHP: the PHP lab builds run under PHP-FPM with three processes and the Collector SDK, against a
/// real Aftory. Besides the steps of the other languages: a cache that looks at the files again, and a queue worker that a
/// deployment forgot.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh php</c>, which builds the lab builds and sets AFTORY_LAB_PHP to the lab directory; without
/// it the test returns. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla PHP". Results and the
/// events the collector sent go to lab/fixtures/php/collector/; every divergence fails the test.
/// </remarks>
public sealed class PhpCollectorTests(PostgresApiFactory factory) : CollectorLab(factory, Setup)
{
    private const string Twig = "tree:twig+twig@v3.32.1";
    private static readonly CollectorLabSetup Setup =
        new("php", "PHP", Environment.GetEnvironmentVariable("AFTORY_LAB_PHP"), "collector-sdk-php-v1", "p1", 9135);

    private static readonly string Php = Environment.GetEnvironmentVariable("AFTORY_PHP") ?? "php";
    private string _version = "PHP";

    [Fact]
    public Task The_PHP_collector_reports_what_the_requests_run_as_written_in_EXPECTED() => RunLabAsync();

    protected override string RuntimeVersion() => _version;

    protected override async Task RunAsync()
    {
        _version = (await ToolAsync(Php, "--version")).Split(" (")[0].Trim();
        var command = Path.Combine(Setup.LabDir!, "..", "src", "CollectorPhp", "bin", "aftory-collector");
        foreach (var build in new[] { "lab-php-b101", "lab-php-b102", "lab-php-b103" })
        {
            await RegisterAsync(build, async label => JsonNode.Parse(await ToolAsync(Php, command, "manifest",
                "--release", build, "--version", label, "--application-directory", Path.Combine(Out, build)))!);
        }

        // 6. The default policy does not list the method yet: the observation is kept but quarantined, and the log says so.
        var dir = await CopyAsync("lab-php-b102", "policy");
        await LaunchAsync(Server(dir), request: true);
        ExpectQuarantine("6 policy without the method", await NextObservationAsync("6-method-not-in-policy"));
        await Task.Delay(TimeSpan.FromSeconds(3));
        var warned = ProcessLog().Contains("method_not_in_policy", StringComparison.Ordinal);
        Record("6 warning in the log of PHP-FPM", "method_not_in_policy", warned ? "method_not_in_policy" : "nothing", warned);
        Stop();
        await AllowMethodAsync();

        // 1. and 2. Three processes, a visitor every second, one report at each heartbeat.
        dir = await CopyAsync("lab-php-b102", Setup.Node);
        var before = await CountAsync();
        await LaunchAsync(Server(dir), request: true);
        var first = await NextObservationAsync("1-startup");
        ExpectRecognition("1 start b102", first, "verified_observation", "lab-php-b102");
        var state = await NodeStateAsync();
        Record("1 node evidence", "verified_observation, lab-php-b102", state, state == "verified_observation, lab-php-b102");
        await Task.Delay(TimeSpan.FromSeconds(24));
        var second = await NextObservationAsync("2-heartbeat");
        var events = await CountAsync() - before;
        var sameProcess = SameProcess(await PayloadAsync(first), await PayloadAsync(second));
        ExpectRecognition("2 heartbeat of three processes", second, "verified_observation", "lab-php-b102", also: sameProcess && events is 2 or 3,
            alsoText: $"same processStartedAt: {Yes(sameProcess)}, {events} events in 25 s");

        // 3. Twig 3.13.0 unpacked over 3.32.1. OPcache does not look, so nothing changes for the requests. (With the old files
        // removed the page breaks: Composer's autoloader asks the disk for classes that only 3.32.1 has. See EXPECTED.md.)
        await ToolAsync("cp", "-a", Path.Combine(Out, "lab-php-b101", "vendor", "twig", "twig") + "/.", Path.Combine(dir, "vendor", "twig", "twig"));
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        if (Flagged(swapped).Length == 0)
        {
            // A heartbeat that was already on its way when the files changed.
            swapped = await NextObservationAsync("3-heartbeat-after-swap");
        }

        var page = await PageAsync();
        ExpectRecognition("3 swap without reload", swapped, "review_required", "lab-php-b102",
            also: Flagged(swapped) == Twig && page?.Contains("Twig 3.32.1", StringComparison.Ordinal) == true,
            alsoText: $"flagged {Flagged(swapped)}, app answers: {Page(page)}");

        // 4. The reload brings the mixed files into the cache: no registered release.
        await ReloadAsync();
        page = await PageAsync();
        ExpectRecognition("4 reload on the mixed files", await NextObservationAsync("4-after-reload"), "unverified", null,
            also: page?.Contains("Twig 3.13.0", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 5. b103: the same version label as b102, another build.
        Stop();
        await LaunchAsync(Server(await CopyAsync("lab-php-b103", "p1-b103")), request: true);
        ExpectRecognition("5 start b103 (label 2.0.1)", await NextObservationAsync("5-b103"), "verified_observation", "lab-php-b103");

        // 7. b102 runs and OPcache looks at the files: those of b103 run without any reload.
        Stop();
        dir = await CopyAsync("lab-php-b102", "p1-follows");
        await LaunchAsync(Server(dir, follows: true), request: true);
        ExpectRecognition("7 start b102 before the update", await NextObservationAsync("7-before-update"), "verified_observation", "lab-php-b102");
        await ReplaceAsync(Path.Combine(Out, "lab-php-b103"), dir);
        await Task.Delay(TimeSpan.FromSeconds(3));
        page = await PageAsync();
        ExpectRecognition("7 update that OPcache sees", await NextObservationAsync("7-after-update"), "verified_observation", "lab-php-b103",
            also: page?.Contains("hotfix, Twig 3.13.0", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 8. The deployment of b103 reloads PHP-FPM and forgets the queue worker.
        Stop();
        dir = await CopyAsync("lab-php-b102", "p1-worker");
        await LaunchAsync(Server(dir, worker: true), request: true);
        ExpectRecognition("8 queue worker before the update", await NextFromAsync("cli", "8-worker-before"), "verified_observation", "lab-php-b102");
        await ReplaceAsync(Path.Combine(Out, "lab-php-b103"), dir);
        await ReloadAsync();
        ExpectRecognition("8 pages after the update", await NextFromAsync("fpm-fcgi", "8-pages-after"), "verified_observation", "lab-php-b103");
        var forgotten = await NextFromAsync("cli", "8-worker-after");
        ExpectRecognition("8 queue worker after the update", forgotten, "review_required", "lab-php-b102",
            also: Flagged(forgotten).Contains(Twig, StringComparison.Ordinal), alsoText: $"flagged {Flagged(forgotten)}");

        // 9. Back to the older, vulnerable release after b102.
        Stop();
        await LaunchAsync(Server(await CopyAsync("lab-php-b102", "p1-rollback")), request: true);
        ExpectRecognition("9 start b102 before the rollback", await NextObservationAsync("9-before-rollback"), "verified_observation", "lab-php-b102");
        Stop();
        dir = await CopyAsync("lab-php-b101", "p1-rollback");
        await LaunchAsync(Server(dir), request: true);
        ExpectRecognition("9 rollback to b101", await NextObservationAsync("9-rollback"), "verified_observation", "lab-php-b101");
        state = await NodeStateAsync();
        Record("9 node evidence", "verified_observation, lab-php-b101", state, state == "verified_observation, lab-php-b101");

        Stop();
        await ExpectOptOutAsync("10 opt-out", () => LaunchAsync(Server(dir), request: true, optOut: true));
    }

    /// <summary>The page without the number of the process.</summary>
    private static string Page(string? page) => page?.Split(", process", 2)[0] ?? "nothing";

    /// <summary>The next observation from PHP-FPM or from the queue worker; both report for the node.</summary>
    private async Task<JsonNode> NextFromAsync(string runtime, string name)
    {
        for (var i = 0; ; i++)
        {
            var next = await NextObservationAsync(name);
            if (i == 5 || (await PayloadAsync(next))["runtime"]!.GetValue<string>().EndsWith(runtime, StringComparison.Ordinal))
            {
                return next;
            }
        }
    }

    private async Task ReloadAsync()
    {
        await ToolAsync("kill", "-HUP", ProcessId.ToString(CultureInfo.InvariantCulture));
        await Task.Delay(TimeSpan.FromSeconds(2));
    }

    /// <summary>A node's own copy of a build, with the dates of the files.</summary>
    private async Task<string> CopyAsync(string build, string node)
    {
        var dir = Path.Combine(Out, "nodes", node);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
        await ToolAsync("cp", "-a", Path.Combine(Out, build), dir);
        // A deployment some time before the start: PHP knows the times of files in whole seconds.
        await Task.Delay(TimeSpan.FromSeconds(2));
        return dir;
    }

    /// <summary>Another directory under the same name, the way an update does it, with the dates of the files.</summary>
    private static async Task ReplaceAsync(string from, string to)
    {
        await ToolAsync("cp", "-a", from, to + ".new");
        Directory.Move(to, to + ".old");
        Directory.Move(to + ".new", to);
        Directory.Delete(to + ".old", recursive: true);
    }

    private ProcessStartInfo Server(string dir, bool follows = false, bool worker = false)
    {
        var start = new ProcessStartInfo("node") { WorkingDirectory = Setup.LabDir };
        start.ArgumentList.Add(Path.Combine(Setup.LabDir!, "php", "server.mjs"));
        start.ArgumentList.Add(dir);
        start.Environment["LAB_AFTORY"] = Aftory.ToString();
        start.Environment["LAB_VALIDATE"] = follows ? "1" : "0";
        if (worker)
        {
            start.Environment["LAB_WORKER"] = "1";
        }

        return start;
    }
}
