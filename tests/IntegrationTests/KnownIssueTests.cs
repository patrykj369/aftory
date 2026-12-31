// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Npgsql;
using static Aftory.IntegrationTests.FleetLab;

namespace Aftory.IntegrationTests;

/// <summary>
/// Known issues on a real database (docs/114): the register with its revisions and approvals (T-KI-02, T-KI-07), whom an issue
/// concerns (T-KI-03) and who may see and change what (T-KI-08).
/// </summary>
public class KnownIssueTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Dictionary<string, string?> Servers(params (string Name, string? Release)[] servers) => servers.ToDictionary(s => s.Name, s => s.Release);

    private static Dictionary<string, int> Counts(JsonNode? of) => of!.AsObject().ToDictionary(p => p.Key, p => N(p.Value));

    private static async Task<(string Group, string Reason)> StandsAsync(HttpClient client, Guid issue, string installation)
    {
        var row = (await Get(client, $"known-issues/{issue}/impact?limit=200"))["items"]!.AsArray().Single(r => S(r!["installationExternalId"]) == installation)!;
        return (S(row["group"]), S(row["reason"]));
    }

    [Fact]
    public async Task An_issue_counts_only_after_approval_and_an_edit_waits_for_one()
    {
        var lab = await CreateAsync(factory);
        var id = G((await Post(lab.Operator, "known-issues", new { productId = lab.Product("app"), externalId = "KI-1", content = IssueContent() }, HttpStatusCode.Created))["id"]);

        // A draft has no impact, and an Operator approves nothing.
        await Refused(HttpStatusCode.Conflict, lab.Viewer, HttpMethod.Get, $"known-issues/{id}/impact");
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Post, $"known-issues/{id}/approve", null, 1);
        await Refused((HttpStatusCode)428, lab.Security, HttpMethod.Post, $"known-issues/{id}/approve");
        var approved = await Post(lab.Security, $"known-issues/{id}/approve", null, ifMatch: 1);
        Assert.Equal(("approved", 1, false), (S(approved["status"]), N(approved["approvedRevision"]), approved["changesWaiting"]!.GetValue<bool>()));

        // An edit is a new revision; what was approved keeps counting.
        await Put(lab.Operator, $"known-issues/{id}", IssueContent("Invoice import drops the last line", "Only with more than 100 lines"), 1);
        await Refused(HttpStatusCode.PreconditionFailed, lab.Operator, HttpMethod.Put, $"known-issues/{id}", IssueContent("Someone else"), 1);
        var detail = await Get(lab.Viewer, $"known-issues/{id}");
        Assert.Equal("Invoice import drops lines", S(detail["issue"]!["content"]!["title"]));
        Assert.Equal("Invoice import drops the last line", S(detail["waiting"]!["title"]));
        Assert.True(detail["issue"]!["changesWaiting"]!.GetValue<bool>());

        var second = await Post(lab.Admin, $"known-issues/{id}/approve", null, ifMatch: 2);
        Assert.Equal("Invoice import drops the last line", S(second["content"]!["title"]));
        var history = await Get(lab.Viewer, $"known-issues/{id}/history");
        Assert.Equal([2, 1], history["revisions"]!.AsArray().Select(r => N(r!["number"])));
        Assert.All(history["revisions"]!.AsArray(), r => Assert.NotNull(r!["approvedAt"]));

        // Withdrawing needs a reason and stops the effect; approving again brings the issue back.
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Post, $"known-issues/{id}/withdraw", new { reason = " " }, field: "reason");
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Post, $"known-issues/{id}/withdraw", new { reason = "Entered twice" });
        Assert.Equal("withdrawn", S((await Post(lab.Security, $"known-issues/{id}/withdraw", new { reason = "Entered twice" }))["status"]));
        await Refused(HttpStatusCode.Conflict, lab.Viewer, HttpMethod.Get, $"known-issues/{id}/impact");
        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Put, $"known-issues/{id}", IssueContent(), 2);
        Assert.Equal("approved", S((await Post(lab.Security, $"known-issues/{id}/approve", null, ifMatch: 2))["status"]));
    }

    [Fact]
    public async Task Two_builds_with_one_label_have_their_own_assessments_and_a_draft_counts_for_nothing()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2-build1", version: "4.2");
        await lab.AddReleaseAsync("4.2-build2", version: "4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("one", "a", Servers(("web", "4.2-build1")));
        await lab.AddInstallationAsync("two", "b", Servers(("web", "4.2-build2")));
        var id = await lab.AddIssueAsync("KI-2", decisions: [("4.2-build1", "affected")]);
        Assert.Equal(("in_scope", "release_with_issue"), await StandsAsync(lab.Viewer, id, "one"));
        Assert.Equal("insufficient_data", (await StandsAsync(lab.Viewer, id, "two")).Group);

        // An Operator writes a draft about the other build: nothing moves until somebody approves it.
        object Draft(int revision) => new { items = new[] { new { releaseId = lab.Release("4.2-build2"), revision, outcome = "fixed", reason = "The second build has the fix." } } };
        await Put(lab.Operator, $"known-issues/{id}/assessments", Draft(0));
        Assert.Equal("insufficient_data", (await StandsAsync(lab.Viewer, id, "two")).Group);
        await Refused(HttpStatusCode.PreconditionFailed, lab.Operator, HttpMethod.Put, $"known-issues/{id}/assessments", Draft(0));
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Put, $"known-issues/{id}/assessments",
            new { approve = true, items = new[] { new { releaseId = lab.Release("4.3"), revision = 0, outcome = "fixed", reason = "The fix is in this one." } } });
        object Approval(int revision) => new { items = new[] { new { releaseId = lab.Release("4.2-build2"), revision } } };
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Post, $"known-issues/{id}/assessments/approve", Approval(1));
        await Refused(HttpStatusCode.PreconditionFailed, lab.Security, HttpMethod.Post, $"known-issues/{id}/assessments/approve", Approval(7));
        await Post(lab.Security, $"known-issues/{id}/assessments/approve", Approval(1));
        Assert.Equal(("out_of_scope", "release_fixed"), await StandsAsync(lab.Viewer, id, "two"));

        // A doubt takes the decision back to "not known", visibly.
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Post, $"known-issues/{id}/assessments/review",
            new { releaseId = lab.Release("4.2-build2"), revision = 1, reason = "A customer still sees it." });
        await Post(lab.Security, $"known-issues/{id}/assessments/review", new { releaseId = lab.Release("4.2-build2"), revision = 1, reason = "A customer still sees it." });
        Assert.Equal("insufficient_data", (await StandsAsync(lab.Viewer, id, "two")).Group);
        var releases = (await Get(lab.Viewer, $"known-issues/{id}/releases"))["items"]!.AsArray();
        Assert.Equal(3, releases.Count);
        Assert.Equal("review_required", S(releases.Single(r => S(r!["releaseExternalId"]) == "4.2-build2")!["counting"]!["status"]));
        Assert.Null(releases.Single(r => S(r!["releaseExternalId"]) == "4.3")!["counting"]);

        // The two are told apart wherever the label would stand alone.
        Assert.Contains("4.2 (4.2-build2)", await lab.Viewer.GetStringAsync(U($"known-issues/{id}/impact/export")), StringComparison.Ordinal);
        Assert.Equal(["4.2 (4.2-build1)", "4.2 (4.2-build2)"], (await Get(lab.Viewer, $"known-issues/{id}/history"))["assessments"]!.AsArray().Select(a => S(a!["versionLabel"])).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_installation_is_in_one_group_and_missing_data_never_put_it_out_of_scope()
    {
        var lab = await CreateAsync(factory);
        foreach (var release in new[] { "4.1", "4.2", "4.3" })
        {
            await lab.AddReleaseAsync(release);
        }

        await lab.AddInstallationAsync("bad", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("bad-half-known", "a", Servers(("web", "4.2"), ("db", null)));
        await lab.AddInstallationAsync("fixed", "b", Servers(("web", "4.3")));
        await lab.AddInstallationAsync("older", "c", Servers(("web", "4.1")));
        await lab.AddInstallationAsync("silent", "d", Servers(("web", null)));
        await lab.AddInstallationAsync("unconfirmed", "e", Servers(("web", "4.3")), confirmed: false);
        await lab.AddInstallationAsync("unknown-build", "f", Servers(("web", null)));
        await lab.RunsAsync("unknown-build", "web", null);
        await lab.AddInstallationAsync("gone", "g", Servers(("web", null)));
        await Post(lab.Admin, $"installations/{lab.Installation("gone")}/decommission", new { reason = "Contract ended", evidence = "Letter of 2026-12-01" });
        var id = await lab.AddIssueAsync("KI-3", decisions: [("4.1", "not_affected"), ("4.2", "affected"), ("4.3", "fixed")]);

        // A version somebody typed in is a hint beside "not enough data", never an answer.
        await Put(lab.Admin, $"nodes/{lab.Node("silent/web")}/declared-version", new { releaseId = lab.Release("4.3") });
        await lab.DrainAsync();

        var impact = await Get(lab.Viewer, $"known-issues/{id}/impact");
        var rows = impact["items"]!.AsArray().ToDictionary(r => S(r!["installationExternalId"]), r => (S(r!["group"]), S(r!["reason"])));
        Assert.Equal(("in_scope", "release_with_issue"), rows["bad"]);
        Assert.Equal("in_scope", rows["bad-half-known"].Item1);
        Assert.Equal(("out_of_scope", "release_fixed"), rows["fixed"]);
        Assert.Equal(("out_of_scope", "release_without_issue"), rows["older"]);
        Assert.Equal(("out_of_scope", "installation_decommissioned"), rows["gone"]);
        Assert.All(new[] { "silent", "unconfirmed", "unknown-build" }, k => Assert.Equal("insufficient_data", rows[k].Item1));
        Assert.Equal("4.3", S(impact["items"]!.AsArray().Single(r => S(r!["installationExternalId"]) == "silent")!["declaredVersions"]![0]));
        Assert.Equal(new Dictionary<string, int> { ["in_scope"] = 2, ["possibly_in_scope"] = 0, ["insufficient_data"] = 3, ["out_of_scope"] = 3 },
            Counts(impact["counts"]!["installations"]));
        Assert.Equal(8, N(impact["total"]));
        // A customer stands where the worst of their installations does.
        Assert.Equal(7, Counts(impact["counts"]!["customers"]).Values.Sum());
        Assert.Equal(1, Counts(impact["counts"]!["customers"])["in_scope"]);

        // The list and the export tell the same.
        var listed = (await Get(lab.Viewer, "known-issues"))["items"]!.AsArray().Single()!;
        Assert.Equal(Counts(impact["counts"]!["installations"]), Counts(listed["counts"]!["installations"]));
        Assert.Equal(Counts(impact["counts"]!["customers"]), Counts(listed["counts"]!["customers"]));
        var csv = await lab.Viewer.GetStringAsync(U($"known-issues/{id}/impact/export?group=in_scope"));
        Assert.Equal(3, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        // The pages of the installation and of the release show it; where it does not concern the installation, it says so.
        Assert.Equal("KI-3", S((await Get(lab.Viewer, $"installations/{lab.Installation("bad")}/known-issues"))["items"]![0]!["issue"]!["externalId"]));
        Assert.Equal("out_of_scope", S((await Get(lab.Viewer, $"installations/{lab.Installation("fixed")}/known-issues"))["items"]![0]!["state"]!["group"]));
        Assert.Equal("fixed", S((await Get(lab.Viewer, $"releases/{lab.Release("4.3")}/known-issues"))["items"]![0]!["assessment"]!["outcome"]));

        // A sentence nobody can decide leaves the installation possibly concerned; it frees none.
        await Put(lab.Operator, $"known-issues/{id}", IssueContent(conditionNote: "Only with more than 100 lines"), 1);
        await Post(lab.Security, $"known-issues/{id}/approve", null, ifMatch: 2);
        Assert.Equal(("possibly_in_scope", "condition_text_only"), await StandsAsync(lab.Viewer, id, "bad"));
        Assert.Equal(("out_of_scope", "release_fixed"), await StandsAsync(lab.Viewer, id, "fixed"));

        // Back to the faulty release: the group follows the evidence, with no person involved.
        await lab.RunsAsync("fixed", "web", "4.2");
        await lab.DrainAsync();
        Assert.Equal("possibly_in_scope", (await StandsAsync(lab.Viewer, id, "fixed")).Group);

        // A source nobody trusts any more proves nothing.
        await Post(lab.Admin, $"sources/{lab.SourceId}/suspend", new { reason = "Its key leaked" });
        await lab.DrainAsync();
        Assert.All((await Get(lab.Viewer, $"known-issues/{id}/impact"))["items"]!.AsArray().Where(r => S(r!["installationExternalId"]) != "gone"),
            r => Assert.Equal("insufficient_data", S(r!["group"])));
    }

    [Fact]
    public async Task Input_is_checked_and_links_are_only_links()
    {
        var lab = await CreateAsync(factory);
        object New(object? content, string number = "KI-4") => new { productId = lab.Product("app"), externalId = number, content };
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(null), field: "title");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(IssueContent(category: "security")), field: "category");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(IssueContent(severity: "CVSS:9")), field: "severity");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(IssueContent(componentPurls: ["Newtonsoft.Json"])), field: "componentPurls");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(IssueContent(relatedIssueIds: [Guid.NewGuid()])), field: "relatedIssueIds");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(IssueContent(), "KI 4"), field: "externalId");
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, "known-issues", New(IssueContent()));

        // Markup is text like any other: kept as typed, never interpreted.
        const string Markup = "<img src=x onerror=alert(1)>";
        var id = G((await Post(lab.Operator, "known-issues", New(IssueContent(Markup)), HttpStatusCode.Created))["id"]);
        Assert.Equal(Markup, S((await Get(lab.Viewer, $"known-issues/{id}"))["issue"]!["content"]!["title"]));
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "known-issues", New(IssueContent()), field: "externalId");

        foreach (var url in new[] { "http://jira.example.com/APP-1", "javascript:alert(1)", "https://user:secret@jira.example.com/APP-1", "jira.example.com/APP-1", "https://jira.example.com/a b" })
        {
            await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"known-issues/{id}/references", new { system = "jira", key = "APP-1", url }, field: "url");
        }

        var reference = await Post(lab.Operator, $"known-issues/{id}/references", new { system = "azure_devops", key = "1204", url = "https://dev.azure.com/acme/_workitems/edit/1204" }, HttpStatusCode.Created);
        Assert.Single((await Get(lab.Viewer, $"known-issues/{id}"))["references"]!.AsArray());
        Assert.Equal(HttpStatusCode.NoContent, (await lab.Operator.DeleteAsync(U($"known-issues/{id}/references/{S(reference["id"])}"))).StatusCode);
        Assert.Empty((await Get(lab.Viewer, $"known-issues/{id}"))["references"]!.AsArray());
    }

    [Fact]
    public async Task An_sbom_only_suggests_releases()
    {
        var lab = await CreateAsync(factory);
        static string Sbom(string purl) => $$"""{"bomFormat":"CycloneDX","specVersion":"1.6","version":1,"components":[{"type":"library","name":"x","version":"1","purl":"{{purl}}"}]}""";
        await lab.AddReleaseAsync("5.1", sbom: Sbom("pkg:nuget/Acme.Import@2.1.0"));
        await lab.AddReleaseAsync("5.2", sbom: Sbom("pkg:nuget/Acme.Import.Extra@2.2.0"));
        await lab.AddReleaseAsync("5.3");
        var id = await lab.AddIssueAsync("KI-5", content: IssueContent(componentPurls: ["pkg:nuget/acme.import@9.9.9"]));
        var rows = (await Get(lab.Viewer, $"known-issues/{id}/releases"))["items"]!.AsArray().ToDictionary(r => S(r!["versionLabel"]), r => r!);
        Assert.True(rows["5.1"]["containsComponent"]!.GetValue<bool>());
        Assert.False(rows["5.2"]["containsComponent"]!.GetValue<bool>());
        Assert.Null(rows["5.3"]["containsComponent"]);
        Assert.All(rows.Values, r => Assert.Null(r["counting"]));
    }

    [Fact]
    public async Task An_issue_never_shows_up_among_vulnerabilities_and_history_cannot_be_rewritten()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("6.1");
        await lab.AddInstallationAsync("site", "a", Servers(("web", "6.1")));
        var id = await lab.AddIssueAsync("KI-6", decisions: [("6.1", "affected")]);

        await using var db = new NpgsqlConnection(factory.ConnectionString);
        await db.OpenAsync();
        async Task<long> CountAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, db);
            command.Parameters.AddWithValue("t", lab.Tenant);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.vulnerabilities WHERE tenant_id = @t"));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.assessments WHERE tenant_id = @t"));
        Assert.Empty((await Get(lab.Viewer, "vulnerabilities"))["items"]!.AsArray());
        Assert.DoesNotContain("KI-6", await lab.Viewer.GetStringAsync(U($"releases/{lab.Release("6.1")}/vex")), StringComparison.Ordinal);

        foreach (var sql in new[]
        {
            "UPDATE aftory.known_issue_revisions SET title = 'x' WHERE tenant_id = @t",
            "DELETE FROM aftory.known_issue_revisions WHERE tenant_id = @t",
            "UPDATE aftory.known_issue_assessments SET outcome = 'fixed' WHERE tenant_id = @t",
            "DELETE FROM aftory.known_issue_assessments WHERE tenant_id = @t",
            "UPDATE aftory.known_issues SET external_id = 'x' WHERE tenant_id = @t",
            "DELETE FROM aftory.known_issues WHERE tenant_id = @t",
        })
        {
            await Assert.ThrowsAsync<PostgresException>(() => CountAsync($"WITH x AS ({sql} RETURNING 1) SELECT count(*) FROM x"));
        }

        Assert.Contains((await Get(lab.Admin, "tenant/audit?limit=100"))["items"]!.AsArray(),
            e => S(e!["action"]) == "known_issue.assessment_approved" && S(e["objectId"]) == id.ToString());
    }

    [Fact]
    public async Task People_see_issues_of_their_products_and_only_that_others_exist()
    {
        var lab = await CreateAsync(factory);
        await lab.AddProductAsync("other");
        var hidden = await lab.AddIssueAsync("KI-7", "other", IssueContent("The same fault in the other product"));
        await Post(lab.Security, $"known-issues/{hidden}/approve", null, ifMatch: 1);
        var own = await lab.AddIssueAsync("KI-7", content: IssueContent(relatedIssueIds: [hidden]));
        var limited = await lab.LimitedAsync("limited", Role.Operator, "app");

        Assert.Equal(own, G((await Get(limited, "known-issues"))["items"]!.AsArray().Single()!["issue"]!["id"]));
        await Refused(HttpStatusCode.NotFound, limited, HttpMethod.Get, $"known-issues/{hidden}");
        await Refused(HttpStatusCode.BadRequest, limited, HttpMethod.Post, "known-issues",
            new { productId = lab.Product("other"), externalId = "KI-8", content = IssueContent() }, field: "productId");
        var body = await limited.GetStringAsync(U($"known-issues/{own}"));
        Assert.Equal((0, 1), (JsonNode.Parse(body)!["related"]!.AsArray().Count, N(JsonNode.Parse(body)!["relatedElsewhere"])));
        Assert.DoesNotContain(hidden.ToString(), body + await limited.GetStringAsync(U($"known-issues/{own}/history")), StringComparison.Ordinal);

        // What they do not see they cannot remove: the relation survives their edit.
        await Put(limited, $"known-issues/{own}", IssueContent("A better title"), 1);
        Assert.Equal("KI-7", S((await Get(lab.Admin, $"known-issues/{own}"))["related"]![0]!["externalId"]));
        // A relation is written on one side and read on both.
        Assert.Equal(own, G((await Get(lab.Admin, $"known-issues/{hidden}"))["related"]![0]!["id"]));

        // The search over all records finds an issue by its number and its title, and only where the person may look (PSCP-139).
        async Task<string[]> FoundAsync(HttpClient who, string q) => [.. (await Get(who, $"search?q={q}"))["groups"]!.AsArray().Where(g => S(g!["kind"]) == "known_issue").SelectMany(g => g!["items"]!.AsArray()).Select(i => S(i!["title"]))];
        Assert.Equal(["A better title", "The same fault in the other product"], (await FoundAsync(lab.Viewer, "ki-7")).Order(StringComparer.Ordinal));
        Assert.Equal(["A better title"], await FoundAsync(limited, "ki-7"));
        Assert.Empty(await FoundAsync(limited, "same%20fault"));

        var foreign = await CreateAsync(factory);
        Assert.Empty(await FoundAsync(foreign.Admin, "ki-7"));
        await Refused(HttpStatusCode.NotFound, foreign.Admin, HttpMethod.Get, $"known-issues/{own}");
        await Refused(HttpStatusCode.NotFound, foreign.Admin, HttpMethod.Post, $"known-issues/{own}/withdraw", new { reason = "Not mine" });
    }

    [Fact]
    public async Task A_waiting_change_keeps_its_relations_and_what_waits_stands_under_to_do()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        await lab.AddInstallationAsync("a-prod", "a", Servers(("web", "4.3")));
        var second = await lab.AddIssueAsync("KI-2");
        var third = await lab.AddIssueAsync("KI-3", content: IssueContent(relatedIssueIds: [second]));
        async Task<List<(string, string)>> WaitingAsync(HttpClient who) =>
            [.. (await Get(who, "overview"))["issuesWaiting"]!.AsArray().Select(w => (S(w!["issueNumber"]), S(w["what"])))];
        Assert.Equal([("KI-2", "issue"), ("KI-3", "issue")], await WaitingAsync(lab.Viewer));
        Assert.Empty(await WaitingAsync((await CreateAsync(factory)).Admin));
        foreach (var id in new[] { second, third })
        {
            await Post(lab.Security, $"known-issues/{id}/approve", ifMatch: 1);
        }

        Assert.Empty(await WaitingAsync(lab.Viewer));
        var first = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected"), ("4.3", "fixed")]);
        // A change nobody approved yet links the first one: the link is this issue's own, and it waits.
        await Put(lab.Operator, $"known-issues/{first}", IssueContent(relatedIssueIds: [third]), 1);
        var link = Assert.Single((await Get(lab.Viewer, $"known-issues/{first}"))["related"]!.AsArray())!;
        Assert.Equal((third, true, true), (G(link["id"]), link["own"]!.GetValue<bool>(), link["waiting"]!.GetValue<bool>()));
        Assert.Equal([("KI-1", "changes")], await WaitingAsync(lab.Viewer));
        // From the other side it counts and is not written there, so it cannot be taken off there.
        var there = Assert.Single((await Get(lab.Viewer, $"known-issues/{second}"))["related"]!.AsArray())!;
        Assert.Equal((third, false, false), (G(there["id"]), there["own"]!.GetValue<bool>(), there["waiting"]!.GetValue<bool>()));
        await Post(lab.Security, $"known-issues/{first}/approve", ifMatch: 2);
        await Put(lab.Operator, $"known-issues/{first}/assessments", new { approve = false, items = new[] { new { releaseId = lab.Release("4.2"), revision = 1, outcome = "unknown", reason = "The test was wrong." } } });
        Assert.Equal([("KI-1", "releases")], await WaitingAsync(lab.Viewer));

        // An installation with the fix hears that the issue was looked at; the list names the running campaign.
        var mine = Assert.Single((await Get(lab.Viewer, $"installations/{lab.Installation("a-prod")}/known-issues"))["items"]!.AsArray(), x => G(x!["issue"]!["id"]) == first)!;
        Assert.Equal(("out_of_scope", "release_fixed"), (S(mine["state"]!["group"]), S(mine["state"]!["reason"])));
        async Task<JsonNode?> CampaignAsync() => (await Get(lab.Viewer, "known-issues"))["items"]!.AsArray().Single(x => G(x!["issue"]!["id"]) == first)!["campaign"];
        Assert.Null(await CampaignAsync());
        var campaign = G((await Post(lab.Operator, "campaigns", new { productId = lab.Product("app"), knownIssueId = first, ownerRef = "Support" }, HttpStatusCode.Created))["campaign"]!["id"]);
        Assert.Equal(campaign, G((await CampaignAsync())!["id"]));
    }

    [Fact]
    public async Task Releases_and_a_draft_are_approved_together_only_as_they_were_read()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("4.2");
        var issue = G((await Post(lab.Security, "known-issues", new { productId = lab.Product("app"), externalId = "KI-1", content = IssueContent() }, HttpStatusCode.Created))["id"]);
        await Put(lab.Operator, $"known-issues/{issue}", IssueContent("Another text"), 1);
        object Body(int? read) => new { approve = true, issueRevision = read, items = new[] { new { releaseId = lab.Release("4.2"), revision = 0, outcome = "affected", reason = "Reproduced." } } };
        var path = $"known-issues/{issue}/assessments";
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Put, path, Body(null), field: "issueRevision");
        await Refused(HttpStatusCode.PreconditionFailed, lab.Security, HttpMethod.Put, path, Body(1));
        Assert.Equal("draft", S((await Get(lab.Viewer, $"known-issues/{issue}"))["issue"]!["status"]));
        await Put(lab.Security, path, Body(2));
        var approved = (await Get(lab.Viewer, $"known-issues/{issue}"))["issue"]!;
        Assert.Equal("approved", S(approved["status"]));

        // Withdrawn and brought back: the revision keeps who approved it first and when.
        async Task<string> FirstAsync()
        {
            await using var db = new Npgsql.NpgsqlConnection(factory.ConnectionString);
            await db.OpenAsync();
            await using var read = new Npgsql.NpgsqlCommand($"SELECT approved_at::text || approved_by::text FROM aftory.known_issue_revisions WHERE issue_id = '{issue}' AND number = 2", db);
            return (string)(await read.ExecuteScalarAsync())!;
        }

        var first = await FirstAsync();
        await Post(lab.Security, $"known-issues/{issue}/withdraw", new { reason = "It was a wrong setting." });
        await Post(lab.Admin, $"known-issues/{issue}/approve", ifMatch: 2);
        Assert.Equal(first, await FirstAsync());
    }
}
