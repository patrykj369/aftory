// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Emitter;

namespace Aftory.Connect;

/// <summary>
/// A .NET application. With .NET 10 or newer and a host builder it gets the Collector SDK; any other modern .NET is left as
/// it is and measured once from outside, which works from .NET Core 3.1 on.
/// </summary>
internal sealed partial class DotNetProject : IProject
{
    private const string Marker = "Aftory.Collector";
    private readonly Dictionary<string, string> _p;
    private readonly string _framework;
    private readonly bool _severalFrameworks;
    private readonly FileChange? _call;
    private readonly bool _connected;

    private DotNetProject(string path, Dictionary<string, string> properties, string framework, bool severalFrameworks)
    {
        Path = path;
        _p = properties;
        _framework = framework;
        _severalFrameworks = severalFrameworks;
        _connected = File.ReadAllText(path).Contains(Marker, StringComparison.Ordinal);
        _call = _connected ? null : FindCall(Folder);
    }

    public string Path { get; }

    private string Folder => System.IO.Path.GetDirectoryName(Path)!;

    private int Major => int.Parse(MajorOf().Match(_framework).Groups[1].Value, CultureInfo.InvariantCulture);

    public string Version => _p["Version"].Length > 0 ? _p["Version"] : "1.0.0";

    public string Description => $"{(IsTrue("UsingMicrosoftNETSdkWeb") ? "ASP.NET Core" : ".NET")}, {_framework}: {Path}";

    public MeasuredBy MeasuredBy => _connected || (Major >= 10 && _call is not null) ? MeasuredBy.Collector : MeasuredBy.Once;

    public string? WhyOnce(Words words) => MeasuredBy == MeasuredBy.Collector ? null
        : Major < 10
            ? words[$"The Collector SDK needs .NET 10 and this project targets {_framework}. The project stays as it is and Aftory measures it once, from outside.",
                $"Collector SDK wymaga .NET 10, a ten projekt używa {_framework}. Projekt zostanie bez zmian, a Aftory zmierzy go raz, z zewnątrz."]
            : words["No \"var builder = WebApplication.CreateBuilder(...)\" (or Host.CreateApplicationBuilder) was found, so the Collector SDK has no clear place. The project stays as it is and Aftory measures it once, from outside. To add the SDK by hand see docs/41.",
                "Nie ma tu „var builder = WebApplication.CreateBuilder(...)” (ani Host.CreateApplicationBuilder), więc nie wiadomo, gdzie dodać Collector SDK. Projekt zostanie bez zmian, a Aftory zmierzy go raz, z zewnątrz. Jak dodać SDK ręcznie, mówi docs/41."];

