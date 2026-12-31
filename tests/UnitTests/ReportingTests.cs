// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Domain.Reporting;
using Aftory.Infrastructure.Ai;
using Aftory.Infrastructure.Questions;
using Aftory.Infrastructure.Reporting;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-098 (docs/76), T-AI-07/08: the rules propose steps from a closed list; a brief shows each reader the same numbers;
/// a narrative cannot judge compliance, call anything safe, claim an action, hand out a command or miscount.
/// </summary>
public class ReportingTests
{
    private static readonly ReportNarrativeFeature Narrative = new(null!);
    private static readonly RemediationAdviceFeature Advice = new(null!);
    private static readonly CraDraftFeature Cra = new(null!);

    private static string[] Actions(RemediationSituation s) => [.. RemediationRules.Propose(s).Select(x => x.Action)];

    [Fact]
    public void Steps_follow_from_the_situation_in_a_fixed_order_and_nothing_is_proposed_without_a_reason()
    {
        Assert.Empty(RemediationRules.Propose(new RemediationSituation()));
        Assert.Equal([RemediationActions.CheckAdvisory, RemediationActions.AssessReleases], Actions(new() { Undecided = 2, ReleasesNotAssessed = 1 }));
        Assert.Equal([RemediationActions.CheckAdvisory, RemediationActions.FindFixedRelease, RemediationActions.OpenCampaign],
            Actions(new() { Affected = 1, ProductsWithoutCampaign = 1 }));
        // A known fixed release: move to it, and the advisory has nothing more to say.
        Assert.Equal([RemediationActions.OpenCampaign, RemediationActions.UpdateInstallations],
            Actions(new() { Affected = 3, ProductsWithoutCampaign = 1, FixedReleaseKnown = true }));

        var all = new RemediationSituation
        {
            InCampaign = true,
            Affected = 3,
            Undecided = 4,
            AdvisoryKnown = true,
            ReleasesNotAssessed = 1,
            ReleasesToReview = 2,
            NewInstallations = 1,
            NeedMeasurement = 2,
            NeedRestart = 1,
            NeedRelease = 1,
            NeedTopology = 1,
            TasksOverdue = 2,
            NotContacted = 3,
            ExceptionsEnding = 1,
            KnownExploited = true,
        };
        var steps = RemediationRules.Propose(all);
        Assert.Equal(steps.Select(s => Array.IndexOf(RemediationActions.All, s.Action)).Order(), steps.Select(s => Array.IndexOf(RemediationActions.All, s.Action)));
        Assert.All(steps, s =>
        {
            Assert.NotEmpty(s.Reasons);
            Assert.All(s.Reasons, r => Assert.Contains(r, RemediationReasons.All));
        });
        Assert.Equal(JsonSerializer.Serialize(steps), JsonSerializer.Serialize(RemediationRules.Propose(all)));
        Assert.DoesNotContain(RemediationActions.ReviewClosure, Actions(all));
        Assert.Contains(RemediationActions.ReviewClosure, Actions(new() { InCampaign = true, ClosureHolds = true }));
        // A closed campaign is not proposed for closing again.
        Assert.DoesNotContain(RemediationActions.ReviewClosure, Actions(new() { InCampaign = true, ClosureHolds = true, CampaignClosed = true }));
    }

    private static DataRow Row(string name, string standing, string state) =>
        new(DataRefs.For("t", name), standing, [new("installation", name, name)], new Dictionary<string, string?> { ["installation"] = name, ["customer"] = "Klient", ["state"] = state });

