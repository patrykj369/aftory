// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Ai;

/// <summary>
/// The adapters one organisation can use (docs/73 §2): the installation's (operator) and its own outside services
/// (BYOK), chosen as "@name". An organisation's adapter is built per task from its profile, with the key decrypted only
/// then, on the guarded transport for outside services. Nothing here returns a key or an address of the installation.
/// </summary>
public sealed class AiProviderCatalog(AftoryDbContext db, IEnumerable<IAiProvider> installation, AiTransport transport, AiNetworkPolicy policy,
    IDataProtectionProvider protection, AiOptions options)
{
    public const string ProfilePrefix = "@";
    public const string KeyPurpose = "Aftory.Ai.ProfileKey.v1";

    public IReadOnlyList<IAiProvider> Installation { get; } = [.. installation];

    public static string KindOf(AiProfile profile) => ProfilePrefix + profile.Name;

    public async Task<IReadOnlyList<AiProviderInfo>> ListAsync(CancellationToken ct)
    {
        // A profile whose address the operator no longer lists is not offered: settings that use it see provider_missing.
        var own = (await db.AiProfiles.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct)).Where(p => AiExternalEndpoints.Allowed(options, p.BaseUrl));
        return
        [
            .. Installation.Select(p => new AiProviderInfo(p.Kind, p.Type, p.Model, p.Support, p.Location, p.Synthetic, "installation")),
            .. own.Select(p => new AiProviderInfo(KindOf(p), p.Type, p.Model, AiProviderTypes.Support(p.Type), AiProviderLocation.External, false, "organisation")),
        ];
    }

    /// <summary>The adapter for a task, or null when it no longer exists.</summary>
    public async Task<IAiProvider?> ResolveAsync(string kind, CancellationToken ct)
    {
        if (!kind.StartsWith(ProfilePrefix, StringComparison.Ordinal))
        {
            return Installation.FirstOrDefault(p => p.Kind == kind);
        }

        var name = kind[ProfilePrefix.Length..];
        var profile = await db.AiProfiles.AsNoTracking().SingleOrDefaultAsync(p => p.Name == name, ct);
        if (profile is null || !AiExternalEndpoints.Allowed(options, profile.BaseUrl))
        {
            return null;
        }

        var runtime = new AiProviderProfile
        {
            Name = kind,
            Type = profile.Type,
            BaseUrl = profile.BaseUrl,
            Model = profile.Model,
            ApiVersion = profile.ApiVersion,
            ApiKey = protection.CreateProtector(KeyPurpose).Unprotect(profile.KeyProtected),
            Location = "external",
        };
        return AiRegistration.Create(runtime, transport.Create(runtime, policy));
    }
}

public sealed record AiProfileInput(string? Name, string? Type, string? BaseUrl, string? Model, string? ApiKey, string? ApiVersion, int? Revision);

