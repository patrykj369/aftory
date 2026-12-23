// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using Aftory.Domain.Intake;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Intake;

/// <summary>The operator's side of the public report form (docs/81 §4). Off by default: then no organisation can open one.</summary>
public sealed class IntakeOptions
{
    public bool PublicForm { get; init; }

    /// <summary>Reports one client address may send in an hour, counted in memory per API instance.</summary>
    public int FormReportsPerAddressPerHour { get; init; } = 5;

    /// <summary>Times one client address may open forms in a minute.</summary>
    public int FormViewsPerAddressPerMinute { get; init; } = 60;

    /// <summary>Reports one organisation's form takes in 24 hours.</summary>
    public int FormReportsPerDay { get; init; } = 50;

    /// <summary>Undecided form reports after which the form refuses more, until somebody has worked through them.</summary>
    public int MaxUndecidedFormReports { get; init; } = 200;

    public int MaxFormBytes { get; init; } = 64 * 1024;
}

public sealed record IntakeSettingsInput(int Revision, IReadOnlyList<string> Contacts, string? PolicyUrl, string? EncryptionUrl, string? AcknowledgmentsUrl,
    string? CanonicalUrl, IReadOnlyList<string> Languages, DateTimeOffset? SecurityTxtExpiresAt, int AcknowledgeDays, int DecisionDays, bool PublicForm);

public enum IntakeOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
    Full,
}

public sealed record IntakeResult<T>(IntakeOutcome Outcome, T? Value, string? Field = null, string? Detail = null);

/// <summary>What the form shows before anybody is signed in: whose form it is and what to expect.</summary>
public sealed record PublicFormView(Guid TenantId, string Organisation, IntakeSettings Settings);

/// <summary>
/// The organisation's side of taking vulnerability reports (PSCP-099, docs/81): contacts, answer times, the texts to
/// publish and the public form. Aftory writes the texts; publishing them is the organisation's step.
/// </summary>
public sealed class IntakeDesk(AftoryDbContext db, TenantScope scope, IntakeOptions options, WebhookOptions web, AuditLog audit, IClock clock)
{
    public const int MaxContacts = 5;
    public const int MaxDays = 365;

    private Guid Tenant => db.CurrentTenantId;

    public bool OperatorAllowsForm => options.PublicForm;

    public async Task<IntakeSettings> SettingsAsync(CancellationToken ct) =>
        await db.IntakeSettings.AsNoTracking().SingleOrDefaultAsync(ct) ?? new IntakeSettings { TenantId = Tenant };

    /// <summary>The form's address while it is open; a path only when the operator has not set the public address.</summary>
    public string? FormAddress(IntakeSettings settings)
    {
        if (!options.PublicForm || !settings.PublicForm || settings.FormKey is not { } key)
        {
            return null;
        }

        var path = $"/report/{key}";
        return web.Link(path) ?? path;
    }

    public async Task<IntakeResult<IntakeSettings>> SaveAsync(IntakeSettingsInput input, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        IntakeResult<IntakeSettings> Invalid(string field, string detail) => new(IntakeOutcome.Invalid, null, field, detail);

        var contacts = new List<string>();
        foreach (var value in input.Contacts)
        {
            if (DisclosureContacts.Normalise(value) is not { } contact)
            {
                return Invalid("contacts", "An e-mail address, a phone number with a country code (+48...) or an https:// address.");
            }

            if (!contacts.Contains(contact, StringComparer.Ordinal))
            {
                contacts.Add(contact);
            }
        }

        if (contacts.Count > MaxContacts)
        {
            return Invalid("contacts", $"At most {MaxContacts} contacts.");
        }

        var urls = new Dictionary<string, string?>();
        foreach (var (field, value) in new[] { ("policyUrl", input.PolicyUrl), ("encryptionUrl", input.EncryptionUrl),
            ("acknowledgmentsUrl", input.AcknowledgmentsUrl), ("canonicalUrl", input.CanonicalUrl) })
        {
            urls[field] = string.IsNullOrWhiteSpace(value) ? null : DisclosureContacts.Https(value);
            if (urls[field] is null && !string.IsNullOrWhiteSpace(value))
            {
                return Invalid(field, "An https:// address, at most 300 characters.");
            }
        }

        var languages = input.Languages.Select(l => l?.Trim() ?? "").Distinct(StringComparer.Ordinal).ToList();
        if (languages.Count > 10 || languages.Any(l => !DisclosureContacts.IsLanguage(l)))
        {
            return Invalid("languages", "Up to 10 language tags such as pl or en.");
        }

        if (input.SecurityTxtExpiresAt is { } expires && (expires <= now || expires > now + SecurityTxt.MaxValidity))
        {
            return Invalid("securityTxtExpiresAt", "A date in the future, at most a year ahead.");
        }

        if (input.AcknowledgeDays is < 1 or > MaxDays)
        {
            return Invalid("acknowledgeDays", $"Between 1 and {MaxDays}.");
        }

        if (input.DecisionDays < input.AcknowledgeDays || input.DecisionDays > MaxDays)
        {
            return Invalid("decisionDays", $"Not shorter than the time to acknowledge, at most {MaxDays}.");
        }

        var settings = await db.IntakeSettings.SingleOrDefaultAsync(ct);
        if ((settings?.Revision ?? 0) != input.Revision)
        {
            return new(IntakeOutcome.Conflict, null, Detail: "Somebody changed these settings in the meantime. Load them again.");
        }

        if (input.PublicForm && !(settings?.PublicForm ?? false) && !options.PublicForm)
        {
            return new(IntakeOutcome.Conflict, null, Detail: "The operator of this installation has not allowed public forms.");
        }

        if (input.PublicForm && contacts.Count == 0)
        {
            // CRA art. 13(17): the single point of contact is not limited to automated tools.
            return Invalid("contacts", "The form cannot be the only way to reach you: add an e-mail address or a phone number.");
        }

        if (input.PublicForm && contacts.All(c => c.StartsWith("https:", StringComparison.Ordinal)))
        {
            return Invalid("contacts", "The form cannot be the only way to reach you: add an e-mail address or a phone number.");
        }

        if (settings is null)
        {
            settings = new IntakeSettings { TenantId = Tenant };
            db.IntakeSettings.Add(settings);
        }

        var opened = input.PublicForm && !settings.PublicForm;
        settings.Contacts = contacts;
        settings.PolicyUrl = urls["policyUrl"];
        settings.EncryptionUrl = urls["encryptionUrl"];
        settings.AcknowledgmentsUrl = urls["acknowledgmentsUrl"];
        settings.CanonicalUrl = urls["canonicalUrl"];
        settings.Languages = languages;
        settings.SecurityTxtExpiresAt = input.SecurityTxtExpiresAt?.ToUniversalTime();
        settings.AcknowledgeDays = input.AcknowledgeDays;
        settings.DecisionDays = input.DecisionDays;
        settings.PublicForm = input.PublicForm;
        if (opened)
        {
            settings.FormKey ??= NewKey();
        }

        settings.Revision++;
        settings.UpdatedAt = now;
        settings.UpdatedBy = actor;
        audit.Add("intake.settings_changed", Tenant, objectType: "intake_settings", objectId: Tenant.ToString(),
            details: new { settings.Revision, contacts = contacts.Count, settings.AcknowledgeDays, settings.DecisionDays, settings.PublicForm });
        return await StoreAsync(settings, ct);
    }

