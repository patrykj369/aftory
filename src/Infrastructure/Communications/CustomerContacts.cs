// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net.Mail;
using Aftory.Domain.Communications;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Communications;

public enum NoticeOutcome
{
    Ok = 1,
    NotFound = 2,
    Invalid = 3,
    Conflict = 4,
    Forbidden = 5,
}

public sealed record NoticeResult<T>(NoticeOutcome Outcome, T? Value, string? Field = null, string? Detail = null);

public static class NoticeResult
{
    public static NoticeResult<T> Ok<T>(T value) => new(NoticeOutcome.Ok, value);

    public static NoticeResult<T> Invalid<T>(string field, string detail) => new(NoticeOutcome.Invalid, default, field, detail);

    public static NoticeResult<T> Conflict<T>(string detail) => new(NoticeOutcome.Conflict, default, null, detail);

    public static NoticeResult<T> NotFound<T>() => new(NoticeOutcome.NotFound, default);
}

public sealed record ContactInput(string? Name, string? Email, string? Role, string? Language, string? ExternalId, bool? Verified, string? VerificationNote);

/// <summary>A contact as people see it: the address in full only for those who manage contacts.</summary>
public sealed record ContactView(CustomerSecurityContact Contact, string? Address, bool Current, string? VerifiedByName);

