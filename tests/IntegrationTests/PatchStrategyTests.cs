// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using static Aftory.IntegrationTests.FleetLab;

namespace Aftory.IntegrationTests;

/// <summary>
/// Strategies compared on real records, the decision, the campaign it starts and its tasks (PSCP-189 to PSCP-192, T-PS-05 to
/// T-PS-08, docs/116). Two channels: v6 has a release with the fix, v5-lts would need one.
/// </summary>
public class PatchStrategyTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Base(FleetLab Lab, Guid Issue)
    {
        public Guid Product => Lab.Product("app");
    }

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Dictionary<string, string?> Server(string? release) => new() { ["web"] = release };

    private async Task<Base> BaseAsync(bool lifecycle = true)
    {
        var lab = await CreateAsync(factory);
        foreach (var r in new[] { "4.0", "5.2", "6.0", "6.1" })
        {
            await lab.AddReleaseAsync(r);
        }

        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddInstallationAsync("new", "a", Server("6.0"));
        await lab.AddInstallationAsync("lts-ready", "b", Server("5.2"));
        await lab.AddInstallationAsync("lts-old-engine", "c", Server("5.2"));
        await lab.AddInstallationAsync("fixed", "d", Server("6.1"));
        var (_, source) = await lab.EnvironmentSourceAsync("CMDB", "new", "lts-ready", "lts-old-engine", "fixed");
        foreach (var (installation, version) in new[] { ("new", "15.1"), ("lts-ready", "15.4"), ("lts-old-engine", "13.2") })
        {
            await lab.SeenAsync(source, installation, "engine", version);
        }

        object Needs(string release, string from) => new { releaseId = lab.Release(release), complete = true, needs = new[] { new { anyOf = new[] { new { componentKey = "engine", from } } } } };
        object Step(string from, string to) => new { fromReleaseId = lab.Release(from), toReleaseId = lab.Release(to), rule = "allowed", schemaMigration = "automatic", reversible = "no" };
        await Put(lab.Security, $"products/{lab.Product("app")}/upgrade-policy",
            new { releases = new[] { Needs("5.2", "13"), Needs("6.0", "15"), Needs("6.1", "15") }, transitions = new[] { Step("5.2", "6.1"), Step("6.0", "6.1") } }, 0);
        if (lifecycle)
        {
            await ChannelsAsync(lab, 0);
        }

        var issue = await lab.AddIssueAsync("BUG-7", decisions: [("4.0", "not_affected"), ("5.2", "affected"), ("6.0", "affected"), ("6.1", "fixed")]);
        return new(lab, issue);
    }

    private static Task<JsonNode> ChannelsAsync(FleetLab lab, int revision, bool all = true) => Put(lab.Security, $"products/{lab.Product("app")}/lifecycle-policy", new
    {
        channels = new[] { ("v6", true, new[] { "6.0", "6.1" }), ("v5-lts", false, ["5.2"]) }.Take(all ? 2 : 1).Select(c => new
        {
            name = c.Item1,
            isDefault = c.Item2,
            releases = c.Item3.Select(r => new { releaseId = lab.Release(r), supportUntil = (string?)null }),
            allowedReleaseIds = Array.Empty<Guid>(),
        }),
        exceptions = Array.Empty<object>(),
    }, revision);

    private static object Hours(int from, int to) => new { from, to, source = "team" };

    /// <summary>The whole question; without the numbers of the older channel Aftory cannot recommend.</summary>
    private static object Question(Base b, bool complete = true, string? fix = "possible") => new
    {
        productId = b.Product,
        knownIssueId = b.Issue,
        startsOn = "2027-01-04",
        branches = new[]
        {
            new { name = "v6", fix, development = (object?)null, testing = (object?)null, release = (object?)null, maintenance = (object?)null, maintenanceMonths = (int?)null },
            new
            {
                name = "v5-lts", fix, development = complete ? Hours(40, 80) : null, testing = (object?)Hours(10, 20), release = (object?)Hours(4, 4), maintenance = (object?)Hours(4, 6),
                maintenanceMonths = (int?)6,
            },
        },
        costs = new { rolloutDirect = Hours(2, 4), rolloutViaIntermediate = Hours(6, 8), rolloutWithEnvironment = Hours(16, 40), customerService = Hours(1, 2) },
        capacity = new { development = 40, testing = 20, rollout = 40, service = 20 },
    };

    private static JsonNode Strategy(JsonNode document, string template) => document["strategies"]!.AsArray().Single(s => (string?)s!["template"] == template)!;

    private static async Task<int> CampaignsAsync(Base b) => (await Get(b.Lab.Viewer, $"campaigns?productId={b.Product}"))["items"]!.AsArray().Count;

    [Fact]
    public async Task A_preview_saves_nothing_and_says_what_each_strategy_covers()
    {
        var b = await BaseAsync();
        await Refused(HttpStatusCode.Forbidden, b.Lab.Viewer, HttpMethod.Post, "patch-strategies/preview", Question(b));
        var document = await Post(b.Lab.Operator, "patch-strategies/preview", Question(b));
        Assert.Equal((3, 3), (N(document["scope"]!["installations"]), N(document["scope"]!["customers"])));
        var newest = Strategy(document, "newest_only");
        var lts = Strategy(document, "newest_and_lts");
        Assert.Equal((2, 1, 3, 0), (N(newest["covered"]), N(newest["afterEnvironment"]), N(lts["covered"]), N(lts["afterEnvironment"])));
        Assert.Equal(("lts-old-engine", "environment_first"), (S(newest["open"]![0]!["installationExternalId"]), S(newest["open"]![0]!["reason"])));
        Assert.Equal((0, 54), (N(newest["engineering"]!["from"]), N(lts["engineering"]!["from"])));
        // The third template is the second one again, and the fourth needs channels somebody chose.
        Assert.Equal(["every_supported", "chosen_branches"], document["notBuilt"]!.AsArray().Select(t => S(t!["template"])).Order(StringComparer.Ordinal).Reverse());
        var target = document["branches"]!.AsArray().Single(x => S(x!["name"]) == "v5-lts")!["target"]!;
        Assert.Equal(("5.2+fix", true, true), (S(target["label"]), target["planned"]!.GetValue<bool>(), target["assumed"]!.GetValue<bool>()));
        Assert.Equal("trade_off", S(document["verdict"]));
        Assert.Null(document["recommended"]);

        var incomplete = await Post(b.Lab.Operator, "patch-strategies/preview", Question(b, complete: false));
        Assert.Equal(("not_enough_data", "estimate_missing"), (S(incomplete["verdict"]), S(incomplete["missing"]![0])));
        Assert.Equal("development", S(Strategy(incomplete, "newest_and_lts")["total"]!["missing"]![0]!["item"]));
        Assert.Contains("fix_possibility_unknown", (await Post(b.Lab.Operator, "patch-strategies/preview", Question(b, fix: null)))["missing"]!.AsArray().Select(S));

        Assert.Empty((await Get(b.Lab.Viewer, "patch-strategies")).AsArray());
        Assert.Equal(0, await CampaignsAsync(b));
        await Refused(HttpStatusCode.BadRequest, b.Lab.Operator, HttpMethod.Post, "patch-strategies/preview", new { productId = b.Product, knownIssueId = Guid.NewGuid() }, field: "knownIssueId");
        await Refused(HttpStatusCode.BadRequest, b.Lab.Operator, HttpMethod.Post, "patch-strategies/preview",
            new { productId = b.Product, knownIssueId = b.Issue, branches = new[] { new { name = "v7" } } }, field: "branches[0].name");
        await Refused(HttpStatusCode.BadRequest, b.Lab.Operator, HttpMethod.Post, "patch-strategies/preview",
            new { productId = b.Product, knownIssueId = b.Issue, branches = new[] { new { name = "v5-lts", releaseId = b.Lab.Release("5.2") } } }, field: "branches[0].releaseId");
        await Refused(HttpStatusCode.BadRequest, b.Lab.Operator, HttpMethod.Post, "patch-strategies/preview",
            new { productId = b.Product, knownIssueId = b.Issue, branches = new[] { new { name = "v5-lts", fix = "maybe" } } });
    }

    [Fact]
    public async Task Without_channels_there_is_nothing_to_compare_and_a_new_channel_changes_the_answer()
    {
        var b = await BaseAsync(lifecycle: false);
        await Refused(HttpStatusCode.Conflict, b.Lab.Operator, HttpMethod.Post, "patch-strategies/preview", new { productId = b.Product, knownIssueId = b.Issue });
        await ChannelsAsync(b.Lab, 0, all: false);
        var one = await Post(b.Lab.Operator, "patch-strategies/preview", new { productId = b.Product, knownIssueId = b.Issue });
        Assert.Single(one["branches"]!.AsArray());
        Assert.Equal(2, Strategy(one, "newest_only")["open"]!.AsArray().Count(o => S(o!["reason"]) == "no_branch"));
        await ChannelsAsync(b.Lab, 1);
        var two = await Post(b.Lab.Operator, "patch-strategies/preview", new { productId = b.Product, knownIssueId = b.Issue });
        Assert.Equal(2, two["branches"]!.AsArray().Count);
        Assert.DoesNotContain(Strategy(two, "newest_only")["open"]!.AsArray(), o => S(o!["reason"]) == "no_branch");
    }

    [Fact]
    public async Task A_decision_starts_the_campaign_once_sets_the_targets_and_gives_tasks()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, "patch-strategies", Question(b));
        var saved = await Post(lab.Operator, "patch-strategies", Question(b), HttpStatusCode.Created);
        var id = G(saved["summary"]!["id"]);
        var sha = S(saved["summary"]!["inputSha256"]);
        var key = S(Strategy(saved["document"]!, "newest_and_lts")["key"]);
        Assert.False(saved["summary"]!["dataChanged"]!.GetValue<bool>());
        object Approve(string? reason = "Customers on v5 cannot change the engine this quarter.", string? input = null, Guid? replaces = null, string? owner = "Support", string? strategy = null) =>
            new { strategyKey = strategy ?? key, reason, inputSha256 = input ?? sha, replacesDecisionId = replaces, campaignOwnerRef = owner };
        var path = $"patch-strategies/{id}/approve";
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Post, path, Approve());
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Post, path, Approve(reason: " "), field: "reason");
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Post, path, Approve(strategy: "none"), field: "strategyKey");
        await Refused(HttpStatusCode.Conflict, lab.Security, HttpMethod.Post, path, Approve(input: new string('0', 64)));
        await Refused(HttpStatusCode.Conflict, lab.Security, HttpMethod.Post, path, Approve(owner: null));
        await Refused(HttpStatusCode.Conflict, lab.Security, HttpMethod.Post, path, Approve(replaces: Guid.NewGuid()));
        Assert.Equal(0, await CampaignsAsync(b));

        // Two people at once: one decision, one campaign.
        var both = await Task.WhenAll(Send(lab.Security, HttpMethod.Post, path, Approve()), Send(lab.Admin, HttpMethod.Post, path, Approve()));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], both.Select(r => r.StatusCode).Order());
        var approved = await Json(both.Single(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal((true, 1, false), (approved["campaignCreated"]!.GetValue<bool>(), N(approved["targetsSet"]), approved["decision"]!["wasRecommended"]!.GetValue<bool>()));
        Assert.Equal(1, await CampaignsAsync(b));
        var campaign = G(approved["campaignId"]);
        var decision = G(approved["decision"]!["id"]);

        async Task<Dictionary<string, string?>> TargetsAsync() => (await Get(lab.Viewer, $"campaigns/{campaign}"))["installations"]!.AsArray()
            .ToDictionary(s => S(s!["exposure"]!["installationExternalId"]), s => (string?)s!["targetRelease"]?["versionLabel"]);
        // Only a release that exists can be a target; 5.2+fix is a plan.
        Assert.Equal("6.1", (await TargetsAsync())["new"]);
        Assert.Null((await TargetsAsync())["lts-ready"]);

        var tasks = $"patch-decisions/{decision}/tasks";
        object Tasks(string? mark, params string[] sites) => new { backports = true, installationIds = sites.Select(lab.Installation), lang = "pl", previewSha256 = mark };
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, tasks, Tasks(null, "fixed"));
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, tasks, Tasks(null, "new"));
        var preview = await Post(lab.Operator, tasks, Tasks(null, "new"));
        Assert.Equal(["Wydać poprawkę w kanale v5-lts jako 5.2+fix, na podstawie 5.2", "Aktualizacja do 6.1 · new"], preview["rows"]!.AsArray().Select(r => S(r!["title"])));
        Assert.Empty((await Get(lab.Viewer, $"campaigns/{campaign}"))["tasks"]!.AsArray());
        await Post(lab.Operator, tasks, Tasks(S(preview["previewSha256"]), "new"));
        Assert.Equal(0, N((await Post(lab.Operator, tasks, Tasks(null, "new")))["new"]));
        Assert.Equal(2, (await Get(lab.Viewer, $"campaigns/{campaign}"))["tasks"]!.AsArray().Count);

        // The release for v5 comes out: the comparison no longer describes the data, and a person sets the target.
        await lab.AddReleaseAsync("5.3");
        var scope = $"campaigns/{campaign}/scope/target";
        object Target(string release, params string[] sites) => new { installationIds = sites.Select(lab.Installation), targetReleaseId = release };
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, scope, Target(lab.Release("5.3").ToString(), "lts-ready"), field: "targetReleaseId");
        await lab.DecideAsync(b.Issue, ("5.3", "fixed"));
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, scope, Target(lab.Release("5.3").ToString(), "lts-ready"));
        await Post(lab.Operator, scope, Target(lab.Release("5.3").ToString(), "lts-ready", "lts-old-engine"));
        Assert.Equal("5.3", (await TargetsAsync())["lts-old-engine"]);
        await Post(lab.Operator, scope, Target("", "lts-old-engine"));
        Assert.Null((await TargetsAsync())["lts-old-engine"]);

        await Put(lab.Security, $"products/{b.Product}/lifecycle-policy", new
        {
            channels = new[] { new { name = "all", isDefault = true, releases = new[] { "5.2", "5.3", "6.0", "6.1" }.Select(r => new { releaseId = lab.Release(r) }), allowedReleaseIds = Array.Empty<Guid>() } },
            exceptions = Array.Empty<object>(),
        }, 1);
        var stale = await Get(lab.Viewer, $"patch-strategies/{id}");
        Assert.True(stale["summary"]!["dataChanged"]!.GetValue<bool>());
        Assert.Equal(saved["document"]!.ToJsonString(), stale["document"]!.ToJsonString());
        await Refused(HttpStatusCode.Conflict, lab.Security, HttpMethod.Post, path, Approve(replaces: decision));
        Assert.Equal(decision, G((await Get(lab.Viewer, $"campaigns/{campaign}/patch-decisions"))[0]!["id"]));
    }

    [Fact]
    public async Task A_second_decision_replaces_the_first_and_clears_its_targets()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        // A campaign that runs already is used, together with what a person took out of it.
        var campaign = G((await Post(lab.Security, "campaigns", new { productId = b.Product, knownIssueId = b.Issue, ownerRef = "Support", targetReleaseId = lab.Release("6.1") }, HttpStatusCode.Created))["campaign"]!["id"]);
        var saved = await Post(lab.Operator, "patch-strategies", Question(b), HttpStatusCode.Created);
        var id = G(saved["summary"]!["id"]);
        Assert.Equal(campaign, G(saved["runningCampaignId"]));
        async Task<JsonNode> ApproveAsync(string template, Guid? replaces) => await Post(lab.Security, $"patch-strategies/{id}/approve",
            new { strategyKey = S(Strategy(saved["document"]!, template)["key"]), reason = "Agreed with support.", inputSha256 = S(saved["summary"]!["inputSha256"]), replacesDecisionId = replaces });
        var first = await ApproveAsync("newest_only", null);
        Assert.Equal((campaign, false, 3), (G(first["campaignId"]), first["campaignCreated"]!.GetValue<bool>(), N(first["targetsSet"])));
        var second = await ApproveAsync("newest_and_lts", G(first["decision"]!["id"]));
        Assert.Equal(1, N(second["targetsSet"]));
        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Post, $"patch-decisions/{G(first["decision"]!["id"])}/tasks", new { backports = true, lang = "en" });
        var history = (await Get(lab.Viewer, $"campaigns/{campaign}/patch-decisions")).AsArray();
        Assert.Equal([G(second["decision"]!["id"]), G(first["decision"]!["id"])], history.Select(d => G(d!["id"])));
        Assert.Equal(G(first["decision"]!["id"]), G(history[0]!["replacesId"]));

        foreach (var (format, needle) in new[]
                 {
                     ("json", "newest_and_lts"), ("html", "5.2+fix"), ("csv", "lts-old-engine"),
                     // The same names as on the screen, what people entered, and why neither strategy won.
                     ("html", "Najnowszy kanał i długie wsparcie"), ("html", "40–80 h (team)"), ("html", "Objęte instalacje: gorzej"), ("csv", "40–80 h (team)"),
                 })
        {
            Assert.Contains(needle, await lab.Viewer.GetStringAsync(U($"patch-strategies/{id}/export?format={format}&lang=pl")), StringComparison.Ordinal);
        }

        // A Polish reader gets a comma, a spreadsheet keeps the point.
        Assert.Matches(@"\d,\d(–\d+(,\d)?)? tyg\.", await lab.Viewer.GetStringAsync(U($"patch-strategies/{id}/export?format=html&lang=pl")));

        Assert.Equal("%PDF"u8.ToArray(), (await lab.Viewer.GetByteArrayAsync(U($"patch-strategies/{id}/export?format=pdf")))[..4]);
        Assert.Single((await Get(lab.Viewer, $"patch-strategies?productId={b.Product}&knownIssueId={b.Issue}")).AsArray());
        var actions = (await Get(lab.Admin, "tenant/audit"))["items"]!.AsArray().Select(a => S(a!["action"])).ToList();
        Assert.Equal(2, actions.Count(a => a == "patch_strategy.approved"));
    }

    [Fact]
    public async Task Another_organisation_and_a_member_without_the_product_see_none_of_it()
    {
        var b = await BaseAsync();
        await b.Lab.AddProductAsync("other");
        var id = G((await Post(b.Lab.Operator, "patch-strategies", Question(b), HttpStatusCode.Created))["summary"]!["id"]);
        var stranger = await CreateAsync(factory);
        var limited = await b.Lab.LimitedAsync("limited", Role.SecurityManager, "other");
        foreach (var client in new[] { stranger.Security, limited })
        {
            await Refused(HttpStatusCode.NotFound, client, HttpMethod.Get, $"patch-strategies/{id}");
            await Refused(HttpStatusCode.NotFound, client, HttpMethod.Get, $"patch-strategies/{id}/export?format=json");
            await Refused(HttpStatusCode.NotFound, client, HttpMethod.Post, $"patch-strategies/{id}/approve", new { strategyKey = "x", reason = "x", inputSha256 = "x" });
            await Refused(HttpStatusCode.BadRequest, client, HttpMethod.Post, "patch-strategies/preview", Question(b), field: "productId");
            Assert.Empty((await Get(client, "patch-strategies")).AsArray());
        }

        // A need for a product the reader cannot see: the comparison is not theirs, a new one names nothing of it.
        var allowed = await b.Lab.LimitedAsync("allowed", Role.SecurityManager, "app");
        Assert.Equal(id, G((await Get(allowed, $"patch-strategies/{id}"))["summary"]!["id"]));
        Assert.Equal("trade_off", S((await Post(allowed, "patch-strategies/preview", Question(b)))["verdict"]));
    }

    [Fact]
    public async Task A_task_names_the_planned_release_and_wrong_strategies_are_named()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        // The campaign has a release of its own, which is not where the strategy sends the older channel.
        await Post(lab.Security, "campaigns", new { productId = b.Product, knownIssueId = b.Issue, ownerRef = "Support", targetReleaseId = lab.Release("6.1") }, HttpStatusCode.Created);
        var saved = await Post(lab.Operator, "patch-strategies", Question(b), HttpStatusCode.Created);
        var approved = await Post(lab.Security, $"patch-strategies/{G(saved["summary"]!["id"])}/approve",
            new { strategyKey = S(Strategy(saved["document"]!, "newest_and_lts")["key"]), reason = "Agreed.", inputSha256 = S(saved["summary"]!["inputSha256"]) });
        var preview = await Post(lab.Operator, $"patch-decisions/{G(approved["decision"]!["id"])}/tasks",
            new { backports = false, installationIds = new[] { lab.Installation("new"), lab.Installation("lts-ready") }, lang = "en" });
        Assert.Equal(["Update to 5.2+fix · lts-ready", "Update to 6.1 · new"], preview["rows"]!.AsArray().Select(r => S(r!["title"])));

        // Hours stay inside: no customer page, no message to another system and no report for a customer has them.
        foreach (var path in new[] { $"customers/{lab.Customer("b")}/evidence-packs" })
        {
            var pack = await Post(lab.Security, path, null, HttpStatusCode.Created);
            var text = await lab.Viewer.GetStringAsync(U($"evidence-packs/{G(pack["id"])}/export?format=json"));
            Assert.DoesNotContain("strateg", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("engineering", text, StringComparison.OrdinalIgnoreCase);
        }

        object Own(string v5, int count = 2) => new
        {
            productId = b.Product,
            knownIssueId = b.Issue,
            branches = new[] { new { name = "v6", fix = "possible" }, new { name = "v5-lts", fix = "not_possible" } },
            strategies = Enumerable.Range(0, count).Select(i => new
            {
                name = $"Own {i}",
                branches = new[] { new { branch = "v6", action = "fix_here", moveTo = (string?)null }, new { branch = "v5-lts", action = v5, moveTo = v5 == "move_to" ? "v6" : null } },
            }),
        };
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "patch-strategies/preview", Own("fix_here"), field: "strategies[0].branches[1].action");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "patch-strategies/preview", Own("move_to", 9), field: "strategies");
        Assert.Equal(8, (await Post(lab.Operator, "patch-strategies/preview", Own("move_to", 8)))["strategies"]!.AsArray().Count);

        // A release of another product is no target.
        await lab.AddProductAsync("other");
        await lab.AddReleaseAsync("o1", "other");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"campaigns/{G(approved["campaignId"])}/scope/target",
            new { installationIds = new[] { lab.Installation("new") }, targetReleaseId = lab.Release("o1").ToString() }, field: "targetReleaseId");
    }

    [Fact]
    public async Task A_backport_leaves_the_newest_channel_where_it_was_and_beats_the_plan_for_it()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        // The older channel gets its fix last: the date of the release must not make it the newest channel.
        await lab.AddReleaseAsync("5.3");
        await Put(lab.Security, $"products/{b.Product}/lifecycle-policy", new
        {
            channels = new[] { (Name: "v6", Default: true, Releases: new[] { "6.0", "6.1" }), (Name: "v5-lts", Default: false, Releases: ["5.2", "5.3"]) }.Select(c => new
            {
                name = c.Name,
                isDefault = c.Default,
                releases = c.Releases.Select(r => new { releaseId = lab.Release(r) }),
                allowedReleaseIds = Array.Empty<Guid>(),
            }),
            exceptions = Array.Empty<object>(),
        }, 1);
        await lab.DecideAsync(b.Issue, ("5.3", "fixed"));
        var planned = new { name = "v5-lts", fix = "possible", planned = new { label = "5.2+fix", basedOnReleaseId = lab.Release("5.2") } };
        async Task<JsonNode> AskAsync(string? newest, string? lts) => await Post(lab.Operator, "patch-strategies/preview",
            new { productId = b.Product, knownIssueId = b.Issue, branches = new[] { planned }, newestBranch = newest, ltsBranch = lts });
        static string Newest(JsonNode d) => S(d["branches"]!.AsArray().Single(x => x!["newest"]!.GetValue<bool>())!["name"]);
        static JsonNode Target(JsonNode d) => d["branches"]!.AsArray().Single(x => S(x!["name"]) == "v5-lts")!["target"]!;

        var asked = await AskAsync(null, null);
        Assert.Equal("v6", Newest(asked));
        // The registered release with the fix comes before the plan written earlier.
        Assert.Equal(("5.3", false), (S(Target(asked)["label"]), Target(asked)["planned"]!.GetValue<bool>()));
        Assert.Contains(Strategy(asked, "newest_only")["branches"]!.AsArray(), x => S(x!["branch"]) == "v6" && S(x["action"]) == "fix_here");

        var said = await AskAsync("v5-lts", "");
        Assert.Equal("v5-lts", Newest(said));
        Assert.Contains(said["notBuilt"]!.AsArray(), n => S(n!["template"]) == "newest_and_lts" && S(n["reason"]) == "no_lts_channel");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, "patch-strategies/preview", new { productId = b.Product, knownIssueId = b.Issue, newestBranch = "v9" }, field: "newestBranch");
    }

    [Fact]
    public async Task A_decision_says_what_it_did_and_leaves_no_target_behind_at_an_excluded_installation()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        var campaign = (await Post(lab.Security, "campaigns", new { productId = b.Product, knownIssueId = b.Issue, ownerRef = "Support", dueAt = "2031-02-01T00:00:00Z" }, HttpStatusCode.Created))["campaign"]!;
        var id = G(campaign["id"]);
        // The due date of the campaign is the deadline, unless a person wants none.
        Assert.NotNull((await Post(lab.Operator, "patch-strategies/preview", new { productId = b.Product, knownIssueId = b.Issue }))["deadline"]);
        Assert.Null((await Post(lab.Operator, "patch-strategies/preview", new { productId = b.Product, knownIssueId = b.Issue, noDeadline = true }))["deadline"]);
        async Task<JsonNode> DecideAsync(string template, Guid? replaces)
        {
            var saved = await Post(lab.Operator, "patch-strategies", Question(b), HttpStatusCode.Created);
            return await Post(lab.Security, $"patch-strategies/{G(saved["summary"]!["id"])}/approve",
                new { strategyKey = S(Strategy(saved["document"]!, template)["key"]), reason = "Agreed.", inputSha256 = S(saved["summary"]!["inputSha256"]), replacesDecisionId = replaces });
        }

        async Task<string?> TargetAsync(string installation)
        {
            await using var db = new Npgsql.NpgsqlConnection(factory.ConnectionString);
            await db.OpenAsync();
            await using var ask = new Npgsql.NpgsqlCommand($"SELECT target_release_id::text FROM aftory.campaign_installations WHERE campaign_id = '{id}' AND installation_id = '{lab.Installation(installation)}'", db);
            return await ask.ExecuteScalarAsync() as string;
        }

        var first = await DecideAsync("newest_and_lts", null);
        // One goes to a registered release, two wait for one that is only planned.
        Assert.Equal((1, 2, 0), (N(first["targetsSet"]), N(first["waiting"]), N(first["outsideCampaign"])));
        Assert.Equal(lab.Release("6.1").ToString(), await TargetAsync("new"));
        var scope = N((await Get(lab.Viewer, $"campaigns/{id}"))["campaign"]!["scopeRevision"]);
        await Post(lab.Security, $"campaigns/{id}/scope/exclude", new { scopeRevision = scope, installationIds = new[] { lab.Installation("new") }, reason = "Switched off next week." });
        var second = await DecideAsync("newest_only", G(first["decision"]!["id"]));
        Assert.Equal(0, N(second["waiting"]));
        Assert.Null(await TargetAsync("new"));
    }

    private static async Task AssessAsync(FleetLab lab, string vulnerability, string release, string outcome)
    {
        var draft = await Put(lab.Security, $"releases/{lab.Release(release)}/assessments/{vulnerability}", new { outcome, reason = $"Checked in {release}.", evidenceRefs = new[] { "SEC-1" } }, 0);
        await Post(lab.Security, $"assessments/{G(draft["id"])}/approve", ifMatch: N(draft["revision"]));
    }

    [Fact]
    public async Task A_vulnerability_is_compared_only_where_it_is_known_and_under_every_name_it_has()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        const string Ghsa = "GHSA-aaaa-bbbb-cccc", Cve = "CVE-2031-1234";
        foreach (var (release, outcome) in new[] { ("5.2", "affected"), ("6.0", "affected"), ("6.1", "fixed") })
        {
            await AssessAsync(lab, Ghsa, release, outcome);
        }

        var campaign = G((await Post(lab.Security, "campaigns", new { productId = b.Product, vulnerabilityId = Ghsa, ownerRef = "Support" }, HttpStatusCode.Created))["campaign"]!["id"]);
        await AssessAsync(lab, Cve, "5.2", "affected");
        // No advisory links the two here, so the confirmation a person would give is written as it is stored.
        await using (var db = new Npgsql.NpgsqlConnection(factory.ConnectionString))
        {
            await db.OpenAsync();
            await using var join = new Npgsql.NpgsqlCommand($"""
                INSERT INTO aftory.vulnerability_identities (id, tenant_id, vulnerability_id, primary_id, reason, confirmed_at)
                SELECT gen_random_uuid(), g.tenant_id, g.id, c.id, 'The advisory names both.', now() FROM aftory.vulnerabilities g JOIN aftory.vulnerabilities c USING (tenant_id)
                WHERE g.tenant_id = '{lab.Tenant}' AND g.identifier = '{Ghsa}' AND c.identifier = '{Cve}'
                """, db);
            Assert.Equal(1, await join.ExecuteNonQueryAsync());
        }

        foreach (var name in new[] { Ghsa, Cve })
        {
            var saved = await Post(lab.Operator, "patch-strategies", new { productId = b.Product, vulnerabilityId = name }, HttpStatusCode.Created);
            Assert.Equal((campaign, 3), (G(saved["runningCampaignId"]), N(saved["document"]!["scope"]!["installations"])));
            Assert.Contains((await Get(lab.Viewer, $"patch-strategies?productId={b.Product}&vulnerabilityId={Ghsa}")).AsArray(), c => G(c!["id"]) == G(saved["summary"]!["id"]));
        }

        // Nothing is known about it in the other product, for its own member and for a person who sees both.
        await lab.AddProductAsync("other");
        var limited = await lab.LimitedAsync("limited", Role.SecurityManager, "other");
        foreach (var client in new[] { limited, lab.Security })
        {
            await Refused(HttpStatusCode.BadRequest, client, HttpMethod.Post, "patch-strategies", new { productId = lab.Product("other"), vulnerabilityId = Cve }, field: "vulnerabilityId");
        }
    }

    [Fact]
    public async Task Words_of_a_comparison_about_a_hidden_product_reach_nobody_without_it()
    {
        var b = await BaseAsync();
        var lab = b.Lab;
        await lab.AddProductAsync("hub");
        await lab.AddReleaseAsync("h1", "hub");
        await Put(lab.Security, $"products/{b.Product}/upgrade-policy", new
        {
            releases = new[] { new { releaseId = lab.Release("6.1"), complete = true, products = new[] { new { productId = lab.Product("hub"), releaseIds = new[] { lab.Release("h1") } } } } },
            transitions = new[] { new { fromReleaseId = lab.Release("6.0"), toReleaseId = lab.Release("6.1"), rule = "allowed", schemaMigration = "none", reversible = "yes" } },
        }, 1);
        var saved = await Post(lab.Operator, "patch-strategies", new { productId = b.Product, knownIssueId = b.Issue, title = "Together with Hub Two" }, HttpStatusCode.Created);
        var id = G(saved["summary"]!["id"]);
        var campaign = G((await Post(lab.Security, $"patch-strategies/{id}/approve", new
        {
            strategyKey = S(saved["document"]!["strategies"]![0]!["key"]),
            reason = "Agreed.",
            inputSha256 = S(saved["summary"]!["inputSha256"]),
            campaignOwnerRef = "Support",
        }))["campaignId"]);
        Assert.Equal("Together with Hub Two", S((await Get(lab.Viewer, $"campaigns/{campaign}/patch-decisions"))[0]!["comparisonTitle"]));

        var limited = await lab.LimitedAsync("limited", Role.SecurityManager, "app");
        await Refused(HttpStatusCode.NotFound, limited, HttpMethod.Get, $"patch-strategies/{id}");
        Assert.Empty((await Get(limited, "patch-strategies")).AsArray());
        var decision = (await Get(limited, $"campaigns/{campaign}/patch-decisions"))[0]!;
        Assert.Null(decision["comparisonTitle"]);
        Assert.Equal("Agreed.", S(decision["reason"]));
    }
}
