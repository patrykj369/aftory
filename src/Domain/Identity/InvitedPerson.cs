// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Identity;

/// <summary>
/// Who an invitation is for (PSCP-159, docs/105 §2). The administrator gives these once, so a person is called in Aftory what
/// the company calls them; whoever opens the link only sets a password.
/// </summary>
public sealed record InvitedPerson(string FirstName, string LastName, string Email, string Login)
{
    /// <summary>Both names and the space between them fit where a person's name is kept (200).</summary>
    public const int MaxNameLength = 99;

    public string DisplayName => $"{FirstName} {LastName}";

    /// <summary>
    /// The person as they are stored, or the name of the first field that is wrong. Without a login of its own the e-mail
    /// address is the login.
    /// </summary>
    public static (InvitedPerson? Person, string? Wrong) From(string? firstName, string? lastName, string? email, string? login)
    {
        if (Name(firstName) is not { } first)
        {
            return (null, "firstName");
        }

        if (Name(lastName) is not { } last)
        {
            return (null, "lastName");
        }

        if (LocalAccount.NormaliseEmail(email) is not { } address)
        {
            return (null, "email");
        }

        return LocalAccount.NormaliseLogin(string.IsNullOrWhiteSpace(login) ? address : login) is { } name
            ? (new InvitedPerson(first, last, address, name), null)
            : (null, "login");
    }

    private static string? Name(string? value)
    {
        var name = value?.Trim();
        return name is { Length: > 0 and <= MaxNameLength } && !name.Any(char.IsControl) ? name : null;
    }
}
