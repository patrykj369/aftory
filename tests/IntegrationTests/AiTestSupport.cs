// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// The test host with AI switched on by the operator (docs/71 §6): the synthetic adapter plus three scripted adapters
/// whose answers each test sets. Short limits keep timeouts, retries, the circuit and the queue limit quick to reach.
/// No adapter reaches a network.
/// </summary>
public sealed class AiApiFactory : PostgresApiFactory
{
    /// <summary>Local and synthetic: allowed on organisation data before PSCP-095, like the built-in synthetic adapter.</summary>
    public ScriptedAiProvider Scripted { get; } = new("scripted", AiProviderLocation.Local, synthetic: true);

    /// <summary>A local model: allowed for synthetic features only until PSCP-095 (privacy gate).</summary>
    public ScriptedAiProvider LocalModel { get; } = new("local-model", AiProviderLocation.Local, synthetic: false);

    /// <summary>An external service: never allowed by local only, and external_allowed is refused until PSCP-095.</summary>
    public ScriptedAiProvider External { get; } = new("external-test", AiProviderLocation.External, synthetic: false);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:Enabled", "true");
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
