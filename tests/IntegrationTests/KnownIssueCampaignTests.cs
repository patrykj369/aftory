// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Aftory.IntegrationTests.FleetLab;

namespace Aftory.IntegrationTests;

/// <summary>
/// Campaigns about a known issue (PSCP-178, PSCP-179, docs/114 §6): one subject per campaign (T-KI-01), closing only with evidence
/// of a release without the fault and coming back without anybody's help (T-KI-05).
/// </summary>
public class KnownIssueCampaignTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Dictionary<string, string?> Servers(params (string Name, string? Release)[] servers) => servers.ToDictionary(s => s.Name, s => s.Release);

    /// <summary>Two customers: one runs the release with the fault, the other already has the fix.</summary>
    private async Task<(FleetLab Lab, Guid Issue)> LabAsync()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("faulty", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("good", "b", Servers(("web", "4.3")));
        return (lab, await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected"), ("4.3", "fixed")]));
    }

    private static async Task<Guid> StartAsync(FleetLab lab, Guid issue, string? target = null) => G((await Post(lab.Operator, "campaigns",
        new { productId = lab.Product("app"), knownIssueId = issue, ownerRef = "Support", targetReleaseId = target is null ? (Guid?)null : lab.Release(target) },
        HttpStatusCode.Created))["campaign"]!["id"]);

    [Fact]
    public async Task A_campaign_has_one_subject_from_its_own_product_and_organisation()
    {
        var (lab, issue) = await LabAsync();
        var product = lab.Product("app");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "campaigns", new { productId = product, ownerRef = "Support" }, field: "vulnerabilityId");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "campaigns",
            new { productId = product, ownerRef = "Support", vulnerabilityId = "CVE-2026-0001", knownIssueId = issue }, field: "knownIssueId");
        var (other, foreign) = await LabAsync();
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "campaigns", new { productId = product, ownerRef = "Support", knownIssueId = foreign }, field: "knownIssueId");
        await other.AddProductAsync("second");
        await Refused(HttpStatusCode.BadRequest, other.Operator, HttpMethod.Post, "campaigns",
            new { productId = other.Product("second"), ownerRef = "Support", knownIssueId = foreign }, field: "knownIssueId");
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, "campaigns", new { productId = product, ownerRef = "Support", knownIssueId = issue });

        // A draft or a withdrawn issue starts no work.
        var draft = G((await Post(lab.Operator, "known-issues", new { productId = product, externalId = "KI-2", content = IssueContent() }, HttpStatusCode.Created))["id"]);
        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Post, "campaigns", new { productId = product, ownerRef = "Support", knownIssueId = draft });

        // The database holds the rule as well, whatever the application does.
        await using var db = new NpgsqlConnection(factory.ConnectionString);
        await db.OpenAsync();
        foreach (var subjects in new[] { "NULL, NULL", $"(SELECT id FROM aftory.vulnerabilities LIMIT 1), '{issue}'" })
        {
            await using var insert = new NpgsqlCommand($"""
                INSERT INTO aftory.vulnerabilities (id, tenant_id, identifier, namespace, first_seen_at) VALUES (gen_random_uuid(), '{lab.Tenant}', 'CVE-2026-' || floor(random() * 1e9), 'cve', now());
                INSERT INTO aftory.campaigns (id, tenant_id, product_id, title, owner_ref, status, scope_revision, created_at, updated_at, vulnerability_id, known_issue_id)
                VALUES (gen_random_uuid(), '{lab.Tenant}', '{product}', 'x', 'y', 'open', 1, now(), now(), {subjects})
                """, db);
            Assert.Equal("ck_campaigns_subject", (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync())).ConstraintName);
        }
    }

    [Fact]
    public async Task One_campaign_runs_per_issue_and_the_issue_cannot_be_withdrawn_under_it()
    {
        var (lab, issue) = await LabAsync();
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "campaigns",
            new { productId = lab.Product("app"), ownerRef = "Support", knownIssueId = issue, targetReleaseId = lab.Release("4.2") }, field: "targetReleaseId");
        var campaign = await StartAsync(lab, issue, "4.3");
        var detail = await Get(lab.Viewer, $"campaigns/{campaign}");
        var subject = detail["campaign"]!["subject"]!;
        Assert.Equal(("known_issue", issue, "KI-1", "Invoice import drops lines"), (S(subject["kind"]), G(subject["id"]), S(subject["identifier"]), S(subject["title"])));
        Assert.Null(detail["campaign"]!["vulnerabilityId"]);
        Assert.Equal("KI-1: Invoice import drops lines", S(detail["campaign"]!["title"]));
        Assert.Equal((1, 1), (N(detail["totals"]!["affected"]), N(detail["totals"]!["fixed"])));
        Assert.Equal(["4.3"], detail["targetCandidates"]!.AsArray().Select(r => S(r!["externalId"])));

        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Post, "campaigns", new { productId = lab.Product("app"), ownerRef = "Support", knownIssueId = issue });
        await Refused(HttpStatusCode.Conflict, lab.Security, HttpMethod.Post, $"known-issues/{issue}/withdraw", new { reason = "Entered twice" });

        // Lists, search, the start page and the assistant's view name the subject, and none of them calls it a vulnerability.
        var row = (await Get(lab.Viewer, "campaigns"))["items"]!.AsArray().Single(c => G(c!["campaign"]!["id"]) == campaign)!;
        Assert.Equal("KI-1", S(row["campaign"]!["subject"]!["identifier"]));
        Assert.Null(row["exploitation"]);
        var start = (await Get(lab.Viewer, "overview"))["campaigns"]!.AsArray().Single(c => G(c!["id"]) == campaign)!;
        Assert.Equal("known_issue", S(start["subject"]!["kind"]));
        Assert.Null(start["vulnerabilityId"]);
        Assert.Empty((await Get(lab.Viewer, "vulnerabilities"))["items"]!.AsArray());
        var advice = await Get(lab.Viewer, $"campaigns/{campaign}/remediation-advice");
        Assert.DoesNotContain(advice["steps"]!.AsArray(), s => S(s!["action"]) is "check_advisory" or "check_reporting");
        Assert.Equal("known_issue", S(advice["scope"]!.AsArray()[2]!["kind"]));
        var pack = await Post(lab.Security, $"customers/{lab.Customer("a")}/evidence-packs", null, HttpStatusCode.Created);
        var stored = await Get(lab.Viewer, $"evidence-packs/{G(pack["id"])}/export?format=json");
        Assert.Empty(stored["campaigns"]!.AsArray());
    }

    [Fact]
    public async Task It_closes_on_evidence_alone_and_comes_back_when_the_fault_does()
    {
        var (lab, issue) = await LabAsync();
        var campaign = await StartAsync(lab, issue, "4.3");

        // A finished task proves nothing.
        var task = await Post(lab.Operator, $"campaigns/{campaign}/tasks", new { type = "update", title = "Update to 4.3", installationId = lab.Installation("faulty") }, HttpStatusCode.Created);
        await Json(await Send(lab.Operator, HttpMethod.Patch, $"campaign-tasks/{G(task["id"])}", new { status = "done", result = "The customer says it is done" }));
        await Refused(HttpStatusCode.UnprocessableEntity, lab.Security, HttpMethod.Post, $"campaigns/{campaign}/close", new { reason = "The task is done." });

        await lab.RunsAsync("faulty", "web", "4.3");
        await lab.DrainAsync();
        var closed = await Post(lab.Security, $"campaigns/{campaign}/close", new { reason = "Both customers run 4.3." });
        Assert.Equal("verified_closed", S(closed["campaign"]!["status"]));

        var report = await Post(lab.Operator, $"campaigns/{campaign}/reports", null, HttpStatusCode.Created);
        var json = await Get(lab.Viewer, $"campaign-reports/{G(report["id"])}/export?format=json");
        Assert.Equal("KI-1", S(json["campaign"]!["knownIssue"]!["externalId"]));
        Assert.Null(json["campaign"]!["vulnerabilityId"]);
        var html = await (await lab.Viewer.GetAsync(U($"campaign-reports/{G(report["id"])}/export?format=html&lang=pl"))).Content.ReadAsStringAsync();
        Assert.Contains("Działa wydanie z poprawką", html, StringComparison.Ordinal);
        Assert.DoesNotContain("podatn", html, StringComparison.OrdinalIgnoreCase);

        // The customer goes back to the release with the fault: the campaign opens again without anybody's help.
        await lab.RunsAsync("faulty", "web", "4.2");
        await lab.DrainAsync();
        Assert.Equal("reopened", S((await Get(lab.Viewer, $"campaigns/{campaign}"))["campaign"]!["status"]));
    }

    [Fact]
    public async Task A_changed_decision_reopens_and_a_withdrawn_issue_does_not()
    {
        var (lab, issue) = await LabAsync();
        var campaign = await StartAsync(lab, issue, "4.3");
        await lab.RunsAsync("faulty", "web", "4.3");
        await lab.DrainAsync();
        await Post(lab.Security, $"campaigns/{campaign}/close", new { reason = "Both customers run 4.3." });

        // Withdrawing says nothing about the customers, so nothing comes back; and nobody reopens work on what is not a fault.
        await Post(lab.Security, $"known-issues/{issue}/withdraw", new { reason = "It was a wrong setting." });
        await lab.DrainAsync();
        await factory.Services.GetRequiredService<CampaignReviewSweep>().SweepAsync(CancellationToken.None);
        Assert.Equal("verified_closed", S((await Get(lab.Viewer, $"campaigns/{campaign}"))["campaign"]!["status"]));
        await Refused(HttpStatusCode.Conflict, lab.Security, HttpMethod.Post, $"campaigns/{campaign}/reopen", new { reason = "Try again" });

        // The issue is back and the release turns out to have the fault after all.
        await Post(lab.Security, $"known-issues/{issue}/approve", null, ifMatch: 1);
        await lab.DrainAsync();
        Assert.Equal("verified_closed", S((await Get(lab.Viewer, $"campaigns/{campaign}"))["campaign"]!["status"]));
        await Put(lab.Security, $"known-issues/{issue}/assessments",
            new { approve = true, items = new[] { new { releaseId = lab.Release("4.3"), revision = 1, outcome = "affected", reason = "The fix was incomplete." } } });
        await lab.DrainAsync();
        Assert.Equal("reopened", S((await Get(lab.Viewer, $"campaigns/{campaign}"))["campaign"]!["status"]));
    }

    [Fact]
    public async Task One_measurement_answers_for_both_kinds_of_campaign_and_limits_hold()
    {
        var (lab, issue) = await LabAsync();
        await lab.AddProductAsync("second");
        await lab.AddInstallationAsync("silent", "a", Servers(("web", null)));
        var campaign = await StartAsync(lab, issue);
        await Json(await Send(lab.Security, HttpMethod.Put, $"releases/{lab.Release("4.2")}/assessments/CVE-2026-7001",
            new { outcome = "affected", reason = "The parser is reachable." }, 0));
        await Post(lab.Operator, "campaigns", new { productId = lab.Product("app"), vulnerabilityId = "CVE-2026-7001", title = "Zlib in the parser", ownerRef = "Security" }, HttpStatusCode.Created);
        // Both concern the same installations; the vulnerability stands first under "to do" whatever the titles are.
        Assert.Equal(["vulnerability", "known_issue"], (await Get(lab.Viewer, "overview"))["campaigns"]!.AsArray().Select(c => S(c!["subject"]!["kind"])));
        var plan = await Get(lab.Operator, "planner");
        Assert.Equal(["known_issue", "vulnerability"], plan["campaigns"]!.AsArray().Select(c => S(c!["subject"]!["kind"])).Order(StringComparer.Ordinal));

        var outsider = await lab.LimitedAsync("outsider", Role.Operator, "second");
        await Refused(HttpStatusCode.NotFound, outsider, HttpMethod.Get, $"campaigns/{campaign}");
        await Refused(HttpStatusCode.BadRequest, outsider, HttpMethod.Post, "campaigns", new { productId = lab.Product("second"), knownIssueId = issue, ownerRef = "x" }, field: "knownIssueId");
    }

    [Fact]
    public async Task A_fact_that_grows_old_brings_the_installation_back_without_any_event()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("good", "a", Servers(("web", "4.3")));
        await lab.AddInstallationAsync("spared", "b", Servers(("web", "4.2")));
        var (_, source) = await lab.EnvironmentSourceAsync("CMDB", "spared");
        await lab.SeenAsync(source, "spared", "engine", "16.0", at: DateTimeOffset.UtcNow.AddDays(-5));
        var conditions = new object[] { new { componentKey = "engine", below = "15.4" } };
        var first = await lab.AddIssueAsync("KI-1", content: IssueContent(conditions: conditions), decisions: [("4.2", "affected"), ("4.3", "fixed")]);
        var second = await lab.AddIssueAsync("KI-2", content: IssueContent(conditions: conditions), decisions: [("4.2", "affected"), ("4.3", "fixed")]);
        var (open, closed) = (await StartAsync(lab, first), await StartAsync(lab, second));
        async Task<int> LeftOutAsync(Guid campaign) => (await Get(lab.Viewer, $"campaigns/{campaign}"))["excluded"]!.AsArray().Count;
        Assert.Equal((1, 1), (await LeftOutAsync(open), await LeftOutAsync(closed)));
        await Post(lab.Security, $"campaigns/{closed}/close", new { reason = "Only one customer runs a release with the fault, and it cannot occur there." });

        // Shorter validity stands in for four weeks of waiting; the message about it is not delivered, as time sends none.
        await using (var db = new NpgsqlConnection(factory.ConnectionString))
        {
            await db.OpenAsync();
            await using var age = new NpgsqlCommand($"UPDATE aftory.environment_settings SET source_days = 1 WHERE tenant_id = '{lab.Tenant}'", db);
            Assert.Equal(1, await age.ExecuteNonQueryAsync());
        }

        // Closing looks at today's facts first: it is refused, and the installation is back at once.
        await Refused(HttpStatusCode.UnprocessableEntity, lab.Security, HttpMethod.Post, $"campaigns/{open}/close", new { reason = "Nothing left." });
        Assert.Equal(0, await LeftOutAsync(open));
        await factory.Services.GetRequiredService<CampaignReviewSweep>().SweepAsync(CancellationToken.None);
        Assert.Equal((0, "reopened"), (await LeftOutAsync(closed), S((await Get(lab.Viewer, $"campaigns/{closed}"))["campaign"]!["status"])));
        var history = (await Get(lab.Viewer, $"campaigns/{closed}"))["scopeHistory"]?.ToJsonString();
        Assert.True(history is null || history.Contains("condition_no_longer_excludes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Subscribers_hear_about_an_approval_and_a_return_and_read_no_customer_in_it()
    {
        var (lab, issue) = await LabAsync();
        var path = FakeWebhookReceiver.NewPath();
        await Post(lab.Admin, "webhooks", new { name = "Support desk", url = $"https://{FakeWebhookReceiver.Host}{path}", topics = new[] { "known_issues" } }, HttpStatusCode.Created);
        var campaign = await StartAsync(lab, issue, "4.3");
        await lab.RunsAsync("faulty", "web", "4.3");
        await lab.DrainAsync();
        await Post(lab.Security, $"campaigns/{campaign}/close", new { reason = "Both customers run 4.3." });
        await Put(lab.Security, $"known-issues/{issue}", IssueContent("Invoice import drops the last line"), 1);
        await Post(lab.Security, $"known-issues/{issue}/approve", ifMatch: 2);
        await lab.RunsAsync("faulty", "web", "4.2", DateTimeOffset.UtcNow);
        await lab.DrainAsync();
        for (var i = 0; i < 40 && FakeWebhookReceiver.Instance.For(path).Count < 2; i++)
        {
            await lab.DrainAsync();
            await Task.Delay(250);
        }

        var sent = FakeWebhookReceiver.Instance.For(path).Select(r => r.Body).ToList();
        Assert.Equal(1, sent.Count(b => b.Contains("known_issue.approved", StringComparison.Ordinal)));
        Assert.Equal(1, sent.Count(b => b.Contains("known_issue.returned", StringComparison.Ordinal)));
        Assert.All(sent, b =>
        {
            Assert.Contains(issue.ToString(), b, StringComparison.Ordinal);
            Assert.DoesNotContain("Invoice import", b, StringComparison.Ordinal);
            Assert.DoesNotContain("Customer ", b, StringComparison.Ordinal);
            Assert.DoesNotContain(lab.Customer("a").ToString(), b, StringComparison.Ordinal);
        });
    }
}
