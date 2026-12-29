// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using Aftory.Emitter;
using Aftory.Measure;
using Aftory.Observation;

namespace Aftory.Connect;

/// <summary>The whole way from a project to its first measurement (docs/107), separate from Main so tests answer in place of a person.</summary>
internal static class Cli
{
    public const string Usage = """
        usage: aftory-connect [<directory>] [--project <file>] [--preview] [--yes]
          Run it in the directory of your product. It finds the application, shows what it would change, and after your yes
          adds the Collector SDK, builds, registers the build and its SBOM in Aftory and takes the first measurement.
          <directory>  default: the current one
          --project    the .csproj or package.json to connect, when there are several
          --preview    only show the changes; needs no setup code, changes and sends nothing
          --yes        do not ask: change the files, build, send and start the application
        The setup code comes from Products > your product > Connect in Aftory. It is asked for, or read from AFTORY_SETUP_CODE.
        exit codes: 0 done, 1 refused by Aftory, 2 usage, 3 not connected or not measured, 4 answered no
        """;

    private sealed record Observed(string EventId, string Validation, IReadOnlyList<string> Reasons, string? Status, string? Release);

    public static async Task<int> RunAsync(string[] args, ITerminal terminal, Func<string, string?> environment, CancellationToken ct)
    {
        if (!TryOptions(args, out var directory, out var project, out var preview, out var yes))
        {
            terminal.Line(Usage);
            return 2;
        }

        try
        {
            return await ConnectAsync(directory, project, preview, yes, terminal, environment, ct);
        }
        catch (ConnectException ex)
        {
            terminal.Line();
            terminal.Line(ex.Message);
            return ex.ExitCode;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            terminal.Line();
            terminal.Line(ex.Message);
            return 3;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return 4;
        }
    }

