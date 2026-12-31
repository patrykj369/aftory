// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Environments;

public enum ComponentKind
{
    Os = 1,
    Database,
    Runtime,
    Service,
    Other,
}

/// <summary>How two versions of a component are put in order.</summary>
public enum VersionComparison
{
    /// <summary>SemVer 2.0: three numbers and pre-release labels.</summary>
    Semver = 1,

    /// <summary>Any count of numbers with dots.</summary>
    Dotted,

    /// <summary>No order at all: a version is only compared with a list.</summary>
    Listed,
}

/// <summary>
/// What an installation needs around the product: an entry of the organisation's own dictionary (FR-113, PSCP-182,
/// docs/115 §4). The names are the organisation's; the code knows none of them.
/// </summary>
public sealed class EnvironmentComponent : ITenantOwned
{
    public const int MaxKeyLength = 64;
    public const int MaxNameLength = 100;
    public const int MaxComponents = 200;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Key { get; init; }
    public required string Name { get; set; }
    public ComponentKind Kind { get; set; }
    public VersionComparison Comparison { get; set; }

    /// <summary>Taken off the dictionary. The facts stay, and a rule that names it cannot be decided any more.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>How long a fact counts. A missing row means the defaults and revision 0; the revision covers the dictionary too.</summary>
public sealed class EnvironmentSettings : ITenantOwned
{
    public const int DefaultSourceDays = 30;
    public const int DefaultDeclaredDays = 365;
    public const int MaxDays = 1825;

    public Guid TenantId { get; init; }
    public int Revision { get; set; }
    public int SourceDays { get; set; } = DefaultSourceDays;
    public int DeclaredDays { get; set; } = DefaultDeclaredDays;
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public enum FactOrigin
{
    /// <summary>A source an administrator approved for this, such as a CMDB.</summary>
    Source = 1,
    Import,
    Manual,
}

/// <summary>"This installation, or this server, has this component in this version." Written once; a newer one replaces it.</summary>
public sealed class EnvironmentFact : ITenantOwned
{
    public const int MaxValueLength = 100;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid InstallationId { get; init; }

    /// <summary>Null when the component belongs to the whole installation.</summary>
    public Guid? NodeId { get; init; }
    public Guid ComponentId { get; init; }

    /// <summary>The version. Null says that the component is not there at all, which is not the same as knowing nothing.</summary>
    public string? Value { get; init; }
    public FactOrigin Origin { get; init; }
    public Guid? SourceId { get; init; }

    /// <summary>When it was seen. Null when nobody said: then the time of recording counts, and the screen says so.</summary>
    public DateTimeOffset? ObservedAt { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }

    public DateTimeOffset CountsFrom => ObservedAt ?? RecordedAt;
}

/// <summary>How much a fact is worth now. Worked out on reading, never stored.</summary>
public enum FactClass
{
    Unknown = 1,
    Confirmed,
    Declared,
    Stale,
    Conflicting,
}

/// <summary>Why a class is not a plain "confirmed" or "declared".</summary>
public enum FactReason
{
    None = 1,

    /// <summary>Nobody recorded anything.</summary>
    Missing,
    Expired,

    /// <summary>The source was suspended, revoked, or may not speak about this installation any more.</summary>
    SourceNotTrusted,
    SourcesDisagree,

    /// <summary>A person or a file says something else than the source, which counts.</summary>
    DeclaredDiffers,
}

/// <summary>What is known about one component of one installation or one server.</summary>
// Fact: The fact that counts, or the newest one that no longer does. Null when there is none.
// Others: Valid facts that say something else: of another source, or the ones a person entered.
// ValidUntil: When the fact stops counting.
public sealed record EnvironmentReading(FactClass Class, FactReason Reason, EnvironmentFact? Fact, IReadOnlyList<EnvironmentFact> Others, DateTimeOffset? ValidUntil)
{
    public static readonly EnvironmentReading Unknown = new(FactClass.Unknown, FactReason.Missing, null, [], null);

    /// <summary>Only these two carry a version that a rule may be compared with.</summary>
    public bool Usable => Class is FactClass.Confirmed or FactClass.Declared;
}

/// <summary>The rules of a fact (docs/115 §4): pure, the same for the installation page, conditions and upgrade paths.</summary>
public static class EnvironmentRules
{
    // facts: Everything recorded about one component of one installation or server, in any order.
    // trusted: Whether a source is active, allowed to send facts and in scope of this installation or server.
    public static EnvironmentReading Read(IEnumerable<EnvironmentFact> facts, VersionComparison comparison, EnvironmentSettings settings,
        Func<EnvironmentFact, bool> trusted, DateTimeOffset now)
    {
        var all = facts.ToList();
        if (all.Count == 0)
        {
            return EnvironmentReading.Unknown;
        }

        // The newest word of each source; what people entered or imported is one voice, and there the last entry counts.
        var bySource = all.Where(f => f.Origin == FactOrigin.Source).GroupBy(f => f.SourceId)
            .Select(g => g.OrderByDescending(f => f.CountsFrom).ThenByDescending(f => f.RecordedAt).ThenByDescending(f => f.Id).First()).ToList();
        var declared = all.Where(f => f.Origin != FactOrigin.Source).OrderByDescending(f => f.RecordedAt).ThenByDescending(f => f.Id).FirstOrDefault();
        DateTimeOffset Until(EnvironmentFact f) => f.CountsFrom.AddDays(f.Origin == FactOrigin.Source ? settings.SourceDays : settings.DeclaredDays);

        var confirmed = bySource.Where(f => trusted(f) && Until(f) > now).OrderByDescending(f => f.CountsFrom).ThenByDescending(f => f.Id).ToList();
        var valid = declared is not null && Until(declared) > now ? declared : null;
        if (confirmed.Count > 0)
        {
            var counts = confirmed[0];
            var disagree = confirmed.Skip(1).Where(f => !Same(comparison, f.Value, counts.Value)).ToList();
            if (disagree.Count > 0)
            {
                return new(FactClass.Conflicting, FactReason.SourcesDisagree, counts, disagree, confirmed.Min(Until));
            }

            var differs = valid is not null && !Same(comparison, valid.Value, counts.Value);
            return new(FactClass.Confirmed, differs ? FactReason.DeclaredDiffers : FactReason.None, counts, differs ? [valid!] : [], Until(counts));
        }

        if (valid is not null)
        {
            return new(FactClass.Declared, FactReason.None, valid, [], Until(valid));
        }

        var newest = all.OrderByDescending(f => f.CountsFrom).ThenByDescending(f => f.RecordedAt).ThenByDescending(f => f.Id).First();
        return new(FactClass.Stale, Until(newest) > now ? FactReason.SourceNotTrusted : FactReason.Expired, newest, [], Until(newest));
    }

