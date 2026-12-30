// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Environments;

/// <summary>
/// "This component in these versions": a condition of a known issue (docs/114 §4.3) or something a release needs
/// (docs/115 §5). The key and name are kept as they were written, so an old revision reads the same after the dictionary changed.
/// </summary>
public sealed record ComponentRange(Guid ComponentId, string Key, string Name, string? From, string? Below, List<string>? Versions)
{
    public VersionRange Range() => new(From, Below, Versions);

    public override string ToString() => $"{Name} {Range()}";
}

/// <summary>Why a rule about the environment cannot be decided; a decided one has none.</summary>
public enum EnvironmentGap
{
    None = 1,

    /// <summary>Nobody recorded the component there.</summary>
    Missing,
    Expired,
    SourceNotTrusted,
    SourcesDisagree,

    /// <summary>Only a person or a file says it, where confirmed data are needed.</summary>
    DeclaredOnly,

    /// <summary>The recorded version cannot be compared with the range.</summary>
    NotComparable,

    /// <summary>The component was taken off the dictionary.</summary>
    ComponentRemoved,

    /// <summary>The rule is for servers of one role, and a server has no role written down.</summary>
    RoleUnknown,

    /// <summary>Nobody confirmed that the list of what the release needs is complete.</summary>
    RequirementsIncomplete,

    /// <summary>The release needs another product, and nobody said which installation of it is used.</summary>
    NotLinked,

    /// <summary>What the linked installation runs is not confirmed.</summary>
    DependencyUnconfirmed,

    /// <summary>The release needs a product the reader has no access to.</summary>
    OutsideAccess,
}

public static class EnvironmentGaps
{
    /// <summary>What is wrong with a reading that a rule cannot use; <see cref="EnvironmentGap.None"/> for a usable one.</summary>
    public static EnvironmentGap Of(EnvironmentReading reading) => reading.Class switch
    {
        FactClass.Unknown => EnvironmentGap.Missing,
        FactClass.Stale => reading.Reason == FactReason.SourceNotTrusted ? EnvironmentGap.SourceNotTrusted : EnvironmentGap.Expired,
        FactClass.Conflicting => EnvironmentGap.SourcesDisagree,
        _ => EnvironmentGap.None,
    };
}
