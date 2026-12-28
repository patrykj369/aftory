// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Aftory.Connect;

/// <summary>
/// A Node.js application installed with npm and started with "node some/file.js", also when that file comes from TypeScript.
/// It is built and started in a copy, because what ships has no development packages and the developer still needs theirs.
/// </summary>
internal sealed partial class NodeProject : IProject
{
    private const string Package = "aftory-collector";
    private static readonly string[] StartScripts = ["start:prod", "start"];
    private static readonly string[] OtherLocks = ["pnpm-lock.yaml", "yarn.lock", "bun.lock", "bun.lockb"];
    private readonly JsonObject _json;
    private readonly string _entry;
    private readonly string _source;
    private readonly bool _connected;

    private readonly string[] _options;

    private NodeProject(string path, JsonObject json, string[] options, string entry, string source)
    {
        _options = options;
        Path = path;
        _json = json;
        _entry = entry;
        _source = source;
        _connected = json["dependencies"] is JsonObject d && d.ContainsKey(Package);
    }

    public string Path { get; }

    private string Folder => System.IO.Path.GetDirectoryName(Path)!;

    public string Version => Text(_json["version"]) ?? "0.0.0";

    public string Description => $"Node.js, {_entry}: {Path}";

    public MeasuredBy MeasuredBy => MeasuredBy.Collector;

    public string? WhyOnce(Words words) => null;

    /// <summary>Null when package.json does not describe an application this program can start.</summary>
    public static NodeProject? Read(string path)
    {
        JsonObject? json;
        try
        {
            json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (json is null)
        {
            return null;
        }

        var folder = System.IO.Path.GetDirectoryName(path)!;
        var scripts = json["scripts"] as JsonObject;
        // What runs in production first; "main" alone may as well be a library, so it needs a start script beside it.
        var command = StartScripts.Select(s => NodeCommand().Match(Text(scripts?[s]) ?? "")).FirstOrDefault(m => m.Success);
        if (command is null)
        {
            return null;
        }

        var entry = command.Groups[2].Value.Replace('\\', '/');
        entry = entry.StartsWith("./", StringComparison.Ordinal) ? entry[2..] : entry;
        return Source(folder, entry) is var (file, source) ? new NodeProject(path, json, command.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries), file, source) : null;
    }

    public Task<IReadOnlyList<FileChange>> PlanAsync(CancellationToken ct)
    {
        if (_connected)
        {
            return Task.FromResult<IReadOnlyList<FileChange>>([]);
        }

        if (OtherLocks.FirstOrDefault(f => File.Exists(Join(f))) is { } other)
        {
            throw new ConnectException($"{other}: this project does not use npm, and aftory-connect knows only npm so far. docs/87 says how to add the collector by hand.");
        }

        var source = new TextFile(Join(_source));
        List<FileChange> changes =
        [
            new(Join("package.json"), null, [$"\"{Package}\": \"file:{Archive}\""]),
            new(Join("package-lock.json"), null, []),
            source.Insert(StartOfCode(source), Call()),
            new(Join(Archive), Pack(), []),
        ];
        return Task.FromResult<IReadOnlyList<FileChange>>(changes);
    }

    public async Task AfterChangesAsync(CancellationToken ct)
    {
        List<string> arguments = ["install", "./" + Archive, "--save", "--no-audit", "--no-fund"];
        if (!Directory.Exists(Join("node_modules")))
        {
            arguments.Add("--package-lock-only");
        }

        await NpmAsync(arguments, Folder, ct);
    }