    /// <summary>Two versions are the same. An absent component is only the same as an absent one.</summary>
    public static bool Same(VersionComparison comparison, string? a, string? b) =>
        a is null || b is null ? a is null && b is null : string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || Compare(comparison, a, b) == 0;

    /// <summary>Null when the versions cannot be put in order: the caller then says "not known", never "no".</summary>
    public static int? Compare(VersionComparison comparison, string a, string b) => comparison switch
    {
        VersionComparison.Semver => PackageVersions.Compare("SEMVER", "", a, b),
        VersionComparison.Dotted => PackageVersions.Compare(PackageVersions.CpeRange, "", a, b),
        _ => null,
    };
}

/// <summary>Which versions a rule means: from one (included) and below another (left out), or a plain list.</summary>
public sealed record VersionRange(string? From, string? Below, IReadOnlyList<string>? Versions)
{
    public const int MaxVersions = 50;

    /// <summary>The mistake in this range, in words for the person who writes it, or null.</summary>
    public string? Problem(VersionComparison comparison)
    {
        var listed = Versions is { Count: > 0 };
        if (listed && (From is not null || Below is not null))
        {
            return "Give either a range or a list of versions, not both.";
        }

        if (!listed && From is null && Below is null)
        {
            return "Give the lowest version, the version it has to stay below, or a list.";
        }

        if (listed)
        {
            return Versions!.Count > MaxVersions ? $"At most {MaxVersions} versions."
                : Versions.Any(v => string.IsNullOrWhiteSpace(v) || v.Length > EnvironmentFact.MaxValueLength) ? "Each version has 1–100 characters."
                : null;
        }

        if (comparison == VersionComparison.Listed)
        {
            return "This component has no order of versions; give a list.";
        }

        foreach (var end in new[] { From, Below })
        {
            if (end is not null && (end.Length > EnvironmentFact.MaxValueLength || EnvironmentRules.Compare(comparison, end, end) is null))
            {
                return $"The version '{(end.Length > 40 ? end[..40] : end)}' cannot be compared in the way this component uses.";
            }
        }

        return From is not null && Below is not null && EnvironmentRules.Compare(comparison, From, Below) >= 0 ? "The lowest version has to be below the upper end." : null;
    }

    /// <summary>Whether the version is inside. Null when it cannot be told. A component that is not there is never inside.</summary>
    public bool? Holds(VersionComparison comparison, string? value)
    {
        if (value is null)
        {
            return false;
        }

        if (Versions is { Count: > 0 })
        {
            // "15.4-1" beside a list of "15.4" may well be the same version, so a spelling that cannot be compared stays open.
            return Versions.Any(v => EnvironmentRules.Same(comparison, v, value)) ? true
                : comparison != VersionComparison.Listed && Versions.Any(v => EnvironmentRules.Compare(comparison, v, value) is null) ? null : false;
        }

        var low = From is null ? 0 : EnvironmentRules.Compare(comparison, value, From);
        var high = Below is null ? -1 : EnvironmentRules.Compare(comparison, value, Below);
        // One end outside settles it even when the other cannot be compared.
        return low < 0 || high >= 0 ? false : low is null || high is null ? null : true;
    }

    /// <summary>"15.0 or newer, below 17.0", in the notation of the exports.</summary>
    public override string ToString() => Versions is { Count: > 0 } ? string.Join(", ", Versions)
        : string.Join(" ", new[] { From is null ? null : $"≥ {From}", Below is null ? null : $"< {Below}" }.Where(p => p is not null));

    /// <summary>A version that both ranges hold exists. Null when it cannot be told.</summary>
    public static bool? Overlap(VersionComparison comparison, VersionRange a, VersionRange b)
    {
        foreach (var (listed, other) in new[] { (a, b), (b, a) })
        {
            if (listed.Versions is { Count: > 0 } versions)
            {
                var inside = versions.Select(v => other.Holds(comparison, v)).ToList();
                return inside.Contains(true) ? true : inside.Contains(null) ? null : false;
            }
        }

        // Both are ranges: the higher start has to lie below the lower end.
        foreach (var (from, below) in new[] { (a.From, b.Below), (b.From, a.Below) })
        {
            if (from is not null && below is not null && EnvironmentRules.Compare(comparison, from, below) is var order && (order is null || order >= 0))
            {
                return order is null ? null : false;
            }
        }

        return true;
    }
}