    private static async Task<int> ConnectAsync(string directory, string? wanted, bool preview, bool yes, ITerminal terminal, Func<string, string?> environment,
        CancellationToken ct)
    {
        SetupCode? code = null;
        if (!preview)
        {
            var text = environment(SetupCode.Variable) is { Length: > 0 } given ? given : terminal.AskSecret("Setup code / Kod z Aftory: ");
            if (!SetupCode.TryRead(text, out code))
            {
                throw new ConnectException("This is not a setup code. Copy the whole code from Aftory. / To nie jest kod z Aftory. Skopiuj cały kod.", 2);
            }
        }

        var words = new Words(code?.Polish ?? false);
        using var http = new HttpClient { BaseAddress = code?.Address, Timeout = TimeSpan.FromSeconds(60) };
        if (code is not null)
        {
            // Before anything is looked at or changed: a code that no longer works is found out now.
            await CheckAsync(http, code, code.BuildToken, "pipeline", words, ct);
            await CheckAsync(http, code, code.RuntimeToken, "runtime", words, ct);
            terminal.Line(words[$"Aftory at {code.Address.Authority}, product {code.Product}", $"Aftory: {code.Address.Authority}, produkt {code.Product}"]);
        }

        var root = Path.GetFullPath(directory);
        var application = await ChooseAsync(root, wanted, yes, terminal, words, ct);
        terminal.Line(words["Found: ", "Znaleziono: "] + application.Description);

        var changes = new ChangeSet(root, await application.PlanAsync(ct));
        terminal.Line();
        if (application.WhyOnce(words) is { } why)
        {
            terminal.Line(why);
        }
        else if (changes.Files.Count == 0)
        {
            terminal.Line(words["The project is connected already; no file changes.", "Projekt jest już podłączony, pliki zostaną bez zmian."]);
        }
        else
        {
            terminal.Line(words["Changes in the project:", "Zmiany w projekcie:"]);
            changes.Show(terminal);
        }

        if (application.MeasuredBy == MeasuredBy.Collector)
        {
            foreach (var missing in Dockerfiles.Missing(root, application.Path))
            {
                var file = Path.GetRelativePath(root, missing.File).Replace('\\', '/');
                terminal.Line();
                terminal.Line(words[$"! {file} restores packages before it has the aftory directory, so the image will not build. This program does not change it; add after line {missing.After}:",
                    $"! {file} pobiera pakiety, zanim ma katalog aftory, więc obraz się nie zbuduje. Ten program go nie zmienia; dopisz po linii {missing.After}:"]);
                terminal.Line("      " + missing.Line);
            }
        }

        if (code is null)
        {
            return 0;
        }

        terminal.Line();
        terminal.Line(words[$"Then the build is made on this computer, and {code.Address.Authority} gets the list of its files with their hashes and the list of its libraries. No source code is sent.",
            $"Potem wersja zostanie zbudowana na tym komputerze, a {code.Address.Authority} dostanie listę jej plików ze skrótami i listę bibliotek. Kod źródłowy nie jest wysyłany."]);
        if (!yes && !Agreed(terminal, words, words["Go ahead?", "Zaczynamy?"]))
        {
            terminal.Line(words["Nothing was changed.", "Nic nie zostało zmienione."]);
            return 4;
        }

        var work = Directory.CreateTempSubdirectory("aftory-connect-");
        try
        {
            var built = await ChangeAndBuildAsync(application, changes, work.FullName, terminal, words, ct);
            var (release, manifest) = Release.Of(application.Version, built);
            var client = new AftoryClient(http, code.BuildToken);
            Accepted(await client.RegisterReleaseAsync(code.Product, manifest.ToJsonString(), ct), words);
            terminal.Line(words[$"✓ Release {release} is registered ({built.Artifacts.Count} artifacts)", $"✓ Wydanie {release} jest zarejestrowane (elementów: {built.Artifacts.Count})"]);
            await SendSbomAsync(client, code, release, built, terminal, words, ct);

            terminal.Line();
            terminal.Line(words["The first measurement needs the application running. It will start on this computer the way it does for you, so it may connect to your database and other services. It stops right after the measurement.",
                "Do pierwszego pomiaru aplikacja musi działać. Uruchomi się na tym komputerze tak jak zwykle, więc może połączyć się z Twoją bazą i innymi usługami. Zaraz po pomiarze zostanie zatrzymana."]);
            if (!yes && !Agreed(terminal, words, words["Start it?", "Uruchomić?"]))
            {
                terminal.Line(words["Not measured. The release is in Aftory; run aftory-connect again to measure.",
                    "Bez pomiaru. Wydanie jest w Aftory; żeby zmierzyć, uruchom aftory-connect jeszcze raz."]);
                return 4;
            }

            var seen = await MeasureAsync(application, built, code, http, words, ct);
            var ok = Judge(seen, release, terminal, words);
            WhatNext(application, changes.Files.Count > 0, code, terminal, words);
            return ok ? 0 : 3;
        }
        finally
        {
            await DeleteAsync(work);
        }
    }

    private static async Task<IProject> ChooseAsync(string root, string? wanted, bool yes, ITerminal terminal, Words words, CancellationToken ct)
    {
        if (!Directory.Exists(root))
        {
            throw new ConnectException(words[$"There is no directory {root}.", $"Nie ma katalogu {root}."], 2);
        }

        var skipped = new List<string>();
        var found = await Projects.FindAsync(root, skipped, ct);
        if (wanted is not null)
        {
            var path = Path.GetFullPath(wanted, root);
            found = [.. found.Where(p => p.Path == path)];
        }

        foreach (var line in skipped)
        {
            terminal.Line(words["Left out: ", "Pominięto: "] + line);
        }

        if (found.Count == 0)
        {
            throw new ConnectException(Projects.OtherLanguage(root) is { } language
                ? words[$"This looks like {language}. Aftory measures it too, but this program sets up only .NET and Node.js so far; the guide of the Collector SDK for {language} is in docs of Aftory.",
                    $"To wygląda na {language}. Aftory też to mierzy, ale ten program podłącza na razie tylko .NET i Node.js; instrukcja Collector SDK dla {language} jest w dokumentacji Aftory."]
                : words[$"No application was found in {root}: neither a .NET project that runs, nor a package.json whose start script is \"node <file>\".",
                    $"W {root} nie ma aplikacji: ani projektu .NET, który się uruchamia, ani package.json ze skryptem start w postaci „node <plik>”."]);
        }

        if (found.Count == 1)
        {
            return found[0];
        }

        terminal.Line(words["Several applications are here:", "Jest tu kilka aplikacji:"]);
        for (var i = 0; i < found.Count; i++)
        {
            terminal.Line($"  {i + 1}. {found[i].Description}");
        }

        var answer = yes ? null : terminal.Ask(words["Which one? ", "Którą podłączyć? "]);
        return int.TryParse(answer, out var n) && n >= 1 && n <= found.Count ? found[n - 1]
            : throw new ConnectException(words["Name one with --project <file>.", "Wskaż jedną przez --project <plik>."], 2);
    }