    /// <summary>Null for a library or tests. <paramref name="skipped"/> gets a line about what might be an application but cannot be connected.</summary>
    public static async Task<DotNetProject?> ReadAsync(string path, List<string> skipped, CancellationToken ct)
    {
        string[] names = ["OutputType", "TargetFramework", "TargetFrameworks", "Version", "AssemblyName", "UsingMicrosoftNETSdkWeb", "IsTestProject",
            "PublishAot", "PublishSingleFile", "ManagePackageVersionsCentrally"];
        var (properties, problem) = await PropertiesAsync(path, names, null, ct);
        if (properties is null)
        {
            skipped.Add($"{path}: dotnet could not read it.\n{problem}");
            return null;
        }

        var frameworks = (properties["TargetFrameworks"].Length > 0 ? properties["TargetFrameworks"] : properties["TargetFramework"])
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var framework = frameworks.Where(f => MajorOf().IsMatch(f)).MaxBy(f => int.Parse(MajorOf().Match(f).Groups[1].Value, CultureInfo.InvariantCulture));
        if (framework is not null && frameworks.Length > 1)
        {
            // The output type and the version may depend on the framework.
            properties = (await PropertiesAsync(path, names, framework, ct)).Properties ?? properties;
        }

        if (!properties["OutputType"].EndsWith("Exe", StringComparison.OrdinalIgnoreCase) || properties["IsTestProject"].Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (framework is null)
        {
            skipped.Add($"{path}: .NET Framework. \"Measure version\" on the page of an installation works for it (docs/39).");
            return null;
        }

        return new DotNetProject(path, properties, framework, frameworks.Length > 1);
    }

    public Task<IReadOnlyList<FileChange>> PlanAsync(CancellationToken ct)
    {
        if (_connected || MeasuredBy == MeasuredBy.Once)
        {
            return Task.FromResult<IReadOnlyList<FileChange>>([]);
        }

        var packages = Carried.Files("nuget").ToList();
        var version = packages.Select(p => p.Name).First(n => n.StartsWith(Marker + ".", StringComparison.Ordinal))[(Marker.Length + 1)..^".nupkg".Length];
        var project = new TextFile(Path);
        var end = project.Text.LastIndexOf("</Project>", StringComparison.Ordinal);
        if (end < 0)
        {
            throw new ConnectException($"{Path} has no </Project>, so it is left alone.");
        }

        var attribute = IsTrue("ManagePackageVersionsCentrally") ? "VersionOverride" : "Version";
        var changes = new List<FileChange>
        {
            project.Insert(end,
            [
                "",
                "  <!-- Aftory: reports which build runs, only where it is switched on (added by aftory-connect). The package is in ./aftory. -->",
                "  <PropertyGroup>",
                "    <RestoreAdditionalProjectSources>$(RestoreAdditionalProjectSources);$(MSBuildThisFileDirectory)aftory</RestoreAdditionalProjectSources>",
                "  </PropertyGroup>",
                "  <ItemGroup>",
                $"    <PackageReference Include=\"{Marker}\" {attribute}=\"{version}\" />",
                "  </ItemGroup>",
            ]),
            _call!,
        };
        var folder = System.IO.Path.Combine(Folder, "aftory");
        changes.AddRange(packages.Select(p => new FileChange(System.IO.Path.Combine(folder, p.Name), p.Content, [])));
        // The usual .gitignore for .NET leaves packages out, and then the build would fail for everybody else.
        changes.Add(new(System.IO.Path.Combine(folder, ".gitignore"), "!*.nupkg\n"u8.ToArray(), ["!*.nupkg"]));
        var lockFile = System.IO.Path.Combine(Folder, "packages.lock.json");
        if (File.Exists(lockFile))
        {
            changes.Add(new(lockFile, null, []));
        }

        return Task.FromResult<IReadOnlyList<FileChange>>(changes);
    }

    public async Task AfterChangesAsync(CancellationToken ct)
    {
        // Also brings packages.lock.json up to date, which a locked restore in the pipeline then expects.
        var restore = await Tool.RunAsync("dotnet", ["restore", Path, "--force-evaluate"], Folder, ct);
        if (restore.ExitCode != 0)
        {
            throw new ConnectException($"dotnet restore failed:\n{restore.Tail()}");
        }
    }

    public async Task<Built> BuildAsync(string workDirectory, CancellationToken ct)
    {
        if (IsTrue("PublishAot") || IsTrue("PublishSingleFile"))
        {
            throw new ConnectException($"{Path} is published as one file, and Aftory recognises a build by its assemblies. Publish it without PublishSingleFile and PublishAot to connect it.");
        }

        var output = System.IO.Path.Combine(workDirectory, "publish");
        List<string> arguments = ["publish", Path, "-c", "Release", "-o", output, "--nologo"];
        if (_severalFrameworks)
        {
            arguments.AddRange(["-f", _framework]);
        }

        var publish = await Tool.RunAsync("dotnet", arguments, Folder, ct);
        if (publish.ExitCode != 0)
        {
            throw new ConnectException($"dotnet publish failed:\n{publish.Tail()}");
        }

        var manifest = ReleaseManifestBuilder.Build("build", "build", output);
        var deps = System.IO.Path.Combine(output, $"{_p["AssemblyName"]}.deps.json");
        var sbom = File.Exists(deps) ? Sbom(await File.ReadAllTextAsync(deps, ct), _p["AssemblyName"], Version) : null;
        return new(output, manifest["artifacts"]!.AsArray(), ReleaseManifestBuilder.Identity, sbom, sbom is null ? $"{_p["AssemblyName"]}.deps.json is missing" : null);
    }

    public ProcessStartInfo Start(Built built, SetupCode code)
    {
        var dll = System.IO.Path.Combine(built.Directory, _p["AssemblyName"] + ".dll");
        // A build that brings its own .NET has that .NET next to it and starts by its own program.
        var self = Directory.EnumerateFiles(built.Directory, "*hostfxr*").Any();
        var program = System.IO.Path.Combine(built.Directory, _p["AssemblyName"] + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var info = Tool.Info("dotnet", self ? [] : [dll], built.Directory);
        if (self)
        {
            info.FileName = program;
        }

        // The developer's own settings and user secrets, as in their IDE, and a free port instead of the usual one.
        info.Environment.TryAdd("ASPNETCORE_ENVIRONMENT", "Development");
        info.Environment.TryAdd("DOTNET_ENVIRONMENT", "Development");
        info.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        return info;
    }

    public IReadOnlyList<string> Variables(SetupCode code) =>
        ["Aftory__Collector__Enabled=true", $"Aftory__Collector__Endpoint={code.Address.GetLeftPart(UriPartial.Authority)}",
         $"Aftory__Collector__InstallationExternalId={code.Installation}", $"Aftory__Collector__NodeExternalId={code.Node}"];

    /// <summary>
    /// CycloneDX 1.6 from the list the build itself wrote: the packages that ship, with their versions and what needs what.
    /// The tool that usually does this would have to be downloaded first.
    /// </summary>
    internal static string Sbom(string depsJson, string application, string version)
    {
        using var deps = JsonDocument.Parse(depsJson);
        var root = deps.RootElement;
        var libraries = root.GetProperty("libraries").EnumerateObject().ToDictionary(l => l.Name, l => l.Value.GetProperty("type").GetString() ?? "", StringComparer.OrdinalIgnoreCase);
        var target = root.GetProperty("targets").GetProperty(root.GetProperty("runtimeTarget").GetProperty("name").GetString()!);

        static string Purl(string key) => $"pkg:nuget/{Uri.EscapeDataString(key[..key.IndexOf('/', StringComparison.Ordinal)])}@{Uri.EscapeDataString(key[(key.IndexOf('/', StringComparison.Ordinal) + 1)..])}";
        string Reference(string key) => libraries[key] == "package" ? Purl(key) : key;

        var components = new JsonArray();
        foreach (var (key, type) in libraries.Where(l => l.Value is "package" or "project").OrderBy(l => l.Key, StringComparer.Ordinal))
        {
            var parts = key.Split('/', 2);
            if (type == "project" && parts[0] == application)
            {
                continue;
            }

            var component = new JsonObject { ["type"] = "library", ["bom-ref"] = Reference(key), ["name"] = parts[0], ["version"] = parts[1] };
            if (type == "package")
            {
                component["purl"] = Purl(key);
            }

            components.Add(component);
        }

        var dependencies = new JsonArray();
        var known = libraries.Where(l => l.Value is "package" or "project").Select(l => l.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var library in target.EnumerateObject().Where(l => known.Contains(l.Name)).OrderBy(l => l.Name, StringComparer.Ordinal))
        {
            var needs = new JsonArray();
            if (library.Value.TryGetProperty("dependencies", out var list))
            {
                foreach (var d in list.EnumerateObject().Select(d => $"{d.Name}/{d.Value.GetString()}").Where(known.Contains).Order(StringComparer.Ordinal))
                {
                    needs.Add(Reference(d));
                }
            }

            dependencies.Add(new JsonObject { ["ref"] = library.Name.StartsWith(application + "/", StringComparison.Ordinal) ? "application" : Reference(library.Name), ["dependsOn"] = needs });
        }

        return new JsonObject
        {
            ["bomFormat"] = "CycloneDX",
            ["specVersion"] = "1.6",
            ["version"] = 1,
            ["metadata"] = new JsonObject
            {
                ["tools"] = new JsonObject
                {
                    ["components"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "application",
                        ["name"] = "aftory-connect",
                        ["version"] = typeof(DotNetProject).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
                    }),
                },
                ["component"] = new JsonObject { ["type"] = "application", ["bom-ref"] = "application", ["name"] = application, ["version"] = version },
            },
            ["components"] = components,
            ["dependencies"] = dependencies,
        }.ToJsonString();
    }

    /// <summary>The line that adds the collector, right after the statement that makes the builder; null when there is none.</summary>
    internal static FileChange? FindCall(string folder)
    {
        foreach (var path in Directory.EnumerateFiles(folder, "*.cs").OrderByDescending(f => System.IO.Path.GetFileName(f) == "Program.cs").ThenBy(f => f, StringComparer.Ordinal))
        {
            var file = new TextFile(path);
            foreach (Match match in Builder().Matches(file.Text))
            {
                var lineStart = file.Text.LastIndexOf('\n', match.Index) + 1;
                var end = EndOfCall(file.Text, match.Index + match.Length);
                // Followed by ";", or the variable holds something else than the builder.
                if (file.Text[lineStart..match.Index].Contains("//", StringComparison.Ordinal) || end < 0)
                {
                    continue;
                }

                var builder = match.Groups[1].Value;
                var indent = file.Indent(match.Index);
                // With its namespace in the call, the using directives at the top need no change.
                return file.Insert(file.NextLine(end),
                [
                    $"{indent}// Aftory: reports which build runs. Off unless Aftory:Collector:Enabled is true.",
                    $"{indent}Aftory.Collector.CollectorServiceCollectionExtensions.AddAftoryCollector({builder}.Services, {builder}.Configuration.GetSection(\"Aftory:Collector\"));",
                ]);
            }
        }

        return null;
    }

    /// <summary>The position of the ";" after the call whose "(" was just read, or -1 when something else follows.</summary>
    private static int EndOfCall(string text, int position)
    {
        var depth = 1;
        for (var i = position; i < text.Length; i++)
        {
            if (text[i] == '"')
            {
                i = text.IndexOf('"', i + 1);
                if (i < 0)
                {
                    return -1;
                }
            }
            else if (text[i] is '(' or '{' or '[')
            {
                depth++;
            }
            else if (text[i] is ')' or '}' or ']' && --depth == 0)
            {
                do
                {
                    i++;
                }
                while (i < text.Length && char.IsWhiteSpace(text[i]));
                return i < text.Length && text[i] == ';' ? i : -1;
            }
        }

        return -1;
    }

    private static async Task<(Dictionary<string, string>? Properties, string Problem)> PropertiesAsync(string path, string[] names, string? framework, CancellationToken ct)
    {
        List<string> arguments = ["msbuild", path, "-nologo", $"-getProperty:{string.Join(',', names)}", "-p:Configuration=Release"];
        if (framework is not null)
        {
            arguments.Add($"-p:TargetFramework={framework}");
        }

        var result = await Tool.RunAsync("dotnet", arguments, System.IO.Path.GetDirectoryName(path)!, ct);
        if (result.ExitCode != 0)
        {
            return (null, result.Tail());
        }

        using var json = JsonDocument.Parse(result.Output);
        return (json.RootElement.GetProperty("Properties").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal), "");
    }

    private bool IsTrue(string name) => _p[name].Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>net8.0, net10.0-windows, netcoreapp3.1; not net48 and not netstandard2.0.</summary>
    [GeneratedRegex(@"^(?:net|netcoreapp)(\d+)\.\d")]
    private static partial Regex MajorOf();

    [GeneratedRegex(@"\b(?:var|WebApplicationBuilder|HostApplicationBuilder)\s+(\w+)\s*=\s*(?:\w+\s*\.\s*)*(?:WebApplication|Host)\s*\.\s*Create(?:Slim|Empty|Application|EmptyApplication)?Builder\s*\(")]
    private static partial Regex Builder();
}
