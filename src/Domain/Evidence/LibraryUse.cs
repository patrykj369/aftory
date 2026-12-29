// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Evidence;

/// <summary>
/// A stretch of one process that accepted runtime observations cover (docs/108). Derived from observations: while the
/// process ran a release on a node, from <see cref="WatchedFrom"/> to <see cref="LastLookAt"/>, Aftory was told which of
/// the release's files it had loaded.
/// </summary>
public sealed class ProcessWatch : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid NodeId { get; init; }
    public Guid ReleaseId { get; init; }
    public Guid SourceId { get; init; }
    /// <summary>The key that signed the offline reports; null for a source that reports by itself.</summary>
    public Guid? OfflineKeyId { get; init; }
    /// <summary>Null when the sender does not know it: then every look stands alone and covers no time.</summary>
    public DateTimeOffset? ProcessStartedAt { get; init; }
    public DateTimeOffset WatchedFrom { get; init; }
    public DateTimeOffset LastLookAt { get; init; }
    public int Looks { get; init; }
}

/// <summary>A file of a release that a process on the node was seen to have loaded, with the earliest observation that shows it.</summary>
public sealed class LoadedFile : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid NodeId { get; init; }
    public Guid ReleaseId { get; init; }
    public Guid SourceId { get; init; }
    public Guid? OfflineKeyId { get; init; }
    public required string Name { get; init; }
    public DateTimeOffset SeenAt { get; init; }
    public Guid ObservationId { get; init; }
}

/// <summary>Whether a library was seen loaded. Says what comes first, never whether something is affected (ADR-043).</summary>
public enum LibraryUseState
{
    /// <summary>A process had it loaded in at least one observation.</summary>
    Loaded = 1,
    /// <summary>Aftory cannot tell, and says why.</summary>
    Unknown,
    /// <summary>Not seen loaded, but watched for less than <see cref="LibraryUse.EnoughTime"/>.</summary>
    TooEarly,
    /// <summary>Watched for long enough and never seen loaded. Not proof: a library may load at the first rare request.</summary>
    NotSeen,
}

/// <summary>Why, in wire spelling (docs/108 §3).</summary>
public static class LibraryUseReasons
{
    public const string SeenLoaded = "seen_loaded";
    public const string NotSeenLoaded = "not_seen_loaded";
    public const string WatchedTooShort = "watched_too_short";
    /// <summary>No finding names the library, for example because a person assessed the vulnerability by hand.</summary>
    public const string LibraryNotNamed = "library_not_named";
    /// <summary>No file of the release is this library; it may be built into another file.</summary>
    public const string NoFile = "no_file";
    /// <summary>Go and Rust compile libraries into the program.</summary>
    public const string BuiltIn = "built_in";
    /// <summary>The file is loaded, but it holds several libraries.</summary>
    public const string SharedFile = "shared_file";
    /// <summary>A .NET package is known here only by the name of its main file, and it may have more files.</summary>
    public const string OnlyMainFileKnown = "only_main_file_known";
    public const string ReleaseUnknown = "release_unknown";
    public const string NotWatched = "not_watched";
    /// <summary>The installation may have servers Aftory does not know about.</summary>
    public const string ServersNotConfirmed = "servers_not_confirmed";
}

/// <summary>One file of a release and the libraries its manifest says are in it.</summary>
public sealed record ReleaseFile(string Name, IReadOnlyList<string> Components);

/// <summary>How sure the files are the library.</summary>
public enum LibraryFilesBasis
{
    /// <summary>All files of the library: named by the manifest, or one package is one file or directory by definition.</summary>
    Complete = 1,
    /// <summary>The file that carries the name of a NuGet package; the package may have others.</summary>
    MainFile,
    /// <summary>Files that hold other libraries too.</summary>
    Shared,
}