    public async Task<Built> BuildAsync(string workDirectory, CancellationToken ct)
    {
        var node = await Tool.RunAsync("node", ["--version"], Folder, ct);
        if (!int.TryParse(node.Output.Trim().TrimStart('v').Split('.')[0], out var major) || major < 22)
        {
            throw new ConnectException($"The collector needs Node.js 22 or newer; this computer has {node.Output.Trim()}.");
        }

        var copy = System.IO.Path.Combine(workDirectory, "app");
        CopyTree(Folder, copy);
        await NpmAsync([File.Exists(System.IO.Path.Combine(copy, "package-lock.json")) ? "ci" : "install", "--no-audit", "--no-fund"], copy, ct);
        await NpmAsync(["run", "build", "--if-present"], copy, ct);
        await NpmAsync(["prune", "--omit=dev", "--no-audit", "--no-fund"], copy, ct);
        if (!File.Exists(System.IO.Path.Combine(copy, _entry)))
        {
            throw new ConnectException($"After npm run build there is no {_entry}, which the start script runs.");
        }

        var tool = System.IO.Path.Combine(copy, "node_modules", Package, "bin", "aftory-collector.js");
        var file = System.IO.Path.Combine(workDirectory, "manifest.json");
        var manifest = await Tool.RunAsync("node",
            [tool, "manifest", "--release", "build", "--version", "build", "--application-directory", System.IO.Path.Combine(copy, ApplicationDirectory), "--out", file], copy, ct);
        if (manifest.ExitCode != 0)
        {
            throw new ConnectException($"The release manifest could not be made:\n{manifest.Tail()}");
        }

        var json = JsonNode.Parse(await File.ReadAllTextAsync(file, ct))!;
        var sbom = await Tool.RunAsync("npm", ["sbom", "--omit=dev", "--sbom-format=cyclonedx", "--sbom-type=application", "--package-lock-only"], copy, ct);
        return new(copy, json["artifacts"]!.AsArray(), Text(json["identity"]) ?? "every listed tree with the listed digest",
            sbom.ExitCode == 0 ? AsVersion16(sbom.Output) : null, sbom.ExitCode == 0 ? null : sbom.Tail(5));
    }

    /// <summary>npm writes CycloneDX 1.5 and Aftory reads from 1.6, which takes every 1.5 document as it is; Aftory validates the result.</summary>
    private static string AsVersion16(string sbom)
    {
        var json = JsonNode.Parse(sbom)!.AsObject();
        json.Remove("$schema");
        json["specVersion"] = "1.6";
        return json.ToJsonString();
    }

