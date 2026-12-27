// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Identity;

/// <summary>How a membership came about, and so who may change it (PSCP-080, docs/17 §2b).</summary>
public enum MembershipSource
{
    /// <summary>Accepted invitation. Roles and status change only by an administrator; group mapping never touches it.</summary>
    Invitation = 1,

    /// <summary>Granted by the organisation's IdP group mapping. Roles follow the user's groups at each sign-in and each mapping change.</summary>
    IdpMapping = 2,
}

/// <summary>
/// One rule: members of <see cref="Group"/> (exact, case-sensitive claim value) get <see cref="Roles"/>, limited to
/// <see cref="ProductIds"/> when the rule names any (PSCP-149).
/// </summary>
public sealed record IdpRoleRule(string Group, Role Roles, IReadOnlyList<Guid>? ProductIds = null);

/// <summary>What a mapping gives one person. <see cref="Products"/> null: every product.</summary>
public sealed record MappedAccess(Role Roles, IReadOnlyList<Guid>? Products)
{
    public static readonly MappedAccess None = new(Role.None, null);
}

/// <summary>
/// One revision of an organisation's IdP group mapping (PSCP-080). Revisions are history: never changed or deleted,
/// the newest one is in force. A mapping applies only to users of the recorded <see cref="Issuer"/>, so a group of
/// the same name from another identity provider gives nothing. An empty rule list switches the mapping off.
/// </summary>
public sealed class IdpRoleMapping : ITenantOwned
{
    public Guid TenantId { get; init; }
    public int Revision { get; init; }
    public required string Issuer { get; init; }
    public List<IdpRoleRule> Rules { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedBy { get; init; }
}

/// <summary>Deterministic rules of the group mapping; no database, no clock.</summary>
public static class IdpRoleMappings
{
    public const int MaxRules = 100;
    public const int MaxGroupLength = 256;

    /// <summary>A sign-in carrying more groups than this is treated as carrying none (fail closed, docs/17 §2b).</summary>
    public const int MaxGroupsPerUser = 500;

    /// <summary>
    /// What the user gets from the mapping: the roles of every rule whose group the user is in. None when the mapping
    /// belongs to another issuer, has no rules, or the user is in none of its groups: no mapping, no access.
    /// <para>
    /// Roles add up, limits do not lift each other: once one matching rule names products, the person sees only the products
    /// their rules name. Otherwise a wide "viewer" group beside a narrow "operator" one would make an operator of everything.
    /// </para>
    /// </summary>
    public static MappedAccess Resolve(IdpRoleMapping? mapping, string userIssuer, IReadOnlyCollection<string>? userGroups)
    {
        if (mapping is null || userGroups is not { Count: > 0 } || !string.Equals(mapping.Issuer, userIssuer, StringComparison.Ordinal))
        {
            return MappedAccess.None;
        }

        var groups = userGroups as IReadOnlySet<string> ?? new HashSet<string>(userGroups, StringComparer.Ordinal);
        var roles = Role.None;
        var products = new HashSet<Guid>();
        foreach (var rule in mapping.Rules)
        {
            if (groups.Contains(rule.Group))
            {
                roles |= rule.Roles;
                products.UnionWith(rule.ProductIds ?? []);
            }
        }

        return new MappedAccess(roles, ProductLimits.Effective(roles, products));
    }

    /// <summary>Validation errors by field; empty when the rules can be saved.</summary>
    public static Dictionary<string, string> Validate(IReadOnlyList<IdpRoleRule> rules)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (rules.Count > MaxRules)
        {
            errors["rules"] = $"At most {MaxRules} rules.";
            return errors;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rules.Count; i++)
        {
            var group = rules[i].Group;
            if (string.IsNullOrWhiteSpace(group) || group.Length > MaxGroupLength || group.Any(char.IsControl) || group != group.Trim())
            {
                errors[$"rules[{i}].group"] = $"A group name of 1 to {MaxGroupLength} characters, without control characters or surrounding spaces.";
            }
            else if (!seen.Add(group))
            {
                errors[$"rules[{i}].group"] = "Each group appears once; give it all its roles in one rule.";
            }

            if (!Roles.IsValid(rules[i].Roles))
            {
                errors[$"rules[{i}].roles"] = "Give at least one of: administrator, security-manager, operator, viewer.";
            }

            if (ProductLimits.Problem(rules[i].Roles, rules[i].ProductIds) is { } problem)
            {
                errors[$"rules[{i}].productIds"] = problem;
            }
        }

        return errors;
    }

    /// <summary>
    /// The groups to keep from a sign-in: distinct exact claim values (a value no rule could hold is skipped), and none
    /// at all when the claim is oversized, so a truncated list never grants a partial set of roles silently.
    /// </summary>
    public static string[] NormaliseGroups(IEnumerable<string>? claimValues)
    {
        if (claimValues is null)
        {
            return [];
        }

        var groups = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var value in claimValues)
        {
            if (string.IsNullOrEmpty(value) || value.Length > MaxGroupLength || value.Any(char.IsControl))
            {
                continue;
            }

            groups.Add(value);
            if (groups.Count > MaxGroupsPerUser)
            {
                return [];
            }
        }

        return [.. groups];
    }
}
