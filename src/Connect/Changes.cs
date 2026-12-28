// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;

namespace Aftory.Connect;

/// <summary>One file as it will be. <see cref="Content"/> null: a tool writes it (npm); it is listed and put back all the same.</summary>
internal sealed record FileChange(string Path, byte[]? Content, IReadOnlyList<string> AddedLines);

/// <summary>The changes to the developer's project: shown first, made together, and all taken back when the build then fails.</summary>
internal sealed class ChangeSet(string root, IReadOnlyList<FileChange> files)
{
    private readonly Dictionary<string, byte[]?> _before = [];
    private readonly List<string> _createdDirectories = [];

    public IReadOnlyList<FileChange> Files { get; } = files;

    public void Show(ITerminal terminal)
    {
        foreach (var file in Files)
        {
            terminal.Line($"  {(File.Exists(file.Path) ? "~" : "+")} {Relative(file.Path)}");
            foreach (var line in file.AddedLines)
            {
                terminal.Line($"      + {line}");
            }
        }
    }

    public void Apply()
    {
        foreach (var file in Files)
        {
            _before[file.Path] = File.Exists(file.Path) ? File.ReadAllBytes(file.Path) : null;
        }

        foreach (var file in Files.Where(f => f.Content is not null))
        {
            var directory = System.IO.Path.GetDirectoryName(file.Path)!;
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                _createdDirectories.Add(directory);
            }

            File.WriteAllBytes(file.Path, file.Content!);
        }
    }

    public void TakeBack()
    {
        foreach (var (path, content) in _before)
        {
            if (content is not null)
            {
                File.WriteAllBytes(path, content);
            }
            else
            {
                File.Delete(path);
            }
        }

        foreach (var directory in _createdDirectories.Where(d => Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()))
        {
            Directory.Delete(directory);
        }
    }

    private string Relative(string path) => System.IO.Path.GetRelativePath(root, path).Replace('\\', '/');
}

/// <summary>A text file edited in place: its byte order mark and line ends stay as they are.</summary>
internal sealed class TextFile
{
    private readonly bool _bom;
    private readonly string _newline;

    public TextFile(string path)
    {
        Path = path;
        var bytes = File.ReadAllBytes(path);
        _bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        try
        {
            Text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes.AsSpan(_bom ? 3 : 0));
        }
        catch (DecoderFallbackException)
        {
            throw new ConnectException($"{path} is not UTF-8 text, so it is left alone.");
        }

        _newline = Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    public string Path { get; }

    public string Text { get; }

    /// <summary>Puts whole lines at <paramref name="position"/>, which must be the start of a line or the end of the text.</summary>
    public FileChange Insert(int position, IReadOnlyList<string> lines)
    {
        var before = Text[..position];
        var gap = before.Length > 0 && !before.EndsWith('\n') ? _newline : "";
        var text = before + gap + string.Concat(lines.Select(l => l + _newline)) + Text[position..];
        var body = new UTF8Encoding(false).GetBytes(text);
        return new(Path, _bom ? [.. Encoding.UTF8.Preamble, .. body] : body, [.. lines.Where(l => l.Trim().Length > 0)]);
    }

    /// <summary>The start of the line after the one <paramref name="position"/> is on.</summary>
    public int NextLine(int position)
    {
        var end = Text.IndexOf('\n', position);
        return end < 0 ? Text.Length : end + 1;
    }

    /// <summary>The spaces or tabs the line of <paramref name="position"/> starts with.</summary>
    public string Indent(int position)
    {
        var start = position == 0 ? 0 : Text.LastIndexOf('\n', position - 1) + 1;
        var end = start;
        while (end < Text.Length && Text[end] is ' ' or '\t')
        {
            end++;
        }

        return Text[start..end];
    }
}

/// <summary>The Collector packages this program carries, so nothing has to come from a public registry.</summary>
internal static class Carried
{
    public static IEnumerable<(string Name, byte[] Content)> Files(string folder)
    {
        var assembly = typeof(Carried).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(folder + "/", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            yield return (name[(folder.Length + 1)..], copy.ToArray());
        }
    }
}
