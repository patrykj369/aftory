// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Identity;

/// <summary>
/// Tenant roles (docs/07 §1). Additive within one tenant. Administrator does not imply
/// SecurityManager: approving assessments and exceptions needs that role explicitly.
/// Integration identities are not users and are modelled separately (PSCP-020).
/// </summary>
[Flags]
public enum Role
{
    None = 0,
    Viewer = 1,
    Operator = 2,
    SecurityManager = 4,
    Administrator = 8,
}

public static class Roles
{
    public const Role All = Role.Viewer | Role.Operator | Role.SecurityManager | Role.Administrator;

    /// <summary>Wire names used by the API contract.</summary>
    private static readonly (Role Role, string Name)[] Wire =
    [
        (Role.Administrator, "administrator"),
        (Role.SecurityManager, "security-manager"),
        (Role.Operator, "operator"),
        (Role.Viewer, "viewer"),
    ];

    public static bool IsValid(Role roles) => roles != Role.None && (roles & ~All) == 0;

    public static IReadOnlyList<string> Names(Role roles) =>
        Wire.Where(w => roles.HasFlag(w.Role)).Select(w => w.Name).ToList();

    /// <summary>Parses wire names. Unknown or empty input is rejected, never ignored.</summary>
    public static bool TryParse(IEnumerable<string>? names, out Role roles)
    {
        roles = Role.None;
        if (names is null)
        {
            return false;
        }

        foreach (var name in names)
        {
            var match = Wire.FirstOrDefault(w => w.Name == name);
            if (match.Name is null)
            {
                roles = Role.None;
                return false;
            }

            roles |= match.Role;
        }

        return IsValid(roles);
    }
}