    /// <summary>A new address for the form, for example after a wave of spam. The old one stops at once.</summary>
    public async Task<IntakeResult<IntakeSettings>> RotateFormKeyAsync(Guid? actor, CancellationToken ct)
    {
        var settings = await db.IntakeSettings.SingleOrDefaultAsync(ct);
        if (settings?.FormKey is null)
        {
            return new(IntakeOutcome.Conflict, null, Detail: "The form has not been opened yet.");
        }

        settings.FormKey = NewKey();
        settings.Revision++;
        settings.UpdatedAt = clock.UtcNow;
        settings.UpdatedBy = actor;
        audit.Add("intake.form_address_changed", Tenant, objectType: "intake_settings", objectId: Tenant.ToString(), details: new { settings.Revision });
        return await StoreAsync(settings, ct);
    }

    private async Task<IntakeResult<IntakeSettings>> StoreAsync(IntakeSettings settings, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two first saves, or two changes of the same revision: the later one loads the settings again.
            db.ChangeTracker.Clear();
            return new(IntakeOutcome.Conflict, null, Detail: "Somebody changed these settings in the meantime. Load them again.");
        }

        return new(IntakeOutcome.Ok, settings);
    }

    /// <summary>The security.txt text, or what is still missing for it.</summary>
    public async Task<IntakeResult<string>> SecurityTxtAsync(CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        return settings.Contacts.Count == 0 ? new(IntakeOutcome.Conflict, null, Detail: "Add a contact first: the file needs one.")
            : settings.SecurityTxtExpiresAt is null ? new(IntakeOutcome.Conflict, null, Detail: "Set the expiry date first: the file needs one.")
            : new(IntakeOutcome.Ok, SecurityTxt.Render(settings, FormAddress(settings)));
    }

    public async Task<string> PolicyAsync(string language, CancellationToken ct)
    {
        var settings = await SettingsAsync(ct);
        var organisation = await db.Tenants.AsNoTracking().Where(t => t.Id == Tenant).Select(t => t.Name).SingleAsync(ct);
        return DisclosurePolicy.Render(organisation, settings, FormAddress(settings), language);
    }

    /// <summary>
    /// Finds the organisation an open form belongs to and enters its scope. Null for a wrong address, a closed form and an
    /// installation without public forms alike, so an answer never says which organisations exist here.
    /// </summary>
    public async Task<PublicFormView?> EnterFormAsync(string formKey, CancellationToken ct)
    {
        if (!options.PublicForm || formKey.Length != KeyLength)
        {
            return null;
        }

        IntakeSettings? settings;
        using (scope.CrossTenant())
        {
            settings = await db.IntakeSettings.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(s => s.FormKey == formKey && s.PublicForm, ct);
        }

        if (settings is null)
        {
            return null;
        }

        scope.Enter(settings.TenantId);
        var organisation = await db.Tenants.AsNoTracking().Where(t => t.Id == settings.TenantId).Select(t => t.Name).SingleAsync(ct);
        return new(settings.TenantId, organisation, settings);
    }

    private const int KeyLength = 32;

    private static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(KeyLength / 2));
}
