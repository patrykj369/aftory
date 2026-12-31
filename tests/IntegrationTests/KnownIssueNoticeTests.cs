// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Npgsql;
using static Aftory.IntegrationTests.FleetLab;

namespace Aftory.IntegrationTests;

/// <summary>
/// What customers are told about a known issue (T-KI-06, docs/114 §8) and what they say back (T-KI-05, docs/114 §7): nothing leaves
/// without an approval and an order, a customer reads only about itself, and no statement changes a result.
/// </summary>
public class KnownIssueNoticeTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Dictionary<string, string?> Servers(params (string Name, string? Release)[] servers) => servers.ToDictionary(s => s.Name, s => s.Release);

    private static async Task<string> ContactAsync(FleetLab lab, string customer, string role, string language = "pl")
    {
        var email = $"{role}-{Guid.NewGuid():N}@{customer}.example";
        await Post(lab.Admin, $"customers/{lab.Customer(customer)}/security-contacts",
            new { name = $"{role} of {customer}", email, role, language, verified = true, verificationNote = "Confirmed on the phone." }, HttpStatusCode.Created);
        return email;
    }

    private static JsonNode Of(JsonNode notice, FleetLab lab, string customer) =>
        notice["recipients"]!["customers"]!.AsArray().Single(c => G(c!["customerId"]) == lab.Customer(customer))!;

    [Fact]
    public async Task Customers_are_told_only_after_an_approval_and_an_order_and_only_about_themselves()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("a-prod", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("b-prod", "b", Servers(("web", "4.3")));
        await lab.AddInstallationAsync("c-prod", "c", Servers(("web", null)));
        var a = await ContactAsync(lab, "a", "technical");
        await ContactAsync(lab, "a", "security");
        await ContactAsync(lab, "c", "security");
        var product = lab.Product("app");

        var draft = G((await Post(lab.Operator, "known-issues", new { productId = product, externalId = "KI-9", content = IssueContent() }, HttpStatusCode.Created))["id"]);
        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Post, "customer-notices", new { productId = product, knownIssueId = draft });
        var issue = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected"), ("4.3", "fixed")]);
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "customer-notices", new { productId = product, knownIssueId = issue, vulnerabilityId = "CVE-2026-1" }, field: "knownIssueId");
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, "customer-notices", new { productId = product, knownIssueId = issue });

        var notice = await Post(lab.Operator, "customer-notices", new { productId = product, knownIssueId = issue }, HttpStatusCode.Created);
        var id = G(notice["notice"]!["id"]);
        Assert.Equal(("known_issue", "KI-1"), (S(notice["notice"]!["subject"]!["kind"]), S(notice["notice"]!["subject"]!["identifier"])));
        // Asking again opens the same one.
        Assert.Equal(id, G((await Post(lab.Operator, "customer-notices", new { productId = product, knownIssueId = issue }))["notice"]!["id"]));

        // The customer with the fix is left out; technical contacts only, and a missing one is said, not replaced.
        Assert.Equal((true, "affected", 1), (Of(notice, lab, "a")["included"]!.GetValue<bool>(), S(Of(notice, lab, "a")["reason"]), Of(notice, lab, "a")["contacts"]!.AsArray().Count));
        Assert.False(Of(notice, lab, "b")["included"]!.GetValue<bool>());
        Assert.Equal((true, "to_verify", "no_technical_contact"),
            (Of(notice, lab, "c")["included"]!.GetValue<bool>(), S(Of(notice, lab, "c")["reason"]), S(Of(notice, lab, "c")["contactProblem"])));

        var text = string.Concat(new[] { "en", "pl" }.Select(l => S(notice["content"]![l]!["subject"]) + S(notice["content"]![l]!["body"])));
        Assert.Contains("KI-1", text, StringComparison.Ordinal);
        foreach (var word in new[] { "podatn", "vulnerab", "bezpiecz", "secur", "stop paying" })
        {
            Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
        }

        async Task<JsonNode> ViewAsync(string customer) => (await Get(lab.Viewer, $"customers/{lab.Customer(customer)}/customer-view"))["view"]!;
        var sha = S(notice["current"]!["sha256"]);
        var settings = await Get(lab.Admin, "customer-notice-settings");
        await Put(lab.Admin, "customer-notice-settings", new { senderIds = new[] { lab.AdminId }, revision = N(settings["revision"]) });
        await Refused(HttpStatusCode.Conflict, lab.Admin, HttpMethod.Post, $"customer-notices/{id}/send", new { revision = 1 });
        await Post(lab.Operator, $"customer-notices/{id}/submit", new { revision = 1 });
        await Post(lab.Security, $"customer-notices/{id}/approve", new { revision = 1, sha256 = sha });
        await lab.DrainAsync();
        Assert.Empty(FakeSmtpServer.Instance.To(a));
        Assert.Empty((await ViewAsync("a"))["knownIssues"]!.AsArray());
        // Telling customers starts no campaign, and a notice about a fault is no public security advisory.
        Assert.Empty((await Get(lab.Viewer, "campaigns"))["items"]!.AsArray());
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Post, "public-advisories", new { noticeId = id, language = "en" }, field: "noticeId");

        await Json(await Send(lab.Admin, HttpMethod.Post, $"customer-notices/{id}/send", new { revision = 1 }), HttpStatusCode.Accepted);
        await lab.DrainAsync();
        var mail = FakeSmtpServer.Text(Assert.Single(FakeSmtpServer.Instance.To(a)));
        Assert.Contains("działa wersja z tym błędem", mail, StringComparison.Ordinal);
        Assert.DoesNotContain("c-prod", mail, StringComparison.Ordinal);

        // The customer's page: the words that were sent and its own installations. The others read nothing.
        var told = Assert.Single((await ViewAsync("a"))["knownIssues"]!.AsArray())!;
        Assert.Equal(("KI-1", "a-prod", "release_with_fault"),
            (S(told["number"]), S(Assert.Single(told["installations"]!.AsArray())!["installationExternalId"]), S(told["installations"]![0]!["standing"])));
        Assert.Empty((await ViewAsync("a"))["notices"]!.AsArray());
        Assert.Empty((await ViewAsync("b"))["knownIssues"]!.AsArray());
        Assert.Empty((await ViewAsync("c"))["knownIssues"]!.AsArray());
        await lab.RunsAsync("a-prod", "web", "4.3");
        await lab.DrainAsync();
        Assert.Equal("release_with_fix", S((await ViewAsync("a"))["knownIssues"]![0]!["installations"]![0]!["standing"]));

        // A withdrawn issue leaves the page and is told to nobody.
        await Post(lab.Security, $"known-issues/{issue}/withdraw", new { reason = "It was a wrong setting." });
        Assert.Empty((await ViewAsync("a"))["knownIssues"]!.AsArray());
    }

    [Fact]
    public async Task A_change_of_recipients_takes_the_approval_back_and_a_withdrawn_issue_is_not_sent()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("a-prod", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("b-prod", "b", Servers(("web", "4.2")));
        await ContactAsync(lab, "a", "technical");
        var b = await ContactAsync(lab, "b", "technical");
        var issue = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected"), ("4.3", "fixed")]);
        var settings = await Get(lab.Admin, "customer-notice-settings");
        await Put(lab.Admin, "customer-notice-settings", new { senderIds = new[] { lab.AdminId }, revision = N(settings["revision"]) });
        var id = G((await Post(lab.Operator, "customer-notices", new { productId = lab.Product("app"), knownIssueId = issue }, HttpStatusCode.Created))["notice"]!["id"]);

        async Task ApproveAsync()
        {
            var now = await Get(lab.Security, $"customer-notices/{id}");
            var revision = N(now["notice"]!["revision"]);
            await Post(lab.Security, $"customer-notices/{id}/submit", new { revision });
            await Post(lab.Security, $"customer-notices/{id}/approve", new { revision, sha256 = S(now["current"]!["sha256"]) });
        }

        await ApproveAsync();
        await lab.RunsAsync("b-prod", "web", "4.3");
        await lab.DrainAsync();
        await Refused(HttpStatusCode.Conflict, lab.Admin, HttpMethod.Post, $"customer-notices/{id}/send", new { revision = 1 });
        Assert.Equal("stale", S((await Get(lab.Admin, $"customer-notices/{id}"))["notice"]!["state"]));
        var refreshed = await Put(lab.Security, $"customer-notices/{id}", new { revision = 1, useTemplate = true, note = "Recipients refreshed." });
        Assert.False(Of(refreshed, lab, "b")["included"]!.GetValue<bool>());
        await ApproveAsync();
        await Post(lab.Security, $"known-issues/{issue}/withdraw", new { reason = "It was a wrong setting." });
        await Refused(HttpStatusCode.Conflict, lab.Admin, HttpMethod.Post, $"customer-notices/{id}/send", new { revision = 2 });
        await lab.DrainAsync();
        Assert.Empty(FakeSmtpServer.Instance.To(b));
    }

    [Fact]
    public async Task A_notice_names_the_target_of_the_campaign_beside_the_one_a_single_installation_has()
    {
        var lab = await CreateAsync(factory);
        foreach (var r in new[] { "4.2", "4.3", "4.4" })
        {
            await lab.AddReleaseAsync(r);
        }

        await lab.AddInstallationAsync("a-prod", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("b-prod", "b", Servers(("web", "4.2")));
        var product = lab.Product("app");
        var issue = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected"), ("4.3", "fixed"), ("4.4", "fixed")]);
        var campaign = G((await Post(lab.Security, "campaigns", new { productId = product, knownIssueId = issue, ownerRef = "Support", targetReleaseId = lab.Release("4.4") }, HttpStatusCode.Created))["campaign"]!["id"]);
        await Post(lab.Operator, $"campaigns/{campaign}/scope/target", new { installationIds = new[] { lab.Installation("a-prod") }, targetReleaseId = lab.Release("4.3").ToString() });
        var notice = await Post(lab.Operator, "customer-notices", new { productId = product, knownIssueId = issue }, HttpStatusCode.Created);
        // Customer b goes to 4.4: a text with 4.3 alone would send them to a release nobody planned for them.
        Assert.False(notice["outdated"]!.GetValue<bool>());
        Assert.Contains("4.3 / 4.4", S(notice["content"]!["en"]!["body"]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_a_customer_says_is_kept_beside_the_evidence_and_changes_nothing()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("a-prod", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("b-prod", "b", Servers(("web", "4.3")));
        await lab.AddProductAsync("second");
        await lab.AddInstallationAsync("other", "a", Servers(("web", null)), product: "second");
        var issue = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected"), ("4.3", "fixed")]);
        var campaign = G((await Post(lab.Operator, "campaigns", new { productId = lab.Product("app"), knownIssueId = issue, ownerRef = "Support" }, HttpStatusCode.Created))["campaign"]!["id"]);
        object Said(string installation, string kind) => new { installationId = lab.Installation(installation), kind, source = "HD-1183", note = "Told by phone" };

        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"known-issues/{issue}/statements", Said("other", "still_occurs"), field: "installationId");
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, $"known-issues/{issue}/statements", Said("a-prod", "still_occurs"));
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"known-issues/{issue}/statements",
            new { installationId = lab.Installation("a-prod"), kind = "resolution_confirmed", source = "x", statedAt = DateTimeOffset.UtcNow.AddDays(2) }, field: "statedAt");

        // "It is fine" on a release with the fault: the evidence still says what runs, and the campaign stays open.
        await Post(lab.Operator, $"known-issues/{issue}/statements", Said("a-prod", "resolution_confirmed"), HttpStatusCode.Created);
        Assert.Equal(1, N((await Get(lab.Viewer, $"campaigns/{campaign}"))["totals"]!["affected"]));
        await Refused(HttpStatusCode.UnprocessableEntity, lab.Security, HttpMethod.Post, $"campaigns/{campaign}/close", new { reason = "The customer confirmed it." });
        Assert.Empty((await Get(lab.Viewer, $"known-issues/{issue}/statements"))["toReview"]!.AsArray());

        // "It happened" is news from before, not a word against the fix.
        await Post(lab.Operator, $"known-issues/{issue}/statements", Said("b-prod", "occurrence_reported"), HttpStatusCode.Created);
        Assert.Empty((await Get(lab.Viewer, "overview"))["issueReviews"]!.AsArray());

        // "It is still there" on a release with the fix: a person is asked to look at the decision again, nothing else moves.
        await Post(lab.Operator, $"known-issues/{issue}/statements", Said("b-prod", "still_occurs"), HttpStatusCode.Created);
        var said = await Get(lab.Viewer, $"known-issues/{issue}/statements");
        Assert.Equal((1, 1, 0), (N(said["confirmed"]), N(said["stillOccurs"]), N(said["reported"])));
        Assert.Equal("b-prod", S(Assert.Single(said["toReview"]!.AsArray())!["installationExternalId"]));
        Assert.Equal("KI-1", S(Assert.Single((await Get(lab.Viewer, "overview"))["issueReviews"]!.AsArray())!["issueNumber"]));
        var impact = await Get(lab.Viewer, $"known-issues/{issue}/impact");
        Assert.Equal("release_fixed", S(impact["items"]!.AsArray().Single(r => S(r!["installationExternalId"]) == "b-prod")!["reason"]));

        // The report counts the two apart from each other.
        var report = G((await Post(lab.Operator, $"campaigns/{campaign}/reports", null, HttpStatusCode.Created))["id"]);
        var voices = (await Get(lab.Viewer, $"campaign-reports/{report}/export?format=json"))["voices"]!;
        Assert.Equal((2, 1, 1, 1), (N(voices["installations"]), N(voices["withoutFault"]), N(voices["confirmed"]), N(voices["stillOccurs"])));

        // A new decision about the release answers the request.
        await Put(lab.Security, $"known-issues/{issue}/assessments",
            new { approve = true, items = new[] { new { releaseId = lab.Release("4.3"), revision = 1, outcome = "fixed", reason = "Checked again: another fault." } } });
        Assert.Empty((await Get(lab.Viewer, "overview"))["issueReviews"]!.AsArray());

        await using var db = new NpgsqlConnection(factory.ConnectionString);
        await db.OpenAsync();
        await using var change = new NpgsqlCommand($"UPDATE aftory.known_issue_statements SET kind = 'still_occurs' WHERE issue_id = '{issue}'", db);
        await Assert.ThrowsAsync<PostgresException>(() => change.ExecuteNonQueryAsync());

        var outsider = await lab.LimitedAsync("outsider", Role.Operator, "second");
        await Refused(HttpStatusCode.NotFound, outsider, HttpMethod.Get, $"known-issues/{issue}/statements");
        await Refused(HttpStatusCode.NotFound, outsider, HttpMethod.Post, $"known-issues/{issue}/statements", Said("other", "still_occurs"));
    }

    [Fact]
    public async Task A_text_written_before_the_present_description_is_neither_approved_nor_sent()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        await lab.AddInstallationAsync("a-prod", "a", Servers(("web", "4.2")));
        await ContactAsync(lab, "a", "technical");
        var issue = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected")]);
        var settings = await Get(lab.Admin, "customer-notice-settings");
        await Put(lab.Admin, "customer-notice-settings", new { senderIds = new[] { lab.AdminId }, revision = N(settings["revision"]) });
        var id = G((await Post(lab.Operator, "customer-notices", new { productId = lab.Product("app"), knownIssueId = issue }, HttpStatusCode.Created))["notice"]!["id"]);
        var path = $"customer-notices/{id}";
        async Task<object> ReadAsync()
        {
            var now = await Get(lab.Security, path);
            return new { revision = N(now["notice"]!["revision"]), sha256 = S(now["current"]!["sha256"]) };
        }

        await Post(lab.Security, $"{path}/submit", new { revision = 1 });
        await Post(lab.Security, $"{path}/approve", await ReadAsync());
        await Put(lab.Security, $"known-issues/{issue}", IssueContent("The workaround loses data"), 1);
        await Post(lab.Security, $"known-issues/{issue}/approve", ifMatch: 2);
        await Refused(HttpStatusCode.Conflict, lab.Admin, HttpMethod.Post, $"{path}/send", new { revision = 1 });
        Assert.True((await Get(lab.Security, path))["outdated"]!.GetValue<bool>());

        // The same words saved again say that a person checked them; the approval starts over.
        var text = (await Get(lab.Security, path))["content"]!.DeepClone();
        var saved = await Put(lab.Security, path, new { revision = 1, content = text });
        Assert.Equal((2, "draft"), (N(saved["notice"]!["revision"]), S(saved["notice"]!["state"])));
        Assert.False(saved["outdated"]!.GetValue<bool>());
        await Post(lab.Security, $"{path}/submit", new { revision = 2 });
        await Post(lab.Security, $"{path}/approve", await ReadAsync());
        await Post(lab.Admin, $"{path}/send", new { revision = 2 }, HttpStatusCode.Accepted);
    }
}
