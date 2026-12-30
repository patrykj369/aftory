// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;
using Aftory.Domain.Environments;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Environments;

public sealed record ComponentInput(string? Key, string? Name, ComponentKind? Kind, VersionComparison? Comparison);

public sealed record DictionaryInput(IReadOnlyList<ComponentInput>? Components, int? SourceDays, int? DeclaredDays);

/// <summary>The components in use, and how long facts about them count.</summary>
public sealed record EnvironmentDictionaryView(EnvironmentSettings Settings, IReadOnlyList<EnvironmentComponent> Components);

/// <summary>The organisation's dictionary of components (FR-113, PSCP-182, docs/115 §4), written as a whole with one revision.</summary>
public sealed partial class EnvironmentComponents(AftoryDbContext db, ITenantScope scope, AuditLog audit, Outbox outbox, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Environment dictionary used outside a tenant scope.");

    public async Task<EnvironmentSettings> SettingsAsync(CancellationToken ct) =>
        await db.EnvironmentSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new EnvironmentSettings { TenantId = Tenant };

    public async Task<EnvironmentDictionaryView> GetAsync(CancellationToken ct) =>
        new(await SettingsAsync(ct), await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null).OrderBy(c => c.Kind).ThenBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(ct));

    /// <summary>
    /// Writes the whole dictionary. An entry that is left out is taken off it: its facts stay and it comes back with them
    /// when the same key is added again.
    /// </summary>
    public async Task<Change<EnvironmentDictionaryView>> ReplaceAsync(int expectedRevision, DictionaryInput input, Guid? actor, CancellationToken ct)
    {
        var errors = Validate(input);
        if (errors.Count > 0)
        {
            return Change.Invalid<EnvironmentDictionaryView>(errors);
        }

        var settings = await db.EnvironmentSettings.SingleOrDefaultAsync(ct);
        if ((settings?.Revision ?? 0) != expectedRevision)
        {
            return Change.Stale<EnvironmentDictionaryView>(settings?.Revision ?? 0);
        }

        var now = clock.UtcNow;
        var stored = await db.EnvironmentComponents.ToDictionaryAsync(c => c.Key, StringComparer.Ordinal, ct);
        var given = input.Components!.ToDictionary(c => c.Key!.Trim(), StringComparer.Ordinal);
        int added = 0, changed = 0, removed = 0;
        foreach (var (key, c) in given)
        {
            if (!stored.TryGetValue(key, out var component))
            {
                db.EnvironmentComponents.Add(new EnvironmentComponent
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = Tenant,
                    Key = key,
                    Name = c.Name!.Trim(),
                    Kind = c.Kind!.Value,
                    Comparison = c.Comparison!.Value,
                    CreatedAt = now,
                    CreatedBy = actor,
                });
                added++;
                continue;
            }

            if (component.RemovedAt is null && component.Name == c.Name!.Trim() && component.Kind == c.Kind && component.Comparison == c.Comparison)
            {
                continue;
            }

            component.Name = c.Name!.Trim();
            component.Kind = c.Kind!.Value;
            component.Comparison = c.Comparison!.Value;
            component.RemovedAt = null;
            changed++;
        }

        foreach (var component in stored.Values.Where(c => c.RemovedAt is null && !given.ContainsKey(c.Key)))
        {
            component.RemovedAt = now;
            removed++;
        }

        if (settings is null)
        {
            settings = new EnvironmentSettings { TenantId = Tenant };
            db.EnvironmentSettings.Add(settings);
        }

        var before = new { settings.SourceDays, settings.DeclaredDays };
        settings.SourceDays = input.SourceDays ?? settings.SourceDays;
        settings.DeclaredDays = input.DeclaredDays ?? settings.DeclaredDays;
        settings.Revision = expectedRevision + 1;
        settings.UpdatedAt = now;
        settings.UpdatedBy = actor;
        audit.Add("environment_dictionary.changed", Tenant, objectType: "environment_dictionary", objectId: Tenant.ToString(),
            details: new { settings.Revision, added, changed, removed, before, after = new { settings.SourceDays, settings.DeclaredDays } });
        // A shorter validity or a taken-off component can bring an installation back into the scope of a known issue.
        outbox.Add("environment.dictionary_changed", Tenant, new { settings.Revision });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return Change.Stale<EnvironmentDictionaryView>((await SettingsAsync(ct)).Revision);
        }

        return Change.Done(await GetAsync(ct));
    }

    private static Dictionary<string, string> Validate(DictionaryInput input)
    {
        var errors = new Dictionary<string, string>();
        foreach (var (field, days) in new[] { ("sourceDays", input.SourceDays), ("declaredDays", input.DeclaredDays) })
        {
            if (days is < 1 or > EnvironmentSettings.MaxDays)
            {
                errors[field] = $"Between 1 and {EnvironmentSettings.MaxDays} days.";
            }
        }

        if (input.Components is null)
        {
            errors["components"] = "Required. An empty list takes every component off the dictionary.";
            return errors;
        }

        if (input.Components.Count > EnvironmentComponent.MaxComponents)
        {
            errors["components"] = $"At most {EnvironmentComponent.MaxComponents} components.";
            return errors;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (c, i) in input.Components.Select((c, i) => (c, i)))
        {
            var key = c.Key?.Trim() ?? "";
            if (!KeyPattern().IsMatch(key))
            {
                errors[$"components[{i}].key"] = "1–64 lower-case letters, digits and . _ -, starting with a letter or digit.";
            }
            else if (!seen.Add(key))
            {
                errors[$"components[{i}].key"] = "The same key appears twice.";
            }

            if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Trim().Length > EnvironmentComponent.MaxNameLength || c.Name.Any(char.IsControl))
            {
                errors[$"components[{i}].name"] = "Required, up to 100 characters.";
            }

            if (c.Kind is null)
            {
                errors[$"components[{i}].kind"] = "One of " + string.Join(", ", Enum.GetValues<ComponentKind>().Select(k => SnakeEnumPublic.ToWire(k))) + ".";
            }

            if (c.Comparison is null)
            {
                errors[$"components[{i}].comparison"] = "One of " + string.Join(", ", Enum.GetValues<VersionComparison>().Select(k => SnakeEnumPublic.ToWire(k))) + ".";
            }
        }

        return errors;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$")]
    private static partial Regex KeyPattern();
}