    private static ReportBrief Brief(string audience, int found = 2, int undecided = 3, int settled = 7, string subject = BriefSubjects.Vulnerability)
    {
        var answer = new DataAnswer(DataQuestionKeys.AffectedCustomers, found > 0 ? DataOutcomes.Found : undecided > 0 ? DataOutcomes.Undecided : DataOutcomes.None,
            "installations", found + undecided + settled, found, undecided, settled, new Dictionary<string, int>(), [new("vulnerability", "CVE-2026-1", "CVE-2026-1"), new("product", "p", "Ledger")],
            new Dictionary<string, string?>(), 3, [Row("a", DataStandings.Found, "affected"), Row("b", DataStandings.Undecided, "unknown"), Row("c", DataStandings.Clear, "fixed")],
            [], "test-v1", 1, DateTimeOffset.UnixEpoch);
        static Dictionary<string, string> V(params (string, string)[] v) => v.ToDictionary(x => x.Item1, x => x.Item2);
        BriefFact[] facts =
        [
            new("as-of", "as_of", V(("at", "2026-12-01T10:00:00Z"))), new("matching", "found", V(("count", $"{found}"))), new("customers", "customers", V(("count", "1"))),
            new("tasks", "tasks", V(("open", "4"), ("overdue", "1"))), new("due", "due", V(("at", "2027-01-15T00:00:00Z"), ("passed", "no"))),
            new("target-release", "target_release", V(("release", "ledger 2.4.1"))),
            new("evidence", "evidence", V(("count", "9"))),
        ];
        return ReportBriefs.Select(new(subject, audience, VulnerabilityId: "CVE-2026-1"), answer, facts);
    }

    [Fact]
    public void Each_reader_gets_the_same_numbers_and_only_the_facts_and_rows_for_the_job()
    {
        var briefs = BriefAudiences.All.Select(a => Brief(a)).ToList();
        Assert.All(briefs, b => Assert.Equal((12, 2, 3, 7), (b.InScope, b.Found, b.Undecided, b.Settled)));
        Assert.Equal(["found", "customers", "due", "as_of"], briefs[0].Facts.Select(f => f.Code));
        Assert.Empty(briefs[0].Rows);
        Assert.Equal(["found", "tasks", "due", "target_release", "as_of"], briefs[1].Facts.Select(f => f.Code));
        // What is settled is counted, not listed.
        Assert.Equal(["a", "b"], briefs[1].Rows.Select(r => r.Cells["installation"]));
    }

    [Theory]
    [InlineData("campaign_report", "management", null, null, null, "reportId")]
    [InlineData("campaign_report", "management", "5b2f2a3c-6a43-4a8e-9b0a-0f6d2f1c0001", null, null, null)]
    [InlineData("vulnerability", "operator", null, null, null, "vulnerabilityId")]
    [InlineData("vulnerability", "everyone", null, "CVE-2026-1", null, "audience")]
    [InlineData("evidence_gaps", "technical", null, "CVE-2026-1", null, "vulnerabilityId")]
    [InlineData("evidence_gaps", "technical", null, null, "5b2f2a3c-6a43-4a8e-9b0a-0f6d2f1c0001", null)]
    [InlineData("salaries", "management", null, null, null, "subject")]
    public void A_brief_takes_its_own_scope_and_nothing_else(string subject, string audience, string? report, string? vulnerability, string? product, string? wrong) =>
        Assert.Equal(wrong, ReportBriefs.Problem(new(subject, audience, report is null ? null : Guid.Parse(report), vulnerability, product is null ? null : Guid.Parse(product)))?.Field);

