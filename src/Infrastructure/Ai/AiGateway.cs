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

public sealed record AiSettingsInput(string? Mode, string? Provider, IReadOnlyList<string>? Features, int? Revision,
    IReadOnlyDictionary<string, string>? FeatureProviders = null, IReadOnlyList<string>? Consents = null, int? TasksPerDay = null, long? TokensPerMonth = null);

/// <summary>An adapter as organisations see it: never its address or key. Owner: the installation's operator or the organisation (BYOK).</summary>
public sealed record AiProviderInfo(string Kind, string Type, string? Model, string Support, AiProviderLocation Location, bool Synthetic,
    string Owner = "installation");

public sealed record AiFeatureInfo(string Key, int Version, Role Roles, AiDataClass DataClass, bool Enabled, string? UnavailableReason, string? Provider,
    IReadOnlyList<string> ExternalCategories, IReadOnlyList<string> LocalOnlyCategories, AiConsent? Consent);

/// <summary>This month's use (UTC) against the organisation's limits; tokens estimated from text length where an adapter reported none.</summary>
public sealed record AiUsageInfo(DateOnly Month, int Calls, long InputTokens, long OutputTokens, long EstimatedTokens, int TasksToday, int TasksPerDay,
    long? TokensPerMonth)
{
    public long Tokens => InputTokens + OutputTokens + EstimatedTokens;
}

public sealed record AiStatus(bool InstanceEnabled, AiSettings Settings, IReadOnlyList<AiProviderInfo> Providers, IReadOnlyList<AiFeatureInfo> Features,
    DateTimeOffset? CircuitOpenUntil, int Queued, int Running, IReadOnlyDictionary<string, int> Last7Days, int? InputTokens7Days, int? OutputTokens7Days,
    IReadOnlyList<AiProviderProblem> ProviderProblems, IReadOnlyList<string> ExternalEndpoints, AiUsageInfo Usage);

public sealed record AiProviderProblem(string Name, string Problem);

/// <summary>Adapter profiles the operator wrote but that cannot be offered, with the reason (no address, no key ever).</summary>
public sealed record AiProviderProblems(IReadOnlyList<AiProviderProblem> Items);

public sealed record AiSource(string Id, string Kind, string? Url, string? RecordKind = null, string? RecordId = null);

/// <summary>
/// A task as its requester sees it: the answer only while the policy still allows it, marked out of date when the data
/// changed, with the fields that were not sent to the adapter and how many texts were masked.
/// </summary>
public sealed record AiTaskView(AiTask Task, JsonObject? Result, bool Stale, string? Withheld, IReadOnlyList<AiSource> Sources, IReadOnlyList<string> Truncated,
    IReadOnlyList<string> Omitted, int Redactions);

