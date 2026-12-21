// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;

namespace Aftory.Infrastructure.Ai;

/// <summary>
/// The operator's switches and limits for AI on this installation (docs/71 §6). Off by default: with
/// <see cref="Enabled"/> false nothing is accepted and no adapter is called, whatever an organisation chose.
/// </summary>
public sealed class AiOptions
{
    /// <summary>Instance switch. False: no AI task is accepted or run.</summary>
    public bool Enabled { get; init; }

    /// <summary>Registers the synthetic adapter (lab and tests). It answers from the context by fixed rules; it is not a model.</summary>
    public bool FakeProvider { get; init; }

    /// <summary>Tasks one worker process runs at the same time.</summary>
    public int MaxConcurrent { get; init; } = 2;

    /// <summary>Tasks of one organisation running at the same time, across workers.</summary>
    public int MaxConcurrentPerTenant { get; init; } = 1;

    /// <summary>Unfinished tasks one organisation may have; more are refused (429).</summary>
    public int MaxQueuedPerTenant { get; init; } = 20;

    /// <summary>Time one call to an adapter may take.</summary>
    public int TimeoutSeconds { get; init; } = 60;

    /// <summary>Attempts per task; only transient failures (timeout, 429, 5xx) are tried again.</summary>
    public int MaxAttempts { get; init; } = 3;

    public int RetryBaseSeconds { get; init; } = 5;

    /// <summary>Days a task and its answer are kept; the audit log keeps who asked for what.</summary>
    public int RetentionDays { get; init; } = 30;

    /// <summary>Characters of context put in front of a model; longer texts are cut and the answer says so.</summary>
    public int MaxContextChars { get; init; } = 16000;

    /// <summary>Characters of an answer; a longer answer is refused.</summary>
    public int MaxOutputChars { get; init; } = 8000;

    /// <summary>Consecutive provider failures of an organisation that open the circuit.</summary>
    public int CircuitFailures { get; init; } = 5;

    /// <summary>Minutes the circuit stays open after the last of those failures.</summary>
    public int CircuitMinutes { get; init; } = 5;

    /// <summary>The adapters this installation offers (docs/72 §2). A profile with a problem is listed with it and never called.</summary>
    public AiProviderProfile[] Providers { get; init; } = [];

    /// <summary>Networks local adapters may connect to (CIDR). Empty: this machine only (127.0.0.0/8, ::1).</summary>
    public string[] LocalNetworks { get; init; } = [];

    /// <summary>
    /// Addresses of outside AI services organisations may bring their own account for (BYOK, docs/73 §2), e.g.
    /// https://api.openai.com/v1. Empty: organisations cannot add one. Compared exactly, without a trailing slash.
    /// </summary>
    public string[] ExternalEndpoints { get; init; } = [];

    /// <summary>Most tasks an organisation may ask for per UTC day, whatever it set.</summary>
    public int MaxTasksPerDayPerTenant { get; init; } = 200;

    /// <summary>Most tokens per month an organisation may set for itself; 0 = no ceiling from the operator.</summary>
    public long MaxTokensPerMonthPerTenant { get; init; }
}

/// <summary>One item of context: data, never instructions. Its id is what an answer cites.</summary>
public sealed record AiContextItem(string Id, string Kind, JsonObject Content, string? Url = null);

/// <summary>What a feature puts in front of a model, built under the requester's rights when the task runs.</summary>
public sealed record AiContext(IReadOnlyList<AiContextItem> Items, DateTimeOffset? DataAsOf, IReadOnlyList<string> Truncated)
{
    public string Sha256() => Aftory.Domain.Communications.Notices.Sha256(JsonSerializer.Serialize(Items.Select(i => new { i.Id, i.Kind, i.Content, i.Url }), JsonSerializerOptions.Web));
}

/// <summary>
/// One call to an adapter. Instructions are fixed per feature and version; data comes separately, so text inside data
/// (an advisory, a name) never becomes an instruction of Aftory's. The adapter must answer with one JSON object.
/// </summary>
public sealed record AiRequest(string Feature, int Version, string Instructions, AiContext Context, string OutputSchema, int MaxOutputChars,
    string Language);

/// <summary>An adapter's answer: the raw text (validated by the gateway, never stored or logged as is) and what it reported.</summary>
public sealed record AiResponse(string Text, string? Model, int? InputTokens = null, int? OutputTokens = null);

