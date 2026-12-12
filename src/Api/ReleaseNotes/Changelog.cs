// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.RegularExpressions;

namespace Aftory.Api.ReleaseNotes;

/// <summary>One section of CHANGELOG.md. <see cref="Version"/> is null for "Unreleased".</summary>
internal sealed record ChangelogRelease(string? Version, DateOnly? Date, IReadOnlyDictionary<string, IReadOnlyList<string>> Items);

/// <summary>
/// Release notes compiled into the API from CHANGELOG.md (PSCP-081, docs/49 §6a), so the notes always match the build
/// that shows them and nothing is fetched from the internet. The format is strict on purpose: a section the parser
/// does not understand fails the unit test and the release script, instead of silently disappearing.
/// </summary>
internal static partial class Changelog
{
    public const string ResourceName = "Aftory.CHANGELOG.md";
    public static readonly string[] Languages = ["en", "pl"];

    private static readonly Lazy<IReadOnlyList<ChangelogRelease>> Embedded = new(() =>
    {
        using var stream = typeof(Changelog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"{ResourceName} is not embedded in the API.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    });

    /// <summary>The notes of this build, newest first.</summary>
    public static IReadOnlyList<ChangelogRelease> Releases => Embedded.Value;

    /// <summary>Parses the changelog; throws <see cref="FormatException"/> naming the line it does not understand.</summary>
    public static IReadOnlyList<ChangelogRelease> Parse(string text)
    {
        var releases = new List<ChangelogRelease>();
        string? version = null;
        DateOnly? date = null;
        Dictionary<string, List<string>>? items = null;
        string? language = null;
        var inSection = false;
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        void Close()
        {
            if (!inSection)
            {
                return;
            }

            if (items!.Count == 0 || items.Values.Any(v => v.Count == 0) || !items.ContainsKey("en"))
            {
                throw new FormatException($"Section {version ?? "Unreleased"} needs English items (### en), and every language listed needs items.");
            }

            releases.Add(new ChangelogRelease(version, date, items.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value)));
        }

        for (var n = 0; n < lines.Length; n++)
        {
            var line = lines[n].TrimEnd();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Close();
                var heading = line[3..].Trim();
                if (heading == "Unreleased")
                {
                    if (releases.Count > 0)
                    {
                        throw new FormatException($"Line {n + 1}: Unreleased must be the first section.");
                    }

                    (version, date) = (null, null);
                }
                else if (Heading().Match(heading) is { Success: true } m
                    && DateOnly.TryParseExact(m.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                {
                    version = m.Groups["version"].Value;
                    date = d;
                    if (releases.Any(r => r.Version == version))
                    {
                        throw new FormatException($"Line {n + 1}: version {version} appears twice.");
                    }
                }
                else
                {
                    throw new FormatException($"Line {n + 1}: expected \"## <version> (<YYYY-MM-DD>)\" or \"## Unreleased\".");
                }

                items = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                language = null;
                inSection = true;
            }
            else if (!inSection)
            {
                continue; // Title and introduction.
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                language = line[4..].Trim();
                if (!Languages.Contains(language) || items!.ContainsKey(language))
                {
                    throw new FormatException($"Line {n + 1}: expected one \"### en\" and at most one \"### pl\" per version.");
                }

                items[language] = [];
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) && language is not null)
            {
                items![language].Add(line[2..].Trim());
            }
            else if (line.StartsWith("  ", StringComparison.Ordinal) && language is not null && items![language].Count > 0)
            {
                var list = items[language];
                list[^1] = $"{list[^1]} {line.Trim()}"; // Continuation of the previous item.
            }
            else if (line.Length > 0)
            {
                throw new FormatException($"Line {n + 1}: expected \"### en\", \"### pl\" or a \"- \" item.");
            }
        }

        Close();
        return releases;
    }

    [GeneratedRegex(@"^(?<version>[0-9]+\.[0-9]+\.[0-9]+(?:[-.][0-9A-Za-z.]+)?) \((?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})\)$")]
    private static partial Regex Heading();
}