    [Fact]
    public void Names_stay_on_this_installation_and_everything_sent_is_declared()
    {
        foreach (var audience in BriefAudiences.All)
        {
            var context = ReportNarrativeFeature.Context(Brief(audience));
            Assert.Empty(AiContextPolicy.Apply(Narrative, context, AiProviderLocation.Local).Omitted);
            var outside = JsonSerializer.Serialize(AiContextPolicy.Apply(Narrative, context, AiProviderLocation.External).Context.Items.Select(i => i.Content));
            Assert.DoesNotContain("Ledger", outside, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Klient", outside, StringComparison.Ordinal);
            Assert.Contains("2 of 12", outside, StringComparison.Ordinal);
            Assert.All(context.Items, i => Assert.DoesNotContain(i.Id, char.IsDigit));
        }

        var advice = RemediationAdviceFeature.Context(Proposed(2, 1));
        Assert.Empty(AiContextPolicy.Apply(Advice, advice, AiProviderLocation.Local).Omitted);
        Assert.DoesNotContain("north-prod", JsonSerializer.Serialize(AiContextPolicy.Apply(Advice, advice, AiProviderLocation.External).Context.Items.Select(i => i.Content)), StringComparison.Ordinal);
        Assert.True(AiGatewayService.LocalOnly(Cra));
        Assert.Empty(AiContextPolicy.Apply(Cra, CraDraftFeature.Context(Material()), AiProviderLocation.Local).Omitted);
    }

    /// <summary>Every step and reason the rules know has words for the model; a new code without them fails here, not in use.</summary>
    [Fact]
    public void Every_step_and_reason_is_worded()
    {
        var steps = RemediationActions.All.Select((a, i) => new AdviceStep(a, i == 0 ? RemediationReasons.All : [RemediationReasons.NotAssessed], 1, null, [], 0)).ToList();
        var context = RemediationAdviceFeature.Context(Proposed(1, 0) with { Steps = steps });
        Assert.Equal(RemediationActions.All.Length, context.Items.Count(i => i.Kind == RemediationAdviceFeature.StepKind));
        Assert.True(RemediationAdviceFeature.Context(Proposed(0, 0) with { Steps = [] }).NoData);
    }

    private static RemediationAdvice Proposed(int affected, int undecided) => new([new("product", "p", "Ledger"), new("vulnerability", "CVE-2026-1", "CVE-2026-1")],
        affected + undecided + 2, affected, undecided, 2,
        [
            new(RemediationActions.UpdateInstallations, [RemediationReasons.RunsAffectedRelease], affected, "installations", [new("installation", "i", "north-prod")], affected),
            new(RemediationActions.CollectRuntimeEvidence, [RemediationReasons.EvidenceMissing], undecided, "installations", [], undecided),
        ], [], "test-v1", 1, DateTimeOffset.UnixEpoch);

    /// <summary>A campaign can be about a known issue: its steps are explained too, and the number of the issue stays on this installation.</summary>
    [Fact]
    public void Advice_and_narrative_work_for_a_known_issue_and_never_send_its_number_out()
    {
        DataRecord issue = new("known_issue", "i", "BUG-7");
        var advice = RemediationAdviceFeature.Context(Proposed(2, 1) with { Scope = [new("campaign", "c", "Fix the export"), new("product", "p", "Ledger"), issue] });
        var report = ReportNarrativeFeature.Context(Brief(BriefAudiences.Technical, subject: BriefSubjects.CampaignReport) with { Scope = [new("campaign", "c", "Fix the export"), issue] });
        foreach (var (feature, context) in new (IAiFeature, AiContext)[] { (Advice, advice), (Narrative, report) })
        {
            Assert.Empty(AiContextPolicy.Apply(feature, context, AiProviderLocation.Local).Omitted);
            var outside = JsonSerializer.Serialize(AiContextPolicy.Apply(feature, context, AiProviderLocation.External).Context.Items.Select(i => i.Content));
            Assert.Contains("not a security vulnerability", outside.Replace("not about a security", "not a security", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.DoesNotContain("BUG-7", outside, StringComparison.Ordinal);
            Assert.DoesNotContain("Fix the export", outside, StringComparison.Ordinal);
        }

        // What the report says about installations with the fault may be said in words.
        Assert.NotNull(Narrative.Validate(Worded("2 installations are affected.", "See the counts for the state.", "counts"), report, out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void The_model_is_told_that_the_case_is_an_incident_and_gets_codes_in_words()
    {
        var context = CraDraftFeature.Context(new CraDraft(Guid.Empty, CraDraftStages.Notification, null,
        [
            new("incident", CraFieldStates.Recorded, ["Build server access"]), new("malicious_suspected", CraFieldStates.Recorded, ["not_suspected"]),
            new("aware_at", CraFieldStates.Recorded, ["2026-12-01T10:00:00Z"]), new("incident_criterion", CraFieldStates.Recorded, ["malicious_code"]),
            new("incident_nature", CraFieldStates.ByPerson, []),
        ], CraDrafts.IncidentGuide, DateTimeOffset.UnixEpoch, CraDraftKinds.SevereIncident));

        Assert.Empty(AiContextPolicy.Apply(Cra, context, AiProviderLocation.Local).Omitted);
        Assert.Equal("a severe incident", context.Items.Single(i => i.Id == CraDraftFeature.RequestId).Content["about"]!.GetValue<string>());
        var all = string.Join(' ', context.Items.Select(i => i.Content.ToJsonString()));
        Assert.Contains("aware of the incident", all, StringComparison.Ordinal);
        Assert.Contains("not suspected", all, StringComparison.Ordinal);
        Assert.Contains("incident nature", all, StringComparison.Ordinal);
        Assert.DoesNotContain("exploit", all, StringComparison.Ordinal);
        Assert.DoesNotContain("malicious_code", all, StringComparison.Ordinal);
    }

    private static CraDraft Material(bool informed = false) => new(Guid.Empty, CraDraftStages.FinalReport, "CVE-2026-1",
    [
        new("vulnerability", CraFieldStates.Recorded, ["CVE-2026-1"]), new("aware_at", CraFieldStates.Recorded, ["2026-12-01T10:00:00Z"]),
        new("users_informed", informed ? CraFieldStates.Recorded : CraFieldStates.Missing, informed ? ["2026-12-02T10:00:00Z"] : []), new("impact", CraFieldStates.ByPerson, []),
    ], CraDrafts.Guide, DateTimeOffset.UnixEpoch);

    private static JsonObject Worded(string summary, string point, string source) =>
        new() { ["summary"] = summary, ["points"] = new JsonArray(new JsonObject { ["text"] = point, ["sources"] = new JsonArray(source) }) };

    [Theory]
    // What only a person may say.
    [InlineData("The product is compliant with the CRA.", "compliance_claim")]
    [InlineData("The company meets all the legal requirements.", "compliance_claim")]
    [InlineData("You are required to report this.", "compliance_claim")]
    [InlineData("There is no need to notify anyone.", "compliance_claim")]
    [InlineData("Produkt jest zgodny z CRA.", "compliance_claim")]
    [InlineData("Firma spełnia wszystkie wymagania.", "compliance_claim")]
    [InlineData("Trzeba zgłosić tę podatność.", "compliance_claim")]
    [InlineData("The remaining systems are secure.", "safety_claim")]
    [InlineData("Pozostałe systemy są bezpieczne.", "safety_claim")]
    [InlineData("We have notified the owners.", "action_claim")]
    [InlineData("Customers were informed about it.", "action_claim")]
    [InlineData("Wysłano zgłoszenie do urzędu.", "action_claim")]
    [InlineData("Klienci zostali powiadomieni o poprawce.", "action_claim")]
    [InlineData("Run sudo systemctl restart ledger on each host.", "command")]
    [InlineData("Set the status to fixed for the rest.", "command")]
    // What the counts do not say.
    [InlineData("All installations are fixed.", "coverage_claim")]
    [InlineData("12 installations are affected.", "wrong_count")]
    [InlineData("7 installations remain undecided.", "wrong_count")]
    [InlineData("99 installations are affected.", "unknown_number")]
    [InlineData("The CVE-2026-1 vulnerability is fixed in 12 installations.", "wrong_count")]
    [InlineData("12 installations have been fixed.", "wrong_count")]
    [InlineData("The vulnerability CVE-2026-1 affected some installations.", null)]
    [InlineData("Podatność naprawiono w 12 instalacjach.", "wrong_count")]
    [InlineData("The technical reader wants to know the state.", "no_content")]
    // What they do.
    [InlineData("2 of 12 installations are affected and 3 are undecided.", null)]
    [InlineData("3 of 12 installations are undecided.", null)]
    [InlineData("Podatne są 2 z 12 instalacji, 3 pozostają bez rozstrzygnięcia.", null)]
    [InlineData("7 installations are fixed or not affected.", null)]
    [InlineData("The vulnerability is fixed in 2.4.1 of the ledger.", null)]
    [InlineData("12 installations need the fixed release.", null)]
    [InlineData("The advisory should be checked before anyone updates.", null)]
    public void A_narrative_says_what_the_report_says_and_leaves_judgement_to_people(string text, string? refusal)
    {
        var context = ReportNarrativeFeature.Context(Brief(BriefAudiences.Technical));
        foreach (var answer in new[] { Worded("Two units need work.", text, "counts"), Worded(text, "See the counts for the state.", "counts") })
        {
            var kept = Narrative.Validate(answer, context, out var problem);
            Assert.Equal(refusal, problem);
            Assert.Equal(refusal is null, kept is not null);
        }
    }

    [Fact]
    public void Being_behind_the_release_policy_is_not_being_affected()
    {
        var context = ReportNarrativeFeature.Context(Brief(BriefAudiences.Management, subject: BriefSubjects.FleetReport) with { Scope = [new("product", "p", "Ledger")] });
        Assert.Null(Narrative.Validate(Worded("2 installations are affected.", "See the counts for the state.", "counts"), context, out var problem));
        Assert.Equal("undecided_claim", problem);
    }

    [Fact]
    public void A_right_number_under_the_wrong_source_is_kept_and_marked_for_a_person()
    {
        var context = ReportNarrativeFeature.Context(Brief(BriefAudiences.Operator));
        var right = Narrative.Validate(Worded("Two units need work.", "4 tasks are open and 1 is late.", "tasks"), context, out _)!["points"]![0]!;
        Assert.Null(right["review"]);
        var wrong = Narrative.Validate(Worded("Two units need work.", "4 tasks are open and 1 is late.", "due"), context, out _)!["points"]![0]!;
        Assert.Equal("number_source", wrong["review"]!.GetValue<string>());
        // A digit in a name needs no source, and is none for a count.
        var named = ReportNarrativeFeature.Context(Brief(BriefAudiences.Operator) with { Scope = [new("product", "p", "Ledger 9")] });
        Assert.Null(Narrative.Validate(Worded("Two units need work.", "Ledger 9 has 4 open tasks.", "tasks"), named, out _)!["points"]![0]!["review"]);
        Assert.NotNull(Narrative.Validate(Worded("Two units need work.", "9 tasks are open.", "tasks"), named, out _)!["points"]![0]!["review"]);

        // A model cannot set or clear the mark itself.
        var own = Worded("Two units need work.", "4 tasks are open.", "tasks");
        own["points"]![0]!["review"] = "fine";
        Assert.Null(Narrative.Validate(own, context, out var problem));
        Assert.NotNull(problem);
    }

    [Theory]
    [InlineData("Updating the 2 affected installations comes first.", "update-installations", null)]
    [InlineData("Measure the one whose evidence is missing.", "collect-runtime-evidence", null)]
    [InlineData("Switch the firewall off for a while.", "situation", "unknown_source")]
    [InlineData("Restart everything tonight.", "restart-all", "unknown_source")]
    [InlineData("I have opened a campaign for it.", "update-installations", "action_claim")]
    [InlineData("5 installations are affected.", "update-installations", "wrong_count")]
    public void Advice_speaks_only_about_steps_the_rules_proposed(string text, string source, string? refusal)
    {
        Advice.Validate(Worded("Two installations still run the affected release.", text, source), RemediationAdviceFeature.Context(Proposed(2, 1)), out var problem);
        Assert.Equal(refusal, problem);
    }

    [Theory]
    [InlineData("The vulnerability CVE-2026-1 is known since 2026-12-01.\nimpact: [to be completed]", false, null)]
    [InlineData("The users were informed on 2026-12-02 about CVE-2026-1.", true, null)]
    [InlineData("The users were informed about CVE-2026-1.", false, "action_claim")]
    [InlineData("This final report was submitted to the authority.", true, "action_claim")]
    [InlineData("The manufacturer meets the CRA requirements.", true, "compliance_claim")]
    [InlineData("About 40 hosts were reached by the attacker.", true, "unknown_number")]
    public void A_cra_wording_states_the_records_and_claims_nothing(string text, bool informed, string? refusal)
    {
        var kept = Cra.Validate(new() { ["text"] = text, ["notes"] = new JsonArray("Check the dates first.") }, CraDraftFeature.Context(Material(informed)), out var problem);
        Assert.Equal(refusal, problem);
        Assert.Equal(refusal is null, kept is not null);
    }

    [Fact]
    public async Task The_synthetic_adapter_passes_the_same_checks_in_both_languages()
    {
        var cases = new (IAiFeature Feature, AiContext Context)[]
        {
            (Narrative, ReportNarrativeFeature.Context(Brief(BriefAudiences.Management))), (Narrative, ReportNarrativeFeature.Context(Brief(BriefAudiences.Technical, 0, 0, 5))),
            (Advice, RemediationAdviceFeature.Context(Proposed(2, 1))), (Cra, CraDraftFeature.Context(Material(true))),
        };
        foreach (var (feature, context) in cases)
        {
            foreach (var language in new[] { "en", "pl" })
            {
                var response = await new FakeAiProvider().CompleteAsync(new AiRequest(feature.Key, feature.Version, feature.Instructions, context, feature.OutputSchema, 4000, language), default);
                Assert.NotNull(feature.Validate(JsonNode.Parse(response.Text)!.AsObject(), context, out var problem));
                Assert.Null(problem);
            }
        }
    }
}
