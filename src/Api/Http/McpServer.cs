// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Infrastructure.Assistant;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Http;

/// <summary>What goes back over HTTP; without a body for a notification.</summary>
internal sealed record McpReply(int Status, JsonObject? Body);

/// <summary>
/// The Model Context Protocol, as much of it as a server with read-only tools needs (PSCP-168, docs/111 §5): one POST, one
/// JSON answer, no session and no stream. It serves the stateless revision 2026-07-28 and the earlier ones that begin
/// with <c>initialize</c>, because assistants in use speak either. It knows nothing about the data: the tools do.
/// </summary>
internal static class McpServer
{
    public const string Modern = "2026-07-28";

    /// <summary>Newest first; the first of <see cref="Legacy"/> is offered to a client that asks for one Aftory does not know.</summary>
    public static readonly string[] Legacy = ["2025-11-25", "2025-06-18", "2025-03-26"];

    public const int MaxBody = 64 * 1024;

    public const string VersionHeader = "MCP-Protocol-Version";
    public const string MethodHeader = "Mcp-Method";
    public const string NameHeader = "Mcp-Name";

    private const string MetaVersion = "io.modelcontextprotocol/protocolVersion";
    private const string MetaCapabilities = "io.modelcontextprotocol/clientCapabilities";
    private const string MetaServer = "io.modelcontextprotocol/serverInfo";

    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;
    private const int HeaderMismatch = -32020;
    private const int UnsupportedVersion = -32022;