/// <summary>
/// The only way into AI (PSCP-093, docs/71; privacy and limits PSCP-095, docs/73): checks the instance switch, the
/// organisation's mode, features, adapters, consent and limits, the requester's role and the referenced records, the
/// queue limit and the circuit, then queues a task. Nothing here calls an adapter; <see cref="AiTaskRunner"/> does, in
/// its own pool. Answers are read back only by their requester, under their rights at the time of reading.
/// </summary>
public sealed class AiGatewayService(AftoryDbContext db, ITenantScope scope, AiOptions options, AiProviderCatalog catalog, AiProviderProblems problems,
    IEnumerable<IAiFeature> features, AuditLog audit, AuditContext auditContext, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("AI used outside a tenant scope.");

    public AiProviderCatalog Catalog => catalog;

    public IReadOnlyList<IAiFeature> Features { get; } = [.. features];

    public static string Wire(AiMode mode) => mode switch { AiMode.LocalOnly => "local_only", AiMode.ExternalAllowed => "external_allowed", _ => "disabled" };

    public async Task<AiSettings> SettingsAsync(CancellationToken ct) =>
        await db.AiSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new AiSettings { TenantId = Tenant };

    /// <summary>The adapter a feature runs on: its own choice, or the organisation's default.</summary>
    public static string? ProviderFor(IAiFeature feature, AiSettings settings) =>
        settings.Mode == AiMode.Disabled ? null : settings.FeatureProviders.GetValueOrDefault(feature.Key) ?? settings.Provider;

    /// <summary>The consent for this feature, if it still covers what the feature would send outside now.</summary>
    public static AiConsent? ValidConsent(IAiFeature feature, AiSettings settings) =>
        settings.Consents.FirstOrDefault(c => c.Feature == feature.Key && c.FeatureVersion == feature.Version
            && c.Categories.SequenceEqual(AiContextPolicy.ExternalCategories(feature), StringComparer.Ordinal));

    /// <summary>Works on organisation data of which nothing may leave: no consent can change that.</summary>
    public static bool LocalOnly(IAiFeature feature) => feature.DataClass == AiDataClass.Organisation && feature.Categories.All(c => !c.ExternalAllowed);

    /// <summary>Why a feature cannot run for this organisation now (settings only, not usage), or null when it can.</summary>
    public string? Blocked(IAiFeature feature, AiSettings settings, IReadOnlyList<AiProviderInfo> providers)
    {
        if (!options.Enabled)
        {
            return "ai_disabled";
        }

        if (settings.Mode == AiMode.Disabled || !settings.Features.Contains(feature.Key))
        {
            return "feature_disabled";
        }

        var kind = ProviderFor(feature, settings);
        var provider = providers.FirstOrDefault(p => p.Kind == kind);
        if (provider is null)
        {
            return "provider_missing";
        }

        if (provider.Location == AiProviderLocation.External)
        {
            if (settings.Mode != AiMode.ExternalAllowed)
            {
                return "provider_not_local";
            }

            // A feature whose every category is local only has nothing it may send outside (docs/75 §4).
            if (LocalOnly(feature))
            {
                return "local_only_feature";
            }

            // An outside service costs money: no call without a monthly ceiling (T-AI-03).
            if (settings.TokensPerMonth is null or <= 0)
            {
                return "budget_needed";
            }

            // Organisation data leaves only with the Administrator's consent to exactly these categories (T-AI-06).
            if (feature.DataClass == AiDataClass.Organisation && ValidConsent(feature, settings) is null)
            {
                return "consent_needed";
            }
        }

        return null;
    }

    private static DateOnly MonthOf(DateTimeOffset t) => new(t.UtcDateTime.Year, t.UtcDateTime.Month, 1);

    public async Task<AiUsageInfo> UsageAsync(AiSettings settings, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var month = MonthOf(now);
        var rows = await db.AiUsage.AsNoTracking().Where(u => u.Month == month).ToListAsync(ct);
        var dayStart = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var today = await db.AiTasks.CountAsync(t => t.CreatedAt >= dayStart, ct);
        var perDay = Math.Min(settings.TasksPerDay ?? int.MaxValue, Math.Max(1, options.MaxTasksPerDayPerTenant));
        return new AiUsageInfo(month, rows.Sum(r => r.Calls), rows.Sum(r => r.InputTokens), rows.Sum(r => r.OutputTokens), rows.Sum(r => r.EstimatedTokens),
            today, perDay, settings.TokensPerMonth);
    }

    /// <summary>budget_exhausted when today's tasks or this month's tokens reached the organisation's limit.</summary>
    public static string? UsageBlocked(AiUsageInfo usage, bool countingNewTask) =>
        (countingNewTask && usage.TasksToday >= usage.TasksPerDay) || (usage.TokensPerMonth is > 0 && usage.Tokens >= usage.TokensPerMonth)
            ? "budget_exhausted"
            : null;

    public async Task<AiStatus> StatusAsync(CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        var providers = await catalog.ListAsync(ct);
        var since = clock.UtcNow.AddDays(-7);
        var recent = await db.AiTasks.AsNoTracking().Where(t => t.CreatedAt >= since)
            .GroupBy(t => t.State).Select(g => new { State = g.Key, Count = g.Count() }).ToListAsync(ct);
        var tokens = await db.AiTasks.AsNoTracking().Where(t => t.CreatedAt >= since && t.State == AiTaskState.Completed)
            .Select(t => new { t.InputTokens, t.OutputTokens }).ToListAsync(ct);
        int? Sum(IEnumerable<int?> values) => values.Any() && values.All(v => v is not null) ? values.Sum() : null;
        var counts = recent.ToDictionary(r => Persistence.Configurations.SnakeEnumPublic.ToWire(r.State), r => r.Count);
        var usage = await UsageAsync(settings, ct);
        var usageBlocked = UsageBlocked(usage, countingNewTask: true);
        return new AiStatus(options.Enabled, settings, providers,
            [
                .. Features.Select(f => new AiFeatureInfo(f.Key, f.Version, f.Roles, f.DataClass, settings.Features.Contains(f.Key),
                    Blocked(f, settings, providers) ?? usageBlocked, ProviderFor(f, settings), AiContextPolicy.ExternalCategories(f),
                    AiContextPolicy.LocalOnlyCategories(f), ValidConsent(f, settings))),
            ],
            await CircuitOpenUntilAsync(db, options, clock.UtcNow, ct), counts.GetValueOrDefault("queued"), counts.GetValueOrDefault("running"), counts,
            Sum(tokens.Select(t => t.InputTokens)), Sum(tokens.Select(t => t.OutputTokens)), problems.Items, AiExternalEndpoints.List(options), usage);
    }

    /// <summary>
    /// Mode, adapters, features, consents and limits (Administrator). Switching off, taking a feature or an adapter away,
    /// or withdrawing a consent stops the organisation's unfinished tasks it concerns at once; an answer that arrives after
    /// that is discarded.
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

        var unknown = (input.Features ?? []).Concat(input.FeatureProviders?.Keys ?? []).Concat(input.Consents ?? [])
            .FirstOrDefault(f => Features.All(x => x.Key != f));
        if (unknown is not null)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "invalid", $"Unknown feature '{unknown}'.", "features");
        }

        if (input.TasksPerDay is < 0 || input.TasksPerDay > Math.Max(1, options.MaxTasksPerDayPerTenant))
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "invalid", $"0 (the installation's limit) to {options.MaxTasksPerDayPerTenant}.", "tasksPerDay");
        }

        if (input.TokensPerMonth is < 0 || (options.MaxTokensPerMonthPerTenant > 0 && input.TokensPerMonth > options.MaxTokensPerMonthPerTenant))
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "invalid",
                options.MaxTokensPerMonthPerTenant > 0 ? $"0 (none) to {options.MaxTokensPerMonthPerTenant}." : "0 (none) or more.", "tokensPerMonth");
        }

        var settings = await db.AiSettings.SingleOrDefaultAsync(ct);
        var current = settings ?? new AiSettings { TenantId = Tenant };
        if (input.Revision != current.Revision)
        {
            return AiResult.Fail<AiSettings>(AiOutcome.Conflict, "changed", "The settings changed meanwhile. Reload and try again.");
        }

        var nextMode = mode ?? current.Mode;
        var nextProvider = nextMode == AiMode.Disabled ? null : input.Provider ?? current.Provider;
        var nextFeatureProviders = nextMode == AiMode.Disabled
            ? []
            : (input.FeatureProviders ?? current.FeatureProviders).Where(p => !string.IsNullOrWhiteSpace(p.Value))
                .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var providers = await catalog.ListAsync(ct);
        if (nextMode != AiMode.Disabled)
        {
            if (!options.Enabled)
            {
                return AiResult.Fail<AiSettings>(AiOutcome.Unavailable, "ai_disabled", "AI is switched off on this installation by its operator.");
            }

            foreach (var kind in nextFeatureProviders.Values.Prepend(nextProvider))
            {
                var provider = providers.FirstOrDefault(p => p.Kind == kind);
                if (provider is null)
                {
                    return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "provider_missing", "Choose an adapter this installation or organisation offers.", "provider");
                }

                if (nextMode == AiMode.LocalOnly && provider.Location != AiProviderLocation.Local)
                {
                    return AiResult.Fail<AiSettings>(AiOutcome.Invalid, "provider_not_local", "Local only takes a local adapter.", "provider");
                }
            }
        }

        var now = clock.UtcNow;
        var asked = (input.Consents ?? current.Consents.Select(c => c.Feature)).ToHashSet(StringComparer.Ordinal);
        var nextConsents = new List<AiConsent>();
        var given = new List<AiConsent>();
        foreach (var feature in Features.Where(f => f.DataClass == AiDataClass.Organisation && !LocalOnly(f) && asked.Contains(f.Key)))
        {
            var kept = ValidConsent(feature, current);
            var consent = kept ?? new AiConsent(feature.Key, feature.Version, AiContextPolicy.ExternalCategories(feature), actor, now);
            nextConsents.Add(consent);
            if (kept is null)
            {
                given.Add(consent);
            }
        }

        var withdrawn = current.Consents.Where(c => nextConsents.All(n => n.Feature != c.Feature)).Select(c => c.Feature).ToList();
        var nextFeatures = (input.Features ?? current.Features).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (settings is null)
        {
            db.AiSettings.Add(current);
        }

        current.Mode = nextMode;
        current.Provider = nextProvider;
        current.Features = nextFeatures;
        current.FeatureProviders = nextFeatureProviders;
        current.Consents = nextConsents;
        current.TasksPerDay = input.TasksPerDay is null ? current.TasksPerDay : input.TasksPerDay == 0 ? null : input.TasksPerDay;
        current.TokensPerMonth = input.TokensPerMonth is null ? current.TokensPerMonth : input.TokensPerMonth == 0 ? null : input.TokensPerMonth;
        current.Revision++;
        current.UpdatedAt = now;
        current.UpdatedBy = actor;

        // Whatever the new settings no longer allow stops now: no queued call goes out under a withdrawn decision.
        var stop = await db.AiTasks.Where(t => t.State == AiTaskState.Queued || t.State == AiTaskState.Running).ToListAsync(ct);
        foreach (var task in stop)
        {
            var feature = Features.FirstOrDefault(f => f.Key == task.Feature);
            var blocked = feature is null ? "feature_changed" : Blocked(feature, current, providers);
            if (feature is not null && blocked is null && ProviderFor(feature, current) == task.Provider)
            {
                continue;
            }

            task.State = AiTaskState.Cancelled;
            task.Reason = "policy_changed";
            task.FinishedAt = now;
            task.LeaseOwner = null;
            task.LeaseExpiresAt = null;
        }

        audit.Add("ai_settings.changed", Tenant, objectType: "ai_settings", objectId: Tenant.ToString(),
            details: new
            {
                mode = Wire(nextMode),
                provider = nextProvider,
                features = nextFeatures,
                featureProviders = nextFeatureProviders,
                consents = nextConsents.Select(c => c.Feature),
                tasksPerDay = current.TasksPerDay,
                tokensPerMonth = current.TokensPerMonth,
                current.Revision,
            });
        foreach (var consent in given)
        {
            audit.Add("ai_consent.given", Tenant, objectType: "ai_settings", objectId: Tenant.ToString(),
                details: new { feature = consent.Feature, version = consent.FeatureVersion, categories = consent.Categories });
        }

        foreach (var feature in withdrawn)
        {
            audit.Add("ai_consent.withdrawn", Tenant, objectType: "ai_settings", objectId: Tenant.ToString(), details: new { feature });
        }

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
        var providers = await catalog.ListAsync(ct);
        if (Blocked(feature, settings, providers) is { } blocked)
        {
            await RefuseAsync(feature.Key, blocked, ct);
            return AiResult.Fail<AiTask>(AiOutcome.Unavailable, blocked, BlockedText(blocked));
        }

        if (UsageBlocked(await UsageAsync(settings, ct), countingNewTask: true) is { } exhausted)
        {
            await RefuseAsync(feature.Key, exhausted, ct);
            return AiResult.Fail<AiTask>(AiOutcome.Unavailable, exhausted, BlockedText(exhausted));
        }

        if (await feature.BuildContextAsync(normalised, ct) is not { } asked)
        {
            return AiResult.Fail<AiTask>(AiOutcome.NotFound, "not_found", "Not found.");
        }

        if (asked.NoData)
        {
            return AiResult.Fail<AiTask>(AiOutcome.Conflict, "no_data", "Aftory has no records in this scope to answer from; no model was asked.");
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
            ProductIds = scope.Products is { } limit ? [.. limit] : null,
            Provider = ProviderFor(feature, settings)!,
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
        "provider_missing" => "The organisation's AI adapter is not available.",
        "provider_not_local" => "Local only allows a local adapter.",
        "local_only_feature" => "This feature works only with a local adapter: none of its data may go to an outside service.",
        "budget_needed" => "An outside AI service needs a monthly token limit in the organisation's AI settings first.",
        "consent_needed" => "This feature sends the organisation's data to an outside service only after an Administrator agrees to the data it sends.",
        "budget_exhausted" => "The organisation's AI limit for today or this month is used up. Everything else works as usual.",
        _ => "AI is not available now.",
    };

    private Task RefuseAsync(string feature, string code, CancellationToken ct) =>
        audit.AppendAsync("ai_task.refused", Tenant, AuditOutcome.Denied, "ai_task", null, new { feature, code }, ct);

    /// <summary>The person's own tasks, without those made while they could see more products than now (PSCP-149).</summary>
    private IQueryable<AiTask> OwnTasks(Guid actor)
    {
        var own = db.AiTasks.Where(t => t.RequestedBy == actor);
        if (scope.Products is not { } limit)
        {
            return own;
        }

        var visible = limit.ToArray();
        return own.Where(t => t.ProductIds != null && t.ProductIds.All(p => visible.Contains(p)));
    }

    /// <summary>The requester's own tasks, newest first.</summary>
    public async Task<IReadOnlyList<AiTask>> ListAsync(Guid actor, CancellationToken ct) =>
        await OwnTasks(actor).AsNoTracking().OrderByDescending(t => t.CreatedAt).Take(50).ToListAsync(ct);

    /// <summary>
    /// One of the requester's tasks, read again under their current rights: another person's task, a feature their
    /// role no longer has, or a record they can no longer read is not found; a policy that no longer allows the feature
    /// withholds the answer; changed data marks it out of date.
    /// </summary>
    public async Task<AiTaskView?> GetAsync(Guid id, Guid actor, Role roles, CancellationToken ct)
    {
        var task = await OwnTasks(actor).AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct);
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

        var providers = await catalog.ListAsync(ct);
        var location = providers.FirstOrDefault(p => p.Kind == task.Provider)?.Location ?? AiProviderLocation.External;
        var prepared = AiContextPolicy.Apply(feature, context, location);
        var sources = context.Items.Where(i => i.Evidence).Select(i => new AiSource(i.Id, i.Kind, i.Url, i.Record?.Kind, i.Record?.Id)).ToList();
        if (task.State != AiTaskState.Completed || task.Result is null)
        {
            return new AiTaskView(task, null, false, null, sources, context.Truncated, prepared.Omitted, prepared.Redactions);
        }

        var settings = await SettingsAsync(ct);
        if (Blocked(feature, settings, providers) is not null || ProviderFor(feature, settings) != task.Provider)
        {
            return new AiTaskView(task, null, false, "policy_changed", sources, context.Truncated, prepared.Omitted, prepared.Redactions);
        }

        return new AiTaskView(task, JsonNode.Parse(task.Result) as JsonObject, context.Sha256() != task.ContextSha256, null, sources, context.Truncated,
            prepared.Omitted, prepared.Redactions);
    }

    /// <summary>Stops one of the requester's unfinished tasks. An answer that arrives later is discarded.</summary>
    public async Task<AiResult<AiTask>> CancelAsync(Guid id, Guid actor, CancellationToken ct)
    {
        var task = await OwnTasks(actor).SingleOrDefaultAsync(t => t.Id == id, ct);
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

    /// <summary>
    /// Adds one call to the organisation's use this month (inside its tenant scope). Tokens the adapter did not report
    /// are counted from text length, so a limit still holds for an adapter that reports nothing.
    /// </summary>
    public async Task RecordUsageAsync(string provider, AiResponse response, int promptChars, CancellationToken ct)
    {
        var estimated = response.InputTokens is null || response.OutputTokens is null
            ? (long)Math.Ceiling((response.InputTokens is null ? promptChars : 0) / 4.0) + (long)Math.Ceiling((response.OutputTokens is null ? response.Text.Length : 0) / 4.0)
            : 0;
        long input = response.InputTokens ?? 0, output = response.OutputTokens ?? 0;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO aftory.ai_usage (tenant_id, month, provider, calls, input_tokens, output_tokens, estimated_tokens)
            VALUES ({Tenant}, {MonthOf(clock.UtcNow)}, {provider}, 1, {input}, {output}, {estimated})
            ON CONFLICT (tenant_id, month, provider) DO UPDATE
               SET calls = ai_usage.calls + 1, input_tokens = ai_usage.input_tokens + EXCLUDED.input_tokens,
                   output_tokens = ai_usage.output_tokens + EXCLUDED.output_tokens, estimated_tokens = ai_usage.estimated_tokens + EXCLUDED.estimated_tokens
            """, ct);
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
        services.AddSingleton(policy);
        services.AddScoped<AiProviderCatalog>();
        services.AddScoped<AiProfileService>();

        services.AddScoped<IAiFeature, ConnectionTestFeature>();
        services.AddScoped<IAiFeature, AlertExplainFeature>();
        services.AddScoped<IAiFeature, NoticeDraftFeature>();
        services.AddScoped<IAiFeature, DataAnswerFeature>();
        services.AddScoped<IAiFeature, ReportNarrativeFeature>();
        services.AddScoped<IAiFeature, RemediationAdviceFeature>();
        services.AddScoped<IAiFeature, CraDraftFeature>();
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