/// <summary>How a failed call ends: tried again later (timeout, 429, 5xx), or not (refused, misconfigured).</summary>
public enum AiFailure
{
    Transient = 1,
    RateLimited = 2,
    Timeout = 3,
    Permanent = 4,
}

public sealed class AiProviderException(string message, AiFailure failure, TimeSpan? retryAfter = null, string? reason = null) : Exception(message)
{
    public AiFailure Failure { get; } = failure;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>A more precise reason for a permanent failure (auth_failed, model_missing, egress_refused, …), kept on the task.</summary>
    public string? Reason { get; } = reason;
}

/// <summary>
/// An AI adapter (docs/67 §3). The gateway is the only caller: it has already checked the organisation's mode, the
/// feature, the requester and the data. Adapters do not see secrets of other adapters, tenants or the database.
/// </summary>
public interface IAiProvider
{
    /// <summary>The name an organisation selects: "fake", or the operator's profile name, e.g. "ollama-qwen".</summary>
    string Kind { get; }

    /// <summary>Adapter type (<see cref="AiProviderTypes"/>).</summary>
    string Type { get; }

    string? Model { get; }

    /// <summary>What has been shown for this type: validated, validated_with_ollama, contract (<see cref="AiProviderTypes.Support"/>).</summary>
    string Support { get; }

    /// <summary>The adapter's own time limit, when the operator set one.</summary>
    TimeSpan? Timeout => null;

    AiProviderLocation Location { get; }

    /// <summary>True for adapters that answer by fixed rules without a model: the only ones allowed on organisation data before PSCP-095.</summary>
    bool Synthetic { get; }

    Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct);
}

/// <summary>
/// The synthetic adapter for the lab and tests: no model, no network. It answers each feature by fixed rules from the
/// context, citing it, so the whole path (queue, limits, validation, screens) can be checked without AI.
/// </summary>
public sealed class FakeAiProvider : IAiProvider
{
    public const string KindName = "fake";

    public string Kind => KindName;
    public string Type => AiProviderTypes.Synthetic;
    public string? Model => "synthetic-rules-v1";
    public string Support => "validated";
    public AiProviderLocation Location => AiProviderLocation.Local;
    public bool Synthetic => true;

    public Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        JsonObject answer = request.Feature switch
        {
            AiFeatureKeys.ConnectionTest => new JsonObject { ["text"] = "ok" },
            AiFeatureKeys.AlertExplain => Explain(request.Context),
            _ => throw new AiProviderException("The synthetic adapter does not know this feature.", AiFailure.Permanent),
        };
        return Task.FromResult(new AiResponse(answer.ToJsonString(), "synthetic-rules-v1"));
    }

    private static JsonObject Explain(AiContext context)
    {
        var advisory = context.Items.FirstOrDefault(i => i.Id == "advisory")?.Content;
        var alert = context.Items.FirstOrDefault(i => i.Id == "alert")?.Content;
        var id = advisory?["identifier"]?.GetValue<string>() ?? "?";
        var severity = advisory?["severity"]?.GetValue<string>() ?? "unknown";
        var product = alert?["product"]?.GetValue<string>() ?? "?";
        var matched = alert?["matchedReleases"]?.GetValue<int>() ?? 0;
        var candidates = alert?["releasesToReview"]?.GetValue<int>() ?? 0;
        var points = new JsonArray
        {
            new JsonObject { ["text"] = $"The advisory {id} is rated {severity}.", ["sources"] = new JsonArray("advisory") },
            new JsonObject { ["text"] = $"{matched} release(s) of {product} match it by package and version.", ["sources"] = new JsonArray("alert") },
        };
        var unknowns = new JsonArray();
        if (candidates > 0)
        {
            unknowns.Add($"{candidates} release(s) could not be decided from their SBOM and need review.");
        }

        if (advisory?["cvssScore"] is null)
        {
            unknowns.Add("The advisory gives no CVSS score.");
        }

        return new JsonObject
        {
            ["summary"] = $"{id} concerns {product}. This text was produced by the synthetic adapter from the data shown, not by a language model.",
            ["points"] = points,
            ["unknowns"] = unknowns,
            ["limitations"] = new JsonArray("Runtime evidence is not part of this explanation."),
        };
    }
}