    public ProcessStartInfo Start(Built built, SetupCode code)
    {
        var info = Tool.Info("node", [.. _options, _entry], built.Directory);
        info.Environment["PORT"] = FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture);
        return info;
    }

    public IReadOnlyList<string> Variables(SetupCode code) =>
        ["AFTORY_COLLECTOR_ENABLED=true", $"AFTORY_COLLECTOR_ENDPOINT={code.Address.GetLeftPart(UriPartial.Authority)}",
         $"AFTORY_COLLECTOR_INSTALLATION={code.Installation}", $"AFTORY_COLLECTOR_NODE={code.Node}"];

    /// <summary>What reaches the customer: the directory of the compiled code, or the whole project when nothing is compiled.</summary>
    private string ApplicationDirectory => _entry == _source ? "." : _entry[.._entry.IndexOf('/', StringComparison.Ordinal)];

    private static string Archive => $"aftory/{Package}-{CarriedVersion}.tgz";

    private static string CarriedVersion => Text(JsonNode.Parse(Carried.Files("node").First(f => f.Name == "package.json").Content)!["version"])!;

    private List<string> Call()
    {
        // The syntax of the source and the module system it ends up in are two things: TypeScript writes "import" for both.
        var typescript = TypeScript().IsMatch(_source);
        var extension = System.IO.Path.GetExtension(_source);
        var modules = extension is ".mjs" or ".mts" || (extension is ".js" or ".ts" && Text(_json["type"]) == "module");
        var here = modules ? "import.meta.dirname" : "__dirname";
        var up = System.IO.Path.GetRelativePath(System.IO.Path.GetDirectoryName(Join(_entry))!, Join(ApplicationDirectory)).Replace('\\', '/');
        var directory = up == "." ? here : $"`${{{here}}}/{up}`";
        return
        [
            modules || typescript ? $"import {{ start as startAftory }} from '{Package}';" : $"const {{ start: startAftory }} = require('{Package}');",
            "",
            "// Aftory: reports which build runs. Off unless AFTORY_COLLECTOR_ENABLED is true.",
            "startAftory({",
            "  enabled: process.env.AFTORY_COLLECTOR_ENABLED === 'true',",
            "  endpoint: process.env.AFTORY_COLLECTOR_ENDPOINT,",
            "  installationExternalId: process.env.AFTORY_COLLECTOR_INSTALLATION,",
            "  nodeExternalId: process.env.AFTORY_COLLECTOR_NODE,",
            $"  applicationDirectory: {directory},",
            "});",
            "",
        ];
    }

    /// <summary>After "#!", comments at the top and 'use strict', which counts only as the first statement.</summary>
    private static int StartOfCode(TextFile file)
    {
        var position = 0;
        var comment = false;
        while (position < file.Text.Length)
        {
            var next = file.NextLine(position);
            var line = file.Text[position..next].Trim();
            if (comment)
            {
                comment = !line.EndsWith("*/", StringComparison.Ordinal);
            }
            else if (line.StartsWith("/*", StringComparison.Ordinal))
            {
                if (line.Contains("*/", StringComparison.Ordinal) && !line.EndsWith("*/", StringComparison.Ordinal))
                {
                    break;
                }

                comment = !line.EndsWith("*/", StringComparison.Ordinal);
            }
            else if (line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal) && !line.StartsWith("#!", StringComparison.Ordinal) && !Strict().IsMatch(line))
            {
                break;
            }

            position = next;
        }

        return position;
    }

    /// <summary>The file that starts and the one a person edits: the same, or the TypeScript or src/ it is built from.</summary>
    private static (string Entry, string Source)? Source(string folder, string entry)
    {
        bool Has(string file) => File.Exists(System.IO.Path.Combine(folder, file));
        var named = CodeFile().IsMatch(entry) ? entry : entry + ".js";
        var slash = named.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && named[..slash] is "dist" or "build" or "out" or "lib")
        {
            var stem = named[(slash + 1)..named.LastIndexOf('.')];
            var extensions = System.IO.Path.GetExtension(named) switch { ".mjs" => new[] { ".mts", ".mjs" }, ".cjs" => [".cts", ".cjs"], _ => [".ts", ".js"] };
            foreach (var candidate in new[] { $"src/{stem}", stem }.SelectMany(s => extensions.Select(e => s + e)).Where(Has))
            {
                return (named, candidate);
            }
        }

        return Has(named) ? (named, named) : null;
    }

    /// <summary>The archive npm would make of the package, so an install copies it instead of linking to a directory.</summary>
    internal static byte[] Pack()
    {
        using var bytes = new MemoryStream();
        using (var gzip = new GZipStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Ustar))
        {
            foreach (var (name, content) in Carried.Files("node"))
            {
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, "package/" + name)
                {
                    DataStream = new MemoryStream(content),
                    ModificationTime = DateTimeOffset.UnixEpoch,
                    Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
                });
            }
        }

        return bytes.ToArray();
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in new DirectoryInfo(from).EnumerateFiles().Where(f => f.LinkTarget is null))
        {
            file.CopyTo(System.IO.Path.Combine(to, file.Name));
        }

        foreach (var child in new DirectoryInfo(from).EnumerateDirectories().Where(d => d.LinkTarget is null && d.Name is not ("node_modules" or ".git")))
        {
            CopyTree(child.FullName, System.IO.Path.Combine(to, child.Name));
        }
    }

    private static async Task NpmAsync(List<string> arguments, string directory, CancellationToken ct)
    {
        var result = await Tool.RunAsync("npm", arguments, directory, ct);
        if (result.ExitCode != 0)
        {
            throw new ConnectException($"npm {arguments[0]} failed:\n{result.Tail()}");
        }
    }

    private static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    private string Join(string file) => System.IO.Path.Combine(Folder, file);

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>"node dist/main", with variables and options before the file; not "next start" or "nodemon x".</summary>
    [GeneratedRegex(@"^\s*(?:cross-env\s+)?(?:\w+=\S+\s+)*node\s+((?:--?[\w-]+(?:=\S+)?\s+)*)([\w@.][\w@./\\-]*)\s*$")]
    private static partial Regex NodeCommand();

    [GeneratedRegex(@"\.[cm]?js$")]
    private static partial Regex CodeFile();

    [GeneratedRegex(@"\.[cm]?ts$")]
    private static partial Regex TypeScript();

    [GeneratedRegex(@"^(['""])use strict\1;?$")]
    private static partial Regex Strict();
}
