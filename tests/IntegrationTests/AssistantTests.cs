// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-168 (docs/111), T-MCP-01 to T-MCP-04: an outside AI assistant reads Aftory's answers. Nothing without the
/// administrator, the names only when they said so, the same counts as the screen, never another organisation, and a record
/// of every question. The protocol itself is in <c>UnitTests/McpServerTests</c>.
/// </summary>
public partial class AiGatewayTests
{
    private const string Mcp = "/api/v1/mcp";

    private static async Task<HttpResponseMessage> SetAssistantAsync(HttpClient admin, string mode)
    {
        var now = await Expect<JsonObject>(await admin.GetAsync(U("/api/v1/assistant-access")));
        return await admin.PutAsJsonAsync(U("/api/v1/assistant-access"), new { mode, revision = now["revision"]!.GetValue<int>() });
    }

    private async Task<(HttpClient Client, string Id, string Token)> AssistantAsync(HttpClient session)
    {
        var issued = await Expect<JsonObject>(await session.PostAsJsonAsync(U("/api/v1/api-tokens"), new { name = "My assistant", scope = "assistant" }), HttpStatusCode.Created);
        var token = issued["token"]!.GetValue<string>();
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, issued["apiToken"]!["id"]!.GetValue<string>(), token);
    }

    private static Task<HttpResponseMessage> CallAssistantAsync(HttpClient client, string tool, object? arguments = null) =>
        client.PostAsJsonAsync(U(Mcp), new { jsonrpc = "2.0", id = 7, method = "tools/call", @params = new { name = tool, arguments = arguments ?? new { } } });

    private static async Task<(JsonObject? Answer, string Text)> AskAssistantAsync(HttpClient client, string tool, object? arguments = null)
    {
        var result = (await Expect<JsonObject>(await CallAssistantAsync(client, tool, arguments)))["result"]!;
        var text = result["content"]![0]!["text"]!.GetValue<string>();
        return (result["isError"]?.GetValue<bool>() == true ? null : JsonNode.Parse(text)!.AsObject(), text);
    }

    [Fact]
    public async Task T_MCP_01_nothing_is_open_until_an_administrator_turns_it_on_and_off_works_at_once()
    {
        var org = await OrgAsync();
        var admin = org.Admin.Client;
        var viewer = (await MemberAsync(org.Tenant, "vera", Role.Viewer)).Client;
        Assert.Equal("off", (await Expect<JsonObject>(await viewer.GetAsync(U("/api/v1/assistant-access"))))["mode"]!.GetValue<string>());

        // Off: not even a key. Only an administrator decides.
        var early = await admin.PostAsJsonAsync(U("/api/v1/api-tokens"), new { name = "Too early", scope = "assistant" });
        Assert.Equal("assistant_off", (await Expect<JsonObject>(early, HttpStatusCode.Conflict))["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(U("/api/v1/assistant-access"), new { mode = "names_shown", revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(U("/api/v1/assistant-access"), new { mode = "everything", revision = 0 })).StatusCode);

        await Expect<JsonObject>(await SetAssistantAsync(admin, "names_hidden"));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(U("/api/v1/assistant-access"), new { mode = "names_shown", revision = 0 })).StatusCode);
        var (assistant, _, _) = await AssistantAsync(viewer);
        // Nothing is recorded yet: no answer may read as "nobody is affected" (PSCP-170).
        Assert.StartsWith("Aftory cannot say yet", (await AskAssistantAsync(assistant, "what_needs_attention")).Answer!["answer"]!.GetValue<string>(), StringComparison.Ordinal);

        // A web page of another origin gets nothing, even with the key; the application's own address is not one.
        using (var foreign = new HttpRequestMessage(HttpMethod.Post, U(Mcp)) { Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }) })
        {
            foreign.Headers.Add("Origin", "https://elsewhere.example");
            Assert.Equal(HttpStatusCode.Forbidden, (await assistant.SendAsync(foreign)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await assistant.PostAsync(U(Mcp), new StringContent(new string(' ', 70_000)))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await assistant.GetAsync(U(Mcp))).StatusCode);

        await Expect<JsonObject>(await SetAssistantAsync(admin, "off"));
        Assert.Equal(HttpStatusCode.Forbidden, (await CallAssistantAsync(assistant, "what_needs_attention")).StatusCode);
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'assistant_access.changed'", org.Tenant));
    }

    [Fact]
    public async Task T_MCP_02_the_counts_are_the_screens_and_names_stay_inside_unless_the_administrator_shows_them()
    {
        var w = await DataWorldAsync("Northwind password=hunter2hunter2");
        var admin = w.Org.Admin.Client;
        await Expect<JsonObject>(await SetAssistantAsync(admin, "names_hidden"));
        var (assistant, _, _) = await AssistantAsync(admin);

        var screen = await AnswerAsync(admin, "affected_customers");
        var (hidden, text) = await AskAssistantAsync(assistant, "affected_customers");
        foreach (var count in new[] { "inScope", "found", "undecided" })
        {
            Assert.Equal(screen[count]!.GetValue<int>(), hidden![count]!.GetValue<int>());
        }

        Assert.Contains("nobody knows yet", hidden!["answer"]!.GetValue<string>(), StringComparison.Ordinal);
        var row = hidden["rows"]![0]!;
        Assert.StartsWith("customer-", row["customer"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.StartsWith("installation-", row["installation"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal($"https://aftory.example.test/installations/{w.NorthProd}", row["link"]!.GetValue<string>());

        // A customer known to be affected is urgent also without an alert or a campaign (PSCP-170).
        var urgent = (await AskAssistantAsync(assistant, "what_needs_attention")).Answer!;
        Assert.Equal(screen["found"]!.GetValue<int>(), urgent["affectedInstallations"]!["found"]!.GetValue<int>());
        Assert.Contains(urgent["affectedInstallations"]!["rows"]!.AsArray(), r => r!["installationId"]!.GetValue<string>() == w.NorthProd.ToString());

        // Not one name in any answer. Asking for a name the person typed returns the id, and still not the name.
        string[] names = ["Northwind", "Contoso", "north-prod", "north-old", "contoso", "Lab App", "lab-app", "cust-n", "hunter2"];
        var (found, foundText) = await AskAssistantAsync(assistant, "find_records", new { text = "northwind" });
        Assert.Contains(found!["records"]!.AsArray(), r => r!["kind"]!.GetValue<string>() == "customer" && r["id"]!.GetValue<string>() == w.Northwind.ToString());
        var answers = new List<string> { text, foundText };
        foreach (var (tool, arguments) in new (string, object)[]
        {
            ("what_needs_attention", new { }), ("installation_state", new { installationId = w.NorthProd, vulnerabilityId = Vuln }), ("stale_evidence", new { customerId = w.Northwind }),
            ("fleet_backlog", new { productId = w.Product }), ("release_assessments", new { productId = w.Product, vulnerabilityId = Vuln }), ("list_vulnerabilities", new { filter = "affected" }),
        })
        {
            var (answer, said) = await AskAssistantAsync(assistant, tool, arguments);
            Assert.True(answer is not null, $"{tool}: {said}");
            answers.Add(said);
        }

        Assert.All(answers, a => Assert.All(names, n => Assert.DoesNotContain(n, a, StringComparison.OrdinalIgnoreCase)));

        await Expect<JsonObject>(await SetAssistantAsync(admin, "names_shown"));
        var (_, shown) = await AskAssistantAsync(assistant, "affected_customers");
        Assert.Contains("Northwind", shown, StringComparison.Ordinal);
        Assert.Contains("north-prod", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task T_MCP_03_another_organisations_records_do_not_exist_and_a_wrong_question_is_explained()
    {
        var a = await DataWorldAsync();
        var b = await DataWorldAsync();
        await Expect<JsonObject>(await SetAssistantAsync(a.Org.Admin.Client, "names_shown"));
        var (assistant, _, _) = await AssistantAsync(a.Org.Admin.Client);

        var (_, all) = await AskAssistantAsync(assistant, "affected_customers");
        Assert.DoesNotContain(b.NorthProd.ToString(), all, StringComparison.Ordinal);
        foreach (var (tool, arguments) in new (string, object)[]
        {
            ("affected_customers", new { productId = b.Product }), ("installation_state", new { installationId = b.NorthProd, vulnerabilityId = Vuln }),
            ("release_assessments", new { productId = b.Product, vulnerabilityId = Vuln }), ("campaign_blockers", new { campaignId = Guid.NewGuid() }),
        })
        {
            var (answer, said) = await AskAssistantAsync(assistant, tool, arguments);
            Assert.Null(answer);
            Assert.StartsWith("No such record", said, StringComparison.Ordinal);
        }

        Assert.Contains("needs it", (await AskAssistantAsync(assistant, "installation_state", new { installationId = a.NorthProd })).Text, StringComparison.Ordinal);
        Assert.Contains("not an id", (await AskAssistantAsync(assistant, "affected_customers", new { customerId = "Northwind" })).Text, StringComparison.Ordinal);
        Assert.Contains("does not take", (await AskAssistantAsync(assistant, "affected_customers", new { sql = "SELECT 1" })).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task T_MCP_04_every_question_is_in_the_audit_without_what_the_person_typed_and_a_lost_membership_ends_it()
    {
        var org = await OrgAsync();
        var member = await MemberAsync(org.Tenant, "olga", Role.Operator);
        await Expect<JsonObject>(await SetAssistantAsync(org.Admin.Client, "names_hidden"));
        var (assistant, id, token) = await AssistantAsync(member.Client);
        await AskAssistantAsync(assistant, "find_records", new { text = "a secret takeover" });
        await AskAssistantAsync(assistant, "affected_customers", new { customerId = Guid.NewGuid() });

        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'assistant.asked' AND object_id = '{id}'", org.Tenant));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'assistant.asked' AND outcome = 'failed' AND details->>'question' = 'affected_customers'", org.Tenant));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND details::text LIKE '%takeover%'", org.Tenant));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND details::text LIKE '%{token[12..]}%'", org.Tenant));

        // At most 60 questions a minute: the assistant is told to wait instead of getting an error it would repeat.
        var refused = 0;
        for (var i = 0; i < 60; i++)
        {
            refused += (await AskAssistantAsync(assistant, "find_records", new { text = "nothing here" })).Text.StartsWith("Too many questions", StringComparison.Ordinal) ? 1 : 0;
        }

        Assert.Equal(2, refused);

        await using (var connection = new NpgsqlConnection(factory.ConnectionString))
        {
            await connection.OpenAsync();
            await using var revoke = new NpgsqlCommand($"UPDATE aftory.memberships SET status = 2 WHERE tenant_id = '{org.Tenant}' AND user_id = '{member.Id}'", connection);
            Assert.Equal(1, await revoke.ExecuteNonQueryAsync());
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await CallAssistantAsync(assistant, "find_records", new { text = "anything" })).StatusCode);
    }
}
