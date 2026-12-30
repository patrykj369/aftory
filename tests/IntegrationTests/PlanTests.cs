// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>Plans computed as a job with explanation, settings, budget and staleness (FR-052/053, T-PL-01–03, PSCP-032).</summary>
public class PlanTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record ActionDto(Guid Id, int Revision);
    private sealed record CampaignRef(Guid Id);
    private sealed record TaskDto(Guid Id, Guid? InstallationId, string Type, string Title, string? OwnerRef, string Status, Guid? PlanId);
    private sealed record CampaignDetail(CampaignRef Campaign, Dictionary<string, int> Totals, TaskDto[] Tasks);
    private sealed record Approval(Plan Plan, TaskDto[] Tasks, int Created, int Reused);
    private sealed record Job(Guid Id, string Type);
    private sealed record Step(int Order, string CandidateId, Guid ActionId, string ActionName, Guid? InstallationId, int Minutes, Guid[] NewGapIds,
        string[] AlternativeCandidateIds);
    private sealed record Uncovered(Guid GapId, string Reason, string[] ExclusionReasons);
    private sealed record Result(Step[] Steps, Uncovered[] Uncovered);
    private sealed record SnapshotGap(Guid Id, string InstallationExternalId, string Resolution);
    private sealed record SnapshotCandidate(string Id, Guid ActionId, int ActionRevision, int Minutes);
    private sealed record Snapshot(SnapshotGap[] Gaps, SnapshotCandidate[] Candidates);
    private sealed record Plan(Guid Id, string Status, int? MinutesBudget, string? Algorithm, string? Mode, string? HeuristicReason, int? ExpectedMinutes,
        int? CoveredGaps, int? TotalGaps, string? InputDigest, bool? Stale, DateTimeOffset? ApprovedAt, Snapshot? Snapshot, Result? Result);
    private sealed record Accepted(Plan Plan, Job Job);
    private sealed record PlanList(Plan[] Items);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Viewer, Guid Product, Guid North, Guid South, Guid InstallationNorth, Guid InstallationSouth);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var release = await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")), Encoding.UTF8,
                "application/json")), HttpStatusCode.Created);
        var north = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "north", name = "Hospital North" }),
            HttpStatusCode.Created);
        var south = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "south", name = "Hospital South" }),
            HttpStatusCode.Created);
        var installations = new List<Guid>();
        foreach (var (externalId, customer) in new[] { ("north-prod", north.Id), ("south-prod", south.Id) })
        {
            var installation = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
                new { externalId, customerId = customer, productId = product.Id, environment = "production" }), HttpStatusCode.Created);
            await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "n1", nodeType = "server" }),
                HttpStatusCode.Created);
            installations.Add(installation.Id);
        }

        // The vulnerability becomes known with an assessment (approved by the admin, who is also allowed to).
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release.Id}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "The vulnerable library is loaded.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new System.Net.Http.Headers.EntityTagHeaderValue("\"0\""));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(put)).StatusCode);
        return new Lab(tenant, client, await factory.SessionAsync(viewer), product.Id, north.Id, south.Id, installations[0], installations[1]);
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private async Task<Plan> ComputeAsync(Lab lab, Guid campaign, object body)
    {
        var accepted = await Expect<Accepted>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/plans"), body), HttpStatusCode.Accepted);
        Assert.Equal(("computing", "plan.compute"), (accepted.Plan.Status, accepted.Job.Type));
        await DrainAsync();
        return await Expect<Plan>(await lab.Viewer.GetAsync(U($"/api/v1/plans/{accepted.Plan.Id}")));
    }

    [Fact]
    public async Task T_PL_01_02_plans_maximise_coverage_then_minimise_minutes_and_explain_every_open_gap()
    {
        var lab = await LabAsync();
        var campaign = (await Expect<CampaignDetail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = lab.Product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created)).Campaign.Id;
        // One bulk read covers the runtime gaps of both installations; a customer report covers both gaps of one installation.
        var monitoring = await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Monitoring export", type = "monitoring_read", ownerRef = "ops", costMode = "once", expectedMinutes = 30 }), HttpStatusCode.Created);
        var report = await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Customer report", type = "customer_report", ownerRef = "account-team", expectedMinutes = 60 }), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/plans"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/plans"),
            new { minutesBudget = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/plans"),
            new { budget = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{Guid.NewGuid()}/plans"), new { })).StatusCode);

        // No budget, contact and offline reports allowed: everything is covered at the lowest cost; the bulk read is redundant.
        var full = await ComputeAsync(lab, campaign, new { allowCustomerContact = true, allowOfflineReports = true });
        Assert.Equal(("ready", "optimal", "plan-solver-v1", 4, 4, 120), (full.Status, full.Mode, full.Algorithm, full.CoveredGaps!.Value, full.TotalGaps!.Value,
            full.ExpectedMinutes!.Value));
        Assert.Equal(2, full.Result!.Steps.Length);
        Assert.All(full.Result.Steps, s => Assert.Equal((report.Id, 2), (s.ActionId, s.NewGapIds.Length)));
        Assert.Contains(monitoring.Id.ToString("N"), full.Result.Steps[0].AlternativeCandidateIds);
        Assert.Empty(full.Result.Uncovered);
        Assert.False(full.Stale);
        Assert.Equal(64, full.InputDigest!.Length);

        // Without customer contact only the bulk read is left; the topology gaps say why they stay open.
        var noContact = await ComputeAsync(lab, campaign, new { });
        Assert.Equal(("optimal", 2, 30), (noContact.Mode, noContact.CoveredGaps!.Value, noContact.ExpectedMinutes!.Value));
        Assert.Equal(monitoring.Id, Assert.Single(noContact.Result!.Steps).ActionId);
        Assert.Equal(2, noContact.Result.Uncovered.Length);
        Assert.All(noContact.Result.Uncovered, u => Assert.Equal(("excluded_by_plan_settings", "customer_contact_not_allowed"),
            (u.Reason, Assert.Single(u.ExclusionReasons))));

        // A 60 minute budget: two gaps either way, the cheaper bulk read wins; the rest is over budget.
        var budget = await ComputeAsync(lab, campaign, new { minutesBudget = 60, allowCustomerContact = true, allowOfflineReports = true });
        Assert.Equal((60, 2, 30), (budget.MinutesBudget!.Value, budget.CoveredGaps!.Value, budget.ExpectedMinutes!.Value));
        Assert.Equal(monitoring.Id, Assert.Single(budget.Result!.Steps).ActionId);
        Assert.All(budget.Result.Uncovered, u => Assert.Equal("over_budget", u.Reason));
        Assert.All(budget.Result.Uncovered, u => Assert.Equal("confirm_topology", budget.Snapshot!.Gaps.Single(g => g.Id == u.GapId).Resolution));
        Assert.Contains(budget.Snapshot!.Candidates, c => c.ActionId == monitoring.Id && c.Minutes == 30 && c.ActionRevision == 1);

        var list = await Expect<PlanList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/plans")));
        Assert.Equal(new[] { budget.Id, noContact.Id, full.Id }, list.Items.Select(p => p.Id));
        Assert.All(list.Items, p => Assert.Null(p.Result));

        // A cost change makes plans that used the action stale; they keep the costs they were computed with.
        await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{monitoring.Id}"), new { revision = 1, expectedMinutes = 90 }));
        var stale = await Expect<Plan>(await lab.Viewer.GetAsync(U($"/api/v1/plans/{budget.Id}")));
        Assert.True(stale.Stale);
        Assert.Equal(30, stale.ExpectedMinutes);
        var again = await ComputeAsync(lab, campaign, new { minutesBudget = 60, allowCustomerContact = true, allowOfflineReports = true });
        Assert.Equal((report.Id, 60, false), (Assert.Single(again.Result!.Steps).ActionId, again.ExpectedMinutes!.Value, again.Stale!.Value));
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Viewer.GetAsync(U($"/api/v1/plans/{Guid.NewGuid()}"))).StatusCode);
    }

    [Fact]
    public async Task T_PL_04_approving_creates_tasks_once_and_a_done_task_without_evidence_changes_nothing()
    {
        var lab = await LabAsync();
        var campaign = (await Expect<CampaignDetail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = lab.Product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created)).Campaign.Id;
        var monitoring = await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Monitoring export", type = "monitoring_read", ownerRef = "ops", costMode = "once", expectedMinutes = 30 }), HttpStatusCode.Created);
        var report = await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Customer report", type = "customer_report", ownerRef = "account-team", expectedMinutes = 60 }), HttpStatusCode.Created);
        var before = await Expect<CampaignDetail>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}")));

        var plan = await ComputeAsync(lab, campaign, new { allowCustomerContact = true, allowOfflineReports = true });
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsync(U($"/api/v1/plans/{plan.Id}/approve"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.PostAsync(U($"/api/v1/plans/{Guid.NewGuid()}/approve"), null)).StatusCode);

        var approved = await Expect<Approval>(await lab.Admin.PostAsync(U($"/api/v1/plans/{plan.Id}/approve"), null));
        Assert.Equal((2, 0), (approved.Created, approved.Reused));
        Assert.NotNull(approved.Plan.ApprovedAt);
        Assert.All(approved.Tasks, t => Assert.Equal(("contact", "account-team", "open", plan.Id), (t.Type, t.OwnerRef, t.Status, t.PlanId!.Value)));
        Assert.Equal(new[] { "Customer report · north-prod", "Customer report · south-prod" }, approved.Tasks.Select(t => t.Title).Order());

        // Approving again, or approving an identical recomputed plan, creates nothing new.
        var again = await Expect<Approval>(await lab.Admin.PostAsync(U($"/api/v1/plans/{plan.Id}/approve"), null));
        Assert.Equal((0, 2), (again.Created, again.Reused));
        var identical = await ComputeAsync(lab, campaign, new { allowCustomerContact = true, allowOfflineReports = true });
        Assert.Equal(plan.InputDigest, identical.InputDigest);
        var reused = await Expect<Approval>(await lab.Admin.PostAsync(U($"/api/v1/plans/{identical.Id}/approve"), null));
        Assert.Equal((0, 2), (reused.Created, reused.Reused));
        Assert.Equal(approved.Tasks.Select(t => t.Id).Order(), reused.Tasks.Select(t => t.Id).Order());

        // A task done without evidence leaves every installation state as it was.
        var task = approved.Tasks[0];
        await Expect<TaskDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaign-tasks/{task.Id}"), new { status = "done", result = "Report requested." }));
        var after = await Expect<CampaignDetail>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}")));
        Assert.Equal(before.Totals, after.Totals);
        Assert.Equal(2, after.Tasks.Count(t => t.PlanId == plan.Id));

        // A stale plan needs a new computation and review; a plan still computing cannot be approved either.
        await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{monitoring.Id}"), new { revision = 1, expectedMinutes = 5 }));
        var stale = await ComputeAsync(lab, campaign, new { allowCustomerContact = true, allowOfflineReports = true });
        await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{report.Id}"), new { revision = 1, expectedMinutes = 50 }));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/plans/{stale.Id}/approve"), null)).StatusCode);
        var queued = await Expect<Accepted>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/plans"), new { }), HttpStatusCode.Accepted);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/plans/{queued.Plan.Id}/approve"), null)).StatusCode);
        await DrainAsync();

        // After the done task, a fresh plan creates a task again only for the step that has no open task.
        var next = await ComputeAsync(lab, campaign, new { allowCustomerContact = true, allowOfflineReports = true });
        var nextApproval = await Expect<Approval>(await lab.Admin.PostAsync(U($"/api/v1/plans/{next.Id}/approve"), null));
        Assert.Equal(nextApproval.Tasks.Length, nextApproval.Created + nextApproval.Reused);
        Assert.DoesNotContain(nextApproval.Tasks, t => t.Id == task.Id);
    }

    private sealed record CompanyGapDto(Guid Id, Guid CampaignId, string Resolution, bool Coverable, string[] ExclusionReasons);
    private sealed record CompanyCheckDto(string Id, Guid ActionId, Guid? InstallationId, Guid? CampaignId, int Minutes, Guid[] GapIds);
    private sealed record CompanyPointDto(int BudgetMinutes, int Minutes, int Covered, string Mode, string[] CheckIds);
    private sealed record CompanyDto(CampaignRef[] Campaigns, CompanyGapDto[] Gaps, CompanyCheckDto[] Checks, CompanyPointDto[] Points, string InputDigest,
        int MoreCampaigns);
    private sealed record CompanyApprovalDto(Guid PlanId, TaskDto[] Tasks, int Created, int Reused);

    [Fact]
    public async Task Company_planner_pays_once_for_a_check_that_answers_two_campaigns_and_approves_only_what_was_seen()
    {
        const string other = "CVE-2021-44228";
        var lab = await LabAsync();
        var release = (await lab.Admin.GetFromJsonAsync<System.Text.Json.Nodes.JsonNode>(U($"/api/v1/products/{lab.Product}/releases")))!["items"]![0]!["id"]!.GetValue<Guid>();
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release}/assessments/{other}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "The logger is loaded.", evidenceRefs = new[] { "SEC-2" } }),
        };
        put.Headers.IfMatch.Add(new System.Net.Http.Headers.EntityTagHeaderValue("\"0\""));
        Assert.Equal(HttpStatusCode.OK, (await lab.Admin.SendAsync(put)).StatusCode);

        var empty = await Expect<CompanyDto>(await lab.Viewer.GetAsync(U("/api/v1/planner")));
        Assert.Empty(empty.Campaigns);
        Assert.Empty(Assert.Single(empty.Points).CheckIds);

        var ids = new List<Guid>();
        foreach (var (vulnerability, due) in new[] { (Ghsa, 30), (other, 5) })
        {
            ids.Add((await Expect<CampaignDetail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
                new { productId = lab.Product, vulnerabilityId = vulnerability, ownerRef = "security-lead", dueAt = DateTimeOffset.UtcNow.AddDays(due) }),
                HttpStatusCode.Created)).Campaign.Id);
        }

        var monitoring = await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Monitoring export", type = "monitoring_read", ownerRef = "ops", costMode = "once", expectedMinutes = 30 }), HttpStatusCode.Created);
        await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Customer report", type = "customer_report", ownerRef = "account-team", expectedMinutes = 60 }), HttpStatusCode.Created);

        // The campaign due first stands first; the bulk read answers both campaigns for 30 minutes, not 60.
        var view = await Expect<CompanyDto>(await lab.Viewer.GetAsync(U("/api/v1/planner")));
        Assert.Equal([ids[1], ids[0]], view.Campaigns.Select(c => c.Id));
        Assert.Equal((8, 0), (view.Gaps.Length, view.MoreCampaigns));
        var read = Assert.Single(view.Checks);
        Assert.Equal((monitoring.Id, 30, 4), (read.ActionId, read.Minutes, read.GapIds.Length));
        Assert.Equal(2, view.Gaps.Where(g => read.GapIds.Contains(g.Id)).Select(g => g.CampaignId).Distinct().Count());
        Assert.All(view.Gaps.Where(g => !g.Coverable), g => Assert.Contains("customer_contact_not_allowed", g.ExclusionReasons));
        Assert.Equal((30, 4, "optimal"), (view.Points[^1].Minutes, view.Points[^1].Covered, view.Points[^1].Mode));

        var all = await Expect<CompanyDto>(await lab.Viewer.GetAsync(U("/api/v1/planner?allowCustomerContact=true&allowOfflineReports=true")));
        Assert.Equal((8, 120), (all.Points[^1].Covered, all.Points[^1].Minutes));
        Assert.NotEqual(view.InputDigest, all.InputDigest);

        Task<HttpResponseMessage> Approve(HttpClient who, int minutes, string digest) => who.PostAsJsonAsync(U("/api/v1/planner/approve"),
            new { minutesBudget = minutes, allowCustomerContact = false, allowOfflineReports = false, inputDigest = digest });
        Assert.Equal(HttpStatusCode.Forbidden, (await Approve(lab.Viewer, 30, view.InputDigest)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Approve(lab.Admin, -1, view.InputDigest)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(lab.Admin, 10, view.InputDigest)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(lab.Admin, 30, all.InputDigest)).StatusCode);

        // The menu counts running campaigns for everybody, and reports of vulnerabilities only for those who handle them.
        var waiting = (await lab.Viewer.GetFromJsonAsync<System.Text.Json.Nodes.JsonNode>(U("/api/v1/waiting")))!;
        Assert.Equal((2, 0), (waiting["campaigns"]!["count"]!.GetValue<int>(), waiting["campaigns"]!["urgent"]!.GetValue<int>()));
        Assert.Null(waiting["reports"]);
        Assert.Equal(0, (await lab.Admin.GetFromJsonAsync<System.Text.Json.Nodes.JsonNode>(U("/api/v1/waiting")))!["reports"]!["count"]!.GetValue<int>());

        // One piece of work is one task, in the campaign due first; approving again creates nothing.
        var approved = await Expect<CompanyApprovalDto>(await Approve(lab.Admin, 30, view.InputDigest));
        Assert.Equal((1, 0), (approved.Created, approved.Reused));
        Assert.Equal(("Monitoring export", "ops"), (approved.Tasks[0].Title, approved.Tasks[0].OwnerRef));
        Assert.Single((await Expect<CampaignDetail>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{ids[1]}")))).Tasks);
        Assert.Empty((await Expect<CampaignDetail>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{ids[0]}")))).Tasks);
        var again = await Expect<CompanyApprovalDto>(await Approve(lab.Admin, 30, view.InputDigest));
        Assert.Equal((0, 1), (again.Created, again.Reused));

        // One campaign alone (PSCP-172): its own gaps and digest, and the task lands in it, whatever is due first elsewhere.
        var one = await Expect<CompanyDto>(await lab.Viewer.GetAsync(U($"/api/v1/planner?campaignId={ids[0]}")));
        Assert.Equal((ids[0], 4, 2), (Assert.Single(one.Campaigns).Id, one.Gaps.Length, Assert.Single(one.Checks).GapIds.Length));
        Assert.All(one.Gaps, g => Assert.Equal(ids[0], g.CampaignId));
        Assert.Empty((await Expect<CompanyDto>(await lab.Viewer.GetAsync(U($"/api/v1/planner?campaignId={Guid.NewGuid()}")))).Campaigns);
        Task<HttpResponseMessage> ApproveOne(HttpClient who, Guid? campaign, string digest) => who.PostAsJsonAsync(U("/api/v1/planner/approve"),
            new { campaignId = campaign, minutesBudget = 30, inputDigest = digest });
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveOne(lab.Admin, ids[0], view.InputDigest)).StatusCode);

        // Somebody limited to the product approves its campaign, but not the plan of the whole organisation.
        var limitedId = await factory.UserAsync("limited");
        await factory.AddMemberAsync(lab.Tenant, limitedId, Role.Operator);
        var limited = await factory.SessionAsync(limitedId, lab.Tenant);
        async Task Limit(Guid product) => Assert.Equal(HttpStatusCode.OK,
            (await lab.Admin.PutAsJsonAsync(U($"/api/v1/tenant/members/{limitedId}/products"), new { productIds = new[] { product } })).StatusCode);
        var elsewhere = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "quiet", name = "Quiet" }), HttpStatusCode.Created);
        await Limit(elsewhere.Id);
        Assert.Empty((await Expect<CompanyDto>(await limited.GetAsync(U($"/api/v1/planner?campaignId={ids[0]}")))).Campaigns);
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveOne(limited, ids[0], one.InputDigest)).StatusCode);
        await Limit(lab.Product);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveOne(limited, null, view.InputDigest)).StatusCode);
        var alone = await Expect<CompanyApprovalDto>(await ApproveOne(limited, ids[0], one.InputDigest));
        Assert.Equal((1, 0), (alone.Created, alone.Reused));
        Assert.Single((await Expect<CampaignDetail>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{ids[0]}")))).Tasks);

        // A changed price means a different plan than the one on the screen.
        await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{monitoring.Id}"), new { revision = 1, expectedMinutes = 45 }));
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(lab.Admin, 30, view.InputDigest)).StatusCode);
    }
}