/// <param name="Files">Names of the files; empty when there is none.</param>
/// <param name="Basis">Meaningful only with files.</param>
/// <param name="Missing">Why there is no file, in wire spelling; null with files.</param>
public sealed record LibraryFiles(IReadOnlyList<string> Files, LibraryFilesBasis Basis, string? Missing)
{
    private const string Tree = "tree:";

    /// <summary>
    /// The files of a release that are the library a scanner named by its package URL. Without a match the answer is that
    /// nothing is known, never that the library is absent.
    /// </summary>
    public static LibraryFiles Of(string? purl, IReadOnlyCollection<ReleaseFile> release)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (PackageUrl.Parse(purl) is not { } library)
        {
            return None(LibraryUseReasons.NoFile);
        }

        var byName = release.Where(f => Carries(f.Name, library)).Select(f => f.Name).ToList();
        if (byName.Count > 0 && library.Type is not "nuget")
        {
            return new(byName, LibraryFilesBasis.Complete, null);
        }

        var named = release.Where(f => f.Components.Any(c => Same(PackageUrl.Parse(c), library))).ToList();
        if (named.Count > 0)
        {
            return new([.. named.Select(f => f.Name)], named.All(f => Alone(f, library)) ? LibraryFilesBasis.Complete : LibraryFilesBasis.Shared, null);
        }

