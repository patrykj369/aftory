// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Products;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Products;

namespace Aftory.Infrastructure.Upgrades;

// The answers with names in them, the same for the screen, the exports and the stored plan. Codes are in their wire spelling.

/// <summary>A release in an answer or a plan. The label carries the identifier where another release of the product has the same one (<see cref="ReleaseLabels"/>).</summary>
public sealed record UpgradeReleaseRef(Guid Id, string ReleaseExternalId, string VersionLabel)
{
    public static async Task<Dictionary<Guid, UpgradeReleaseRef>> ReadAsync(AftoryDbContext db, IQueryable<Release> releases, CancellationToken ct) =>
        (await ReleaseLabels.ListAsync(db, releases, ct)).ToDictionary(r => r.Id, r => new UpgradeReleaseRef(r.Id, r.ExternalId, r.Name));
}

public sealed record RangeView(string Key, string Name, string? From, string? Below, IReadOnlyList<string>? Versions);

public sealed record AlternativeView(RangeView Range, string Status, string Gap, IReadOnlyList<string> Values);

/// <summary>Another product the release needs. Without a name when the reader has no access to it.</summary>
public sealed record DependencyView(Guid? ProductId, string? ProductName, IReadOnlyList<string> Versions);

/// <summary>A need compared with the installation: "component", "product", or "description" when the list itself is not complete.</summary>
public sealed record NeedView(string Kind, string? Role, IReadOnlyList<AlternativeView> AnyOf, DependencyView? Product, string Status, string Gap, string Basis)
{
    /// <summary>The servers that keep the need open or do not meet it; empty when that is every server it asks about.</summary>
    public IReadOnlyList<string> Servers { get; init; } = [];
}

public sealed record WorkOptionView(RangeView Range, string Timing, IReadOnlyList<string> Values);

public sealed record WorkView(string? Role, IReadOnlyList<WorkOptionView> Options);

public sealed record StepView(UpgradeReleaseRef From, UpgradeReleaseRef To, string SchemaMigration, string Reversible, string? Note, string Status, bool SupportEnded,
    IReadOnlyList<NeedView> Needs, IReadOnlyList<WorkView> Work);

public sealed record PathView(UpgradeReleaseRef From, bool SupportEnded, DateTimeOffset? SupportUntil, string Outcome, string NoPath, string Basis, IReadOnlyList<StepView> Steps);

/// <summary>
/// One installation on the way to a release. <c>Indicative</c> is worked out from versions people entered while what runs is not
/// confirmed; it is a hint and never counts in a sum.
/// </summary>
public sealed record InstallationUpgrade(Guid InstallationId, string InstallationExternalId, Guid CustomerId, string CustomerName, string Environment, string Outcome,
    string NoPath, string Basis, bool StartUnknown, string ServerList, IReadOnlyList<string> UnconfirmedNodes, bool DependencyCycle, IReadOnlyList<PathView> Paths, IReadOnlyList<PathView> Indicative,
    string InputSha256);

public sealed record UpgradeAnswer(UpgradeReleaseRef Target, bool TargetSupportEnded, DateTimeOffset? TargetSupportUntil, int? PolicyRevision, string Algorithm, DateTimeOffset EvaluatedAt);

/// <summary>What stands in the way of how many installations. <c>Release</c> is the one whose list of requirements is not complete.</summary>
public sealed record Obstacle(string Kind, string? Role, IReadOnlyList<RangeView> AnyOf, DependencyView? Product, string Gap, int Installations, UpgradeReleaseRef? Release = null);

/// <summary>Every installation of the product that is in use, in exactly one group.</summary>
public sealed record UpgradeReadiness(UpgradeAnswer Answer, IReadOnlyDictionary<string, int> Groups, IReadOnlyDictionary<string, int> DeclaredBasis, int Total, bool Truncated,
    IReadOnlyList<Obstacle> Obstacles, IReadOnlyList<Obstacle> Gaps, IReadOnlyList<InstallationUpgrade> Rows)
{
    /// <summary>The policy names a product this reader has no access to.</summary>
    public bool HiddenProducts { get; init; }
}

public sealed record GroupChange(Guid InstallationId, string InstallationExternalId, string CustomerName, string From, string To);

public sealed record UpgradeSimulation(UpgradeReadiness Before, UpgradeReadiness After, IReadOnlyList<GroupChange> Changed);
