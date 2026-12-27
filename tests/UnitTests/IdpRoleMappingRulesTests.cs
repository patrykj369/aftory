// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Claims;
using Aftory.Api.Auth;
using Aftory.Domain.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Aftory.UnitTests;

/// <summary>PSCP-080: deterministic rules of the IdP group mapping (docs/17 §2b).</summary>
public class IdpRoleMappingRulesTests
{
    private const string Issuer = "https://idp.test/realms/aftory";
    private static readonly string[] TokenGroups = ["aftory-operators", "aftory-security"];

    private static IdpRoleMapping Mapping(params IdpRoleRule[] rules) => new() { TenantId = Guid.NewGuid(), Revision = 1, Issuer = Issuer, Rules = [.. rules] };

    [Fact]
    public void Roles_are_the_union_of_every_matching_rule()
    {
        var mapping = Mapping(new IdpRoleRule("ops", Role.Operator), new IdpRoleRule("readers", Role.Viewer), new IdpRoleRule("admins", Role.Administrator));

        Assert.Equal(Role.Operator | Role.Viewer, IdpRoleMappings.Resolve(mapping, Issuer, ["readers", "ops", "unrelated"]).Roles);
    }

    /// <summary>PSCP-149: limits add up among the rules that name products, and a rule without any does not lift them.</summary>
    [Fact]
    public void Limits_to_products_add_up_and_only_an_administrator_has_none()
    {
        var (a, b) = (Guid.Parse("00000000-0000-0000-0000-00000000000a"), Guid.Parse("00000000-0000-0000-0000-00000000000b"));
        var mapping = Mapping(new IdpRoleRule("one", Role.Operator, [a]), new IdpRoleRule("two", Role.Viewer, [b, a]), new IdpRoleRule("wide", Role.Viewer), new IdpRoleRule("admins", Role.Administrator));

        Assert.Equal([a], IdpRoleMappings.Resolve(mapping, Issuer, ["one"]).Products);
        Assert.Equal([a, b], IdpRoleMappings.Resolve(mapping, Issuer, ["one", "two"]).Products);
        Assert.Equal([a], IdpRoleMappings.Resolve(mapping, Issuer, ["one", "wide"]).Products);
        Assert.Null(IdpRoleMappings.Resolve(mapping, Issuer, ["wide"]).Products);
        Assert.Null(IdpRoleMappings.Resolve(mapping, Issuer, ["one", "admins"]).Products);
        Assert.Equal(["rules[0].productIds", "rules[1].productIds", "rules[2].productIds"], IdpRoleMappings.Validate([
            new("none", Role.Viewer, []), new("admins", Role.Administrator, [a]), new("many", Role.Viewer, [.. Enumerable.Range(0, 201).Select(_ => Guid.NewGuid())]), new("fine", Role.Viewer, [a]),
        ]).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void No_mapping_no_groups_or_no_match_give_no_roles()
    {
        var mapping = Mapping(new IdpRoleRule("ops", Role.Operator));

        Assert.Equal(Role.None, IdpRoleMappings.Resolve(null, Issuer, ["ops"]).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, Issuer, null).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, Issuer, []).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, Issuer, ["other"]).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(Mapping(), Issuer, ["ops"]).Roles);
    }

    [Fact]
    public void Groups_match_exactly_and_only_for_the_mappings_issuer()
    {
        var mapping = Mapping(new IdpRoleRule("Ops", Role.Operator));

        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, Issuer, ["ops"]).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, Issuer, ["/Ops"]).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, Issuer + "/", ["Ops"]).Roles);
        Assert.Equal(Role.None, IdpRoleMappings.Resolve(mapping, "https://evil.test/realms/aftory", ["Ops"]).Roles);
        Assert.Equal(Role.Operator, IdpRoleMappings.Resolve(mapping, Issuer, ["Ops"]).Roles);
    }

    [Fact]
    public void Validation_refuses_bad_groups_duplicates_and_roles()
    {
        Assert.Empty(IdpRoleMappings.Validate([new("ops", Role.Operator), new("/aftory/admins", Role.Administrator | Role.SecurityManager)]));
        Assert.Empty(IdpRoleMappings.Validate([]));

        var errors = IdpRoleMappings.Validate([
            new("", Role.Viewer), new(" ops", Role.Viewer), new("a\nb", Role.Viewer), new(new string('g', 257), Role.Viewer),
            new("dup", Role.Viewer), new("dup", Role.Operator), new("none", Role.None), new("bad", (Role)32),
        ]);

        Assert.Equal(["rules[0].group", "rules[1].group", "rules[2].group", "rules[3].group", "rules[5].group", "rules[6].roles", "rules[7].roles"],
            errors.Keys.Order(StringComparer.Ordinal));
        Assert.Single(IdpRoleMappings.Validate(Enumerable.Range(0, 101).Select(i => new IdpRoleRule($"g{i}", Role.Viewer)).ToList()));
    }

    [Fact]
    public void Groups_from_a_sign_in_are_distinct_and_an_oversized_claim_counts_as_none()
    {
        Assert.Equal(["a", "b"], IdpRoleMappings.NormaliseGroups(["b", "a", "b", "", "x\u0000y", new string('g', 257)]));
        Assert.Empty(IdpRoleMappings.NormaliseGroups(null));
        Assert.Empty(IdpRoleMappings.NormaliseGroups(Enumerable.Range(0, 501).Select(i => $"g{i}")));
        Assert.Equal(500, IdpRoleMappings.NormaliseGroups(Enumerable.Range(0, 500).Select(i => $"g{i}")).Length);
    }

    [Fact]
    public void The_groups_claim_is_read_by_its_configured_name_one_claim_per_value()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("groups", "ops"), new Claim("groups", "readers"), new Claim("roles", "admin")]));

        Assert.Equal(["ops", "readers"], AuthenticationSetup.GroupsFrom(principal, "groups"));
        Assert.Equal(["admin"], AuthenticationSetup.GroupsFrom(principal, "roles"));
        Assert.Null(AuthenticationSetup.GroupsFrom(principal, "wids"));
        Assert.Null(AuthenticationSetup.GroupsFrom(principal, ""));
        Assert.Null(AuthenticationSetup.GroupsFrom(null, "groups"));
    }

    [Fact]
    public async Task A_groups_array_in_a_real_id_token_reaches_the_mapping_as_one_claim_per_group()
    {
        // The OIDC handler validates ID tokens with JsonWebTokenHandler and inbound claim mapping off, as configured here.
        var key = new SymmetricSecurityKey(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var token = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = "aftory-web",
            Claims = new Dictionary<string, object> { ["sub"] = "u1", ["groups"] = TokenGroups },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });

        var result = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = "aftory-web",
            IssuerSigningKey = key,
        });

        Assert.True(result.IsValid);
        Assert.Equal(["aftory-operators", "aftory-security"], AuthenticationSetup.GroupsFrom(new ClaimsPrincipal(result.ClaimsIdentity), "groups"));
    }
}
