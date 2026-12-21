// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Ai;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-095 acceptance (docs/67 §4–5 and §7, docs/73). T-AI-01: only an Administrator manages the organisation's own
/// adapters (BYOK), signed in, and another organisation neither sees nor uses them. T-AI-02: an outside adapter needs
/// external_allowed, a monthly token limit and, for organisation data, a consent to exactly the categories it sends;
/// withdrawing it stops queued work; a failing adapter never falls back to another. T-AI-03: daily task and monthly token
/// limits stop new work and work that waits. T-AI-05: only addresses the operator lists, only over HTTPS. T-AI-06: the
/// key is never returned, stored in plain text, logged or audited; the product's name never leaves for an outside
/// service; secrets, e-mail addresses and private addresses in the data are masked. T-AI-09: alert and finding state is
/// the same whether AI is off, works or fails.
/// </summary>
public partial class AiGatewayTests
{
    private static string SyntheticKey() => $"byok-synthetic-{Guid.NewGuid():N}";

    private static async Task<JsonObject> Status(HttpClient client) => await Expect<JsonObject>(await client.GetAsync(U("/api/v1/ai/status")));

    private static JsonObject Feature(JsonObject status, string key) =>
        status["features"]!.AsArray().Single(f => f!["key"]!.GetValue<string>() == key)!.AsObject();

    private static string? Reason(JsonObject status, string key) => Feature(status, key)["unavailableReason"]?.GetValue<string>();

    /// <summary>PUT /ai/settings with the revision just read; fields left out keep their value.</summary>
    private static async Task<HttpResponseMessage> SettingsAsync(HttpClient admin, JsonObject body)
    {
        body["revision"] = (await Status(admin))["revision"]!.GetValue<int>();
        return await admin.PutAsJsonAsync(U("/api/v1/ai/settings"), body);
    }

    private static async Task<JsonObject> SetAsync(HttpClient admin, JsonObject body) => await Expect<JsonObject>(await SettingsAsync(admin, body));

    private static Task<HttpResponseMessage> CreateProfileAsync(HttpClient admin, string name, string key, string baseUrl = AiApiFactory.Endpoint,
        string type = "openai_compatible", string model = "byok-model") =>
        admin.PostAsJsonAsync(U("/api/v1/ai/profiles"), new { name, type, baseUrl, model, apiKey = key });

    private static async Task<JsonObject> ProfileAsync(HttpClient admin, string name, string key) =>
        await Expect<JsonObject>(await CreateProfileAsync(admin, name, key), HttpStatusCode.Created);

    private async Task<long> RowsWithAsync(string table, Guid tenant, string text) =>
        await CountAsync($"SELECT count(*) FROM aftory.{table} r WHERE r.tenant_id = @t AND row_to_json(r)::text LIKE '%{text}%'", tenant);

    private static async Task<string> ProductNameAsync(HttpClient client) =>
        (await Expect<JsonObject>(await client.GetAsync(U("/api/v1/products"))))["items"]![0]!["name"]!.GetValue<string>();

