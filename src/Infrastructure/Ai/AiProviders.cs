// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Questions;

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

/// <summary>
/// One item of context: data, never instructions. Its id is what an answer cites. An item that is not evidence (the
/// person's own question, docs/75 §4) cannot be cited, and nothing in it grounds a number or an identifier.
/// </summary>
public sealed record AiContextItem(string Id, string Kind, JsonObject Content, string? Url = null, bool Evidence = true, DataRecord? Record = null, bool Background = false)
{
    /// <summary>Background grounds the numbers of an answer, but a point has to name something more exact as its source.</summary>
    public bool Citable => Evidence && !Background;
}

/// <summary>What a feature puts in front of a model, built under the requester's rights when the task runs.</summary>
/// <param name="Items">The data, item by item.</param>
/// <param name="DataAsOf">The time the data holds for.</param>
/// <param name="Truncated">What did not fit.</param>
/// <param name="NoData">The records are readable but hold nothing to answer from: no model is asked (docs/75 §4).</param>
public sealed record AiContext(IReadOnlyList<AiContextItem> Items, DateTimeOffset? DataAsOf, IReadOnlyList<string> Truncated, bool NoData = false)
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
            AiFeatureKeys.NoticeDraft => Draft(request.Context, request.Language),
            AiFeatureKeys.DataAnswer => AnswerData(request.Context, request.Language),
            AiFeatureKeys.ReportNarrative => Narrate(request.Context, request.Language),
            AiFeatureKeys.RemediationAdvice => Advise(request.Context, request.Language),
            AiFeatureKeys.CraDraft => DraftCra(request.Context, request.Language),
            _ => throw new AiProviderException("The synthetic adapter does not know this feature.", AiFailure.Permanent),
        };
        return Task.FromResult(new AiResponse(answer.ToJsonString(), "synthetic-rules-v1"));
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static JsonObject Explain(AiContext context)
    {
        var advisory = context.Items.FirstOrDefault(i => i.Id == "advisory")?.Content;
        var alert = context.Items.FirstOrDefault(i => i.Id == "alert")?.Content;
        var checks = context.Items.FirstOrDefault(i => i.Id == "checks")?.Content;
        var id = Str(advisory?["identifier"]) ?? "?";
        var severity = Str(advisory?["severity"]) ?? "unknown";
        var product = Str(alert?["product"]) ?? "the product";
        var matched = alert?["matchedReleases"]?.GetValue<int>() ?? 0;
        var candidates = alert?["releasesToReview"]?.GetValue<int>() ?? 0;
        var points = new JsonArray
        {
            new JsonObject { ["text"] = $"The advisory {id} is rated {severity}.", ["sources"] = new JsonArray("advisory") },
            new JsonObject { ["text"] = $"{matched} release(s) of {product} match it by package and version.", ["sources"] = new JsonArray("alert") },
        };
        var unknowns = new JsonArray();
        foreach (var package in (advisory?["affected"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var fixedIn = (package["fixed"] as JsonArray ?? []).Select(Str).OfType<string>().ToList();
            if (fixedIn.Count > 0)
            {
                points.Add(new JsonObject { ["text"] = $"The source names {string.Join(", ", fixedIn)} as fixed for {Str(package["package"])}.", ["sources"] = new JsonArray("advisory") });
            }
        }

        foreach (var conflict in (checks?["conflicts"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var other = Str(conflict["advisory"]);
            points.Add(new JsonObject
            {
                ["text"] = $"Aftory found a disagreement between sources: {Str(conflict["code"])}{(other is null ? "" : $" ({other})")}.",
                ["sources"] = new JsonArray("checks"),
            });
        }

        if (candidates > 0)
        {
            unknowns.Add($"{candidates} release(s) could not be decided from their SBOM and need review.");
        }

        if (advisory?["cvssScore"] is null)
        {
            unknowns.Add("The advisory gives no CVSS score.");
        }

        var missing = new JsonArray();
        foreach (var gap in (checks?["gaps"] as JsonArray ?? []).Select(Str).OfType<string>())
        {
            missing.Add(gap switch
            {
                "no_fix_in_source" => "The source names no fixed version: check the vendor's own advisory.",
                "versions_to_review" => "A person decides whether the releases to review use an affected version.",
                "not_assessed" => "Releases that match have no approved assessment yet.",
                "review_required" => "An approved assessment needs another look because its basis changed.",
                "no_severity" => "The source gives no severity.",
                _ => "The source gives no description.",
            });
        }

        return new JsonObject
        {
            ["summary"] = $"{id} concerns {product}. This text was produced by the synthetic adapter from the data shown, not by a language model.",
            ["points"] = points,
            ["unknowns"] = unknowns,
            ["missing"] = missing,
            ["limitations"] = new JsonArray("Runtime evidence is not part of this explanation."),
        };
    }

    private static JsonObject AnswerData(AiContext context, string language)
    {
        var pl = language == "pl";
        var result = context.Items.First(i => i.Id == DataAnswerFeature.ResultId).Content;
        int Number(string name) => result[name]?.GetValue<int>() ?? 0;
        var (found, undecided, inScope) = (Number("found"), Number("undecided"), Number("inScope"));
        var points = new JsonArray
        {
            new JsonObject
            {
                ["text"] = pl ? $"W zakresie: {inScope}, pasuje: {found}, bez rozstrzygnięcia: {undecided}." : $"In scope: {inScope}, matching: {found}, undecided: {undecided}.",
                ["sources"] = new JsonArray(DataAnswerFeature.ResultId),
            },
        };
        foreach (var row in context.Items.Where(i => i.Kind == DataAnswerFeature.RowKind).Take(3))
        {
            var c = row.Content;
            var name = Str(c["installation"]) ?? Str(c["node"]) ?? Str(c["release"]) ?? Str(c["vulnerability"]) ?? "?";
            var state = Str(c["state"]) ?? Str(c["evidence"]) ?? Str(c["update"]) ?? Str(c["assessment"]) ?? Str(c["reason"]) ?? "unknown";
            points.Add(new JsonObject { ["text"] = $"{name}: {state}.", ["sources"] = new JsonArray(row.Id) });
        }

        return new JsonObject
        {
            ["answered"] = true,
            ["summary"] = pl ? "Odpowiedź złożona regułami adaptera syntetycznego z pokazanych danych, nie przez model językowy."
                : "This answer was put together by the synthetic adapter's rules from the data shown, not by a language model.",
            ["points"] = points,
            ["unknowns"] = undecided > 0 ? new JsonArray(pl ? $"Bez rozstrzygnięcia pozostaje: {undecided}." : $"Still undecided: {undecided}.") : new JsonArray(),
            ["limitations"] = new JsonArray(),
        };
    }

    private static string BySynthetic(string language) => language == "pl"
        ? "Tekst złożony regułami adaptera syntetycznego z pokazanych danych, nie przez model językowy."
        : "This text was put together by the synthetic adapter's rules from the data shown, not by a language model.";

    private static JsonObject Narrate(AiContext context, string language)
    {
        var counts = context.Items.First(i => i.Id == ReportNarrativeFeature.CountsId).Content;
        int Number(string name) => counts[name]?.GetValue<int>() ?? 0;
        var pl = language == "pl";
        var points = new JsonArray
        {
            new JsonObject
            {
                ["text"] = pl ? $"W zakresie: {Number("inScope")}, wymaga uwagi: {Number("found")}, bez rozstrzygnięcia: {Number("undecided")}."
                    : $"In scope: {Number("inScope")}, needing attention: {Number("found")}, undecided: {Number("undecided")}.",
                ["sources"] = new JsonArray(ReportNarrativeFeature.CountsId),
            },
        };
        foreach (var fact in context.Items.Where(i => i.Kind == ReportNarrativeFeature.FactKind && i.Id != "vulnerability").Take(4))
        {
            points.Add(new JsonObject { ["text"] = Str(fact.Content["statement"]), ["sources"] = new JsonArray(fact.Id) });
        }

        return new JsonObject
        {
            ["summary"] = BySynthetic(language),
            ["points"] = points,
        };
    }

    private static JsonObject Advise(AiContext context, string language) => new()
    {
        ["summary"] = BySynthetic(language),
        ["points"] = new JsonArray([.. context.Items.Where(i => i.Kind == RemediationAdviceFeature.StepKind).Take(6).Select(i => (JsonNode)new JsonObject
        {
            ["text"] = $"{Str(i.Content["step"])} {Str(i.Content["why"])}".Trim(),
            ["sources"] = new JsonArray(i.Id),
        })]),
    };

    private static JsonObject DraftCra(AiContext context, string language)
    {
        // The description is an outside text; it stays on the screen next to the draft and is not repeated unread.
        var lines = context.Items.Where(i => i.Kind == CraDraftFeature.FieldKind && i.Id != "description")
            .Select(i => $"{Str(i.Content["field"])}: {string.Join(", ", (i.Content["values"] as JsonArray ?? []).Select(Str))}").ToList();
        var gaps = context.Items.First(i => i.Id == CraDraftFeature.GapsId).Content;
        lines.AddRange((gaps["missing"] as JsonArray ?? []).Concat(gaps["personWrites"] as JsonArray ?? []).Select(Str).Select(f => $"{f}: [to be completed]"));
        return new JsonObject { ["text"] = string.Join('\n', lines), ["notes"] = new JsonArray(BySynthetic(language)) };
    }

    private static JsonObject Draft(AiContext context, string language)
    {
        var pl = language == "pl";
        var advisory = context.Items.FirstOrDefault(i => i.Id == "advisory")?.Content;
        var versions = context.Items.FirstOrDefault(i => i.Id == "versions")?.Content;
        var id = Str(advisory?["identifier"]) ?? "?";
        var product = Str(context.Items.FirstOrDefault(i => i.Id == "product")?.Content["name"]) ?? (pl ? "produkt" : "the product");
        var affected = (versions?["affectedVersions"] as JsonArray ?? []).Select(Str).OfType<string>().ToList();
        var fix = Str(versions?["fixedVersion"]);
        var due = Str(versions?["dueAt"]);
        var b = new System.Text.StringBuilder();
        b.AppendLine(pl ? "Dzień dobry, {{customer}}," : "Hello {{customer}},").AppendLine();
        b.AppendLine(pl ? $"Informujemy o podatności {id} w {product}." : $"We are letting you know about vulnerability {id} in {product}.").AppendLine();
        b.AppendLine(pl ? $"Wersje, których dotyczy: {(affected.Count == 0 ? "jeszcze ustalamy" : string.Join(", ", affected))}."
            : $"Affected versions: {(affected.Count == 0 ? "still being established" : string.Join(", ", affected))}.").AppendLine();
        b.AppendLine(pl ? "Państwa instalacje:" : "Your installations:").AppendLine("{{installations}}").AppendLine();
        b.AppendLine(fix is null
            ? pl ? "Nie ma jeszcze zweryfikowanej poprawki." : "There is no verified fix yet."
            : pl ? $"Wersja {fix} zawiera poprawkę." : $"Version {fix} contains the fix.");
        if (due is not null)
        {
            b.AppendLine(pl ? $"Planowany termin: {due}." : $"Target date: {due}.");
        }

        return new JsonObject
        {
            ["subject"] = pl ? $"Komunikat bezpieczeństwa: {id}" : $"Security notice: {id}",
            ["body"] = b.ToString().TrimEnd(),
            ["notes"] = new JsonArray(pl ? "Szkic napisany regułami adaptera syntetycznego, nie przez model językowy." : "Drafted by the synthetic adapter's rules, not by a language model."),
        };
    }
}
