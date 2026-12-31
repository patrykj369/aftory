// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Reporting;

/// <summary>
/// The steps the Remediation Advisor may propose (PSCP-098, FR-100, docs/76 §4). The list is closed: neither a rule nor a
/// model can add one while running. Each is work for a person on a screen Aftory already has; none is carried out here.
/// </summary>
public static class RemediationActions
{
    public const string CheckAdvisory = "check_advisory";
    public const string AssessReleases = "assess_releases";
    public const string FindFixedRelease = "find_fixed_release";
    public const string OpenCampaign = "open_campaign";
    public const string UpdateInstallations = "update_installations";
    public const string DecideNewInstallations = "decide_new_installations";
    public const string CollectRuntimeEvidence = "collect_runtime_evidence";
    public const string IdentifyRelease = "identify_release";
    public const string ConfirmTopology = "confirm_topology";
    public const string ComputePlan = "compute_plan";
    public const string FinishOverdueTasks = "finish_overdue_tasks";
    public const string ContactCustomers = "contact_customers";
    public const string ReviewExceptions = "review_exceptions";
    public const string CheckReporting = "check_reporting";
    public const string ReviewClosure = "review_closure";

    /// <summary>In the order they are proposed: what decides the state first, then the work, then the follow-up.</summary>
    public static readonly string[] All =
    [
        CheckAdvisory, AssessReleases, FindFixedRelease, OpenCampaign, UpdateInstallations, DecideNewInstallations, CollectRuntimeEvidence, IdentifyRelease,
        ConfirmTopology, ComputePlan, FinishOverdueTasks, ContactCustomers, ReviewExceptions, CheckReporting, ReviewClosure,
    ];
}

/// <summary>Why a step is proposed, as codes the screen explains.</summary>
public static class RemediationReasons
{
    public const string NoAdvisory = "no_advisory";
    public const string NoFixInSource = "no_fix_in_source";
    public const string AdvisoryWithdrawn = "advisory_withdrawn";
    public const string NotAssessed = "not_assessed";
    public const string ReviewRequired = "review_required";
    public const string NoFixedRelease = "no_fixed_release";
    public const string NoOpenCampaign = "no_open_campaign";
    public const string RunsAffectedRelease = "runs_affected_release";
    public const string NewInstallations = "new_installations";
    public const string EvidenceMissing = "evidence_missing";
    public const string RestartNeeded = "restart_needed";
    public const string ReleaseNotRecognised = "release_not_recognised";
    public const string TopologyOpen = "topology_open";
    public const string NoPlan = "no_plan";
    public const string PlanOutOfDate = "plan_out_of_date";
    public const string TasksOverdue = "tasks_overdue";
    public const string NoContactRecorded = "no_contact_recorded";
    public const string ExceptionsEnding = "exceptions_ending";
    public const string KnownExploited = "known_exploited";
    public const string ClosureHolds = "closure_holds";

    public static readonly string[] All =
    [
        NoAdvisory, NoFixInSource, AdvisoryWithdrawn, NotAssessed, ReviewRequired, NoFixedRelease, NoOpenCampaign, RunsAffectedRelease, NewInstallations,
        EvidenceMissing, RestartNeeded, ReleaseNotRecognised, TopologyOpen, NoPlan, PlanOutOfDate, TasksOverdue, NoContactRecorded, ExceptionsEnding,
        KnownExploited, ClosureHolds,
    ];
}

/// <summary>What a proposed step's number counts.</summary>
public static class RemediationUnits
{
    public const string Installations = "installations";
    public const string Releases = "releases";
    public const string Products = "products";
    public const string Tasks = "tasks";
    public const string Exceptions = "exceptions";
}

/// <summary>What the rules look at: counts and yes/no answers read from the organisation's records at one moment.</summary>
public sealed record RemediationSituation
{
    /// <summary>A campaign's own scope; otherwise every installation of the products in scope.</summary>
    public bool InCampaign { get; init; }

    public bool CampaignClosed { get; init; }
    public int Affected { get; init; }
    public int Undecided { get; init; }

    /// <summary>False for a known issue: no public source writes about it, so there is nothing to check.</summary>
    public bool AdvisoryApplies { get; init; } = true;
    public bool AdvisoryKnown { get; init; }
    public bool AdvisoryWithdrawn { get; init; }
    public bool FixInSource { get; init; }

    /// <summary>Releases that run or were reported by a scanner and that nobody has assessed for this vulnerability.</summary>
    public int ReleasesNotAssessed { get; init; }

    /// <summary>Releases whose approved assessment lost its basis, or says unknown.</summary>
    public int ReleasesToReview { get; init; }

    /// <summary>An approved assessment says a release is fixed (or the campaign names a target).</summary>
    public bool FixedReleaseKnown { get; init; }

    /// <summary>Products with affected installations and no open campaign.</summary>
    public int ProductsWithoutCampaign { get; init; }

    public int NewInstallations { get; init; }

    // Installations by what would close their gap (docs/28 §7).
    public int NeedMeasurement { get; init; }
    public int NeedRestart { get; init; }
    public int NeedRelease { get; init; }
    public int NeedTopology { get; init; }

    public bool PlanReady { get; init; }
    public bool PlanOutOfDate { get; init; }
    public int TasksOverdue { get; init; }

