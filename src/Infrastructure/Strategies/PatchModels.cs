// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Domain.Strategies;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Upgrades;

namespace Aftory.Infrastructure.Strategies;

// ---- what a person asks; everything nullable, so that every gap is named --------------------------------------------------

public sealed record EstimateInput(decimal? From, decimal? To, string? Source, DateOnly? Date);

/// <summary>A release with the fix that nobody registered yet, as an assumption: it takes over what the release it is based on needs and which transitions lead there.</summary>
public sealed record PlannedReleaseInput(string? Label, Guid? BasedOnReleaseId, bool? Complete, IReadOnlyList<NeedInput?>? Needs, IReadOnlyList<Guid>? FromReleaseIds);

public sealed record PatchBranchInput(string? Name, [property: JsonConverter(typeof(WireSpelling<FixPossibility>))] FixPossibility? Fix, string? FixNote, Guid? ReleaseId, PlannedReleaseInput? Planned, EstimateInput? Development, EstimateInput? Testing,
    EstimateInput? Release, EstimateInput? Maintenance, int? MaintenanceMonths);

public sealed record PatchCostsInput(EstimateInput? RolloutDirect, EstimateInput? RolloutViaIntermediate, EstimateInput? RolloutWithEnvironment, EstimateInput? CustomerService);

public sealed record PatchCapacityInput(decimal? Development, decimal? Testing, decimal? Rollout, decimal? Service);

public sealed record BranchPlanInput(string? Branch, [property: JsonConverter(typeof(WireSpelling<BranchAction>))] BranchAction? Action, string? MoveTo, string? Reason);

public sealed record PatchStrategyInput(string? Key, string? Name, IReadOnlyList<BranchPlanInput?>? Branches);

/// <summary>
/// The question. Without strategies Aftory builds the templates of docs/116 §4. <c>LtsBranch</c> null means the channel whose
/// name says so, empty means none. <c>NewestBranch</c> null means the choice of docs/116 §3. <c>NoDeadline</c> leaves out also
/// the due date of the campaign.
/// </summary>
public sealed record PatchRequest(Guid? ProductId, string? VulnerabilityId, Guid? KnownIssueId, string? Title, DateOnly? StartsOn, DateTimeOffset? Deadline, int? UndecidedLimitPercent, string? LtsBranch,
    IReadOnlyList<string>? BackportBranches, IReadOnlyList<PatchBranchInput?>? Branches, PatchCostsInput? Costs, PatchCapacityInput? Capacity, IReadOnlyList<PatchStrategyInput?>? Strategies,
    string? NewestBranch = null, bool? NoDeadline = null);

// ---- the answer; codes in their wire spelling -----------------------------------------------------------------------------

public sealed record FixTargetView(Guid? ReleaseId, string Label, bool Planned, UpgradeReleaseRef? BasedOn, bool Assumed);

/// <summary>A channel of the lifecycle policy with the installations that run its releases and still need the fix.</summary>
public sealed record PatchBranchView(string Name, bool Newest, bool Lts, bool Supported, DateTimeOffset? SupportUntil, IReadOnlyList<UpgradeReleaseRef> Releases, int Installations, string Fix, string? FixNote,
    FixTargetView? Target);

public sealed record EffortKeyView(string Item, string? Branch);

public sealed record EffortView(decimal From, decimal To, IReadOnlyList<EffortKeyView> Missing);

public sealed record StrategyTimeView(decimal? WeeksFrom, decimal? WeeksTo, IReadOnlyList<string> MissingCapacity, string Deadline);

public sealed record BranchPlanView(string Branch, string Action, string? MoveTo, string? Reason);

/// <summary>An installation that the strategy leaves without the fix for now, with the reason.</summary>
public sealed record OpenInstallation(Guid InstallationId, string InstallationExternalId, string CustomerName, bool Production, string Group, string Reason, string? Gap, string? Branch, string? Target);

public sealed record StrategyView(string Key, string? Name, string? Template, IReadOnlyList<BranchPlanView> Branches, IReadOnlyDictionary<string, int> Groups, int Covered, int CoveredProduction,
    int CoveredCustomers, int CoveredDeclared, int AfterEnvironment, EffortView Engineering, EffortView Maintenance, EffortView Rollout, EffortView Service, EffortView Total, StrategyTimeView Time,
    int FixedBranches, bool Dominated, int ProductionLeft, IReadOnlyList<OpenInstallation> Open, IReadOnlyList<ReachedByRelease> Reached);

/// <summary>The installations a strategy takes to one release, right away or after a change of their environment.</summary>
public sealed record ReachedByRelease(Guid? ReleaseId, string Label, bool Planned, IReadOnlyList<Guid> InstallationIds);

/// <summary>A template that could not be built, and why.</summary>
public sealed record TemplateNotBuilt(string Template, string Reason, string? SameAs);

// InstallationIds: everything compared, so that a decision can say later which installations it was about.
public sealed record PatchScope(int Installations, int Production, int Customers, int LeftOut, bool Truncated, IReadOnlyList<Guid> InstallationIds);

public sealed record AspectView(string Key, string Other, string Aspect, string Answer);

public sealed record PatchDocument(int SchemaVersion, DateTimeOffset EvaluatedAt, string Algorithm, PlanParty Product, SubjectRef Subject, string Title, DateOnly StartsOn, DateTimeOffset? Deadline,
    int UndecidedLimitPercent, int? LifecycleRevision, int? UpgradePolicyRevision, PatchScope Scope, IReadOnlyList<PatchBranchView> Branches, IReadOnlyList<StrategyView> Strategies,
    IReadOnlyList<TemplateNotBuilt> NotBuilt, string Verdict, string? Recommended, IReadOnlyList<string> Missing, IReadOnlyList<AspectView> Comparisons, IReadOnlyList<string> Assumptions, PatchRequest Request,
    string InputSha256);

/// <summary>Whether the data are still the same; null when this reader sees other products than the author did.</summary>
public sealed record PatchComparisonSummary(PatchComparison Comparison, SubjectRef Subject, string ProductName, string? CreatedByName, bool? DataChanged);

public sealed record PatchDecisionView(PatchDecision Decision, string? StrategyName, string? Template, string? CreatedByName, string? ComparisonTitle);

public sealed record PatchComparisonView(PatchComparisonSummary Summary, PatchDocument Document, IReadOnlyList<PatchDecisionView> Decisions, Guid? RunningCampaignId);

public sealed record PatchApproval(string? StrategyKey, string? Reason, string? InputSha256, Guid? ReplacesDecisionId, string? CampaignOwnerRef, string? CampaignTitle);

/// <summary>
/// What a decision did. <c>TargetsSet</c>: installations of the campaign that got a registered release as their target.
/// <c>Waiting</c>: those whose release is only planned, so a person sets their target later. <c>OutsideCampaign</c>:
/// installations the strategy reaches that are not in the campaign.
/// </summary>
public sealed record PatchApproved(PatchDecisionView Decision, Guid CampaignId, bool CampaignCreated, int TargetsSet, int Waiting, int OutsideCampaign);