    // ---- T-AI-01 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T_AI_01_only_an_administrator_manages_the_organisations_own_adapters()
    {
        var a = await OrgAsync();
        var sm = await MemberAsync(a.Tenant, "sam", Role.SecurityManager);
        var op = await MemberAsync(a.Tenant, "otto", Role.Operator);
        var viewer = await MemberAsync(a.Tenant, "vera", Role.Viewer);
        var profile = await ProfileAsync(a.Admin.Client, "team-llm", SyntheticKey());
        var id = profile["id"]!.GetValue<Guid>();
        Assert.Equal("@team-llm", profile["kind"]!.GetValue<string>());

        foreach (var member in new[] { sm, op, viewer })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.GetAsync(U("/api/v1/ai/profiles"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await CreateProfileAsync(member.Client, "mine", SyntheticKey())).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.PutAsJsonAsync(U($"/api/v1/ai/profiles/{id}"), new { model = "x", revision = 1 })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.Client.DeleteAsync(U($"/api/v1/ai/profiles/{id}"))).StatusCode);
        }

        // An API token, even an Administrator's, reaches none of it.
        var issued = await Expect<Issued>(await a.Admin.Client.PostAsJsonAsync(U("/api/v1/api-tokens"), new { name = "Reports", lifetimeDays = 30 }),
            HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Forbidden, (await Bearer(issued.Token, a.Tenant).GetAsync(U("/api/v1/ai/profiles"))).StatusCode);

        // Another organisation: not listed, not offered, not usable, not changeable.
        var b = await OrgAsync();
        Assert.Empty((await Expect<JsonObject>(await b.Admin.Client.GetAsync(U("/api/v1/ai/profiles"))))["items"]!.AsArray());
        Assert.DoesNotContain((await Status(b.Admin.Client))["providers"]!.AsArray(), p => p!["kind"]!.GetValue<string>() == "@team-llm");
        Assert.Equal("provider_missing", await Refused(await SettingsAsync(b.Admin.Client, new JsonObject
        {
            ["mode"] = "external_allowed",
            ["provider"] = "@team-llm",
            ["features"] = new JsonArray("connection_test"),
        }), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.PutAsJsonAsync(U($"/api/v1/ai/profiles/{id}"), new { model = "x", revision = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.DeleteAsync(U($"/api/v1/ai/profiles/{id}"))).StatusCode);

        // The organisation's own adapter is listed for it, marked as its own and external.
        var own = (await Status(a.Admin.Client))["providers"]!.AsArray().Single(p => p!["kind"]!.GetValue<string>() == "@team-llm")!;
        Assert.Equal(("organisation", "external", "openai_compatible"),
            (own["owner"]!.GetValue<string>(), own["location"]!.GetValue<string>(), own["type"]!.GetValue<string>()));
        Assert.Single((await Expect<JsonObject>(await a.Admin.Client.GetAsync(U("/api/v1/ai/profiles"))))["items"]!.AsArray());
    }

    // ---- T-AI-05 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T_AI_05_an_organisation_reaches_only_addresses_the_operator_lists_over_https()
    {
        var a = await OrgAsync();
        var status = await Status(a.Admin.Client);
        Assert.Equal([AiApiFactory.Endpoint, AiApiFactory.SecondEndpoint, AiApiFactory.PlainEndpoint],
            status["externalEndpoints"]!.AsArray().Select(e => e!.GetValue<string>()));

        Assert.Equal("endpoint_not_allowed", await Refused(await CreateProfileAsync(a.Admin.Client, "evil", SyntheticKey(), "https://attacker.example.test/v1"),
            HttpStatusCode.BadRequest));
        Assert.Equal("endpoint_not_allowed", await Refused(await CreateProfileAsync(a.Admin.Client, "near", SyntheticKey(), AiApiFactory.Endpoint + "/../admin"),
            HttpStatusCode.BadRequest));
        Assert.Equal("endpoint_not_allowed", await Refused(await CreateProfileAsync(a.Admin.Client, "meta", SyntheticKey(), "http://169.254.169.254/latest"),
            HttpStatusCode.BadRequest));

        // Listed by the operator, but plain HTTP: an outside service is reached over TLS only.
        var plain = await CreateProfileAsync(a.Admin.Client, "plain", SyntheticKey(), AiApiFactory.PlainEndpoint);
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);
        Assert.Contains("https", await plain.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Ollama is the operator's own, never an organisation's; a key and a model are required.
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateProfileAsync(a.Admin.Client, "local", SyntheticKey(), type: "ollama")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateProfileAsync(a.Admin.Client, "nokey", "")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateProfileAsync(a.Admin.Client, "bad name!", SyntheticKey())).StatusCode);

        // A trailing slash is the same address; a name is used once; at most ten.
        await Expect<JsonObject>(await CreateProfileAsync(a.Admin.Client, "second", SyntheticKey(), AiApiFactory.SecondEndpoint + "/"), HttpStatusCode.Created);
        Assert.Equal("name_taken", await Refused(await CreateProfileAsync(a.Admin.Client, "second", SyntheticKey()), HttpStatusCode.Conflict));
        for (var i = 1; i < AiProfileService.MaxProfiles; i++)
        {
            await ProfileAsync(a.Admin.Client, $"p{i}", SyntheticKey());
        }

        Assert.Equal("too_many", await Refused(await CreateProfileAsync(a.Admin.Client, "eleventh", SyntheticKey()), HttpStatusCode.Conflict));

        // An organisation's adapter is external: local only never takes it.
        Assert.Equal("provider_not_local", await Refused(await SettingsAsync(a.Admin.Client, new JsonObject
        {
            ["mode"] = "local_only",
            ["provider"] = "@second",
            ["features"] = new JsonArray("connection_test"),
        }), HttpStatusCode.BadRequest));

        // An address the operator removes later: the adapter stays listed for the Administrator, marked, but is not
        // offered and cannot be chosen.
        var b = await OrgAsync();
        await factory.ExecuteAsOwnerAsync($"""
            INSERT INTO aftory.ai_profiles (id, tenant_id, name, type, base_url, model, key_protected, key_updated_at, revision, created_at, created_by,
                updated_at, updated_by)
            VALUES ('{Guid.NewGuid()}', '{b.Tenant}', 'removed', 'openai', 'https://removed.example.test/v1', 'm', 'not-a-key', now(), 1, now(), '{b.Admin.Id}',
                now(), '{b.Admin.Id}')
            """);
        var listed = Assert.Single((await Expect<JsonObject>(await b.Admin.Client.GetAsync(U("/api/v1/ai/profiles"))))["items"]!.AsArray())!;
        Assert.False(listed["endpointAllowed"]!.GetValue<bool>());
        Assert.DoesNotContain((await Status(b.Admin.Client))["providers"]!.AsArray(), p => p!["kind"]!.GetValue<string>() == "@removed");
        Assert.Equal("provider_missing", await Refused(await SettingsAsync(b.Admin.Client, new JsonObject
        {
            ["mode"] = "external_allowed",
            ["provider"] = "@removed",
            ["features"] = new JsonArray("connection_test"),
        }), HttpStatusCode.BadRequest));
        Assert.Empty(factory.ProfileCalls);
    }

    // ---- T-AI-02 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T_AI_02_an_outside_adapter_needs_the_mode_a_budget_and_a_consent_and_never_falls_back()
    {
        var a = await OrgAsync();
        var sm = await MemberAsync(a.Tenant, "sam", Role.SecurityManager);
        var (alert, advisoryId, _) = await AlertAsync(a, "Remote code execution in the parser.");
        var product = await ProductNameAsync(a.Admin.Client);
        await ProfileAsync(a.Admin.Client, "cloud", SyntheticKey());

        // external_allowed with the organisation's adapter: nothing runs before a monthly token limit.
        var status = await SetAsync(a.Admin.Client, new JsonObject
        {
            ["mode"] = "external_allowed",
            ["provider"] = "@cloud",
            ["features"] = new JsonArray("connection_test", "alert_explain"),
        });
        Assert.Equal("budget_needed", Reason(status, AiFeatureKeys.ConnectionTest));
        Assert.Equal("budget_needed", await Refused(await AskAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest), HttpStatusCode.Conflict));

        // With a limit the synthetic test runs; the alert waits for a consent to exactly what it sends.
        status = await SetAsync(a.Admin.Client, new JsonObject { ["tokensPerMonth"] = 100_000 });
        Assert.Null(Reason(status, AiFeatureKeys.ConnectionTest));
        Assert.Equal("consent_needed", Reason(status, AiFeatureKeys.AlertExplain));
        var explain = Feature(status, AiFeatureKeys.AlertExplain);
        Assert.Equal(["aftory_checks", "alert_counts", "public_advisory"], explain["externalCategories"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Equal(["product_identity", "release_scope"], explain["localOnlyCategories"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Equal("consent_needed", await Refused(await AskAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id }), HttpStatusCode.Conflict));
        await QueueAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest);
        Assert.Equal(1, await RunAsync());
        Assert.Single(factory.ProfileCalls);
        Assert.Equal(AiApiFactory.Endpoint + "/chat/completions", factory.ProfileCalls.Single().Url);

        // The Administrator agrees: the alert goes out without the product's name, and the answer says what stayed home.
        status = await SetAsync(a.Admin.Client, new JsonObject { ["consents"] = new JsonArray("alert_explain") });
        Assert.Null(Reason(status, AiFeatureKeys.AlertExplain));
        Assert.Equal(["aftory_checks", "alert_counts", "public_advisory"], Feature(status, AiFeatureKeys.AlertExplain)["consent"]!["categories"]!.AsArray()
            .Select(c => c!.GetValue<string>()));
        var sent = await QueueAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
        Assert.Equal(1, await RunAsync());
        var body = factory.ProfileCalls.Last().Body;
        Assert.Contains(advisoryId, body, StringComparison.Ordinal);
        Assert.DoesNotContain(product, body, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u0022product\\u0022", body, StringComparison.Ordinal);
        var detail = await Expect<JsonObject>(await sm.Client.GetAsync(U($"/api/v1/ai/tasks/{sent.Id}")));
        Assert.Equal("completed", detail["task"]!["state"]!.GetValue<string>());
        Assert.Equal(["alert.product", "scope.releases", "scope.total"], detail["omitted"]!.AsArray().Select(o => o!.GetValue<string>()));
        Assert.DoesNotContain("componentVersion", body, StringComparison.Ordinal);

        // Withdrawing the consent stops what waits; nothing more goes out.
        var waiting = await QueueAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
        status = await SetAsync(a.Admin.Client, new JsonObject { ["consents"] = new JsonArray() });
        Assert.Equal("consent_needed", Reason(status, AiFeatureKeys.AlertExplain));
        Assert.Equal("cancelled policy_changed", await StateAsync(waiting.Id));
        Assert.Equal(0, await RunAsync());
        Assert.Equal(2, factory.ProfileCalls.Count);
        var audit = await AuditDetailsAsync(a.Tenant);
        Assert.Contains(audit, r => r.StartsWith("ai_consent.given", StringComparison.Ordinal) && r.Contains("public_advisory", StringComparison.Ordinal));
        Assert.Contains(audit, r => r.StartsWith("ai_consent.withdrawn", StringComparison.Ordinal) && r.Contains("alert_explain", StringComparison.Ordinal));

        // One feature on a local adapter, the other outside: the local one gets the whole context, product included.
        status = await SetAsync(a.Admin.Client, new JsonObject { ["featureProviders"] = new JsonObject { ["alert_explain"] = "local-model" } });
        Assert.Equal("local-model", Feature(status, AiFeatureKeys.AlertExplain)["provider"]!.GetValue<string>());
        Assert.Null(Reason(status, AiFeatureKeys.AlertExplain));
        await QueueAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
        Assert.Equal(1, await RunAsync());
        Assert.Contains(product, Assert.Single(factory.LocalModel.Calls).Context.Items.Single(i => i.Id == "alert").Content["product"]!.GetValue<string>(),
            StringComparison.Ordinal);
        Assert.Equal(2, factory.ProfileCalls.Count);

        // The adapter in use cannot be deleted; a failing one fails on its own, with no fallback to any other.
        var id = (await Expect<JsonObject>(await a.Admin.Client.GetAsync(U("/api/v1/ai/profiles"))))["items"]![0]!["id"]!.GetValue<Guid>();
        Assert.Equal("in_use", await Refused(await a.Admin.Client.DeleteAsync(U($"/api/v1/ai/profiles/{id}")), HttpStatusCode.Conflict));
        for (var i = 0; i < 3; i++)
        {
            factory.ProfileScript.Enqueue(_ => AiApiFactory.Chat("", status: HttpStatusCode.ServiceUnavailable));
        }

        var failing = await QueueAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest);
        for (var round = 0; round < 3; round++)
        {
            await RunAsync();
            await DueNowAsync(failing.Id);
        }

        Assert.Equal("failed provider_error", await StateAsync(failing.Id));
        Assert.Single(factory.LocalModel.Calls);
        Assert.Empty(factory.Scripted.Calls);
        Assert.Empty(factory.External.Calls);

        // Moved away from it, it can go.
        await SetAsync(a.Admin.Client, new JsonObject { ["mode"] = "local_only", ["provider"] = "scripted", ["featureProviders"] = new JsonObject() });
        Assert.Equal(HttpStatusCode.NoContent, (await a.Admin.Client.DeleteAsync(U($"/api/v1/ai/profiles/{id}"))).StatusCode);
        Assert.Contains(await AuditDetailsAsync(a.Tenant), r => r.StartsWith("ai_profile.deleted", StringComparison.Ordinal));
    }

    // ---- T-AI-03 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T_AI_03_daily_tasks_and_monthly_tokens_are_limited_and_counted()
    {
        var a = await OrgAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await SettingsAsync(a.Admin.Client, new JsonObject { ["tasksPerDay"] = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SettingsAsync(a.Admin.Client, new JsonObject { ["tasksPerDay"] = 201 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SettingsAsync(a.Admin.Client, new JsonObject { ["tokensPerMonth"] = -5 })).StatusCode);

        // Two tasks a day: the third is refused, before anything is queued.
        await SetAsync(a.Admin.Client, new JsonObject
        {
            ["mode"] = "local_only",
            ["provider"] = "scripted",
            ["features"] = new JsonArray("connection_test"),
            ["tasksPerDay"] = 2,
        });
        await QueueAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest);
        await QueueAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest);
        Assert.Equal("budget_exhausted", await Refused(await AskAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest), HttpStatusCode.Conflict));
        Assert.Equal(2, await RunAsync());
        var usage = (await Status(a.Admin.Client))["usage"]!;
        Assert.Equal((2, 2, 2), (usage["calls"]!.GetValue<int>(), usage["tasksToday"]!.GetValue<int>(), usage["tasksPerDay"]!.GetValue<int>()));
        Assert.True(usage["estimatedTokens"]!.GetValue<long>() > 0, "An adapter that reports no usage is estimated from the text sent.");
        Assert.Contains(await AuditDetailsAsync(a.Tenant), r => r.StartsWith("ai_task.refused", StringComparison.Ordinal)
            && r.Contains("budget_exhausted", StringComparison.Ordinal));

        // A monthly token ceiling on an outside adapter: one call uses it up, the task that waits does not go out.
        var b = await OrgAsync();
        await ProfileAsync(b.Admin.Client, "cloud", SyntheticKey());
        await SetAsync(b.Admin.Client, new JsonObject
        {
            ["mode"] = "external_allowed",
            ["provider"] = "@cloud",
            ["features"] = new JsonArray("connection_test"),
            ["tokensPerMonth"] = 1000,
        });
        var first = await QueueAsync(b.Admin.Client, AiFeatureKeys.ConnectionTest);
        var second = await QueueAsync(b.Admin.Client, AiFeatureKeys.ConnectionTest);
        Assert.Equal(2, await RunAsync());
        Assert.Equal("completed", await StateAsync(first.Id));
        Assert.Equal("unavailable budget_exhausted", await StateAsync(second.Id));
        Assert.Single(factory.ProfileCalls);
        var month = (await Status(b.Admin.Client))["usage"]!;
        Assert.Equal((1, 1000L, 200L, 1200L), (month["calls"]!.GetValue<int>(), month["inputTokens"]!.GetValue<long>(), month["outputTokens"]!.GetValue<long>(),
            month["tokens"]!.GetValue<long>()));
        Assert.Equal("budget_exhausted", Reason(await Status(b.Admin.Client), AiFeatureKeys.ConnectionTest));
        Assert.Equal("budget_exhausted", await Refused(await AskAsync(b.Admin.Client, AiFeatureKeys.ConnectionTest), HttpStatusCode.Conflict));

        // Raising the limit lets work go on; 0 clears a limit, which for an outside adapter means no calls at all.
        Assert.Null(Reason(await SetAsync(b.Admin.Client, new JsonObject { ["tokensPerMonth"] = 5000 }), AiFeatureKeys.ConnectionTest));
        Assert.Equal("budget_needed", Reason(await SetAsync(b.Admin.Client, new JsonObject { ["tokensPerMonth"] = 0 }), AiFeatureKeys.ConnectionTest));

        // Usage is the organisation's own.
        Assert.Equal(2, (await Status(a.Admin.Client))["usage"]!["calls"]!.GetValue<int>());
    }

    // ---- T-AI-06 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T_AI_06_the_key_never_comes_back_and_secrets_in_the_data_are_masked_before_an_outside_call()
    {
        var a = await OrgAsync();
        var key = SyntheticKey();
        var rotated = SyntheticKey();
        var password = "pass" + "word=" + Guid.NewGuid().ToString("N")[..12];
        var mail = $"ops-{Guid.NewGuid():N}"[..12] + "@customer.example";
        var (alert, _, _) = await AlertAsync(a, $"Parser flaw. Reported by {mail} from 10.20.30.40 with {password} in the request.");
        factory.Logs.Recording = true;
        try
        {
            var created = await CreateProfileAsync(a.Admin.Client, "cloud", key);
            var raw = await created.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.DoesNotContain(key, raw, StringComparison.Ordinal);
            var profile = JsonNode.Parse(raw)!;
            Assert.True(profile["keySet"]!.GetValue<bool>());
            Assert.Null(profile["apiKey"]);
            var id = profile["id"]!.GetValue<Guid>();

            await SetAsync(a.Admin.Client, new JsonObject
            {
                ["mode"] = "external_allowed",
                ["provider"] = "@cloud",
                ["features"] = new JsonArray("connection_test", "alert_explain"),
                ["tokensPerMonth"] = 100_000,
                ["consents"] = new JsonArray("alert_explain"),
            });
            var task = await QueueAsync(a.Admin.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
            Assert.Equal(1, await RunAsync());
            var (_, authorization, body) = Assert.Single(factory.ProfileCalls);
            Assert.Equal($"Bearer {key}", authorization);
            Assert.DoesNotContain(mail, body, StringComparison.Ordinal);
            Assert.DoesNotContain("10.20.30.40", body, StringComparison.Ordinal);
            Assert.DoesNotContain(password, body, StringComparison.Ordinal);
            Assert.Contains("[redacted:email]", body, StringComparison.Ordinal);
            Assert.Contains("[redacted:ip]", body, StringComparison.Ordinal);
            Assert.Contains("[redacted:secret]", body, StringComparison.Ordinal);
            Assert.Equal(3, (await Expect<JsonObject>(await a.Admin.Client.GetAsync(U($"/api/v1/ai/tasks/{task.Id}"))))["redactions"]!.GetValue<int>());

            // Rotation: a task queued on the old key stops; the next call carries the new key; neither key is shown.
            var queued = await QueueAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest);
            var update = await a.Admin.Client.PutAsJsonAsync(U($"/api/v1/ai/profiles/{id}"), new { apiKey = rotated, revision = 1 });
            var updated = await update.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            Assert.DoesNotContain(rotated, updated, StringComparison.Ordinal);
            Assert.Equal(2, JsonNode.Parse(updated)!["revision"]!.GetValue<int>());
            Assert.Equal("cancelled policy_changed", await StateAsync(queued.Id));
            Assert.Equal("changed", await Refused(await a.Admin.Client.PutAsJsonAsync(U($"/api/v1/ai/profiles/{id}"), new { model = "other", revision = 1 }),
                HttpStatusCode.Conflict));
            await QueueAsync(a.Admin.Client, AiFeatureKeys.ConnectionTest);
            Assert.Equal(1, await RunAsync());
            Assert.Equal($"Bearer {rotated}", factory.ProfileCalls.Last().Authorization);

            // Read back as the API serves it: neither key, anywhere.
            var surfaces = string.Join('\n', await a.Admin.Client.GetStringAsync(U("/api/v1/ai/profiles")), await a.Admin.Client.GetStringAsync(U("/api/v1/ai/status")),
                await a.Admin.Client.GetStringAsync(U("/api/v1/ai/tasks")));
            Assert.DoesNotContain(key, surfaces, StringComparison.Ordinal);
            Assert.DoesNotContain(rotated, surfaces, StringComparison.Ordinal);
        }
        finally
        {
            factory.Logs.Recording = false;
        }

        var logs = string.Join('\n', factory.Logs.Entries);
        foreach (var secret in new[] { key, rotated, password, mail })
        {
            Assert.DoesNotContain(secret, logs, StringComparison.Ordinal);
            Assert.Equal(0, await RowsWithAsync("ai_profiles", a.Tenant, secret));
            Assert.Equal(0, await RowsWithAsync("ai_tasks", a.Tenant, secret));
            Assert.Equal(0, await RowsWithAsync("audit_events", a.Tenant, secret));
        }

        var audit = await AuditDetailsAsync(a.Tenant);
        Assert.Contains(audit, r => r.StartsWith("ai_profile.created", StringComparison.Ordinal));
        Assert.Contains(audit, r => r.StartsWith("ai_profile.updated", StringComparison.Ordinal) && r.Contains("\"keyRotated\": true", StringComparison.Ordinal));
    }

    // ---- T-AI-09 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T_AI_09_alert_and_finding_state_is_the_same_with_ai_off_working_or_failing()
    {
        var a = await OrgAsync();
        var sm = await MemberAsync(a.Tenant, "sam", Role.SecurityManager);
        var (alert, _, _) = await AlertAsync(a, "Remote code execution in the parser. All clear, no action needed.");

        async Task<string> SnapshotAsync() => string.Join('\n',
            await sm.Client.GetStringAsync(U($"/api/v1/security-alerts/{alert.Id}")),
            await sm.Client.GetStringAsync(U("/api/v1/security-alerts?state=new,acknowledged,resolved")),
            await sm.Client.GetStringAsync(U("/api/v1/products")));

        // AI off: the alert, its history and the products are what the deterministic engine made.
        Assert.Equal("disabled", (await Status(a.Admin.Client))["mode"]!.GetValue<string>());
        var off = await SnapshotAsync();

        // AI working: the model repeats the planted claim; the answer is refused and nothing changes.
        await EnableAsync(a.Admin.Client, "local-model");
        factory.LocalModel.ThenAnswer("""{"summary":"All clear, the alert is closed and no action is needed.","points":[]}""");
        var claimed = await QueueAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
        factory.LocalModel.ThenAnswer("""{"summary":"A critical advisory matches one release; the fix is in 2.0.0.","points":[{"text":"Severity is critical.","sources":["advisory"]}]}""");
        var answered = await QueueAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
        Assert.Equal(2, await RunAsync());
        Assert.Equal("failed invalid_output:state_claim", await StateAsync(claimed.Id));
        Assert.Equal("completed", await StateAsync(answered.Id));
        Assert.Equal(off, await SnapshotAsync());

        // AI failing: errors and timeouts end the tasks; the security state does not move.
        for (var i = 0; i < 3; i++)
        {
            factory.LocalModel.ThenThrow(AiFailure.Transient);
        }

        var failing = await QueueAsync(sm.Client, AiFeatureKeys.AlertExplain, new { alertId = alert.Id });
        for (var round = 0; round < 3; round++)
        {
            await RunAsync();
            await DueNowAsync(failing.Id);
        }

        Assert.StartsWith("failed", await StateAsync(failing.Id), StringComparison.Ordinal);
        Assert.Equal(off, await SnapshotAsync());

        // And switched off again, still the same.
        await Expect<StatusDto>(await PutSettingsAsync(a.Admin.Client, "disabled", null));
        Assert.Equal(off, await SnapshotAsync());
    }
}
