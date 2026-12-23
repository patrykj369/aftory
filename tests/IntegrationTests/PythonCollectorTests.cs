// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-106, T-SDK-01 for Python: the three Python lab builds run under Gunicorn with three workers and the Collector SDK,
/// against a real Aftory. Besides the steps of the other languages: one report for all workers, a reload that keeps the
/// server and replaces its workers, and bytecode of another version left behind.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh python</c>, which builds the lab builds and sets AFTORY_LAB_PYTHON to the lab directory;
/// without it the test returns. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla Pythona".
/// Results and the events the collector sent go to lab/fixtures/python/collector/; every divergence fails the test.
/// </remarks>
public sealed class PythonCollectorTests(PostgresApiFactory factory) : CollectorLab(factory, Setup)
{
    private static readonly CollectorLabSetup Setup =
        new("python", "Python", Environment.GetEnvironmentVariable("AFTORY_LAB_PYTHON"), "collector-sdk-python-v1", "p1", 9132);

    private string _version = "python";

    [Fact]
    public Task The_Python_collector_reports_what_the_workers_run_as_written_in_EXPECTED() => RunLabAsync();

    protected override string RuntimeVersion() => _version;

    protected override async Task RunAsync()
    {
        _version = (await ToolAsync(Python(Path.Combine(Out, "lab-python-b102")), "--version")).Trim();
        foreach (var build in new[] { "lab-python-b101", "lab-python-b102", "lab-python-b103" })
        {
            await RegisterAsync(build, async label => JsonNode.Parse(await ToolAsync(Python(Path.Combine(Out, build)), "-m", "aftory_collector", "manifest",
                "--release", build, "--version", label, "--application-directory", Path.Combine(Out, build, "app")))!);
        }

        // 6. The default policy does not list the method yet: the observation is kept but quarantined, and the log says so.
        var dir = await CopyAsync("lab-python-b102", "policy");
        await LaunchAsync(Gunicorn(dir), request: true);
        ExpectQuarantine("6 policy without the method", await NextObservationAsync("6-method-not-in-policy"));
        await Task.Delay(500);
        var warned = ProcessLog().Contains("method_not_in_policy", StringComparison.Ordinal);
        Record("6 warning in the application's log", "method_not_in_policy", warned ? "method_not_in_policy" : "nothing", warned);
        Stop();
        await AllowMethodAsync();

        // 1. and 2. Three workers, one report at each heartbeat.
        dir = await CopyAsync("lab-python-b102", Setup.Node);
        var before = await CountAsync();
        await LaunchAsync(Gunicorn(dir), request: true);
        var first = await NextObservationAsync("1-startup");
        ExpectRecognition("1 start b102", first, "verified_observation", "lab-python-b102");
        var state = await NodeStateAsync();
        Record("1 node evidence", "verified_observation, lab-python-b102", state, state == "verified_observation, lab-python-b102");
        await Task.Delay(TimeSpan.FromSeconds(24));
        var second = await NextObservationAsync("2-heartbeat");
        var events = await CountAsync() - before;
        var sameProcess = SameProcess(await PayloadAsync(first), await PayloadAsync(second));
        ExpectRecognition("2 heartbeat of three workers", second, "verified_observation", "lab-python-b102", also: sameProcess && events is 2 or 3,
            alsoText: $"same processStartedAt: {Yes(sameProcess)}, {events} events in 25 s");

        // 3. The files of Jinja2 3.1.5 put in place of 3.1.6 without a restart; the package still says 3.1.6.
        var jinja = Path.Combine(SitePackages(dir), "jinja2");
        Directory.Delete(jinja, recursive: true);
        await ToolAsync("cp", "-a", Path.Combine(SitePackages(Path.Combine(Out, "lab-python-b101")), "jinja2"), jinja);
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        if (Flagged(swapped).Length == 0)
        {
            // A heartbeat that was already on its way when the files changed.
            swapped = await NextObservationAsync("3-heartbeat-after-swap");
        }

        var page = await PageAsync();
        ExpectRecognition("3 swap without restart", swapped, "review_required", "lab-python-b102",
            also: Flagged(swapped) == "tree:jinja2@3.1.6" && page?.Contains("Jinja2 3.1.6", StringComparison.Ordinal) == true,
            alsoText: $"flagged {Flagged(swapped)}, app answers: {Page(page)}");

        // 4. Restart on the mixed files: no registered release.
        Stop();
        await LaunchAsync(Gunicorn(dir), request: true);
        page = await PageAsync();
        ExpectRecognition("4 restart on the mixed files", await NextObservationAsync("4-after-restart"), "unverified", null,
            also: page?.Contains("Jinja2 3.1.5", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 5. b103: the same version label as b102, another build.
        Stop();
        await LaunchAsync(Gunicorn(await CopyAsync("lab-python-b103", "p1-b103")), request: true);
        ExpectRecognition("5 start b103 (label 2.0.1)", await NextObservationAsync("5-b103"), "verified_observation", "lab-python-b103");

        // 7. b102 runs; the files of b103 replace it and Gunicorn gets a HUP: the server stays, its workers are new.
        Stop();
        dir = await CopyAsync("lab-python-b102", "p1-reload");
        await LaunchAsync(Gunicorn(dir), request: true);
        ExpectRecognition("7 start b102 before the reload", await NextObservationAsync("7-before-reload"), "verified_observation", "lab-python-b102");
        var from = Path.Combine(Out, "lab-python-b103");
        foreach (var old in Directory.GetDirectories(SitePackages(dir), "jinja2*"))
        {
            Directory.Delete(old, recursive: true);
        }

        foreach (var @new in Directory.GetDirectories(SitePackages(from), "jinja2*"))
        {
            await ToolAsync("cp", "-a", @new, SitePackages(dir));
        }

        // The directory itself stays: it is the server's working directory.
        await ToolAsync("cp", "-a", Path.Combine(from, "app") + "/.", Path.Combine(dir, "app"));
        await ToolAsync("kill", "-HUP", ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Task.Delay(TimeSpan.FromSeconds(5));
        var reloaded = await NextObservationAsync("7-after-reload");
        page = await PageAsync();
        ExpectRecognition("7 reload with the files of b103", reloaded, "verified_observation", "lab-python-b103",
            also: page?.Contains("hotfix, Jinja2 3.1.5", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 8. The source is 3.1.6, the cached bytecode is 3.1.5 and fits its date and size: Python runs the bytecode.
        Stop();
        dir = await CopyAsync("lab-python-b102", "p1-bytecode");
        await ToolAsync(Python(dir), "-c", """
            import os, py_compile, sys
            old, new = sys.argv[1:]
            text, now = open(new, "rb").read(), os.stat(new).st_mtime
            open(new, "wb").write(open(old, "rb").read())
            os.utime(new, (now, now))
            py_compile.compile(new)
            open(new, "wb").write(text)
            os.utime(new, (now, now))
            """, Path.Combine(SitePackages(from), "jinja2", "__init__.py"), Path.Combine(SitePackages(dir), "jinja2", "__init__.py"));
        await LaunchAsync(Gunicorn(dir), request: true);
        page = await PageAsync();
        ExpectRecognition("8 bytecode of another version", await NextObservationAsync("8-bytecode"), "unverified", null,
            also: page?.Contains("Jinja2 3.1.5", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        Stop();
        await ExpectOptOutAsync("9 opt-out", () => LaunchAsync(Gunicorn(dir), request: true, optOut: true));
    }

    private static string Python(string dir) => Path.Combine(dir, "venv", "bin", "python");

    private static string SitePackages(string dir) => Path.Combine(Directory.GetDirectories(Path.Combine(dir, "venv", "lib"), "python3*").Single(), "site-packages");

    /// <summary>The page without the number of the process.</summary>
    private static string Page(string? page) => page?.Split(", process", 2)[0] ?? "nothing";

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
        return dir;
    }

    private ProcessStartInfo Gunicorn(string dir)
    {
        var start = new ProcessStartInfo(Python(dir), ["-m", "gunicorn", "--chdir", "app", "--workers", "3", "--bind", $"127.0.0.1:{Setup.Port}", "wsgi:app"])
        {
            WorkingDirectory = dir,
        };
        start.Environment["LAB_AFTORY"] = Aftory.ToString();
        return start;
    }
}