        return byName.Count > 0 ? new(byName, LibraryFilesBasis.MainFile, null)
            : None(library.Type is "golang" or "cargo" ? LibraryUseReasons.BuiltIn : LibraryUseReasons.NoFile);
    }

    /// <summary>
    /// Whether the file is this library and nothing else. A JAR that names one Maven artifact may still hold the application
    /// too, because Gradle writes no pom.properties for it; then the name of the file is not the one of the artifact.
    /// </summary>
    private static bool Alone(ReleaseFile file, PackageCoordinates library) => file.Components.Count == 1
        && (library.Type != "maven" || file.Name.StartsWith(library.DisplayName[(library.DisplayName.LastIndexOf(':') + 1)..], StringComparison.OrdinalIgnoreCase));

    private static LibraryFiles None(string reason) => new([], LibraryFilesBasis.Complete, reason);

    private static bool Same(PackageCoordinates? component, PackageCoordinates library) => component is not null
        && component.Ecosystem == library.Ecosystem && component.Name == library.Name
        && (component.Version is null || library.Version is null || SameVersion(library.Type, component.Version, library.Version));

    /// <summary>Whether the file name itself says it is this package: tree:name@version (docs/85 §3.4), artifact-version.jar, or package.dll.</summary>
    private static bool Carries(string file, PackageCoordinates library)
    {
        switch (library.Type)
        {
            case "npm" or "pypi" or "composer":
                var at = file.LastIndexOf('@');
                if (!file.StartsWith(Tree, StringComparison.Ordinal) || at <= Tree.Length)
                {
                    return false;
                }

                // A slash of a scoped name is written as a plus, because a name holds no path.
                return PackageUrl.NormalizeName(library.Ecosystem, file[Tree.Length..at].Replace('+', '/')) == library.Name
                    && (library.Version is null || SameVersion(library.Type, file[(at + 1)..], library.Version));
            case "maven":
                var artifact = library.DisplayName[(library.DisplayName.LastIndexOf(':') + 1)..];
                return library.Version is not null && file.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                    && (file.Equals($"{artifact}-{library.Version}.jar", StringComparison.OrdinalIgnoreCase)
                        || file.StartsWith($"{artifact}-{library.Version}-", StringComparison.OrdinalIgnoreCase));
            case "nuget":
                return file.Equals(library.DisplayName + ".dll", StringComparison.OrdinalIgnoreCase);
            default:
                return false;
        }
    }

    private static bool SameVersion(string type, string a, string b)
    {
        static string Plain(string type, string v) => type == "composer" && v.Length > 1 && v[0] is 'v' or 'V' ? v[1..] : v;
        return string.Equals(Plain(type, a), Plain(type, b), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The answer and its reason. <c>WatchedFor</c> is the time observations of the release on this node cover, zero when
/// unknown; <c>SeenAt</c> and <c>ObservationId</c> name the earliest observation that shows it loaded.
/// </summary>
public sealed record LibraryUseResult(LibraryUseState State, string Reason, TimeSpan WatchedFor, DateTimeOffset? SeenAt = null, Guid? ObservationId = null);

/// <summary>
/// The rules of docs/108 §3. Deterministic and one-sided: anything unclear is unknown, and nothing here changes an
/// assessment or a state of the evidence engine.
/// </summary>
public static class LibraryUse
{
    public const string Algorithm = "library-use-v1";

    /// <summary>Watched for less than a week, a library that nobody saw may belong to a job that runs once a week.</summary>
    public static readonly TimeSpan EnoughTime = TimeSpan.FromDays(7);

    /// <summary>One library on one node.</summary>
    /// <param name="files">Which files of the node's release are the library.</param>
    /// <param name="loaded">The loaded files of that release on that node.</param>
    /// <param name="watches">The watched stretches of processes that ran that release on that node.</param>
    public static LibraryUseResult Of(LibraryFiles files, IReadOnlyCollection<LoadedFile> loaded, IReadOnlyCollection<ProcessWatch> watches)
    {
        ArgumentNullException.ThrowIfNull(files);
        var watched = Covered(watches);
        if (files.Missing is { } missing)
        {
            return new(LibraryUseState.Unknown, missing, watched);
        }

        var first = loaded.Where(l => files.Files.Contains(l.Name, StringComparer.OrdinalIgnoreCase)).OrderBy(l => l.SeenAt).ThenBy(l => l.Id).FirstOrDefault();
        if (first is not null)
        {
            return files.Basis == LibraryFilesBasis.Shared
                ? new(LibraryUseState.Unknown, LibraryUseReasons.SharedFile, watched, first.SeenAt, first.ObservationId)
                : new(LibraryUseState.Loaded, LibraryUseReasons.SeenLoaded, watched, first.SeenAt, first.ObservationId);
        }

        return files.Basis == LibraryFilesBasis.MainFile ? new(LibraryUseState.Unknown, LibraryUseReasons.OnlyMainFileKnown, watched)
            : watches.Count == 0 ? new(LibraryUseState.Unknown, LibraryUseReasons.NotWatched, watched)
            : watched < EnoughTime ? new(LibraryUseState.TooEarly, LibraryUseReasons.WatchedTooShort, watched)
            : new(LibraryUseState.NotSeen, LibraryUseReasons.NotSeenLoaded, watched);
    }

    /// <summary>
    /// The answer for several libraries of one node, or for several nodes of one installation: one that is loaded decides,
    /// then one nobody can tell about. Only when every part was watched long enough is the whole "not seen".
    /// The time is the shortest one, because that is how long all of them were watched.
    /// </summary>
    public static LibraryUseResult? Combine(IReadOnlyCollection<LibraryUseResult> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var decisive = parts.OrderBy(p => p.State).ThenBy(p => p.SeenAt ?? DateTimeOffset.MaxValue).ThenBy(p => p.WatchedFor).FirstOrDefault();
        return decisive is null or { State: LibraryUseState.Loaded } ? decisive : decisive with { WatchedFor = parts.Min(p => p.WatchedFor) };
    }

    /// <summary>Total time of the stretches, overlaps counted once. A stretch without a known process start covers no time.</summary>
    public static TimeSpan Covered(IReadOnlyCollection<ProcessWatch> watches)
    {
        ArgumentNullException.ThrowIfNull(watches);
        var total = TimeSpan.Zero;
        DateTimeOffset? until = null;
        foreach (var w in watches.Where(w => w.ProcessStartedAt is not null).OrderBy(w => w.WatchedFrom))
        {
            var from = until is { } u && u > w.WatchedFrom ? u : w.WatchedFrom;
            if (w.LastLookAt > from)
            {
                total += w.LastLookAt - from;
                until = w.LastLookAt;
            }
        }

        return total;
    }
}