    /// <summary>The files are the developer's: when the build fails after the changes, every one of them is put back.</summary>
    private static async Task<Built> ChangeAndBuildAsync(IProject application, ChangeSet changes, string work, ITerminal terminal, Words words, CancellationToken ct)
    {
        terminal.Line();
        var done = false;
        try
        {
            if (changes.Files.Count > 0)
            {
                changes.Apply();
                await application.AfterChangesAsync(ct);
                terminal.Line(words["✓ The changes are in the project", "✓ Zmiany są w projekcie"]);
            }

            terminal.Line(words["… Building", "… Buduję"]);
            var built = await application.BuildAsync(work, ct);
            done = true;
            return built;
        }
        finally
        {
            if (!done && changes.Files.Count > 0)
            {
                changes.TakeBack();
                terminal.Line(words["The build did not work, so the project is as it was before.", "Budowanie się nie udało, więc projekt jest taki jak przedtem."]);
            }
        }
    }

    private static async Task SendSbomAsync(AftoryClient client, SetupCode code, string release, Built built, ITerminal terminal, Words words, CancellationToken ct)
    {
        // Without a list of libraries the release is still recognised; only vulnerabilities in them stay unknown.
        var result = built.Sbom is null ? null : await client.ImportSbomAsync(code.Product, release, built.Sbom, ct);
        terminal.Line(result?.ExitCode == 0
            ? words["✓ The list of libraries (SBOM) is sent", "✓ Lista bibliotek (SBOM) jest wysłana"]
            : words["! There is no list of libraries (SBOM), so Aftory cannot look for vulnerabilities in them yet: ",
                "! Brak listy bibliotek (SBOM), więc Aftory nie sprawdzi na razie ich podatności: "] + (built.SbomProblem ?? Short(result!.Body)));
    }

    private static async Task<Observed?> MeasureAsync(IProject application, Built built, SetupCode code, HttpClient http, Words words, CancellationToken ct)
    {
        var before = await LatestAsync(http, code, words, ct);
        var info = application.Start(built, code);
        if (application.MeasuredBy == MeasuredBy.Collector)
        {
            foreach (var variable in application.Variables(code))
            {
                var parts = variable.Split('=', 2);
                info.Environment[parts[0]] = parts[1];
            }

            info.Environment["AFTORY_COLLECTOR_TOKEN"] = code.RuntimeToken;
        }

        using var process = new Process { StartInfo = info };
        var log = new Queue<string>();
        DataReceivedEventHandler keep = (_, e) =>
        {
            lock (log)
            {
                log.Enqueue(e.Data ?? "");
                while (log.Count > 25)
                {
                    log.Dequeue();
                }
            }
        };
        process.OutputDataReceived += keep;
        process.ErrorDataReceived += keep;
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            var limit = Stopwatch.StartNew();
            var sent = application.MeasuredBy == MeasuredBy.Collector;
            while (limit.Elapsed < TimeSpan.FromSeconds(90))
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
                if (!sent && !process.HasExited && limit.Elapsed > TimeSpan.FromSeconds(3))
                {
                    sent = await MeasureOnceAsync(process.Id, built, code, http, words, ct);
                }

                if (sent && await LatestAsync(http, code, words, ct) is { } now && now.EventId != before?.EventId)
                {
                    return now;
                }

                if (process.HasExited)
                {
                    lock (log)
                    {
                        throw new ConnectException(words[$"The application stopped by itself (exit code {process.ExitCode}) before it was measured. The end of what it wrote:",
                            $"Aplikacja sama się zatrzymała (kod {process.ExitCode}), zanim udało się ją zmierzyć. Koniec tego, co napisała:"]
                            + "\n" + string.Join('\n', log.Where(l => l.Length > 0).Select(l => "    " + l)));
                    }
                }
            }