    /// <summary>Answers one message. <paramref name="ask"/> runs a tool; null: there is no such tool.</summary>
    public static async Task<McpReply> HandleAsync(ReadOnlyMemory<byte> body, IHeaderDictionary headers, string instructions,
        Func<string, JsonElement?, Task<AssistantAnswer?>> ask)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            return Error(400, null, ParseError, "Not valid JSON.");
        }

        using (document)
        {
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object || Text(message, "jsonrpc") != "2.0" || Text(message, "method") is not { } method)
            {
                return Error(400, null, InvalidRequest, "Send one JSON-RPC 2.0 request.");
            }

            if (!message.TryGetProperty("id", out var idElement))
            {
                // A notification, such as notifications/initialized: there is nothing to keep, so nothing to do.
                return new(202, null);
            }

            if (idElement.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
            {
                return Error(400, null, InvalidRequest, "The id must be text or a number.");
            }

            var id = JsonNode.Parse(idElement.GetRawText());
            JsonElement? parameters = message.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object ? p : null;
            var meta = parameters is { } given && given.TryGetProperty("_meta", out var m) && m.ValueKind == JsonValueKind.Object ? m : (JsonElement?)null;
            var claimed = meta is { } withVersion ? Text(withVersion, MetaVersion) : null;
            var header = headers[VersionHeader].ToString();
            var modern = claimed is not null || header == Modern;
            if (modern && Refuse(id, method, parameters, meta, claimed, headers) is { } refusal)
            {
                return refusal;
            }

            if (!modern && header.Length > 0 && method != "initialize" && !Legacy.Contains(header))
            {
                return Unsupported(id, header);
            }

            switch (method)
            {
                case "initialize" when !modern:
                    var wanted = parameters is { } i ? Text(i, "protocolVersion") : null;
                    return Result(id, modern, new JsonObject
                    {
                        ["protocolVersion"] = Legacy.Contains(wanted) ? wanted : Legacy[0],
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["serverInfo"] = ServerInfo(),
                        ["instructions"] = instructions,
                    });
                case "ping" when !modern:
                    return Result(id, modern, []);
                case "server/discover" when modern:
                    return Result(id, modern, Cacheable(new JsonObject
                    {
                        ["supportedVersions"] = Versions(),
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["instructions"] = instructions,
                    }));
                case "tools/list":
                    var list = new JsonObject { ["tools"] = new JsonArray([.. AssistantTools.All.Select(t => (JsonNode)Describe(t))]) };
                    return Result(id, modern, modern ? Cacheable(list) : list);
                case "tools/call":
                    var name = parameters is { } call ? Text(call, "name") : null;
                    if (name is null)
                    {
                        return Error(modern ? 400 : 200, id, InvalidParams, "Name the tool.");
                    }

                    JsonElement? arguments = parameters!.Value.TryGetProperty("arguments", out var a) ? a : null;
                    if (await ask(name, arguments) is not { } answer)
                    {
                        return Error(200, id, InvalidParams, "Unknown tool.");
                    }

                    var text = answer.Content?.ToJsonString(Json) ?? answer.Problem!;
                    var result = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) };
                    if (answer.Problem is not null)
                    {
                        result["isError"] = true;
                    }

                    return Result(id, modern, result);
                default:
                    return Error(modern ? 404 : 200, id, MethodNotFound, "Method not found.");
            }
        }
    }

    /// <summary>The checks revision 2026-07-28 asks a server to make: what the headers say must be what the body says.</summary>
    private static McpReply? Refuse(JsonNode? id, string method, JsonElement? parameters, JsonElement? meta, string? claimed, IHeaderDictionary headers)
    {
        if (claimed is null)
        {
            return Error(400, id, InvalidParams, $"_meta needs {MetaVersion}.");
        }

        if (headers[VersionHeader].ToString() != claimed)
        {
            return Error(400, id, HeaderMismatch, $"{VersionHeader} must be the version in _meta.");
        }

        if (claimed != Modern)
        {
            return Unsupported(id, claimed);
        }

        if (!meta!.Value.TryGetProperty(MetaCapabilities, out var capabilities) || capabilities.ValueKind != JsonValueKind.Object)
        {
            return Error(400, id, InvalidParams, $"_meta needs {MetaCapabilities}.");
        }

        if (headers[MethodHeader].ToString() != method)
        {
            return Error(400, id, HeaderMismatch, $"{MethodHeader} must be the method of the request.");
        }

        return method == "tools/call" && Decoded(headers[NameHeader].ToString()) != (parameters is { } p ? Text(p, "name") : null)
            ? Error(400, id, HeaderMismatch, $"{NameHeader} must be the name of the tool.")
            : null;
    }

    /// <summary>A header value that could not travel as plain text comes as <c>=?base64?…?=</c>.</summary>
    private static string? Decoded(string value)
    {
        const string start = "=?base64?", end = "?=";
        if (!value.StartsWith(start, StringComparison.Ordinal) || !value.EndsWith(end, StringComparison.Ordinal) || value.Length < start.Length + end.Length)
        {
            return value;
        }

        var bytes = new byte[value.Length];
        return Convert.TryFromBase64String(value[start.Length..^end.Length], bytes, out var n) ? Encoding.UTF8.GetString(bytes, 0, n) : null;
    }

    private static JsonObject Describe(AssistantTool tool)
    {
        var properties = new JsonObject();
        foreach (var p in tool.Parameters)
        {
            var schema = new JsonObject { ["type"] = "string", ["description"] = p.Description };
            if (p.IsId)
            {
                schema["format"] = "uuid";
            }

            if (p.Values is { } values)
            {
                schema["enum"] = new JsonArray([.. values.Select(v => (JsonNode)v)]);
            }

            properties[p.Name] = schema;
        }

        var input = new JsonObject { ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false };
        if (tool.Parameters.Any(p => p.Required))
        {
            input["required"] = new JsonArray([.. tool.Parameters.Where(p => p.Required).Select(p => (JsonNode)p.Name)]);
        }

        return new JsonObject
        {
            ["name"] = tool.Name,
            ["title"] = tool.Title,
            ["description"] = tool.Description,
            ["inputSchema"] = input,
            ["annotations"] = new JsonObject { ["title"] = tool.Title, ["readOnlyHint"] = true, ["destructiveHint"] = false, ["idempotentHint"] = true, ["openWorldHint"] = false },
        };
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject ServerInfo() => new() { ["name"] = "aftory", ["title"] = "Aftory", ["version"] = AftoryVersion.Current };

    private static JsonArray Versions() => new([.. Legacy.Prepend(Modern).Select(v => (JsonNode)v)]);

    /// <summary>The list and the instructions depend on the organisation's choice, so no shared cache may keep them, and not for long.</summary>
    private static JsonObject Cacheable(JsonObject result)
    {
        result["ttlMs"] = 300_000;
        result["cacheScope"] = "private";
        return result;
    }

    private static McpReply Result(JsonNode? id, bool modern, JsonObject result)
    {
        if (modern)
        {
            result["resultType"] = "complete";
            result["_meta"] = new JsonObject { [MetaServer] = ServerInfo() };
        }

        return new(200, new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });
    }

    private static McpReply Unsupported(JsonNode? id, string requested) =>
        Error(400, id, UnsupportedVersion, "Unsupported protocol version", new JsonObject { ["supported"] = Versions(), ["requested"] = requested.Length > 40 ? requested[..40] : requested });

    private static McpReply Error(int status, JsonNode? id, int code, string message, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null)
        {
            error["data"] = data;
        }

        var body = new JsonObject { ["jsonrpc"] = "2.0", ["error"] = error };
        if (id is not null)
        {
            body["id"] = id;
        }

        return new(status, body);
    }

    private static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
