// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;
using Aftory.Domain.Planning;
using Aftory.Infrastructure.Evidence;

namespace Aftory.Infrastructure.Planning;

/// <summary>Why an action cannot be used for some gaps; every exclusion is shown, never silently dropped (FR-051).</summary>
public static class ExclusionReasons
{
    public const string ActionInactive = "action_inactive";
    public const string SourceNotActive = "source_not_active";
    public const string CustomerContactForbidden = "customer_contact_forbidden";
    public const string ActionUnavailableHere = "action_unavailable_here";
}

/// <summary>Where a gap sits: enough of the installation to match an action's target selector and constraints.</summary>
public sealed record GapSite(Gap Gap, Guid InstallationId, string InstallationExternalId, Guid CustomerId, Guid ProductId,
    InstallationEnvironment Environment, string? NodeExternalId);

/// <summary>One usable choice for a planner: an action, for all its gaps (once) or for one installation, with its cost.</summary>
public sealed record Candidate(string Id, Guid ActionId, Guid? InstallationId, int Minutes, IReadOnlyList<Guid> GapIds);

public sealed record Exclusion(Guid ActionId, Guid? InstallationId, string Reason, IReadOnlyList<Guid> GapIds);

public sealed record CoverageResult(IReadOnlyList<GapSite> Gaps, IReadOnlyList<Candidate> Candidates, IReadOnlyList<Exclusion> Exclusions,
    IReadOnlyList<Guid> Uncovered)
{
    public IEnumerable<string> CoveredBy(Guid gapId) => Candidates.Where(c => c.GapIds.Contains(gapId)).Select(c => c.Id);
}

/// <summary>
/// Matches gaps against the action catalogue: an action covers a gap when its target selector matches the
/// installation and it offers the gap's resolution. Inactive actions, inactive sources and constraints exclude
/// coverage with a reason. Deterministic: the same inputs give the same candidates in the same order. Coverage is
/// an expectation that the information can be obtained, not a result.
/// </summary>
public static class CoverageBuilder
{
    public static CoverageResult Build(IReadOnlyList<GapSite> gaps, IReadOnlyList<CatalogAction> actions, IReadOnlyList<PlanningConstraint> constraints,
        IReadOnlySet<Guid> activeSources)
    {
        var ordered = gaps.OrderBy(g => g.InstallationExternalId, StringComparer.Ordinal).ThenBy(g => g.Gap.Id).ToList();
        var candidates = new List<Candidate>();
        var exclusions = new List<Exclusion>();
        foreach (var action in actions.OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.Id))
        {
            var matching = ordered.Where(g => Matches(action, g)).ToList();
            if (matching.Count == 0)
            {
                continue;
            }

            var actionReason = !action.Active ? ExclusionReasons.ActionInactive
                : action.SourceId is { } source && !activeSources.Contains(source) ? ExclusionReasons.SourceNotActive
                : null;
            if (actionReason is not null)
            {
                exclusions.Add(new Exclusion(action.Id, null, actionReason, [.. matching.Select(g => g.Gap.Id)]));
                continue;
            }

            var usable = new List<GapSite>();
            foreach (var site in matching.GroupBy(g => g.InstallationId))
            {
                var first = site.First();
                var reason = Blocked(action, first, constraints);
                if (reason is null)
                {
                    usable.AddRange(site);
                }
                else
                {
                    exclusions.Add(new Exclusion(action.Id, site.Key, reason, [.. site.Select(g => g.Gap.Id)]));
                }
            }

            if (usable.Count == 0)
            {
                continue;
            }

            if (action.CostMode == ActionCostMode.Once)
            {
                candidates.Add(new Candidate(action.Id.ToString("N"), action.Id, null, action.ExpectedMinutes, [.. usable.Select(g => g.Gap.Id)]));
            }
            else
            {
                foreach (var site in usable.GroupBy(g => g.InstallationId))
                {
                    candidates.Add(new Candidate($"{action.Id:N}/{site.Key:N}", action.Id, site.Key, action.ExpectedMinutes,
                        [.. site.Select(g => g.Gap.Id)]));
                }
            }
        }

        var covered = candidates.SelectMany(c => c.GapIds).ToHashSet();
        return new CoverageResult(ordered, candidates, exclusions, [.. ordered.Select(g => g.Gap.Id).Where(id => !covered.Contains(id))]);
    }

    public static bool Matches(CatalogAction action, GapSite site) =>
        action.Resolutions.Contains(site.Gap.Resolution)
        && (action.ProductId is null || action.ProductId == site.ProductId)
        && (action.CustomerId is null || action.CustomerId == site.CustomerId)
        && (action.Environment is null || action.Environment == site.Environment);

    private static string? Blocked(CatalogAction action, GapSite site, IReadOnlyList<PlanningConstraint> constraints)
    {
        bool Hits(PlanningConstraint c) => (c.CustomerId is null || c.CustomerId == site.CustomerId)
            && (c.InstallationId is null || c.InstallationId == site.InstallationId);

        if (action.RequiresCustomerContact && constraints.Any(c => c.Kind == ConstraintKind.NoCustomerContact && Hits(c)))
        {
            return ExclusionReasons.CustomerContactForbidden;
        }

        return constraints.Any(c => c.Kind == ConstraintKind.ActionUnavailable && c.ActionId == action.Id && Hits(c))
            ? ExclusionReasons.ActionUnavailableHere
            : null;
    }

    /// <summary>The resolutions an action of this type usually provides; a starting point the operator can change.</summary>
    public static IReadOnlyList<string> SuggestedResolutions(ActionType type) => type switch
    {
        ActionType.MonitoringRead or ActionType.ApiBulkRead => [GapResolutions.MeasureRuntime],
        ActionType.RuntimeMeasurement => [GapResolutions.MeasureRuntime, GapResolutions.RestartAndMeasure],
        ActionType.IdentityVerification => [GapResolutions.RegisterOrIdentifyRelease],
        ActionType.CustomerReport => [GapResolutions.MeasureRuntime, GapResolutions.ConfirmTopology],
        ActionType.TopologyConfirmation => [GapResolutions.ConfirmTopology],
        ActionType.AssessmentReview => [GapResolutions.ApproveAssessment, GapResolutions.ReviseAssessment],
        _ => [],
    };

    public static readonly IReadOnlyList<string> AllResolutions =
    [
        GapResolutions.MeasureRuntime, GapResolutions.RestartAndMeasure, GapResolutions.RegisterOrIdentifyRelease,
        GapResolutions.ApproveAssessment, GapResolutions.ReviseAssessment, GapResolutions.ConfirmTopology,
    ];
}
