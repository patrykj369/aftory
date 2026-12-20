// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Ai;

/// <summary>Why a gateway call did not do what was asked; mapped to HTTP by the API.</summary>
public enum AiOutcome
{
    Ok = 0,
    NotFound = 1,
    Invalid = 2,
    Conflict = 3,
    Forbidden = 4,
    TooMany = 5,

    /// <summary>AI cannot be used now (switched off, feature off, circuit open); the rest of Aftory is unaffected.</summary>
    Unavailable = 6,
}

public sealed record AiResult<T>(AiOutcome Outcome, T? Value, string? Code = null, string? Detail = null, string? Field = null);

public static class AiResult
{
    public static AiResult<T> Ok<T>(T value) => new(AiOutcome.Ok, value);

    public static AiResult<T> Fail<T>(AiOutcome outcome, string code, string detail, string? field = null) => new(outcome, default, code, detail, field);
}

public sealed record AiSettingsInput(string? Mode, string? Provider, IReadOnlyList<string>? Features, int? Revision);

public sealed record AiProviderInfo(string Kind, string Type, string? Model, string Support, AiProviderLocation Location, bool Synthetic);

public sealed record AiFeatureInfo(string Key, int Version, Role Roles, AiDataClass DataClass, bool Enabled, string? UnavailableReason);

public sealed record AiStatus(bool InstanceEnabled, AiSettings Settings, IReadOnlyList<AiProviderInfo> Providers, IReadOnlyList<AiFeatureInfo> Features,
    DateTimeOffset? CircuitOpenUntil, int Queued, int Running, IReadOnlyDictionary<string, int> Last7Days, int? InputTokens7Days, int? OutputTokens7Days,
    IReadOnlyList<AiProviderProblem> ProviderProblems);

public sealed record AiProviderProblem(string Name, string Problem);

/// <summary>Adapter profiles the operator wrote but that cannot be offered, with the reason (no address, no key ever).</summary>
public sealed record AiProviderProblems(IReadOnlyList<AiProviderProblem> Items);

public sealed record AiSource(string Id, string Kind, string? Url);

/// <summary>A task as its requester sees it: the answer only while the policy still allows it, marked out of date when the data changed.</summary>
public sealed record AiTaskView(AiTask Task, JsonObject? Result, bool Stale, string? Withheld, IReadOnlyList<AiSource> Sources, IReadOnlyList<string> Truncated);

