// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// The test host with AI switched on by the operator (docs/71 §6): the synthetic adapter plus three scripted adapters
/// whose answers each test sets. Short limits keep timeouts, retries, the circuit and the queue limit quick to reach.
/// The operator allows two outside addresses for organisations' own adapters (PSCP-095) and one plain-HTTP address that
/// must still be refused; those adapters get a transport that records each call and answers like an OpenAI-compatible
/// service. No adapter reaches a network.
/// </summary>
public sealed class AiApiFactory : PostgresApiFactory
{
    public const string Endpoint = "https://llm.example.test/v1";
    public const string SecondEndpoint = "https://second.example.test";
    public const string PlainEndpoint = "http://plain.example.test/v1";

    /// <summary>Local and synthetic, like the built-in synthetic adapter.</summary>
    public ScriptedAiProvider Scripted { get; } = new("scripted", AiProviderLocation.Local, synthetic: true);

    /// <summary>A local model: may read organisation data (PSCP-095).</summary>
    public ScriptedAiProvider LocalModel { get; } = new("local-model", AiProviderLocation.Local, synthetic: false);

    /// <summary>An external service: never with local only; with external_allowed only within a budget and a consent (PSCP-095).</summary>
    public ScriptedAiProvider External { get; } = new("external-test", AiProviderLocation.External, synthetic: false);

    /// <summary>What an organisation's own adapter is sent: address, Authorization header and body.</summary>
    public ConcurrentQueue<(string Url, string? Authorization, string Body)> ProfileCalls { get; } = new();

    /// <summary>The next answers of organisations' adapters; with none queued they answer like a model that follows the schema.</summary>
    public ConcurrentQueue<Func<string, HttpResponseMessage>> ProfileScript { get; } = new();

    public void ResetProfiles()
    {
        ProfileCalls.Clear();
        ProfileScript.Clear();
    }

    /// <summary>An OpenAI-compatible envelope with the given answer and usage.</summary>
    public static HttpResponseMessage Chat(string content, int prompt = 1000, int completion = 200, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(new JsonObject
            {
                ["model"] = "byok-model",
                ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content } }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = prompt, ["completion_tokens"] = completion },
            }.ToJsonString(), Encoding.UTF8, "application/json"),
        };

    private HttpResponseMessage AnswerProfile(HttpRequestMessage request)
    {
        var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        ProfileCalls.Enqueue((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
        if (ProfileScript.TryDequeue(out var step))
        {
            return step(body);
        }

        return Chat(body.Contains("Synthetic connection test.", StringComparison.Ordinal)
            ? """{"text":"ok"}"""
            : """{"summary":"A critical advisory matches a release.","points":[{"text":"The advisory is rated critical.","sources":["advisory"]}]}""");
    }

    private sealed class Recording(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:Enabled", "true");
        builder.UseSetting("Ai:ExternalEndpoints:0", Endpoint);
        builder.UseSetting("Ai:ExternalEndpoints:1", SecondEndpoint + "/");
        builder.UseSetting("Ai:ExternalEndpoints:2", PlainEndpoint);
        builder.UseSetting("Ai:FakeProvider", "true");
        builder.UseSetting("Ai:TimeoutSeconds", "1");
        builder.UseSetting("Ai:MaxAttempts", "3");
        builder.UseSetting("Ai:RetryBaseSeconds", "1");
        builder.UseSetting("Ai:MaxQueuedPerTenant", "3");
        builder.UseSetting("Ai:CircuitFailures", "3");
        builder.UseSetting("Ai:CircuitMinutes", "5");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IAiProvider>(Scripted);
            services.AddSingleton<IAiProvider>(LocalModel);
            services.AddSingleton<IAiProvider>(External);
            services.AddSingleton(new AiTransport(profile =>
                profile.Name.StartsWith(AiProviderCatalog.ProfilePrefix, StringComparison.Ordinal) ? new Recording(AnswerProfile) : null));
        });
    }
}

/// <summary>An adapter that records every call and answers from a script; with no step left it answers like the synthetic adapter.</summary>
public sealed class ScriptedAiProvider(string kind, AiProviderLocation location, bool synthetic) : IAiProvider
{
    private readonly FakeAiProvider _fallback = new();

    public string Kind => kind;
    public string Type => "scripted";
    public string? Model => "scripted-model";
    public string Support => "test";
    public AiProviderLocation Location => location;
    public bool Synthetic => synthetic;

    public ConcurrentQueue<Func<AiRequest, CancellationToken, Task<AiResponse>>> Script { get; } = new();

    public ConcurrentQueue<AiRequest> Calls { get; } = new();

    public void Then(Func<AiRequest, CancellationToken, Task<AiResponse>> step) => Script.Enqueue(step);

    public void ThenAnswer(string text) => Then((_, _) => Task.FromResult(new AiResponse(text, "scripted-model", 120, 40)));

    public void ThenThrow(AiFailure failure, TimeSpan? retryAfter = null) =>
        Then((_, _) => Task.FromException<AiResponse>(new AiProviderException($"scripted {failure}", failure, retryAfter)));

    public void ThenHang() => Then(async (_, ct) =>
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException("unreachable");
    });

    public void Reset()
    {
        Script.Clear();
        Calls.Clear();
    }

    public Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct)
    {
        Calls.Enqueue(request);
        return Script.TryDequeue(out var step) ? step(request, ct) : _fallback.CompleteAsync(request, ct);
    }
}