            return null;
        }
        finally
        {
            Tool.Kill(process);
        }
    }

    /// <summary>What aftory-measure does, with this program as the parent of the process: Linux lets a parent read it without root.</summary>
    private static async Task<bool> MeasureOnceAsync(int pid, Built built, SetupCode code, HttpClient http, Words words, CancellationToken ct)
    {
        try
        {
            var snapshot = new ClrProcessReader().Read(pid);
            var artifacts = RuntimeMeasurement.Artifacts(snapshot, built.Directory);
            if (!artifacts.Any(a => a.Loaded))
            {
                return false;
            }

            var target = new MeasurementTarget(code.Installation, code.Node, built.Directory, null);
            Accepted(await new AftoryClient(http, code.RuntimeToken).EventAsync(RuntimeMeasurement.Event(snapshot, target, artifacts, DateTimeOffset.UtcNow).ToJsonString(), ct), words);
            return true;
        }
        catch (MeasurementException)
        {
            // Not ready yet, or never will be: the caller tries again until its time is up.
            return false;
        }
    }

    private static bool Judge(Observed? seen, string release, ITerminal terminal, Words words)
    {
        if (seen is null)
        {
            terminal.Line(words["! The application ran, but no measurement arrived within 90 seconds. Check that nothing sets AFTORY_COLLECTOR_DISABLED here.",
                "! Aplikacja działała, ale w 90 sekund nie przyszedł żaden pomiar. Sprawdź, czy nic nie ustawia tu AFTORY_COLLECTOR_DISABLED."]);
            return false;
        }

        if (seen.Validation == "quarantined")
        {
            terminal.Line(seen.Reasons.Contains("method_not_in_policy")
                ? words["! The measurement arrived and waits: an administrator still has to allow this kind of measurement. The Connect screen has a button for it.",
                    "! Pomiar przyszedł i czeka: administrator musi jeszcze dopuścić ten rodzaj pomiaru. Na ekranie „Podłącz” jest do tego przycisk."]
                : words["! The measurement arrived but Aftory set it aside: ", "! Pomiar przyszedł, ale Aftory odłożyło go na bok: "] + string.Join(", ", seen.Reasons));
            return false;
        }

        if (seen.Status != "recognised" || seen.Release != release)
        {
            terminal.Line(words[$"! The measurement arrived, but what runs was not recognised as {release} (result: {seen.Status} {seen.Release}).",
                $"! Pomiar przyszedł, ale to, co działa, nie zostało rozpoznane jako {release} (wynik: {seen.Status} {seen.Release})."]);
            return false;
        }

        terminal.Line(words[$"✓ Measured: {release} really runs here. Look at the Connect screen.", $"✓ Zmierzone: tu naprawdę działa {release}. Zajrzyj na ekran „Podłącz”."]);
        return true;
    }

    private static void WhatNext(IProject application, bool changed, SetupCode code, ITerminal terminal, Words words)
    {
        if (application.MeasuredBy == MeasuredBy.Once)
        {
            return;
        }

        terminal.Line();
        terminal.Line(words["What is next:", "Co dalej:"]);
        if (changed)
        {
            terminal.Line(words["  - Look through the changes and commit them, together with the aftory directory.", "  - Przejrzyj zmiany i zapisz je w repozytorium razem z katalogiem aftory."]);
        }

        terminal.Line(words["  - The application reports nothing until these variables are set where it runs, with the installation and server of that customer:",
            "  - Aplikacja niczego nie wysyła, dopóki tam, gdzie działa, nie ustawisz tych zmiennych, z instalacją i serwerem danego klienta:"]);
        foreach (var variable in application.Variables(code))
        {
            terminal.Line("      " + variable);
        }

        terminal.Line(words["      AFTORY_COLLECTOR_TOKEN=<the token of that customer's source>", "      AFTORY_COLLECTOR_TOKEN=<token źródła dla tego klienta>"]);
        terminal.Line(words["  - Every version you ship has to be registered. aftory-emit does it from your pipeline (docs/38).",
            "  - Każda wydana wersja musi być zarejestrowana. Z pipeline'u robi to aftory-emit (docs/38)."]);
    }

    private static async Task CheckAsync(HttpClient http, SetupCode code, string token, string kind, Words words, CancellationToken ct)
    {
        using var json = await GetAsync(http, "/api/v1/integration/source", token, code, words, ct);
        var root = json.RootElement;
        if (!root.GetProperty("acceptsObservations").GetBoolean() || !root.GetProperty("allowedKinds").EnumerateArray().Any(k => k.GetString() == kind))
        {
            throw new ConnectException(words["The sources behind this code are switched off in Aftory. Make a new code.", "Źródła z tego kodu są w Aftory wyłączone. Przygotuj nowy kod."], 1);
        }
    }

    private static async Task<Observed?> LatestAsync(HttpClient http, SetupCode code, Words words, CancellationToken ct)
    {
        using var json = await GetAsync(http, "/api/v1/integration/observations/latest", code.RuntimeToken, code, words, ct);
        var o = json.RootElement.GetProperty("observation");
        if (o.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var r = o.GetProperty("recognition");
        return new(o.GetProperty("eventId").GetString()!, o.GetProperty("validation").GetString()!, [.. o.GetProperty("validationReasons").EnumerateArray().Select(x => x.GetString()!)],
            r.ValueKind == JsonValueKind.Null ? null : r.GetProperty("status").GetString(), r.ValueKind == JsonValueKind.Null ? null : r.GetProperty("releaseExternalId").GetString());
    }

    private static async Task<JsonDocument> GetAsync(HttpClient http, string path, string token, SetupCode code, Words words, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if ((int)response.StatusCode is 401 or 403)
            {
                throw new ConnectException(words["Aftory does not accept this code: it has expired or was withdrawn. Make a new one.", "Aftory nie przyjmuje tego kodu: wygasł albo został odwołany. Przygotuj nowy."], 1);
            }

            response.EnsureSuccessStatusCode();
            return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new ConnectException(words[$"No connection to Aftory at {code.Address}: {ex.Message}", $"Brak połączenia z Aftory pod adresem {code.Address}: {ex.Message}"]);
        }
    }

    private static void Accepted(EmitResult result, Words words)
    {
        if (result.ExitCode != 0)
        {
            throw new ConnectException(words["Aftory did not take it: ", "Aftory tego nie przyjęło: "] + $"{result.Status} {Short(result.Body)}", result.ExitCode);
        }
    }

    private static string Short(string body) => body.Length <= 1000 ? body : body[..1000];

    private static bool Agreed(ITerminal terminal, Words words, string question) =>
        terminal.Ask($"{question} {words["[y/N]", "[t/N]"]} ")?.Trim().ToLowerInvariant() is "y" or "yes" or "t" or "tak";

    private static async Task DeleteAsync(DirectoryInfo directory)
    {
        // Windows lets go of the files of a process a moment after it ends.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                directory.Delete(recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(300);
            }
        }
    }

    private static bool TryOptions(string[] args, out string directory, out string? project, out bool preview, out bool yes)
    {
        (directory, project, preview, yes) = (".", null, false, false);
        var named = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--preview":
                    preview = true;
                    break;
                case "--yes":
                    yes = true;
                    break;
                case "--project" when i + 1 < args.Length:
                    project = args[++i];
                    break;
                case var d when !d.StartsWith('-') && !named:
                    directory = d;
                    named = true;
                    break;
                default:
                    return false;
            }
        }

        return true;
    }
}