/// <summary>
/// The only way into AI (PSCP-093, docs/71): checks the instance switch, the organisation's mode and features, the
/// requester's role and the referenced records, the queue limit and the circuit, then queues a task. Nothing here calls
/// an adapter; <see cref="AiTaskRunner"/> does, in its own pool. Answers are read back only by their requester, under
/// their rights at the time of reading.
/// </summary>
public sealed class AiGatewayService(AftoryDbContext db, ITenantScope scope, AiOptions options, IEnumerable<IAiProvider> providers, AiProviderProblems problems,
    IEnumerable<IAiFeature> features, AuditLog audit, AuditContext auditContext, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("AI used outside a tenant scope.");

    public IReadOnlyList<IAiProvider> Providers { get; } = [.. providers];

    public IReadOnlyList<IAiFeature> Features { get; } = [.. features];

    public static string Wire(AiMode mode) => mode switch { AiMode.LocalOnly => "local_only", AiMode.ExternalAllowed => "external_allowed", _ => "disabled" };

    public async Task<AiSettings> SettingsAsync(CancellationToken ct) =>
        await db.AiSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new AiSettings { TenantId = Tenant };

    /// <summary>Why a feature cannot run for this organisation now, or null when it can.</summary>
    public string? Blocked(IAiFeature feature, AiSettings settings)
    {
        if (!options.Enabled)
        {
            return "ai_disabled";
        }

        if (settings.Mode == AiMode.Disabled || !settings.Features.Contains(feature.Key))
        {
            return "feature_disabled";
        }

        var provider = Providers.FirstOrDefault(p => p.Kind == settings.Provider);
        if (provider is null)
        {
            return "provider_missing";
        }

        if (settings.Mode == AiMode.LocalOnly && provider.Location != AiProviderLocation.Local)
        {
            return "provider_not_local";
        }

        // Until the privacy settings of PSCP-095 exist, organisation data goes to synthetic adapters only.
        return feature.DataClass == AiDataClass.Organisation && !provider.Synthetic ? "privacy_gate" : null;
    }

    public async Task<AiStatus> StatusAsync(CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        var since = clock.UtcNow.AddDays(-7);
        var recent = await db.AiTasks.AsNoTracking().Where(t => t.CreatedAt >= since)
            .GroupBy(t => t.State).Select(g => new { State = g.Key, Count = g.Count() }).ToListAsync(ct);
        var tokens = await db.AiTasks.AsNoTracking().Where(t => t.CreatedAt >= since && t.State == AiTaskState.Completed)
            .Select(t => new { t.InputTokens, t.OutputTokens }).ToListAsync(ct);
        int? Sum(IEnumerable<int?> values) => values.Any() && values.All(v => v is not null) ? values.Sum() : null;
        var counts = recent.ToDictionary(r => Persistence.Configurations.SnakeEnumPublic.ToWire(r.State), r => r.Count);
        return new AiStatus(options.Enabled, settings, [.. Providers.Select(p => new AiProviderInfo(p.Kind, p.Type, p.Model, p.Support, p.Location, p.Synthetic))],
            [.. Features.Select(f => new AiFeatureInfo(f.Key, f.Version, f.Roles, f.DataClass, settings.Features.Contains(f.Key), Blocked(f, settings)))],
            await CircuitOpenUntilAsync(db, options, clock.UtcNow, ct), counts.GetValueOrDefault("queued"), counts.GetValueOrDefault("running"), counts,
            Sum(tokens.Select(t => t.InputTokens)), Sum(tokens.Select(t => t.OutputTokens)), problems.Items);
    }

    /// <summary>
    /// Mode, adapter and features (Administrator). Switching off, or taking a feature or the adapter away, stops the
    /// organisation's unfinished tasks at once; an answer that arrives after that is discarded.
    /// </summary>
    public async Task<AiResult<AiSettings>> SetSettingsAsync(AiSettingsInput input, Guid actor, CancellationToken ct)
    {
        if (input.Revision is null)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "invalid", "The revision you saw is required.", "revision");
        }

        AiMode? mode = input.Mode switch
        {
            null => null,
            "disabled" => AiMode.Disabled,
            "local_only" => AiMode.LocalOnly,
            "external_allowed" => AiMode.ExternalAllowed,
            _ => (AiMode)0,
        };
        if (mode == 0)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "invalid", "disabled, local_only or external_allowed.", "mode");
        }

        if (mode == AiMode.ExternalAllowed)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "external_not_available",
                "External providers need the organisation's data and privacy settings, which this installation does not have yet.", "mode");
        }

        var unknown = input.Features?.FirstOrDefault(f => Features.All(x => x.Key != f));
        if (unknown is not null)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "invalid", $"Unknown feature '{unknown}'.", "features");
        }

        var settings = await db.AiSettings.SingleOrDefaultAsync(ct);
        var current = settings ?? new AiSettings { TenantId = Tenant };
        if (input.Revision != current.Revision)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Conflict, "changed", "The settings changed meanwhile. Reload and try again.");
        }

        var nextMode = mode ?? current.Mode;
        var nextProvider = nextMode == AiMode.Disabled ? null : input.Provider ?? current.Provider;
        if (nextMode != AiMode.Disabled)
        {
            if (!options.Enabled)
            {
                return AiResult.Fail<AiSettings>(AiOutcome.Unavailable, "ai_disabled", "AI is switched off on this installation by its operator.");
            }

            var provider = Providers.FirstOrDefault(p => p.Kind == nextProvider);
            if (provider is null)
            {
                return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "provider_missing", "Choose an adapter this installation offers.", "provider");
            }

            if (nextMode == AiMode.LocalOnly && provider.Location != AiProviderLocation.Local)
            {
                return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "provider_not_local", "Local only takes a local adapter.", "provider");
            }
        }

        var nextFeatures = (input.Features ?? current.Features).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (settings is null)
        {
            db.AiSettings.Add(current);
        }

        current.Mode = nextMode;
        current.Provider = nextProvider;
        current.Features = nextFeatures;
        current.Revision++;
        current.UpdatedAt = clock.UtcNow;
        current.UpdatedBy = actor;

        var stop = await db.AiTasks.Where(t => t.State == AiTaskState.Queued || t.State == AiTaskState.Running).ToListAsync(ct);
        foreach (var task in stop.Where(t => nextMode == AiMode.Disabled || t.Provider != nextProvider || !nextFeatures.Contains(t.Feature)))
        {
            task.State = AiTaskState.Cancelled;
            task.Reason = "policy_changed";
            task.FinishedAt = clock.UtcNow;
            task.LeaseOwner = null;
            task.LeaseExpiresAt = null;
        }

        audit.Add("ai_settings.changed", Tenant, objectType: "ai_settings", objectId: Tenant.ToString(),
            details: new { mode = Wire(nextMode), provider = nextProvider, features = nextFeatures, current.Revision });
        await db.SaveChangesAsync(ct);
        return AiResult.Ok<AiSettings>(current);
    }

    /// <summary>Queues one task after every check, or says why not (and records the refusal).</summary>
    public async Task<AiResult<AiTask>> RequestAsync(string? featureKey, JsonElement? refs, string? language, Guid actor, Role roles, CancellationToken ct)
    {
        var feature = Features.FirstOrDefault(f => f.Key == featureKey);
        if (feature is null)
        {
            return AiResult.Fail<AiTask>(AiOutcome.Invalid, "invalid", "Unknown feature.", "feature");
        }

        if ((roles & feature.Roles) == 0)
        {
            await RefuseAsync(feature.Key, "role", ct);
            return AiResult.Fail<AiTask>(AiOutcome.Forbidden, "role", "Your role does not include this AI feature.");
        }

        language ??= "en";
        if (language is not ("en" or "pl"))
        {
            return AiResult.Fail<AiTask>(AiOutcome.Invalid, "invalid", "en or pl.", "language");
        }

        var normalised = feature.NormaliseRefs(refs, out var refsProblem);
        if (normalised is null)
        {
            return AiResult.Fail<AiTask>(AiOutcome.Invalid, "invalid", refsProblem ?? "Invalid references.", "refs");
        }

        var settings = await SettingsAsync(ct);
        if (Blocked(feature, settings) is { } blocked)
        {
            await RefuseAsync(feature.Key, blocked, ct);
            return AiResult.Fail<AiTask>(AiOutcome.Unavailable, blocked, BlockedText(blocked));
        }

        if (await feature.BuildContextAsync(normalised, ct) is null)
        {
            return AiResult.Fail<AiTask>(AiOutcome.NotFound, "not_found", "Not found.");
        }

        var now = clock.UtcNow;
        if (await CircuitOpenUntilAsync(db, options, now, ct) is { } until)
        {
            await RefuseAsync(feature.Key, "circuit_open", ct);
            return AiResult.Fail<AiTask>(AiOutcome.Unavailable, "circuit_open",
                $"The AI adapter failed several times in a row; it is not called again until {until:u}. Everything else works as usual.");
        }

        var unfinished = await db.AiTasks.CountAsync(t => t.State == AiTaskState.Queued || t.State == AiTaskState.Running, ct);
        if (unfinished >= options.MaxQueuedPerTenant)
        {
            await RefuseAsync(feature.Key, "queue_full", ct);
            return AiResult.Fail<AiTask>(AiOutcome.TooMany, "queue_full", "Too many AI tasks of this organisation are waiting. Try again later.");
        }

        var task = new AiTask
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            RequestedBy = actor,
            Feature = feature.Key,
            FeatureVersion = feature.Version,
            Refs = normalised,
            SettingsRevision = settings.Revision,
            Provider = settings.Provider!,
            Language = language,
            State = AiTaskState.Queued,
            MaxAttempts = Math.Max(1, options.MaxAttempts),
            RunAfter = now,
            CreatedAt = now,
            ExpiresAt = now.AddDays(Math.Max(1, options.RetentionDays)),
            CorrelationId = auditContext.CorrelationId,
        };
        db.AiTasks.Add(task);
        audit.Add("ai_task.requested", Tenant, objectType: "ai_task", objectId: task.Id.ToString(),
            details: new { feature = feature.Key, version = feature.Version, provider = task.Provider, settingsRevision = settings.Revision });
        await db.SaveChangesAsync(ct);
        return AiResult.Ok<AiTask>(task);
    }

    public static string BlockedText(string code) => code switch
    {
        "ai_disabled" => "AI is switched off on this installation. Everything else works as usual.",
        "feature_disabled" => "This AI feature is not switched on for the organisation.",
        "provider_missing" => "The organisation's AI adapter is not available on this installation.",
        "provider_not_local" => "Local only allows a local adapter.",
        "privacy_gate" => "This feature reads the organisation's data; it runs only on the synthetic adapter until the AI privacy settings exist.",
        _ => "AI is not available now.",
    };

    private Task RefuseAsync(string feature, string code, CancellationToken ct) =>
        audit.AppendAsync("ai_task.refused", Tenant, AuditOutcome.Denied, "ai_task", null, new { feature, code }, ct);

    /// <summary>The requester's own tasks, newest first.</summary>
    public async Task<IReadOnlyList<AiTask>> ListAsync(Guid actor, CancellationToken ct) =>
        await db.AiTasks.AsNoTracking().Where(t => t.RequestedBy == actor).OrderByDescending(t => t.CreatedAt).Take(50).ToListAsync(ct);

    /// <summary>
    /// One of the requester's tasks, read again under their current rights: another person's task, a feature their
    /// role no longer has, or a record they can no longer read is not found; a policy that no longer allows the feature
    /// withholds the answer; changed data marks it out of date.
    /// </summary>
    public async Task<AiTaskView?> GetAsync(Guid id, Guid actor, Role roles, CancellationToken ct)
    {
        var task = await db.AiTasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id && t.RequestedBy == actor, ct);
        var feature = Features.FirstOrDefault(f => f.Key == task?.Feature);
        if (task is null || feature is null || (roles & feature.Roles) == 0)
        {
            return null;
        }

        var context = await feature.BuildContextAsync(task.Refs, ct);
        if (context is null)
        {
            return null;
        }

        var sources = context.Items.Select(i => new AiSource(i.Id, i.Kind, i.Url)).ToList();
        if (task.State != AiTaskState.Completed || task.Result is null)
        {
            return new AiTaskView(task, null, false, null, sources, context.Truncated);
        }

        var settings = await SettingsAsync(ct);
        if (Blocked(feature, settings) is not null || settings.Provider != task.Provider)
        {
            return new AiTaskView(task, null, false, "policy_changed", sources, context.Truncated);
        }

        return new AiTaskView(task, JsonNode.Parse(task.Result) as JsonObject, context.Sha256() != task.ContextSha256, null, sources, context.Truncated);
    }

    /// <summary>Stops one of the requester's unfinished tasks. An answer that arrives later is discarded.</summary>
    public async Task<AiResult<AiTask>> CancelAsync(Guid id, Guid actor, CancellationToken ct)
    {
        var task = await db.AiTasks.SingleOrDefaultAsync(t => t.Id == id && t.RequestedBy == actor, ct);
        if (task is null)
        {
            return AiResult.Fail<AiTask>(AiOutcome.NotFound, "not_found", "Not found.");
        }

        if (task.State is not (AiTaskState.Queued or AiTaskState.Running))
        {
            return AiResult.Fail<AiTask>(AiOutcome.Conflict, "finished", "The task has already finished.");
        }

        task.State = AiTaskState.Cancelled;
        task.Reason = "cancelled_by_person";
        task.FinishedAt = clock.UtcNow;
        task.LeaseOwner = null;
        task.LeaseExpiresAt = null;
        audit.Add("ai_task.cancelled", Tenant, objectType: "ai_task", objectId: id.ToString(), details: new { feature = task.Feature });
        await db.SaveChangesAsync(ct);
        return AiResult.Ok<AiTask>(task);
    }

    private static readonly string[] CircuitReasons = ["timeout", "rate_limited", "provider_error"];

    /// <summary>
    /// The circuit of the organisation in the current scope: open while its last <see cref="AiOptions.CircuitFailures"/>
    /// finished tasks all failed at the provider and the newest of them is younger than <see cref="AiOptions.CircuitMinutes"/>.
    /// Computed from the tasks, so every API and worker process sees the same state.
    /// </summary>
    internal static async Task<DateTimeOffset?> CircuitOpenUntilAsync(AftoryDbContext db, AiOptions options, DateTimeOffset now, CancellationToken ct)
    {
        var n = Math.Max(1, options.CircuitFailures);
        var last = await db.AiTasks.AsNoTracking()
            .Where(t => t.FinishedAt != null && (t.State == AiTaskState.Completed || t.State == AiTaskState.Failed))
            .OrderByDescending(t => t.FinishedAt).Take(n).Select(t => new { t.State, t.Reason, t.FinishedAt }).ToListAsync(ct);
        if (last.Count < n || last.Any(t => t.State != AiTaskState.Failed || !CircuitReasons.Contains(t.Reason)))
        {
            return null;
        }

        var until = last[0].FinishedAt!.Value.AddMinutes(options.CircuitMinutes);
        return until > now ? until : null;
    }
}

