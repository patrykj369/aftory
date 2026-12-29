// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Api.Http;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Assistant;
using Microsoft.AspNetCore.Http;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-168 (docs/111 §5), T-MCP-05: the protocol an AI assistant speaks to Aftory, the stateless revision and the ones
/// that begin with <c>initialize</c>, and what a name becomes when the organisation keeps names to itself.
/// </summary>
public class McpServerTests
{
    private const string Meta = """{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}""";

    private static Task<AssistantAnswer?> Ask(string name, JsonElement? arguments) => Task.FromResult(name switch
    {
        "find_records" => new AssistantAnswer(new JsonObject { ["answer"] = "Zażółć <1>" }),
        "stale_evidence" => new AssistantAnswer(null, "productId: not an id."),
        _ => null,
    });

    private static Task<McpReply> SendAsync(string body, params (string Name, string Value)[] headers)
    {
        var context = new DefaultHttpContext();
        foreach (var (name, value) in headers)
        {
            context.Request.Headers[name] = value;
        }

        return McpServer.HandleAsync(Encoding.UTF8.GetBytes(body), context.Request.Headers, "How to read it.", Ask);
    }

    private static Task<McpReply> ModernAsync(string method, string parameters = "", string? name = null, string? header = null, string version = McpServer.Modern) =>
        SendAsync($$"""{"jsonrpc":"2.0","id":"a","method":"{{method}}","params":{ {{parameters}} "_meta":{{Meta}} } }""",
            [("MCP-Protocol-Version", version), ("Mcp-Method", header ?? method), .. name is null ? Array.Empty<(string, string)>() : [("Mcp-Name", name)]]);

    private static int Code(McpReply reply) => reply.Body!["error"]!["code"]!.GetValue<int>();

