// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.Connect;

/// <summary>How the first measurement is taken.</summary>
internal enum MeasuredBy
{
    /// <summary>The Collector SDK in the application, which goes on reporting wherever it is switched on.</summary>
    Collector,

    /// <summary>Once from outside, as aftory-measure does (docs/39), when the SDK cannot be added to this project.</summary>
    Once,
}

/// <summary>What was built, before it is given an identifier; Directory is where the application runs from.</summary>
internal sealed record Built(string Directory, JsonArray Artifacts, string Identity, string? Sbom, string? SbomProblem);

/// <summary>A project this program can connect. Everything about one technology is behind this, as ADR-026 asks.</summary>
internal interface IProject
{
    string Path { get; }

    /// <summary>One line for the person: what it is and where.</summary>
    string Description { get; }

    string Version { get; }

    MeasuredBy MeasuredBy { get; }

    /// <summary>Why the Collector SDK is not added, when it is not.</summary>
    string? WhyOnce(Words words);

    /// <summary>Empty when the project is connected already.</summary>
    Task<IReadOnlyList<FileChange>> PlanAsync(CancellationToken ct);

    /// <summary>What a tool has to do after the files are written, such as npm install.</summary>
    Task AfterChangesAsync(CancellationToken ct);

    /// <summary>Builds what ships into a directory outside the project.</summary>
    Task<Built> BuildAsync(string workDirectory, CancellationToken ct);

    ProcessStartInfo Start(Built built, SetupCode code);

    /// <summary>What switches the collector on at a customer, as environment variables.</summary>
    IReadOnlyList<string> Variables(SetupCode code);
}

internal static class Release
{
    /// <summary>
    /// The version and the content: the same files always get the same identifier, so running this again changes nothing,
    /// and two builds under one version stay two releases.
    /// </summary>
    public static (string Id, JsonObject Manifest) Of(string version, Built built)
    {
        var listed = string.Join('\n', built.Artifacts.Select(a => $"{a!["name"]} {a["mvid"]} {a["digest"]}").Order(StringComparer.Ordinal));
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(listed)))[..8];
        var label = string.Concat(version.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-')).TrimStart('.', '_', '-');
        label = label.Length == 0 ? "0.0.0" : label[..Math.Min(label.Length, 64)];
        var id = $"{label}-{digest}";
        return (id, new JsonObject
        {
            ["schemaVersion"] = 1,
            ["releaseExternalId"] = id,
            ["versionLabel"] = label,
            ["identity"] = built.Identity,
            ["artifacts"] = built.Artifacts.DeepClone(),
        });
    }
}

internal static class Projects
{
    private static readonly string[] Skipped = ["bin", "obj", "node_modules", "dist", "build", "out", "vendor", "target", "aftory"];

    /// <summary>Applications under <paramref name="root"/>, nearest first. Tests and libraries are not applications.</summary>
    public static async Task<IReadOnlyList<IProject>> FindAsync(string root, List<string> skipped, CancellationToken ct)
    {
        var found = new List<IProject>();
        foreach (var file in Walk(root, f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || f == "package.json", Skipped))
        {
            ct.ThrowIfCancellationRequested();
            if (System.IO.Path.GetExtension(file).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                if (await DotNetProject.ReadAsync(file, skipped, ct) is { } dotnet)
                {
                    found.Add(dotnet);
                }
            }
            else if (NodeProject.Read(file) is { } node)
            {
                found.Add(node);
            }
        }

        return found;
    }

    /// <summary>Languages Aftory has a Collector SDK for and this program does not set up yet.</summary>
    public static string? OtherLanguage(string root)
    {
        (string File, string Name)[] known =
            [("pom.xml", "Java"), ("build.gradle", "Java"), ("build.gradle.kts", "Java"), ("pyproject.toml", "Python"), ("requirements.txt", "Python"),
             ("composer.json", "PHP"), ("go.mod", "Go"), ("Cargo.toml", "Rust"), ("CMakeLists.txt", "C / C++")];
        return known.FirstOrDefault(k => File.Exists(System.IO.Path.Combine(root, k.File))).Name;
    }

    /// <summary>Files under a directory whose name is wanted, nearest first and four levels deep, without hidden and skipped directories.</summary>
    internal static IEnumerable<string> Walk(string directory, Func<string, bool> wanted, string[] skipped, int depth = 0)
    {
        string[] files, children;
        try
        {
            files = Directory.GetFiles(directory);
            children = depth == 4 ? [] : Directory.GetDirectories(directory);
        }
        catch (UnauthorizedAccessException) when (depth > 0)
        {
            // Such as the data of a database that a container keeps next to the code under its own account.
            yield break;
        }

        foreach (var file in files.Where(f => wanted(System.IO.Path.GetFileName(f))).Order(StringComparer.Ordinal))
        {
            yield return file;
        }

        foreach (var child in children.Order(StringComparer.Ordinal))
        {
            var name = System.IO.Path.GetFileName(child);
            if (name.StartsWith('.') || skipped.Contains(name, StringComparer.OrdinalIgnoreCase) || new DirectoryInfo(child).LinkTarget is not null)
            {
                continue;
            }

            foreach (var file in Walk(child, wanted, skipped, depth + 1))
            {
                yield return file;
            }
        }
    }
}
