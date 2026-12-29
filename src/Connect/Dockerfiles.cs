// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;

namespace Aftory.Connect;

/// <summary>A line a Dockerfile needs, because its image restores packages before it has the aftory directory.</summary>
internal sealed record DockerfileLine(string File, int After, string Line);

/// <summary>
/// Most Dockerfiles copy the project file, restore, and only then copy the rest. After aftory-connect the restore also needs
/// the packages in ./aftory, so such an image stops building. The file is only read: the build context is not known here, and
/// the person decides about their image.
/// </summary>
internal static partial class Dockerfiles
{
    private static readonly string[] Skipped = ["bin", "obj", "node_modules", "aftory"];

    public static IReadOnlyList<DockerfileLine> Missing(string root, string projectPath)
    {
        var project = Path.GetFileName(projectPath);
        return [.. Files(root, 0).Select(f => Read(f, project)).OfType<DockerfileLine>()];
    }

    /// <summary>Null when the image already has the directory in time, or does not restore this project from a copied file.</summary>
    private static DockerfileLine? Read(string file, string project)
    {
        DockerfileLine? wanted = null;
        var number = 0;
        foreach (var line in File.ReadLines(file).Select(l => l.Trim()))
        {
            number++;
            if (Stage().IsMatch(line))
            {
                wanted = null;
            }
            else if (Copy().Match(line) is { Success: true } copy)
            {
                var parts = copy.Groups[1].Value.Split((char[])[' ', '\t', '[', ']', '"', ','], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }

                var sources = parts[..^1].Select(p => p.Replace('\\', '/')).ToList();
                if (sources.Any(s => s is "." or "./" or "*" || s.TrimEnd('/').EndsWith("aftory", StringComparison.Ordinal)))
                {
                    // The whole context or the directory itself is there before the restore.
                    return null;
                }

                if (wanted is null && sources.FirstOrDefault(s => Names(s, project)) is { } source)
                {
                    var from = source[..(source.LastIndexOf('/') + 1)];
                    var to = parts[^1].Replace('\\', '/');
                    to = to.EndsWith(project, StringComparison.OrdinalIgnoreCase) ? to[..^project.Length] : to.TrimEnd('/') + "/";
                    wanted = new(file, number, $"COPY {from}aftory/ {(to.Length == 0 ? "./" : to)}aftory/");
                }
            }
            else if (wanted is not null && Restore().IsMatch(line))
            {
                return wanted;
            }
        }

        return null;
    }

    /// <summary>"Shop.csproj", "src/*.csproj" and "package*.json" name the project's file; "package-lock.json" does not.</summary>
    private static bool Names(string source, string project) =>
        Regex.IsMatch(project, $"^{Regex.Escape(source[(source.LastIndexOf('/') + 1)..]).Replace("\\*", ".*", StringComparison.Ordinal)}$", RegexOptions.IgnoreCase);

    private static IEnumerable<string> Files(string directory, int depth)
    {
        foreach (var file in Directory.EnumerateFiles(directory).Where(f => Name().IsMatch(Path.GetFileName(f))).Order(StringComparer.Ordinal))
        {
            yield return file;
        }

        if (depth == 4)
        {
            yield break;
        }

        foreach (var child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            if (Path.GetFileName(child).StartsWith('.') || Skipped.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase) || new DirectoryInfo(child).LinkTarget is not null)
            {
                continue;
            }

            foreach (var file in Files(child, depth + 1))
            {
                yield return file;
            }
        }
    }

    [GeneratedRegex(@"^(?:.+\.)?Dockerfile(?:\..+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Name();

    [GeneratedRegex(@"^FROM\s", RegexOptions.IgnoreCase)]
    private static partial Regex Stage();

    [GeneratedRegex(@"^(?:COPY|ADD)\s+(?!.*--from=)(?:--\S+\s+)*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Copy();

    [GeneratedRegex(@"^RUN\s.*\b(?:dotnet\s+(?:restore|build|publish)|npm\s+(?:ci|install|i))\b", RegexOptions.IgnoreCase)]
    private static partial Regex Restore();
}