    [Theory]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-03-26", "2025-03-26")]
    [InlineData("2024-01-01", "2025-11-25")]
    public async Task An_assistant_that_begins_with_initialize_gets_a_revision_both_know(string asked, string given)
    {
        var reply = await SendAsync($$"""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"{{asked}}","capabilities":{},"clientInfo":{"name":"x","version":"1"} } }""");
        Assert.Equal(200, reply.Status);
        Assert.Equal(given, reply.Body!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("How to read it.", reply.Body["result"]!["instructions"]!.GetValue<string>());
        Assert.Equal(0, reply.Body["id"]!.GetValue<int>());

        Assert.Equal(new McpReply(202, null), await SendAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        var list = await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", ("MCP-Protocol-Version", given));
        Assert.Equal(AssistantTools.All.Count, list.Body!["result"]!["tools"]!.AsArray().Count);
        Assert.Null(list.Body["result"]!["resultType"]);
        Assert.Equal(200, (await SendAsync("""{"jsonrpc":"2.0","id":2,"method":"ping"}""")).Status);
    }

    [Fact]
    public async Task The_stateless_revision_is_served_without_a_handshake()
    {
        var found = await ModernAsync("server/discover");
        Assert.Equal(200, found.Status);
        Assert.Contains(found.Body!["result"]!["supportedVersions"]!.AsArray(), v => v!.GetValue<string>() == McpServer.Modern);
        Assert.Equal("complete", found.Body["result"]!["resultType"]!.GetValue<string>());
        Assert.Equal("private", found.Body["result"]!["cacheScope"]!.GetValue<string>());

        var answer = await ModernAsync("tools/call", "\"name\":\"find_records\",\"arguments\":{},", "find_records");
        Assert.Equal("""{"answer":"Zażółć <1>"}""", answer.Body!["result"]!["content"]![0]!["text"]!.GetValue<string>());
        var encoded = $"=?base64?{Convert.ToBase64String("find_records"u8)}?=";
        Assert.Equal(200, (await ModernAsync("tools/call", "\"name\":\"find_records\",", encoded)).Status);

        var unknown = await ModernAsync("resources/list");
        Assert.Equal((404, -32601), (unknown.Status, Code(unknown)));
    }

    [Fact]
    public async Task Headers_that_say_something_else_than_the_message_are_refused()
    {
        foreach (var reply in new[]
        {
            await ModernAsync("tools/list", header: "tools/call"),
            await ModernAsync("tools/list", version: "2025-11-25"),
            await ModernAsync("tools/call", "\"name\":\"find_records\",", "stale_evidence"),
            await ModernAsync("tools/call", "\"name\":\"find_records\","),
        })
        {
            Assert.Equal((400, -32020), (reply.Status, Code(reply)));
        }

        var noMeta = await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", ("MCP-Protocol-Version", McpServer.Modern));
        Assert.Equal((400, -32602), (noMeta.Status, Code(noMeta)));
        var future = await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", ("MCP-Protocol-Version", "2031-01-01"));
        Assert.Equal((400, -32022), (future.Status, Code(future)));
        Assert.Contains(future.Body!["error"]!["data"]!["supported"]!.AsArray(), v => v!.GetValue<string>() == McpServer.Modern);
    }

    [Fact]
    public async Task Rubbish_is_an_error_and_a_wrong_question_is_an_answer_the_model_can_act_on()
    {
        Assert.Equal((400, -32700), ((await SendAsync("{")).Status, Code(await SendAsync("{"))));
        foreach (var body in new[] { "[]", "1", "{}", """{"jsonrpc":"1.0","id":1,"method":"ping"}""", """{"jsonrpc":"2.0","id":null,"method":"ping"}""", """{"jsonrpc":"2.0","id":{},"method":"ping"}""" })
        {
            var reply = await SendAsync(body);
            Assert.Equal((400, -32600), (reply.Status, Code(reply)));
        }

        var wrong = await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"stale_evidence","arguments":{"productId":"x"} } }""");
        Assert.True(wrong.Body!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("productId: not an id.", wrong.Body["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(-32602, Code(await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"delete_everything"} }""")));
        Assert.Equal(-32601, Code(await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"sampling/createMessage"}""")));
    }

    [Fact]
    public async Task Every_tool_says_it_only_reads_and_takes_nothing_it_does_not_name()
    {
        var tools = (await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""")).Body!["result"]!["tools"]!.AsArray();
        Assert.All(tools, t =>
        {
            Assert.True(t!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
            Assert.False(t["inputSchema"]!["additionalProperties"]!.GetValue<bool>());
            Assert.Matches("^[a-z_]{3,64}$", t["name"]!.GetValue<string>());
        });
    }

    [Theory]
    [InlineData("installation_state", """{"installationId":"0b0f3a52-55e2-4c55-9d43-6a7f3a4a1c11"}""", "vulnerabilityId: this question needs it.")]
    [InlineData("affected_customers", """{"customerId":"customer-7KQ2MRTX"}""", "customerId: not an id")]
    [InlineData("affected_customers", """{"sql":"x"}""", "sql: affected_customers does not take it.")]
    [InlineData("list_vulnerabilities", """{"filter":"everything"}""", "filter: one of")]
    [InlineData("find_records", """{"text":["a"]}""", "text: text of at most")]
    [InlineData("find_records", """["a"]""", "The arguments must be an object.")]
    public void A_wrong_argument_is_refused_with_words(string tool, string arguments, string problem)
    {
        using var json = JsonDocument.Parse(arguments);
        Assert.StartsWith(problem, AssistantTools.Read(AssistantTools.All.Single(t => t.Name == tool), json.RootElement).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Hidden_names_are_codes_that_stay_and_an_unknown_field_is_left_out()
    {
        var hidden = new AssistantNames(AssistantMode.NamesHidden, "key-1");
        var code = hidden.Field("customer", "Northwind Ltd");
        Assert.Matches("^customer-[A-Z2-9]{8}$", code);
        Assert.Equal(code, hidden.Name("customer", "Northwind Ltd"));
        Assert.NotEqual(code, hidden.Name("customer", "Northwind"));
        Assert.NotEqual(code, new AssistantNames(AssistantMode.NamesHidden, "key-2").Name("customer", "Northwind Ltd"));
        Assert.StartsWith("record-", hidden.Name("team", "Red team"), StringComparison.Ordinal);

        Assert.Equal("affected", hidden.Field("state", "affected"));
        Assert.Equal("CVE-2026-1", hidden.Name("vulnerability", "CVE-2026-1"));
        Assert.Null(hidden.Field("somethingNew", "Northwind Ltd"));
        Assert.Null(hidden.Field("customer", ""));

        Assert.Equal("Northwind Ltd", new AssistantNames(AssistantMode.NamesShown, "key-1").Field("somethingNew", "Northwind Ltd"));
        Assert.DoesNotContain("hunter2", new AssistantNames(AssistantMode.NamesShown, "key-1").Name("customer", "North password=hunter2hunter2"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2.4.1", "2.4.1")]
    [InlineData("v3.0-rc.2", "v3.0-rc.2")]
    [InlineData("desk (2.4.1), agent (1.0)", "2.4.1, 1.0")]
    public void A_version_number_is_kept(string value, string kept) => Assert.Equal(kept, new AssistantNames(AssistantMode.NamesHidden, "k").Field("release", value));

    [Theory]
    [InlineData("2.4.1-northwind")]
    [InlineData("Northwind special")]
    [InlineData("desk (2.4.1), Northwind")]
    [InlineData("2.4.1\n")]
    public void A_version_with_any_other_word_is_a_code(string value) =>
        Assert.StartsWith("release-", new AssistantNames(AssistantMode.NamesHidden, "k").Field("release", value), StringComparison.Ordinal);
}