/// <summary>
/// Customers' security contacts (docs/70 §2): kept by Administrator, Security Manager and Operator, from the screen or
/// from a CRM through the same API (the CRM's id makes a repeated write an update). An address is encrypted at rest,
/// unique per customer, and written to only once a person confirmed it and while that confirmation is current.
/// </summary>
public sealed class CustomerContacts(AftoryDbContext db, ITenantScope scope, AuditLog audit, CommunicationOptions options, IDataProtectionProvider protection,
    IClock clock)
{
    public const string ProtectorPurpose = "Aftory.Communications.Contact.v1";
    public const int MaxPerCustomer = 20;
    public static readonly string[] Roles = ["security", "technical", "management", "other"];

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Contacts used outside a tenant scope.");

    private IDataProtector Protector => protection.CreateProtector(ProtectorPurpose);

    public bool IsCurrent(CustomerSecurityContact c, DateTimeOffset now) =>
        c.Status == CustomerContactStatus.Active && c.VerifiedAt is { } at && at.AddDays(options.ContactValidityDays) > now;

    public string Unprotect(CustomerSecurityContact c) => Protector.Unprotect(c.AddressProtected);

    public async Task<IReadOnlyList<ContactView>?> ListAsync(Guid customerId, bool withAddress, CancellationToken ct)
    {
        if (!await db.Customers.AsNoTracking().AnyAsync(c => c.Id == customerId, ct))
        {
            return null;
        }

        var contacts = await db.CustomerSecurityContacts.AsNoTracking().Where(c => c.CustomerId == customerId && c.Status != CustomerContactStatus.Removed)
            .OrderBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(ct);
        return await ViewsAsync(contacts, withAddress, ct);
    }

    private async Task<IReadOnlyList<ContactView>> ViewsAsync(List<CustomerSecurityContact> contacts, bool withAddress, CancellationToken ct)
    {
        var verifiers = contacts.Select(c => c.VerifiedBy).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => verifiers.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email, ct);
        var now = clock.UtcNow;
        return [.. contacts.Select(c => new ContactView(c, withAddress ? Unprotect(c) : null, IsCurrent(c, now),
            c.VerifiedBy is { } v ? names.GetValueOrDefault(v) : null))];
    }

    public async Task<NoticeResult<(ContactView View, bool Created)>> SaveAsync(Guid customerId, ContactInput input, Guid actor, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return NoticeResult.NotFound<(ContactView, bool)>();
        }

        var externalId = string.IsNullOrWhiteSpace(input.ExternalId) ? null : input.ExternalId.Trim();
        if (externalId is { Length: > 200 })
        {
            return NoticeResult.Invalid<(ContactView, bool)>("externalId", "At most 200 characters.");
        }

        var existing = externalId is null ? null
            : await db.CustomerSecurityContacts.SingleOrDefaultAsync(c => c.CustomerId == customerId && c.ExternalId == externalId, ct);
        if (existing is not null)
        {
            // A CRM sending the same contact again updates it.
            var updated = await UpdateAsync(existing.Id, input with { ExternalId = null }, null, actor, ct);
            return updated.Outcome == NoticeOutcome.Ok ? NoticeResult.Ok<(ContactView, bool)>((updated.Value!, false))
                : new(updated.Outcome, default, updated.Field, updated.Detail);
        }

        if (customer.Status == CustomerStatus.Archived)
        {
            return NoticeResult.Invalid<(ContactView, bool)>("customerId", "The customer is archived.");
        }

        if (await db.CustomerSecurityContacts.CountAsync(c => c.CustomerId == customerId && c.Status != CustomerContactStatus.Removed, ct) >= MaxPerCustomer)
        {
            return NoticeResult.Invalid<(ContactView, bool)>("email", $"At most {MaxPerCustomer} contacts per customer.");
        }

        if (Validate(input, true) is { } problem)
        {
            return NoticeResult.Invalid<(ContactView, bool)>(problem.Field, problem.Detail);
        }

        var now = clock.UtcNow;
        var address = Normalise(input.Email!)!;
        var contact = new CustomerSecurityContact
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CustomerId = customerId,
            ExternalId = externalId,
            Name = input.Name!.Trim(),
            Role = input.Role ?? "security",
            Language = input.Language ?? "en",
            AddressProtected = Protector.Protect(address),
            Hint = Hint(address),
            AddressHash = Hash(address),
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
            UpdatedBy = actor,
        };
        if (input.Verified == true)
        {
            Verify(contact, input.VerificationNote, actor, now);
        }

        db.CustomerSecurityContacts.Add(contact);
        audit.Add("customer_contact.created", Tenant, objectType: "customer_contact", objectId: contact.Id.ToString(),
            details: new { customerId, contact.Role, contact.Language, verified = contact.VerifiedAt is not null });
        if (await SaveUniqueAsync(ct) is { } conflict)
        {
            return NoticeResult.Conflict<(ContactView, bool)>(conflict);
        }

        return NoticeResult.Ok<(ContactView, bool)>(((await ViewsAsync([contact], true, ct))[0], true));
    }

    public async Task<NoticeResult<ContactView>> UpdateAsync(Guid id, ContactInput input, int? revision, Guid actor, CancellationToken ct)
    {
        var contact = await db.CustomerSecurityContacts.SingleOrDefaultAsync(c => c.Id == id && c.Status != CustomerContactStatus.Removed, ct);
        if (contact is null)
        {
            return NoticeResult.NotFound<ContactView>();
        }

        if (revision is { } r && r != contact.Revision)
        {
            return NoticeResult.Conflict<ContactView>("The contact changed meanwhile. Reload and try again.");
        }

        if (Validate(input, false) is { } problem)
        {
            return NoticeResult.Invalid<ContactView>(problem.Field, problem.Detail);
        }

        var now = clock.UtcNow;
        var changed = new List<string>();
        if (input.Name is { } name && name.Trim() != contact.Name)
        {
            contact.Name = name.Trim();
            changed.Add("name");
        }

        if (input.Role is { } role && role != contact.Role)
        {
            contact.Role = role;
            changed.Add("role");
        }

        if (input.Language is { } language && language != contact.Language)
        {
            contact.Language = language;
            changed.Add("language");
        }

        if (input.Email is { } email && Hash(Normalise(email)!) != contact.AddressHash)
        {
            var address = Normalise(email)!;
            contact.AddressProtected = Protector.Protect(address);
            contact.Hint = Hint(address);
            contact.AddressHash = Hash(address);
            // Another address is another person until someone confirms it.
            contact.VerifiedAt = null;
            contact.VerifiedBy = null;
            contact.VerificationNote = null;
            changed.Add("address");
        }

        if (input.Verified == true && (contact.VerifiedAt is null || changed.Contains("address") || !IsCurrent(contact, now)))
        {
            Verify(contact, input.VerificationNote, actor, now);
            changed.Add("verified");
        }

        if (changed.Count > 0)
        {
            contact.Revision++;
            contact.UpdatedAt = now;
            contact.UpdatedBy = actor;
            audit.Add("customer_contact.changed", Tenant, objectType: "customer_contact", objectId: contact.Id.ToString(), details: new { changed });
            if (await SaveUniqueAsync(ct) is { } conflict)
            {
                return NoticeResult.Conflict<ContactView>(conflict);
            }
        }

        return NoticeResult.Ok<ContactView>((await ViewsAsync([contact], true, ct))[0]);
    }

    public async Task<NoticeResult<ContactView>> VerifyAsync(Guid id, string? note, Guid actor, CancellationToken ct)
    {
        var contact = await db.CustomerSecurityContacts.SingleOrDefaultAsync(c => c.Id == id && c.Status != CustomerContactStatus.Removed, ct);
        if (contact is null)
        {
            return NoticeResult.NotFound<ContactView>();
        }

        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 500)
        {
            return NoticeResult.Invalid<ContactView>("note", "Say how the contact was confirmed (at most 500 characters).");
        }

        var now = clock.UtcNow;
        Verify(contact, note, actor, now);
        contact.Revision++;
        contact.UpdatedAt = now;
        contact.UpdatedBy = actor;
        audit.Add("customer_contact.verified", Tenant, objectType: "customer_contact", objectId: contact.Id.ToString());
        await db.SaveChangesAsync(ct);
        return NoticeResult.Ok<ContactView>((await ViewsAsync([contact], true, ct))[0]);
    }

    /// <summary>active or do_not_contact, with a note. The customer's wish not to be contacted is kept with the contact.</summary>
    public async Task<NoticeResult<ContactView>> SetStatusAsync(Guid id, string? status, string? note, Guid actor, CancellationToken ct)
    {
        var contact = await db.CustomerSecurityContacts.SingleOrDefaultAsync(c => c.Id == id && c.Status != CustomerContactStatus.Removed, ct);
        if (contact is null)
        {
            return NoticeResult.NotFound<ContactView>();
        }

        CustomerContactStatus next = status switch
        {
            "active" => CustomerContactStatus.Active,
            "do_not_contact" => CustomerContactStatus.DoNotContact,
            _ => 0,
        };
        if (next == 0)
        {
            return NoticeResult.Invalid<ContactView>("status", "active or do_not_contact.");
        }

        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 500)
        {
            return NoticeResult.Invalid<ContactView>("note", "A reason is required (at most 500 characters).");
        }

        if (contact.Status != next)
        {
            contact.Status = next;
            contact.StatusNote = note.Trim();
            contact.Revision++;
            contact.UpdatedAt = clock.UtcNow;
            contact.UpdatedBy = actor;
            audit.Add("customer_contact.status_changed", Tenant, objectType: "customer_contact", objectId: contact.Id.ToString(),
                details: new { status });
            await db.SaveChangesAsync(ct);
        }

        return NoticeResult.Ok<ContactView>((await ViewsAsync([contact], true, ct))[0]);
    }

    /// <summary>Removed contacts stay for the history of what was sent; they are never written to again.</summary>
    public async Task<bool> RemoveAsync(Guid id, Guid actor, CancellationToken ct)
    {
        var contact = await db.CustomerSecurityContacts.SingleOrDefaultAsync(c => c.Id == id && c.Status != CustomerContactStatus.Removed, ct);
        if (contact is null)
        {
            return false;
        }

        contact.Status = CustomerContactStatus.Removed;
        contact.Revision++;
        contact.UpdatedAt = clock.UtcNow;
        contact.UpdatedBy = actor;
        audit.Add("customer_contact.removed", Tenant, objectType: "customer_contact", objectId: contact.Id.ToString());
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void Verify(CustomerSecurityContact contact, string? note, Guid actor, DateTimeOffset now)
    {
        contact.VerifiedAt = now;
        contact.VerifiedBy = actor;
        contact.VerificationNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }

    private static (string Field, string Detail)? Validate(ContactInput input, bool creating)
    {
        if ((creating || input.Name is not null) && (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200))
        {
            return ("name", "A name of at most 200 characters.");
        }

        if ((creating || input.Email is not null) && Normalise(input.Email) is null)
        {
            return ("email", "One email address, like security@customer.example.");
        }

        if (input.Role is not null && !Roles.Contains(input.Role))
        {
            return ("role", "security, technical, management or other.");
        }

        if (input.Language is not null and not ("en" or "pl"))
        {
            return ("language", "en or pl.");
        }

        if (input.VerificationNote is { Length: > 500 })
        {
            return ("verificationNote", "At most 500 characters.");
        }

        return input.Verified == true && string.IsNullOrWhiteSpace(input.VerificationNote)
            ? ("verificationNote", "Say how the contact was confirmed.")
            : null;
    }

    /// <summary>One plain address, no display name, no list, no line breaks; the domain in lower case.</summary>
    public static string? Normalise(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 254 || text.IndexOfAny([',', ';', '<', '>', '"', '\r', '\n', ' ']) >= 0)
        {
            return null;
        }

        if (!MailAddress.TryCreate(text, out var parsed) || parsed.Address != text || !parsed.Host.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        return $"{parsed.User}@{parsed.Host.ToLowerInvariant()}";
    }

    public static string Hint(string address)
    {
        var at = address.IndexOf('@', StringComparison.Ordinal);
        return at <= 0 ? "…" : $"{address[0]}…{address[at..]}";
    }

    private string Hash(string address) => Notices.Sha256($"{Tenant:N}:{address.ToLowerInvariant()}");

    private async Task<string?> SaveUniqueAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return "This customer already has a contact with this address or CRM id.";
        }
    }
}
