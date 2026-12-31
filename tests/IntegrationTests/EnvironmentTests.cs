// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using static Aftory.IntegrationTests.FleetLab;

namespace Aftory.IntegrationTests;

/// <summary>
/// Facts about the environment of installations (PSCP-182, T-UP-01, docs/115 §4) and conditions of known issues that are
/// compared with them (PSCP-183, T-KI-04, docs/114 §4.3).
/// </summary>
public class EnvironmentTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Dictionary<string, string?> Servers(params (string Name, string? Release)[] servers) => servers.ToDictionary(s => s.Name, s => s.Release);

    private static async Task<JsonNode> ItemAsync(FleetLab lab, string installation, string component) =>
        (await Get(lab.Viewer, $"installations/{lab.Installation(installation)}/environment"))["items"]!.AsArray().Single(i => S(i!["component"]!["key"]) == component)!;

    private static (string, string, string?) Of(JsonNode item) => (S(item["class"]), S(item["reason"]), item["fact"]!["value"]?.GetValue<string>());

    [Fact]
    public async Task The_dictionary_belongs_to_the_organisation_and_has_a_revision()
    {
        var lab = await CreateAsync(factory);
        var empty = await Get(lab.Viewer, "environment-components");
        Assert.Equal((0, 30, 365, 0), (N(empty["revision"]), N(empty["sourceDays"]), N(empty["declaredDays"]), empty["components"]!.AsArray().Count));
        var body = new { components = new[] { new { key = "engine", name = "Database engine", kind = "database", comparison = "dotted" } }, sourceDays = 14 };
        await Refused(HttpStatusCode.PreconditionRequired, lab.Admin, HttpMethod.Put, "environment-components", body);
        await Refused(HttpStatusCode.Forbidden, lab.Operator, HttpMethod.Put, "environment-components", body, 0);
        await Refused(HttpStatusCode.BadRequest, lab.Admin, HttpMethod.Put, "environment-components",
            new { components = new[] { new { key = "Bad key", name = "x", kind = "database", comparison = "dotted" } } }, 0, "components[0].key");
        await Refused(HttpStatusCode.BadRequest, lab.Admin, HttpMethod.Put, "environment-components",
            new { components = new[] { new { key = "a", name = "x", kind = "planet", comparison = "dotted" } } }, 0, "components[0].kind");
        var written = await Put(lab.Security, "environment-components", body, 0);
        Assert.Equal((1, 14, 365), (N(written["revision"]), N(written["sourceDays"]), N(written["declaredDays"])));
        await Refused(HttpStatusCode.PreconditionFailed, lab.Admin, HttpMethod.Put, "environment-components", body, 0);

        // Taken off and added again, it is the same component with the same facts.
        var id = G(written["components"]![0]!["id"]);
        await lab.AddInstallationAsync("one", "a", Servers(("web", null)));
        await lab.EnteredAsync("one", "engine", "15.4");
        Assert.Empty((await Put(lab.Admin, "environment-components", new { components = Array.Empty<object>() }, 1))["components"]!.AsArray());
        Assert.Empty((await Get(lab.Viewer, $"installations/{lab.Installation("one")}/environment"))["items"]!.AsArray());
        Assert.Equal(id, G((await Put(lab.Admin, "environment-components", body, 2))["components"]![0]!["id"]));
        Assert.Equal(("declared", "none", "15.4"), Of(await ItemAsync(lab, "one", "engine")));
    }

    [Fact]
    public async Task The_five_classes_are_told_apart_and_a_suspended_source_loses_its_word_at_once()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted", "system:os:listed", "queue:service:semver");
        await lab.AddInstallationAsync("one", "a", Servers(("web", null), ("db", null)));
        await lab.AddInstallationAsync("two", "a", Servers(("web", null)));
        var (cmdb, client) = await lab.EnvironmentSourceAsync("CMDB", "one");
        var (_, second) = await lab.EnvironmentSourceAsync("Script", "one");

        var view = await Get(lab.Viewer, $"installations/{lab.Installation("one")}/environment");
        Assert.Equal(["system", "engine", "queue"], view["unknown"]!.AsArray().Select(c => S(c!["key"])));
        await lab.EnteredAsync("one", "engine", "14.2");
        Assert.Equal(("declared", "none", "14.2"), Of(await ItemAsync(lab, "one", "engine")));

        Assert.Equal(1, N((await lab.SeenAsync(client, "one", "engine", "15.4"))["recorded"]));
        var item = await ItemAsync(lab, "one", "engine");
        Assert.Equal(("confirmed", "declared_differs", "15.4"), Of(item));
        Assert.Equal(("CMDB", "14.2"), (S(item["fact"]!["sourceName"]), S(item["others"]![0]!["value"])));

        await lab.SeenAsync(second, "one", "engine", "15.6");
        Assert.Equal("conflicting", S((await ItemAsync(lab, "one", "engine"))["class"]));

        await lab.SeenAsync(client, "one", "queue", "3.1.0", at: DateTimeOffset.UtcNow.AddDays(-40));
        Assert.Equal(("stale", "expired", "3.1.0"), Of(await ItemAsync(lab, "one", "queue")));

        // A server has facts of its own, next to those of the whole installation; "absent" is a value.
        await lab.SeenAsync(client, "one", "system", null, "web");
        item = await ItemAsync(lab, "one", "system");
        Assert.Equal(("confirmed", "none", null), Of(item));
        Assert.Equal((true, "web"), (item["fact"]!["absent"]!.GetValue<bool>(), S(item["nodeExternalId"])));

        await Post(lab.Admin, $"sources/{cmdb}/suspend", new { reason = "Audit" });
        Assert.Equal(("stale", "source_not_trusted", null), Of(await ItemAsync(lab, "one", "system")));
        Assert.Equal(("confirmed", "declared_differs", "15.6"), Of(await ItemAsync(lab, "one", "engine")));
        Assert.Equal(5, (await Get(lab.Viewer, $"installations/{lab.Installation("one")}/environment"))["history"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_source_speaks_only_in_its_scope_with_a_time_and_about_versions()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddInstallationAsync("one", "a", Servers(("web", null)));
        await lab.AddInstallationAsync("two", "b", Servers(("web", null)));
        var (id, client) = await lab.EnvironmentSourceAsync("CMDB", "one");
        object Items(string installation = "one", string component = "engine", string? value = "15.4", string? at = null, string? node = null, bool? absent = null) => new
        {
            schemaVersion = 1,
            items = new[] { new { installationExternalId = installation, nodeExternalId = node, componentKey = component, value, absent, observedAt = at ?? At(DateTimeOffset.UtcNow) } },
        };
        Task Bad(object body, string field) => Refused(HttpStatusCode.BadRequest, client, HttpMethod.Post, "ingest/environment", body, field: field);

        await Bad(Items("two"), "items[0].installationExternalId");
        await Bad(Items("nobody"), "items[0].installationExternalId");
        await Bad(Items(node: "db"), "items[0].nodeExternalId");
        await Bad(Items(component: "unknown"), "items[0].componentKey");
        await Bad(Items(value: new string('1', 101)), "items[0].value");
        await Bad(Items(value: "host=db.internal;password=x"), "items[0].value");
        await Bad(Items(absent: true), "items[0].value");
        await Bad(Items(at: At(DateTimeOffset.UtcNow.AddHours(1))), "items[0].observedAt");
        await Bad(new { schemaVersion = 1, items = new[] { new { installationExternalId = "one", componentKey = "engine", value = "15.4" } } }, "items[0].observedAt");
        await Bad(new { schemaVersion = 2, items = Array.Empty<object>() }, "schemaVersion");

        // The same batch again records nothing, and a source without the kind is refused.
        var same = Items(at: At(DateTimeOffset.UtcNow.AddMinutes(-3)));
        Assert.Equal((1, 0), Counts(await Post(client, "ingest/environment", same)));
        Assert.Equal((0, 1), Counts(await Post(client, "ingest/environment", same)));
        await Post(lab.Admin, $"sources/{id}/suspend", new { reason = "Audit" });
        await Refused(HttpStatusCode.Forbidden, client, HttpMethod.Post, "ingest/environment", same);
        await Refused(HttpStatusCode.Unauthorized, lab.Admin, HttpMethod.Post, "ingest/environment", same);

        await Refused(HttpStatusCode.Forbidden, lab.Viewer, HttpMethod.Post, $"installations/{lab.Installation("one")}/environment", new { items = new[] { new { componentKey = "engine", value = "1" } } });
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, $"installations/{lab.Installation("one")}/environment",
            new { items = new[] { new { componentKey = "engine", value = "1", nodeId = lab.Node("two/web") } } }, field: "items[0].nodeId");
        static (int, int) Counts(JsonNode n) => (N(n["recorded"]), N(n["unchanged"]));
    }

    private static MultipartFormDataContent Csv(string rows) => new()
    {
        { new ByteArrayContent(Encoding.UTF8.GetBytes("installation_external_id,node_external_id,component_key,version,presence,observed_at\n" + rows)), "environment", "environment.csv" },
    };

    [Fact]
    public async Task The_fourth_file_is_previewed_imported_and_changes_nothing_the_second_time()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted", "system:os:listed");
        await lab.AddInstallationAsync("one", "a", Servers(("web", null)));
        const string rows = "one,,engine,15.4,,2026-12-01T09:00:00Z\none,web,system,noble,present,\none,web,engine,,absent,\n";
        async Task<JsonNode> PreviewAsync(string text) => await Json(await lab.Admin.PostAsync(U("installation-imports"), Csv(text)), HttpStatusCode.Created);

        var preview = await PreviewAsync(rows);
        Assert.Equal((0, 3, true), (N(preview["errorCount"]), N(preview["rows"]!["new"]), preview["files"]!["environment"]!.GetValue<bool>()));
        await Post(lab.Admin, $"installation-imports/{S(preview["id"])}/commit", null, HttpStatusCode.Accepted);
        await lab.DrainAsync();
        Assert.Equal(("declared", "none", "15.4"), Of((await Get(lab.Viewer, $"installations/{lab.Installation("one")}/environment"))["items"]!.AsArray().First(i => i!["nodeId"] is null)!));
        preview = await PreviewAsync(rows);
        Assert.Equal((0, 0, 3), (N(preview["rows"]!["new"]), N(preview["rows"]!["changed"]), N(preview["rows"]!["unchanged"])));
        preview = await PreviewAsync(rows.Replace("15.4", "16.1", StringComparison.Ordinal));
        Assert.Equal("16.1", S(Assert.Single(preview["changes"]!.AsArray())!["fields"]!["version"]!["to"]));

        var wrong = await PreviewAsync("nobody,,engine,1,,\none,db,engine,1,,\none,,planet,1,,\none,,engine,=1+1,,\none,,engine,1,absent,\none,web,engine,http://db:5432,,\none,web,system,1,,2099-01-01T00:00:00Z\none,web,system,1,,\n");
        Assert.Equal(["unknown_reference", "unknown_reference", "unknown_component", "formula_prefix", "invalid_version", "version_or_absent", "duplicate", "invalid_version", "future_timestamp", "duplicate"],
            wrong["errors"]!.AsArray().Select(e => S(e!["code"])));
    }

    /// <summary>Four installations with the same faulty release and different knowledge about the database.</summary>
    [Fact]
    public async Task A_condition_puts_an_installation_out_of_scope_only_with_confirmed_data()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddReleaseAsync("4.2");
        await lab.AddReleaseAsync("4.3");
        foreach (var key in new[] { "old", "new", "said", "silent" })
        {
            await lab.AddInstallationAsync(key, key, Servers(("web", "4.2")));
        }

        var (source, client) = await lab.EnvironmentSourceAsync("CMDB", "old", "new", "said", "silent");
        await lab.SeenAsync(client, "old", "engine", "14.2");
        await lab.SeenAsync(client, "new", "engine", "16.0");
        await lab.EnteredAsync("said", "engine", "16.0");
        object When(string? from, string? below, string key = "engine") => new { componentKey = key, from, below };
        var issue = await lab.AddIssueAsync("KI-1", content: IssueContent(conditions: [When(null, "15.4")]), decisions: [("4.2", "affected"), ("4.3", "fixed")]);

        async Task<Dictionary<string, (string Group, string Reason)>> ImpactAsync() => (await Get(lab.Viewer, $"known-issues/{issue}/impact"))["items"]!.AsArray()
            .ToDictionary(i => S(i!["installationExternalId"]), i => (S(i!["group"]), S(i["reason"])));
        var impact = await ImpactAsync();
        Assert.Equal(("in_scope", "conditions_met"), impact["old"]);
        Assert.Equal(("out_of_scope", "condition_not_met"), impact["new"]);
        Assert.Equal(("possibly_in_scope", "condition_undecided"), impact["said"]);
        Assert.Equal(("possibly_in_scope", "condition_undecided"), impact["silent"]);
        var said = (await Get(lab.Viewer, $"known-issues/{issue}/impact"))["items"]!.AsArray().Single(i => S(i!["installationExternalId"]) == "said")!["conditions"]![0]!;
        Assert.Equal(("undecided", "declared_only", "16.0"), (S(said["result"]), S(said["gap"]), S(said["values"]![0])));

        // The campaign leaves that one out with the reason, and takes it back when its database is not confirmed any more.
        var campaign = G((await Post(lab.Operator, "campaigns", new { productId = lab.Product("app"), knownIssueId = issue, ownerRef = "Support" }, HttpStatusCode.Created))["campaign"]!["id"]);
        async Task<Dictionary<string, string?>> LeftOutAsync() => (await Get(lab.Viewer, $"campaigns/{campaign}"))["excluded"]!.AsArray()
            .ToDictionary(s => S(s!["installationExternalId"]), s => s!["reason"]?.GetValue<string>());
        Assert.Equal([new("new", "condition_not_met")], await LeftOutAsync());
        await lab.RunsAsync("old", "web", "4.3");
        await lab.RunsAsync("said", "web", "4.3");
        await lab.RunsAsync("silent", "web", "4.3");
        await lab.DrainAsync();
        await Post(lab.Security, $"campaigns/{campaign}/close", new { reason = "Everybody has the fix." });
        await Post(lab.Admin, $"sources/{source}/suspend", new { reason = "Audit" });
        await lab.DrainAsync();
        Assert.Empty(await LeftOutAsync());
        Assert.Equal("reopened", S((await Get(lab.Viewer, $"campaigns/{campaign}"))["campaign"]!["status"]));

        // Another condition is another revision with another answer; a component taken off the dictionary decides nothing.
        await Post(lab.Admin, $"sources/{source}/activate");
        await lab.DrainAsync();
        await Put(lab.Security, $"known-issues/{issue}", IssueContent(conditions: [When("16.0", null)]), 1);
        await Post(lab.Security, $"known-issues/{issue}/approve", ifMatch: 2);
        Assert.Equal(("in_scope", "conditions_met"), (await ImpactAsync())["new"]);
        await lab.ComponentsAsync();
        Assert.Equal(("possibly_in_scope", "condition_undecided"), (await ImpactAsync())["new"]);
        // The rest of the description can still be changed; another range of the removed component cannot be written.
        await Put(lab.Security, $"known-issues/{issue}", IssueContent("A better title", conditions: [When("16.0", null)]), 2);
        await Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Put, $"known-issues/{issue}", IssueContent(conditions: [When("15.0", null)]), 3, "conditions[0].componentKey");
        await lab.ComponentsAsync("engine:database:dotted");

        Task Bad(string field, params object[] conditions) => Refused(HttpStatusCode.BadRequest, lab.Security, HttpMethod.Post, "known-issues",
            new { productId = lab.Product("app"), externalId = "KI-9", content = IssueContent(conditions: conditions) }, field: field);
        await Bad("conditions", [.. Enumerable.Repeat(When("1", null), 6)]);
        await Bad("conditions[0].componentKey", When("1", null, "planet"));
        await Bad("conditions[0].range", When("2", "1"));
        await Bad("conditions[0].range", When(null, null));
    }

    [Fact]
    public async Task Facts_change_no_evidence_state_and_a_limited_member_sees_only_their_product()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddProductAsync("other");
        await lab.AddReleaseAsync("4.2");
        await lab.AddInstallationAsync("mine", "a", Servers(("web", "4.2")));
        await lab.AddInstallationAsync("theirs", "a", Servers(("web", null)), "other");
        var before = (await Get(lab.Viewer, "fleet"))["items"]!.ToJsonString();
        var (_, client) = await lab.EnvironmentSourceAsync("CMDB", "mine", "theirs");
        await lab.SeenAsync(client, "mine", "engine", "15.4");
        await lab.SeenAsync(client, "theirs", "engine", "15.4");
        static string Bare(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"(evaluatedAt|validUntil)\":\"[^\"]*\"", "");
        Assert.Equal(Bare(before), Bare((await Get(lab.Viewer, "fleet"))["items"]!.ToJsonString()));

        var limited = await lab.LimitedAsync("limited", Role.Operator, "app");
        Assert.Single((await Get(limited, $"installations/{lab.Installation("mine")}/environment"))["items"]!.AsArray());
        await Refused(HttpStatusCode.NotFound, limited, HttpMethod.Get, $"installations/{lab.Installation("theirs")}/environment");
        await Refused(HttpStatusCode.NotFound, limited, HttpMethod.Post, $"installations/{lab.Installation("theirs")}/environment", new { items = new[] { new { componentKey = "engine", value = "1" } } });
        Assert.Single((await Get(limited, "environment-components"))["components"]!.AsArray());
    }

    [Fact]
    public async Task Times_with_an_offset_are_kept_a_repeated_batch_is_recognised_and_an_empty_entry_is_named()
    {
        var lab = await CreateAsync(factory);
        await lab.ComponentsAsync("engine:database:dotted");
        await lab.AddReleaseAsync("4.2");
        await lab.AddInstallationAsync("a", "a", Servers(("web", "4.2")));
        var (_, source) = await lab.EnvironmentSourceAsync("CMDB", "a");
        // Seven digits after the second and another time zone, as .NET and Java write them.
        var local = DateTimeOffset.UtcNow.AddHours(-1).ToOffset(TimeSpan.FromHours(2));
        var seen = local.AddTicks(7 - (local.Ticks % 10)).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        object Batch() => new { schemaVersion = 1, items = new[] { new { installationExternalId = "a", componentKey = "engine", value = "15.1", observedAt = seen } } };
        Assert.Equal((1, 0), Counts(await Post(source, "ingest/environment", Batch())));
        Assert.Equal((0, 1), Counts(await Post(source, "ingest/environment", Batch())));
        var path = $"installations/{lab.Installation("a")}/environment";
        await Post(lab.Operator, path, new { items = new[] { new { componentKey = "engine", value = "15.1", observedAt = seen } } }, HttpStatusCode.Created);
        var issue = await lab.AddIssueAsync("KI-1", decisions: [("4.2", "affected")]);
        await Post(lab.Operator, $"known-issues/{issue}/statements",
            new { installationId = lab.Installation("a"), kind = "still_occurs", source = "Ticket 7", statedAt = seen }, HttpStatusCode.Created);

        await Refused(HttpStatusCode.BadRequest, source, HttpMethod.Post, "ingest/environment", new { schemaVersion = 1, items = new object?[] { null } }, field: "items[0].componentKey");
        await Refused(HttpStatusCode.BadRequest, lab.Operator, HttpMethod.Post, path, new { items = new object?[] { null } }, field: "items[0].componentKey");
        await Refused(HttpStatusCode.BadRequest, lab.Admin, HttpMethod.Put, "environment-components", new { components = new object?[] { null } }, 1);
        static (int, int) Counts(JsonNode n) => (N(n["recorded"]), N(n["unchanged"]));
    }
}
