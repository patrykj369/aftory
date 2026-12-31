// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using static Aftory.IntegrationTests.FleetLab;

namespace Aftory.IntegrationTests;

/// <summary>
/// Requirements of releases, paths, the readiness of the base, customer plans and links between installations
/// (PSCP-184 to PSCP-188, T-UP-02 to T-UP-09, docs/115). The base is the owner's scenario of docs/115 §1.
/// </summary>
public class UpgradeTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Dictionary<string, string?> Servers(params (string Name, string? Release)[] servers) => servers.ToDictionary(s => s.Name, s => s.Release);

    private static object Engine(string? from = null, string? below = null) => new { anyOf = new[] { new { componentKey = "engine", from, below } } };

    private static object Needs(FleetLab lab, string release, params object[] needs) => new { releaseId = lab.Release(release), complete = true, needs };

    private static object Step(FleetLab lab, string from, string to, string rule = "allowed", string schema = "automatic") =>
        new { fromReleaseId = lab.Release(from), toReleaseId = lab.Release(to), rule, schemaMigration = schema, reversible = "no" };

    private static object Policy(FleetLab lab, string engine = "15") => new
    {
        releases = new[] { Needs(lab, "4.9", Engine("12")), Needs(lab, "5.0", Engine("13")), Needs(lab, "5.1", Engine("14")), Needs(lab, "5.2", Engine(engine)) },
        transitions = new[] { Step(lab, "4.9", "5.0"), Step(lab, "5.0", "5.1"), Step(lab, "5.1", "5.2", schema: "manual"), Step(lab, "4.9", "5.2", "forbidden") },
    };

    /// <summary>Six customers, each in another situation on the way to 5.2.</summary>
    private async Task<FleetLab> BaseAsync(bool withPolicy = true)
    {
        var lab = await CreateAsync(factory);
        foreach (var r in new[] { "4.2", "4.9", "5.0", "5.1", "5.2" })
        {
            await lab.AddReleaseAsync(r);
        }

        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddInstallationAsync("done", "a", Servers(("web", "5.2")));
        await lab.AddInstallationAsync("ready", "b", Servers(("web", "5.1")));
        await lab.AddInstallationAsync("old-engine", "c", Servers(("web", "5.1")));
        await lab.AddInstallationAsync("two-steps", "d", Servers(("web", "4.9")));
        await lab.AddInstallationAsync("ancient", "e", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("silent", "f", Servers(("web", null)));
        var (_, source) = await lab.EnvironmentSourceAsync("CMDB", "done", "ready", "old-engine", "two-steps", "ancient", "silent");
        foreach (var (installation, version) in new[] { ("ready", "15.4"), ("old-engine", "14.8"), ("two-steps", "16.1"), ("ancient", "11.2") })
        {
            await lab.SeenAsync(source, installation, "engine", version);
        }

        if (withPolicy)
        {
            await Put(lab.Security, Path(lab), Policy(lab), 0);
        }

        return lab;
    }

    private static string Path(FleetLab lab) => $"products/{lab.Product("app")}/upgrade-policy";

    private static async Task<JsonNode> ReadinessAsync(FleetLab lab, string target = "5.2", string extra = "") =>
        await Get(lab.Viewer, $"products/{lab.Product("app")}/upgrade-readiness?targetReleaseId={lab.Release(target)}{extra}");

    private static Dictionary<string, string> Outcomes(JsonNode readiness) => readiness["items"]!.AsArray().ToDictionary(i => S(i!["installationExternalId"]), i => S(i!["outcome"]));

    [Fact]
    public async Task A_policy_has_revisions_and_names_every_mistake()
    {
        var lab = await BaseAsync(withPolicy: false);
        await lab.AddProductAsync("other");
        await lab.AddReleaseAsync("9.0", "other");
        Assert.Equal(0, N((await Get(lab.Viewer, Path(lab)))["policy"]!["revision"]));
        await Refused(HttpStatusCode.PreconditionRequired, lab.Admin, HttpMethod.Put, Path(lab), Policy(lab));
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Put, Path(lab), Policy(lab), 0);
        async Task Wrong(string field, object body) => await Refused(HttpStatusCode.BadRequest, lab.Admin, HttpMethod.Put, Path(lab), body, 0, field);
        await Wrong("releases[0].releaseId", new { releases = new[] { Needs(lab, "9.0") } });
        await Wrong("releases[1].releaseId", new { releases = new[] { Needs(lab, "5.2"), Needs(lab, "5.2") } });
        await Wrong("releases[0].needs[0].anyOf[0].range", new { releases = new[] { Needs(lab, "5.2", Engine("17", "15")) } });
        await Wrong("releases[0].needs[0].anyOf", new { releases = new[] { Needs(lab, "5.2", new { role = "db" }) } });
        await Wrong("releases[0].needs[0].anyOf[0].componentKey", new { releases = new[] { Needs(lab, "5.2", new { anyOf = new[] { new { componentKey = "none", from = "1" } } }) } });
        await Wrong("transitions[0].toReleaseId", new { transitions = new[] { Step(lab, "5.1", "5.1") } });
        await Wrong("transitions[1].toReleaseId", new { transitions = new[] { Step(lab, "5.1", "5.2"), Step(lab, "5.1", "5.2", "forbidden") } });
        await Wrong("transitions[0].fromReleaseId", new { transitions = new[] { Step(lab, "9.0", "5.2") } });
        await Wrong("transitions[0].rule", new { transitions = new[] { Step(lab, "5.1", "5.2", "perhaps") } });
        await Wrong("releases[0].products[0].productId", new { releases = new[] { new { releaseId = lab.Release("5.2"), products = new[] { new { productId = lab.Product("app"), releaseIds = new[] { lab.Release("5.1") } } } } } });
        await Wrong("releases[0].products[0].releaseIds", new { releases = new[] { new { releaseId = lab.Release("5.2"), products = new[] { new { productId = lab.Product("other"), releaseIds = new[] { lab.Release("5.1") } } } } } });

        var saved = await Put(lab.Security, Path(lab), Policy(lab), 0);
        Assert.Equal((1, 4, 4), (N(saved["revision"]), saved["releases"]!.AsArray().Count, saved["transitions"]!.AsArray().Count));
        await Refused(HttpStatusCode.PreconditionFailed, lab.Admin, HttpMethod.Put, Path(lab), Policy(lab), 0);
        await Put(lab.Admin, Path(lab), Policy(lab, "16"), 1);
        var view = await Get(lab.Viewer, Path(lab));
        Assert.Equal((2, 2), (N(view["policy"]!["revision"]), view["revisions"]!.AsArray().Count));
        Assert.Equal(1, N((await Get(lab.Viewer, Path(lab) + "?revision=1"))["policy"]!["revision"]));
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Viewer.GetAsync(U(Path(lab) + "?revision=9"))).StatusCode);
    }

    [Fact]
    public async Task Every_customer_of_the_scenario_is_in_the_right_group_and_the_groups_add_up()
    {
        var lab = await BaseAsync();
        var all = await ReadinessAsync(lab);
        Assert.Equal(new Dictionary<string, string>
        {
            ["done"] = "at_target",
            ["ready"] = "direct",
            ["old-engine"] = "environment_first",
            ["two-steps"] = "via_intermediate",
            ["ancient"] = "no_confirmed_path",
            ["silent"] = "insufficient_data",
        }, Outcomes(all).OrderBy(x => x.Key, StringComparer.Ordinal).ToDictionary());
        Assert.Equal((6, 6), (N(all["total"]), all["groups"]!.AsObject().Sum(g => N(g.Value))));
        Assert.Equal(("component", "15", 1), (S(all["obstacles"]![0]!["kind"]), S(all["obstacles"]![0]!["anyOf"]![0]!["from"]), N(all["obstacles"]![0]!["installations"])));
        Assert.Equal(("start", 1), (S(all["gaps"]![0]!["kind"]), N(all["gaps"]![0]!["installations"])));
        Assert.Equal(["two-steps"], Outcomes(await ReadinessAsync(lab, extra: "&group=via_intermediate")).Keys);
        var page = await ReadinessAsync(lab, extra: "&limit=4");
        Assert.Equal((4, "4"), (page["items"]!.AsArray().Count, S(page["nextCursor"])));
        Assert.Equal(2, (await ReadinessAsync(lab, extra: "&limit=4&cursor=4"))["items"]!.AsArray().Count);

        var path = await Get(lab.Viewer, $"installations/{lab.Installation("two-steps")}/upgrade-path?targetReleaseId={lab.Release("5.2")}");
        var steps = path["installation"]!["paths"]![0]!["steps"]!.AsArray();
        Assert.Equal(["5.0", "5.1", "5.2"], steps.Select(s => S(s!["to"]!["versionLabel"])));
        Assert.Equal(("manual", "no", "confirmed"), (S(steps[2]!["schemaMigration"]), S(steps[2]!["reversible"]), S(path["installation"]!["basis"])));
        path = await Get(lab.Viewer, $"installations/{lab.Installation("old-engine")}/upgrade-path?targetReleaseId={lab.Release("5.2")}");
        var option = path["installation"]!["paths"]![0]!["steps"]![0]!["work"]![0]!["options"]![0]!;
        Assert.Equal(("before", "15", "14.8"), (S(option["timing"]), S(option["range"]!["from"]), S(option["values"]![0])));
        await Refused(HttpStatusCode.BadRequest, lab.Viewer, HttpMethod.Get, $"installations/{lab.Installation("ready")}/upgrade-path?targetReleaseId={Guid.NewGuid()}");

        var csv = await lab.Viewer.GetStringAsync(U($"products/{lab.Product("app")}/upgrade-readiness/export?targetReleaseId={lab.Release("5.2")}"));
        Assert.Equal(7, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        var actions = await lab.Viewer.GetStringAsync(U($"products/{lab.Product("app")}/upgrade-readiness/export?targetReleaseId={lab.Release("5.2")}&content=actions&lang=pl"));
        Assert.Contains("15 lub nowsza (teraz: 14.8)", actions, StringComparison.Ordinal);
        Assert.Contains("Producent nie opisał przejścia", actions, StringComparison.Ordinal);
        // The sentence that promises nothing goes with every form of the answer, in the language of the file.
        Assert.All(actions.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1), line => Assert.Contains("nie gwarantuje powodzenia", line, StringComparison.Ordinal));
        Assert.Contains("does not guarantee", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_is_missing_names_the_server_and_the_release()
    {
        var lab = await BaseAsync(withPolicy: false);
        await Put(lab.Security, Path(lab), new { releases = new[] { new { releaseId = lab.Release("5.2"), complete = false, needs = new[] { Engine("15") } } }, transitions = new[] { Step(lab, "5.1", "5.2") } }, 0);
        await lab.AddInstallationAsync("half", "g", Servers(("db-1", "5.1"), ("db-2", "5.1")));
        await Post(lab.Operator, $"installations/{lab.Installation("half")}/environment", new { items = new[] { new { componentKey = "engine", nodeId = lab.Node("half/db-1"), value = "15.2" } } }, HttpStatusCode.Created);

        var environment = await Get(lab.Viewer, $"installations/{lab.Installation("half")}/environment");
        Assert.Equal(("engine", "db-2"), (S(environment["incomplete"]![0]!["component"]!["key"]), S(environment["incomplete"]![0]!["servers"]!.AsArray().Single())));
        Assert.Empty(environment["unknown"]!.AsArray());
        var path = await Get(lab.Viewer, $"installations/{lab.Installation("half")}/upgrade-path?targetReleaseId={lab.Release("5.2")}");
        Assert.Equal(["db-2"], path["installation"]!["paths"]![0]!["steps"]![0]!["needs"]![0]!["servers"]!.AsArray().Select(s => S(s)));
        var incomplete = (await ReadinessAsync(lab))["gaps"]!.AsArray().Single(g => S(g!["kind"]) == "description")!;
        Assert.Equal("5.2", S(incomplete["release"]!["versionLabel"]));

        // A component that leaves the dictionary keeps its place in the policy, so the rest of it can still be changed.
        var dictionary = await Get(lab.Admin, "environment-components");
        await Put(lab.Admin, "environment-components", new { components = new[] { new { key = "cache", name = "Cache", kind = "service", comparison = "dotted" } }, sourceDays = 30, declaredDays = 365 }, N(dictionary["revision"]));
        await Put(lab.Security, Path(lab), new { releases = new[] { new { releaseId = lab.Release("5.2"), complete = true, needs = new[] { Engine("15") } } }, transitions = new[] { Step(lab, "5.1", "5.2") } }, 1);
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Put, Path(lab), new { releases = new[] { Needs(lab, "5.2", Engine("16")) } }, 2, "releases[0].needs[0].anyOf[0].componentKey");
    }

    [Fact]
    public async Task A_target_after_its_end_of_support_has_to_be_meant()
    {
        var lab = await BaseAsync();
        await Put(lab.Admin, $"products/{lab.Product("app")}/lifecycle-policy", new
        {
            channels = new[] { new { name = "stable", isDefault = true, releases = new[] { new { releaseId = lab.Release("5.1"), supportUntil = At(DateTimeOffset.UtcNow.AddDays(-3)) }, new { releaseId = lab.Release("5.2"), supportUntil = At(DateTimeOffset.UtcNow.AddYears(1)) } } } },
        }, 0);
        await Refused(HttpStatusCode.Conflict, lab.Viewer, HttpMethod.Get, $"products/{lab.Product("app")}/upgrade-readiness?targetReleaseId={lab.Release("5.1")}");
        var meant = await ReadinessAsync(lab, "5.1", "&allowUnsupported=true");
        Assert.True(meant["answer"]!["targetSupportEnded"]!.GetValue<bool>());
        var step = (await Get(lab.Viewer, $"installations/{lab.Installation("two-steps")}/upgrade-path?targetReleaseId={lab.Release("5.2")}"))["installation"]!["paths"]![0]!["steps"]![1]!;
        Assert.Equal(("5.1", true), (S(step["to"]!["versionLabel"]), step["supportEnded"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task A_simulation_says_what_saving_gives_and_leaves_only_an_audit_entry()
    {
        var lab = await BaseAsync();
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, $"products/{lab.Product("app")}/upgrade-simulations", new { targetReleaseId = lab.Release("5.2"), policy = Policy(lab, "16") });
        var simulated = await Post(lab.Operator, $"products/{lab.Product("app")}/upgrade-simulations", new { targetReleaseId = lab.Release("5.2"), policy = Policy(lab, "16") });
        Assert.Equal(("direct", "environment_first", "ready"), (S(simulated["changed"]![0]!["from"]), S(simulated["changed"]![0]!["to"]), S(simulated["changed"]!.AsArray().Single()!["installationExternalId"])));
        Assert.Equal((1, 1), (N((await Get(lab.Viewer, Path(lab)))["policy"]!["revision"]), N(simulated["before"]!["direct"])));
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"products/{lab.Product("app")}/upgrade-simulations",
            new { targetReleaseId = lab.Release("5.2"), policy = new { transitions = new[] { Step(lab, "5.1", "5.1") } } }, field: "policy.transitions[0].toReleaseId");

        var trail = (await Get(lab.Admin, "tenant/audit"))["items"]!.AsArray().Where(e => S(e!["action"]) == "upgrade_policy.simulated").ToList();
        Assert.DoesNotContain("16", trail.Single()!["details"]!.ToJsonString().Replace(lab.Release("5.2").ToString(), "", StringComparison.Ordinal), StringComparison.Ordinal);
        await Put(lab.Admin, Path(lab), Policy(lab, "16"), 1);
        Assert.Equal(simulated["after"]!.ToJsonString(), (await ReadinessAsync(lab))["groups"]!.ToJsonString());
    }

    [Fact]
    public async Task A_plan_stays_as_it_was_says_when_the_data_changed_and_gives_tasks_after_a_preview()
    {
        var lab = await BaseAsync();
        var customer = lab.Customer("c");
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, $"customers/{customer}/upgrade-plans", new { targetReleaseId = lab.Release("5.2") });
        var plan = await Post(lab.Operator, $"customers/{customer}/upgrade-plans", new { targetReleaseId = lab.Release("5.2") }, HttpStatusCode.Created);
        var id = G(plan["summary"]!["id"]);
        Assert.Equal((1, false), (N(plan["summary"]!["installations"]), plan["summary"]!["dataChanged"]!.GetValue<bool>()));
        Assert.Contains("nie gwarantuje", S(plan["document"]!["statementPl"]), StringComparison.Ordinal);

        foreach (var (format, needle) in new[] { ("json", "nie gwarantuje"), ("html", "nie gwarantuje powodzenia"), ("csv", "15 lub nowsza") })
        {
            Assert.Contains(needle, await lab.Viewer.GetStringAsync(U($"upgrade-plans/{id}/export?format={format}&lang=pl")), StringComparison.Ordinal);
        }

        Assert.Equal("%PDF"u8.ToArray(), (await lab.Viewer.GetByteArrayAsync(U($"upgrade-plans/{id}/export?format=pdf")))[..4]);
        await Refused(HttpStatusCode.BadRequest, lab.Viewer, HttpMethod.Get, $"upgrade-plans/{id}/export?format=doc", field: "format");

        // Tasks: a running campaign about this product, first the list, then the same list confirmed.
        var issue = await lab.AddIssueAsync("BUG-1", decisions: [("5.1", "affected"), ("5.2", "fixed")]);
        var campaign = G((await Post(lab.Security, "campaigns", new { productId = lab.Product("app"), knownIssueId = issue, ownerRef = "Support" }, HttpStatusCode.Created))["campaign"]!["id"]);
        var step = new { installationId = lab.Installation("old-engine"), fromReleaseId = lab.Release("5.1"), toReleaseId = lab.Release("5.2") };
        object Tasks(string? mark, Guid? to = null, Guid? target = null) => new
        {
            campaignId = to ?? campaign,
            lang = "pl",
            previewSha256 = mark,
            steps = new[] { new { step.installationId, step.fromReleaseId, toReleaseId = target ?? step.toReleaseId, type = "update" }, new { step.installationId, step.fromReleaseId, toReleaseId = target ?? step.toReleaseId, type = "contact" } },
        };
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"upgrade-plans/{id}/tasks", Tasks(null, target: lab.Release("5.0")), field: "steps[0]");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"upgrade-plans/{id}/tasks", Tasks(null, Guid.NewGuid()), field: "campaignId");
        var preview = await Post(lab.Operator, $"upgrade-plans/{id}/tasks", Tasks(null));
        Assert.Equal((2, "new"), (N(preview["new"]), S(preview["rows"]![0]!["status"])));
        Assert.Empty((await Get(lab.Viewer, $"campaigns/{campaign}"))["tasks"]!.AsArray());
        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Post, $"upgrade-plans/{id}/tasks", Tasks(new string('0', 64)));
        var done = await Post(lab.Operator, $"upgrade-plans/{id}/tasks", Tasks(S(preview["previewSha256"])));
        Assert.All(done["rows"]!.AsArray(), r => Assert.Equal("created", S(r!["status"])));
        var again = await Post(lab.Operator, $"upgrade-plans/{id}/tasks", Tasks(null));
        Assert.Equal((0, "exists"), (N(again["new"]), S(again["rows"]![0]!["status"])));
        await Post(lab.Operator, $"upgrade-plans/{id}/tasks", Tasks(S(again["previewSha256"])));
        Assert.Equal(2, (await Get(lab.Viewer, $"campaigns/{campaign}"))["tasks"]!.AsArray().Count);

        // A finished task changes no result; new evidence does, and the plan says so without changing.
        await Json(await Send(lab.Operator, HttpMethod.Patch, $"campaign-tasks/{G(done["rows"]![0]!["taskId"])}", new { status = "done", result = "Updated" }));
        Assert.False((await Get(lab.Viewer, $"upgrade-plans/{id}"))["summary"]!["dataChanged"]!.GetValue<bool>());
        await lab.EnteredAsync("old-engine", "engine", "15.0");
        Assert.False((await Get(lab.Viewer, $"upgrade-plans/{id}"))["summary"]!["dataChanged"]!.GetValue<bool>()); // the source still says 14.8
        await lab.RunsAsync("old-engine", "web", "5.2", DateTimeOffset.UtcNow);
        var changed = await Get(lab.Viewer, $"upgrade-plans/{id}");
        Assert.True(changed["summary"]!["dataChanged"]!.GetValue<bool>());
        Assert.Equal(plan["document"]!.ToJsonString(), changed["document"]!.ToJsonString());

        // The plan states support dates, so an end of support is a change of what it stands on.
        var next = await Post(lab.Operator, $"customers/{lab.Customer("b")}/upgrade-plans", new { targetReleaseId = lab.Release("5.2") }, HttpStatusCode.Created);
        await Put(lab.Admin, $"products/{lab.Product("app")}/lifecycle-policy", new
        {
            channels = new[] { new { name = "stable", isDefault = true, releases = new[] { new { releaseId = lab.Release("5.2"), supportUntil = At(DateTimeOffset.UtcNow.AddYears(1)) } } } },
        }, 0);
        Assert.True((await Get(lab.Viewer, $"upgrade-plans/{G(next["summary"]!["id"])}"))["summary"]!["dataChanged"]!.GetValue<bool>());
        Assert.Single((await Get(lab.Viewer, $"customers/{customer}/upgrade-plans")).AsArray());
    }

    [Fact]
    public async Task Links_stay_within_one_customer_and_a_need_for_another_product_reads_what_is_confirmed_there()
    {
        var lab = await BaseAsync(withPolicy: false);
        await lab.AddProductAsync("hub");
        await lab.AddReleaseAsync("h1", "hub");
        await lab.AddReleaseAsync("h2", "hub");
        await lab.AddInstallationAsync("hub-b", "b", Servers(("hub", "h1")), "hub");
        await lab.AddInstallationAsync("hub-c", "c", Servers(("hub", "h1")), "hub");
        await Put(lab.Admin, Path(lab), new
        {
            releases = new[] { new { releaseId = lab.Release("5.2"), complete = true, products = new[] { new { productId = lab.Product("hub"), releaseIds = new[] { lab.Release("h2") } } } } },
            transitions = new[] { Step(lab, "5.1", "5.2") },
        }, 0);
        async Task<JsonNode> ReadyAsync(HttpClient client) => (await Get(client, $"installations/{lab.Installation("ready")}/upgrade-path?targetReleaseId={lab.Release("5.2")}"))["installation"]!;
        static JsonNode Need(JsonNode i) => i["paths"]![0]!["steps"]![0]!["needs"]![0]!;
        Assert.Equal("not_linked", S(Need(await ReadyAsync(lab.Viewer))["gap"]));

        var links = $"installations/{lab.Installation("ready")}/links";
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, links, new { usesInstallationId = lab.Installation("hub-c") }, field: "usesInstallationId");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, links, new { usesInstallationId = lab.Installation("ready") }, field: "usesInstallationId");
        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, links, new { usesInstallationId = lab.Installation("hub-b") });
        var linked = await Post(lab.Operator, links, new { usesInstallationId = lab.Installation("hub-b") });
        await Post(lab.Operator, links, new { usesInstallationId = lab.Installation("hub-b") });
        Assert.Equal(("hub-b", false), (S((await Get(lab.Viewer, links))["uses"]!.AsArray().Single()!["externalId"]), linked["dependencyCycle"]!.GetValue<bool>()));
        Assert.Equal("environment_first", S((await ReadyAsync(lab.Viewer))["outcome"]));
        await lab.RunsAsync("hub-b", "hub", "h2", DateTimeOffset.UtcNow);
        Assert.Equal("direct", S((await ReadyAsync(lab.Viewer))["outcome"]));
        var plan = await Post(lab.Operator, $"customers/{lab.Customer("b")}/upgrade-plans", new { targetReleaseId = lab.Release("5.2") }, HttpStatusCode.Created);

        // A person limited to this product learns only that something is outside their access.
        var limited = await lab.LimitedAsync("Limited", Role.SecurityManager, "app");
        var seen = await ReadyAsync(limited);
        Assert.Equal(("insufficient_data", "outside_access"), (S(seen["outcome"]), S(Need(seen)["gap"])));
        Assert.DoesNotContain("Product hub", seen.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(lab.Product("hub").ToString(), seen.ToJsonString(), StringComparison.Ordinal);
        Assert.Null((await Get(limited, links))["uses"]![0]!["externalId"]);
        await Refused(HttpStatusCode.NotFound, limited, HttpMethod.Get, $"upgrade-plans/{G(plan["summary"]!["id"])}");
        var policy = (await Get(limited, Path(lab)))["policy"]!;
        Assert.Equal((0, 1), (policy["releases"]![0]!["products"]!.AsArray().Count, N(policy["releases"]![0]!["hiddenProducts"])));
        await Put(limited, Path(lab), new { releases = new[] { Needs(lab, "5.2") }, transitions = new[] { Step(lab, "5.1", "5.2") } }, 1);
        Assert.Equal("Product hub", S((await Get(lab.Viewer, Path(lab)))["policy"]!["releases"]![0]!["products"]![0]!["productName"]));

        // A circle is saved and reported; an archived installation answers nothing.
        Assert.True((await Post(lab.Operator, $"installations/{lab.Installation("hub-b")}/links", new { usesInstallationId = lab.Installation("ready") }))["dependencyCycle"]!.GetValue<bool>());
        Assert.True((await ReadyAsync(lab.Viewer))["dependencyCycle"]!.GetValue<bool>());
        await Post(lab.Admin, $"installations/{lab.Installation("hub-b")}/decommission", new { reason = "Contract ended", evidence = "Letter of 2026-12-01" });
        Assert.Equal(("insufficient_data", "not_linked"), (S((await ReadyAsync(lab.Viewer))["outcome"]), S(Need(await ReadyAsync(lab.Viewer))["gap"])));
        await Json(await lab.Operator.DeleteAsync(U($"{links}/{G((await Get(lab.Viewer, links))["uses"]![0]!["id"])}")));
        Assert.Equal("not_linked", S(Need(await ReadyAsync(lab.Viewer))["gap"]));
    }

    [Fact]
    public async Task A_list_of_servers_nobody_confirmed_leaves_the_way_open()
    {
        var lab = await BaseAsync();
        await lab.AddInstallationAsync("unlisted", "b", Servers(("web", "5.2")), confirmed: false);
        async Task<JsonNode> WayAsync(string key) => (await Get(lab.Viewer, $"installations/{lab.Installation(key)}/upgrade-path?targetReleaseId={lab.Release("5.2")}"))["installation"]!;
        var way = await WayAsync("unlisted");
        Assert.Equal(("insufficient_data", "unconfirmed", true, 0), (S(way["outcome"]), S(way["serverList"]), way["startUnknown"]!.GetValue<bool>(), way["unconfirmedNodes"]!.AsArray().Count));
        await lab.ConfirmServersAsync("unlisted", ["web"]);
        Assert.Equal(("at_target", "confirmed"), (S((await WayAsync("unlisted"))["outcome"]), S((await WayAsync("unlisted"))["serverList"])));

        // The same holds for the installation of another product that this one uses, and an archived one answers nothing.
        await lab.AddProductAsync("hub");
        await lab.AddReleaseAsync("h2", "hub");
        await lab.AddInstallationAsync("hub-b", "b", Servers(("hub", "h2")), "hub", confirmed: false);
        await Put(lab.Admin, Path(lab), new
        {
            releases = new[] { new { releaseId = lab.Release("5.2"), complete = true, products = new[] { new { productId = lab.Product("hub"), releaseIds = new[] { lab.Release("h2") } } } } },
            transitions = new[] { Step(lab, "5.1", "5.2") },
        }, 1);
        await Post(lab.Operator, $"installations/{lab.Installation("ready")}/links", new { usesInstallationId = lab.Installation("hub-b") });
        async Task<(string, string)> NeedAsync() => (S((await WayAsync("ready"))["outcome"]), S((await WayAsync("ready"))["paths"]![0]!["steps"]![0]!["needs"]![0]!["gap"]));
        Assert.Equal(("insufficient_data", "dependency_unconfirmed"), await NeedAsync());
        await lab.ConfirmServersAsync("hub-b", ["hub"]);
        Assert.Equal(("direct", "none"), await NeedAsync());
        await Post(lab.Admin, $"installations/{lab.Installation("hub-b")}/decommission", new { reason = "Switched off", evidence = "Letter" });
        Assert.Equal(("insufficient_data", "not_linked"), await NeedAsync());
    }

    [Fact]
    public async Task Tasks_need_a_running_campaign_and_an_export_never_starts_a_formula()
    {
        var lab = await BaseAsync();
        var plan = G((await Post(lab.Operator, $"customers/{lab.Customer("b")}/upgrade-plans", new { targetReleaseId = lab.Release("5.2") }, HttpStatusCode.Created))["summary"]!["id"]);
        var issue = await lab.AddIssueAsync("BUG-1", decisions: [("4.2", "not_affected"), ("4.9", "not_affected"), ("5.1", "not_affected"), ("5.2", "not_affected")]);
        var campaign = G((await Post(lab.Security, "campaigns", new { productId = lab.Product("app"), knownIssueId = issue, ownerRef = "Support", installationIds = new[] { lab.Installation("ready") } },
            HttpStatusCode.Created))["campaign"]!["id"]);
        await using (var db = new Npgsql.NpgsqlConnection(factory.ConnectionString))
        {
            await db.OpenAsync();
            await using var change = new Npgsql.NpgsqlCommand($"UPDATE aftory.campaigns SET status = 'verified_closed' WHERE id = '{campaign}'; UPDATE aftory.customers SET name = '=HYPERLINK(1)' WHERE id = '{lab.Customer("b")}'", db);
            Assert.Equal(2, await change.ExecuteNonQueryAsync());
        }

        await Refused(HttpStatusCode.Conflict, lab.Operator, HttpMethod.Post, $"upgrade-plans/{plan}/tasks", new
        {
            campaignId = campaign,
            lang = "en",
            steps = new[] { new { installationId = lab.Installation("ready"), fromReleaseId = lab.Release("5.1"), toReleaseId = lab.Release("5.2"), type = "update" } },
        });
        var second = G((await Post(lab.Operator, $"customers/{lab.Customer("b")}/upgrade-plans", new { targetReleaseId = lab.Release("5.2") }, HttpStatusCode.Created))["summary"]!["id"]);
        foreach (var path in new[] { $"upgrade-plans/{second}/export?format=csv", $"products/{lab.Product("app")}/upgrade-readiness/export?targetReleaseId={lab.Release("5.2")}" })
        {
            var csv = await lab.Viewer.GetStringAsync(U(path));
            Assert.Contains("HYPERLINK", csv, StringComparison.Ordinal);
            Assert.DoesNotContain(csv.Split(["\r\n", ","], StringSplitOptions.None), cell => cell.TrimStart('"').StartsWith('='));
        }
    }

    [Fact]
    public async Task Two_builds_with_one_label_are_told_apart_in_answers_plans_and_strategies()
    {
        var lab = await CreateAsync(factory);
        await lab.AddReleaseAsync("old");
        await lab.AddReleaseAsync("b2", version: "1.4.1");
        await lab.AddReleaseAsync("b3", version: "1.4.1");
        await lab.AddInstallationAsync("one", "a", Servers(("web", "b3")));
        await Put(lab.Security, Path(lab), new { releases = new[] { Needs(lab, "b2") }, transitions = new[] { Step(lab, "b3", "b2") } }, 0);

        var readiness = await ReadinessAsync(lab, "b2");
        var step = readiness["items"]![0]!["paths"]![0]!["steps"]![0]!;
        Assert.Equal(("1.4.1 (b2)", "1.4.1 (b3)", "1.4.1 (b2)"), (S(readiness["answer"]!["target"]!["versionLabel"]), S(step["from"]!["versionLabel"]), S(step["to"]!["versionLabel"])));
        var plan = G((await Post(lab.Operator, $"customers/{lab.Customer("a")}/upgrade-plans", new { targetReleaseId = lab.Release("b2") }, HttpStatusCode.Created))["summary"]!["id"]);
        Assert.Contains("1.4.1 (b3) → 1.4.1 (b2)", await lab.Viewer.GetStringAsync(U($"upgrade-plans/{plan}/export?format=html&lang=en")), StringComparison.Ordinal);

        await Put(lab.Security, $"products/{lab.Product("app")}/lifecycle-policy", new
        {
            channels = new[]
            {
                new { name = "all", isDefault = true, releases = new[] { "old", "b2", "b3" }.Select(r => new { releaseId = lab.Release(r), supportUntil = (string?)null }), allowedReleaseIds = Array.Empty<Guid>() },
            },
            exceptions = Array.Empty<object>(),
        }, 0);
        var issue = await lab.AddIssueAsync("BUG-2", decisions: [("b3", "affected"), ("b2", "fixed")]);
        var strategies = await Post(lab.Operator, "patch-strategies/preview", new { productId = lab.Product("app"), knownIssueId = issue });
        Assert.Equal("1.4.1 (b2)", S(strategies["branches"]![0]!["target"]!["label"]));
        Assert.Equal("old", S(strategies["branches"]![0]!["releases"]!.AsArray().Single(r => S(r!["releaseExternalId"]) == "old")!["versionLabel"]));
    }
}