/// <summary>
/// An organisation's own outside AI services (BYOK, docs/73 §2), Administrator only. The address must be one the operator
/// lists; the key is encrypted at once and never returned. Changing the model or the key stops unfinished tasks on the
/// adapter; a profile in use cannot be deleted until the settings stop using it.
/// </summary>
public sealed class AiProfileService(AftoryDbContext db, ITenantScope scope, AiOptions options, IDataProtectionProvider protection, AuditLog audit,
    IClock clock)
{
    public static readonly string[] Types = [AiProviderTypes.OpenAiCompatible, AiProviderTypes.OpenAi, AiProviderTypes.AzureOpenAi, AiProviderTypes.Anthropic,
        AiProviderTypes.Gemini];

    public const int MaxProfiles = 10;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("AI used outside a tenant scope.");

    private IDataProtector Protector => protection.CreateProtector(AiProviderCatalog.KeyPurpose);

    public async Task<IReadOnlyList<AiProfile>> ListAsync(CancellationToken ct) => await db.AiProfiles.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);

    public async Task<AiResult<AiProfile>> CreateAsync(AiProfileInput input, Guid actor, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Unavailable, "ai_disabled", "AI is switched off on this installation by its operator.");
        }

        var name = input.Name?.Trim() ?? "";
        if (name.Length is 0 or > 30 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Invalid, "invalid", "1-30 letters, digits, '-', '_' or '.'.", "name");
        }

        if (input.Type is null || !Types.Contains(input.Type))
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Invalid, "invalid", $"One of {string.Join(", ", Types)}.", "type");
        }

        var url = AiExternalEndpoints.Normalise(input.BaseUrl ?? "");
        if (!AiExternalEndpoints.Allowed(options, url))
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Invalid, "endpoint_not_allowed", "Choose an address the operator of this installation allows.", "baseUrl");
        }

        if (Check(input.Type, url, input.Model, input.ApiKey, input.ApiVersion) is { } problem)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Invalid, "invalid", problem.Detail, problem.Field);
        }

        if (await db.AiProfiles.CountAsync(ct) >= MaxProfiles)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Conflict, "too_many", $"An organisation has at most {MaxProfiles} adapters of its own.");
        }

        if (await db.AiProfiles.AnyAsync(p => p.Name == name, ct))
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Conflict, "name_taken", "The organisation already has an adapter of this name.", "name");
        }

        var now = clock.UtcNow;
        var profile = new AiProfile
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Name = name,
            Type = input.Type,
            BaseUrl = url,
            Model = input.Model!.Trim(),
            ApiVersion = string.IsNullOrWhiteSpace(input.ApiVersion) ? null : input.ApiVersion.Trim(),
            KeyProtected = Protector.Protect(input.ApiKey!.Trim()),
            KeyUpdatedAt = now,
            Revision = 1,
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
            UpdatedBy = actor,
        };
        db.AiProfiles.Add(profile);
        audit.Add("ai_profile.created", Tenant, objectType: "ai_profile", objectId: profile.Id.ToString(),
            details: new { name, type = profile.Type, baseUrl = url, model = profile.Model });
        await db.SaveChangesAsync(ct);
        return AiResult.Ok(profile);
    }

    /// <summary>A new model, API version or key (rotation). Unfinished tasks on the adapter stop; later answers are discarded.</summary>
    public async Task<AiResult<AiProfile>> UpdateAsync(Guid id, AiProfileInput input, Guid actor, CancellationToken ct)
    {
        var profile = await db.AiProfiles.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (profile is null)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.NotFound, "not_found", "Not found.");
        }

        if (input.Revision != profile.Revision)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Conflict, "changed", "The adapter changed meanwhile. Reload and try again.");
        }

        var model = input.Model?.Trim() ?? profile.Model;
        var key = string.IsNullOrWhiteSpace(input.ApiKey) ? null : input.ApiKey.Trim();
        var apiVersion = input.ApiVersion is null ? profile.ApiVersion : string.IsNullOrWhiteSpace(input.ApiVersion) ? null : input.ApiVersion.Trim();
        if (Check(profile.Type, profile.BaseUrl, model, key ?? "kept", apiVersion) is { } problem)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Invalid, "invalid", problem.Detail, problem.Field);
        }

        var now = clock.UtcNow;
        profile.Model = model;
        profile.ApiVersion = apiVersion;
        if (key is not null)
        {
            profile.KeyProtected = Protector.Protect(key);
            profile.KeyUpdatedAt = now;
        }

        profile.Revision++;
        profile.UpdatedAt = now;
        profile.UpdatedBy = actor;
        var stopped = await StopTasksAsync(AiProviderCatalog.KindOf(profile), ct);
        audit.Add("ai_profile.updated", Tenant, objectType: "ai_profile", objectId: profile.Id.ToString(),
            details: new { name = profile.Name, model, apiVersion, keyRotated = key is not null, stoppedTasks = stopped, profile.Revision });
        await db.SaveChangesAsync(ct);
        return AiResult.Ok(profile);
    }

    public async Task<AiResult<AiProfile>> DeleteAsync(Guid id, CancellationToken ct)
    {
        var profile = await db.AiProfiles.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (profile is null)
        {
            return AiResult.Fail<AiProfile>(AiOutcome.NotFound, "not_found", "Not found.");
        }

        var kind = AiProviderCatalog.KindOf(profile);
        var settings = await db.AiSettings.AsNoTracking().SingleOrDefaultAsync(ct);
        if (settings is not null && settings.Mode != AiMode.Disabled && (settings.Provider == kind || settings.FeatureProviders.ContainsValue(kind)))
        {
            return AiResult.Fail<AiProfile>(AiOutcome.Conflict, "in_use", "The settings still use this adapter. Choose another one first.");
        }

        db.AiProfiles.Remove(profile);
        var stopped = await StopTasksAsync(kind, ct);
        audit.Add("ai_profile.deleted", Tenant, objectType: "ai_profile", objectId: profile.Id.ToString(), details: new { name = profile.Name, stoppedTasks = stopped });
        await db.SaveChangesAsync(ct);
        return AiResult.Ok(profile);
    }

    private async Task<int> StopTasksAsync(string kind, CancellationToken ct)
    {
        var tasks = await db.AiTasks.Where(t => t.Provider == kind && (t.State == AiTaskState.Queued || t.State == AiTaskState.Running)).ToListAsync(ct);
        foreach (var task in tasks)
        {
            task.State = AiTaskState.Cancelled;
            task.Reason = "policy_changed";
            task.FinishedAt = clock.UtcNow;
            task.LeaseOwner = null;
            task.LeaseExpiresAt = null;
        }

        return tasks.Count;
    }

    private static (string Field, string Detail)? Check(string type, string url, string? model, string? key, string? apiVersion)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 1000)
        {
            return ("apiKey", "Required, at most 1000 characters.");
        }

        if (apiVersion is { Length: > 40 })
        {
            return ("apiVersion", "At most 40 characters.");
        }

        var problem = new AiProviderProfile { Name = "check", Type = type, BaseUrl = url, Model = model ?? "", ApiKey = key, ApiVersion = apiVersion, Location = "external" }
            .Problem();
        return problem is null ? null : (problem.Split(':')[0], problem);
    }
}