    /// <summary>Installations in scope that are affected and for which the campaign records no contact.</summary>
    public int NotContacted { get; init; }

    public int ExceptionsEnding { get; init; }
    public bool KnownExploited { get; init; }
    public bool ReportingCaseExists { get; init; }
    public bool ClosureHolds { get; init; }
}

public sealed record RemediationStep(string Action, IReadOnlyList<string> Reasons, int? Count, string? Unit);

/// <summary>
/// Which steps follow from a situation (FR-100, docs/76 §4). Pure and repeatable: the same situation gives the same steps
/// in the same order, with AI on, off or failing. A step is a proposal; states change only through evidence, assessments
/// and decisions people make elsewhere in Aftory.
/// </summary>
public static class RemediationRules
{
    public const string Algorithm = "remediation-rules-v1";

    /// <summary>An exception that ends within this many days is worth another look now.</summary>
    public const int ExceptionNoticeDays = 14;

    public static IReadOnlyList<RemediationStep> Propose(RemediationSituation s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var steps = new List<RemediationStep>();
        void Add(string action, int? count, string? unit, params string?[] reasons) =>
            steps.Add(new(action, [.. reasons.OfType<string>()], count, unit));

        var open = s.Affected + s.Undecided + s.NewInstallations > 0;
        var toAssess = s.ReleasesNotAssessed + s.ReleasesToReview;
        // What the source says matters while someone still has to assess, or has nothing to move the affected ones to.
        if (s.AdvisoryApplies && (toAssess > 0 || (s.Affected > 0 && !s.FixedReleaseKnown)) && (!s.AdvisoryKnown || s.AdvisoryWithdrawn || !s.FixInSource))
        {
            Add(RemediationActions.CheckAdvisory, null, null, !s.AdvisoryKnown ? RemediationReasons.NoAdvisory
                : s.AdvisoryWithdrawn ? RemediationReasons.AdvisoryWithdrawn : RemediationReasons.NoFixInSource);
        }

        if (toAssess > 0)
        {
            Add(RemediationActions.AssessReleases, toAssess, RemediationUnits.Releases, s.ReleasesNotAssessed > 0 ? RemediationReasons.NotAssessed : null,
                s.ReleasesToReview > 0 ? RemediationReasons.ReviewRequired : null);
        }

        if (s.Affected > 0 && !s.FixedReleaseKnown)
        {
            Add(RemediationActions.FindFixedRelease, null, null, RemediationReasons.NoFixedRelease);
        }

        if (!s.InCampaign && s.ProductsWithoutCampaign > 0)
        {
            Add(RemediationActions.OpenCampaign, s.ProductsWithoutCampaign, RemediationUnits.Products, RemediationReasons.NoOpenCampaign);
        }

        if (s.Affected > 0 && s.FixedReleaseKnown)
        {
            Add(RemediationActions.UpdateInstallations, s.Affected, RemediationUnits.Installations, RemediationReasons.RunsAffectedRelease);
        }

        if (s.NewInstallations > 0)
        {
            Add(RemediationActions.DecideNewInstallations, s.NewInstallations, RemediationUnits.Installations, RemediationReasons.NewInstallations);
        }

        if (s.NeedMeasurement + s.NeedRestart > 0)
        {
            Add(RemediationActions.CollectRuntimeEvidence, s.NeedMeasurement + s.NeedRestart, RemediationUnits.Installations,
                s.NeedMeasurement > 0 ? RemediationReasons.EvidenceMissing : null, s.NeedRestart > 0 ? RemediationReasons.RestartNeeded : null);
        }

        if (s.NeedRelease > 0)
        {
            Add(RemediationActions.IdentifyRelease, s.NeedRelease, RemediationUnits.Installations, RemediationReasons.ReleaseNotRecognised);
        }

        if (s.NeedTopology > 0)
        {
            Add(RemediationActions.ConfirmTopology, s.NeedTopology, RemediationUnits.Installations, RemediationReasons.TopologyOpen);
        }

        if (s.InCampaign && !s.CampaignClosed && s.Undecided > 0 && (!s.PlanReady || s.PlanOutOfDate))
        {
            Add(RemediationActions.ComputePlan, null, null, s.PlanReady ? RemediationReasons.PlanOutOfDate : RemediationReasons.NoPlan);
        }

        if (s.TasksOverdue > 0)
        {
            Add(RemediationActions.FinishOverdueTasks, s.TasksOverdue, RemediationUnits.Tasks, RemediationReasons.TasksOverdue);
        }

        if (s.InCampaign && !s.CampaignClosed && s.NotContacted > 0)
        {
            Add(RemediationActions.ContactCustomers, s.NotContacted, RemediationUnits.Installations, RemediationReasons.NoContactRecorded);
        }

        if (s.ExceptionsEnding > 0)
        {
            Add(RemediationActions.ReviewExceptions, s.ExceptionsEnding, RemediationUnits.Exceptions, RemediationReasons.ExceptionsEnding);
        }

        if (open && s.KnownExploited && !s.ReportingCaseExists)
        {
            Add(RemediationActions.CheckReporting, null, null, RemediationReasons.KnownExploited);
        }

        if (s.InCampaign && !s.CampaignClosed && s.ClosureHolds)
        {
            Add(RemediationActions.ReviewClosure, null, null, RemediationReasons.ClosureHolds);
        }

        return steps;
    }
}