/// <summary>Registers the gateway, its features and the adapters the operator allowed.</summary>
public static class AiRegistration
{
    public static IServiceCollection AddAftoryAi(this IServiceCollection services, AiOptions options)
    {
        services.AddSingleton(options);
        if (options.FakeProvider)
        {
            services.AddSingleton<IAiProvider, FakeAiProvider>();
        }

        // The operator's adapters (docs/72 §2). A profile with a problem is reported on the AI page and never called.
        var policy = new AiNetworkPolicy(options.LocalNetworks);
        var problems = policy.Problems.Select(p => new AiProviderProblem("localNetworks", p)).ToList();
        var names = new HashSet<string>(StringComparer.Ordinal) { FakeAiProvider.KindName };
        foreach (var profile in options.Providers.Where(p => !string.IsNullOrWhiteSpace(p.BaseUrl) || !string.IsNullOrWhiteSpace(p.Name)))
        {
            var problem = profile.Problem() ?? (names.Add(profile.Name) ? null : "name: used twice, or reserved");
            if (problem is not null)
            {
                problems.Add(new AiProviderProblem(profile.Name, problem));
                continue;
            }

            services.AddSingleton<IAiProvider>(sp => Create(profile, sp.GetRequiredService<AiTransport>().Create(profile, policy)));
        }

        services.AddSingleton(new AiProviderProblems(problems));
        services.AddSingleton(new AiTransport());

        services.AddScoped<IAiFeature, ConnectionTestFeature>();
        services.AddScoped<IAiFeature, AlertExplainFeature>();
        services.AddScoped<AiGatewayService>();
        services.AddSingleton<AiTaskRunner>();
        return services;
    }

    public static IAiProvider Create(AiProviderProfile profile, HttpMessageHandler handler) => profile.Type switch
    {
        AiProviderTypes.Ollama => new OllamaProvider(profile, handler),
        AiProviderTypes.AzureOpenAi => new AzureOpenAiProvider(profile, handler),
        AiProviderTypes.Anthropic => new AnthropicProvider(profile, handler),
        AiProviderTypes.Gemini => new GeminiProvider(profile, handler),
        _ => new OpenAiChatProvider(profile, handler),
    };

    /// <summary>The refs JSON of a task, for display: e.g. {"alertId": "…"}.</summary>
    public static JsonObject Refs(AiTask task) => JsonNode.Parse(task.Refs) as JsonObject ?? [];

    internal static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
}
