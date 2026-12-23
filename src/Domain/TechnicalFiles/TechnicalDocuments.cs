// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;

namespace Aftory.Domain.TechnicalFiles;

/// <summary>What may be added to the technical documentation: file types, names, addresses and texts.</summary>
public static class TechnicalDocuments
{
    public const int MaxTitle = 200;
    public const int MaxNote = 2000;
    public const int MaxUrl = 500;
    public const int MaxFileName = 200;

    /// <summary>Below the 20 MiB a whole request may have at the web server, which also counts the form around the file.</summary>
    public const long MaxFileBytes = 19L * 1024 * 1024;

    private const string Polish = "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ";
    private const string Latin = "acelnoszzACELNOSZZ";

    // No HTML, SVG, archives or macro formats: nothing that runs when somebody opens the package.
    private static readonly string[] Office = ["docx", "xlsx", "pptx", "odt", "ods", "odp"];
    private static readonly string[] Text = ["txt", "md", "csv", "json", "xml", "asc"];

    public static readonly IReadOnlyList<string> Extensions = ["pdf", .. Office, .. Text, "png", "jpg", "jpeg", "sig", "p7s"];

    /// <summary>Points the regulation always asks for (art. 13(2) and 13(12)): "does not apply" is not an answer to them.</summary>
    public static bool MayNotApply(TechnicalDocumentKind kind) => kind is not (TechnicalDocumentKind.RiskAssessment
        or TechnicalDocumentKind.DeclarationOfConformity or TechnicalDocumentKind.Other);

    /// <summary>The last part of the name a browser sent, without control and formatting characters. Null when nothing is left.</summary>
    public static string? FileName(string? raw)
    {
        var name = (raw ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        name = new string([.. name.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)]).Trim();
        return name.Length is 0 or > MaxFileName || name.Trim('.').Length == 0 ? null : name;
    }

    public static string Extension(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var dot = fileName.LastIndexOf('.');
        return dot < 0 ? "" : fileName[(dot + 1)..].ToLowerInvariant();
    }

    /// <summary>Whether the first bytes fit the extension. Catches a renamed file, not a harmful one: Aftory does not scan for malware.</summary>
    public static bool LooksLike(string extension, ReadOnlySpan<byte> start) => extension switch
    {
        "pdf" => start.IndexOf("%PDF-"u8) >= 0,
        "png" => start.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47]),
        "jpg" or "jpeg" => start.StartsWith<byte>([0xFF, 0xD8, 0xFF]),
        "sig" or "p7s" => true,
        _ when Office.Contains(extension) => start.StartsWith("PK"u8),
        _ when Text.Contains(extension) => !start.Contains((byte)0),
        _ => false,
    };

    /// <summary>
    /// The name inside a package: plain ASCII, no folders, never a reserved Windows name (the version comes first) and
    /// never longer than 100 characters. The original name is in the manifest.
    /// </summary>
    public static string PackageName(int version, string fileName)
    {
        var extension = Extension(fileName);
        var stem = extension.Length == 0 ? fileName : fileName[..^(extension.Length + 1)];
        var plain = new StringBuilder();
        foreach (var c in stem)
        {
            // The images run with invariant globalization, where Normalize() does not take letters apart: a plain table instead.
            var at = Polish.IndexOf(c, StringComparison.Ordinal);
            var letter = at < 0 ? c : Latin[at];
            if (char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_')
            {
                plain.Append(letter);
            }
            else if (plain.Length > 0 && plain[^1] != '_')
            {
                plain.Append('_');
            }
        }

        var name = plain.ToString().Trim('_');
        name = name.Length == 0 ? "document" : name.Length > 80 ? name[..80] : name;
        return $"v{version.ToString(System.Globalization.CultureInfo.InvariantCulture)}-{name}.{extension}";
    }

    public static string? Url(string? raw)
    {
        var text = raw?.Trim() ?? "";
        return text.Length is > 0 and <= MaxUrl && !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Host.Length > 0
            ? text
            : null;
    }

    public static string? Title(string? raw)
    {
        var text = raw?.Trim() ?? "";
        return text.Length is 0 or > MaxTitle || text.Any(char.IsControl) ? null : text;
    }

    public static bool IsNote(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= MaxNote && !text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));
    }
}
