// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.UnitTests;

/// <summary>Personal API token format (PSCP-087): marked, random, hashed, and never mistaken for a source credential.</summary>
public class ApiTokenRulesTests
{
    [Fact]
    public void A_token_is_marked_random_and_only_its_hash_and_prefix_are_kept()
    {
        var a = ApiTokenRules.Create();
        var b = ApiTokenRules.Create();

        Assert.NotEqual(a, b);
        Assert.True(ApiTokenRules.LooksValid(a));
        Assert.Equal(51, a.Length);
        Assert.Equal("aft_pat_", ApiTokenRules.PrefixOf(a)[..8]);
        Assert.Equal(12, ApiTokenRules.PrefixOf(a).Length);
        Assert.Equal(64, ApiTokenRules.Hash(a).Length);
        Assert.Equal(ApiTokenRules.Hash(a), ApiTokenRules.Hash(a));
        Assert.DoesNotContain(a[8..], ApiTokenRules.Hash(a), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aft_pat_")]
    [InlineData("aft_src_0123456789012345678901234567890123456789012")]
    [InlineData("aft_pat_01234567890123456789012345678901234567890 2")]
    [InlineData("aft_pat_012345678901234567890123456789012345678901")]
    public void Anything_else_is_not_a_token(string? value) => Assert.False(ApiTokenRules.LooksValid(value));

    [Fact]
    public void A_source_credential_never_goes_to_the_personal_token_scheme()
    {
        Assert.False(ApiTokenRules.IsPersonalToken("aft_src_abc"));
        Assert.False(ApiTokenRules.IsPersonalToken(null));
        Assert.True(ApiTokenRules.IsPersonalToken("aft_pat_anything"));
    }

    [Fact]
    public void Every_token_expires_within_a_year_and_reads_only()
    {
        Assert.All(ApiTokenRules.LifetimeDays, d => Assert.InRange(d, 1, 365));
        Assert.Contains(ApiTokenRules.DefaultLifetimeDays, ApiTokenRules.LifetimeDays);
        Assert.Equal(["read", "assistant"], ApiTokenRules.Scopes);
    }

    [Fact]
    public void Revoked_or_expired_tokens_are_not_active()
    {
        var now = DateTimeOffset.Parse("2026-12-14T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        ApiToken Token(DateTimeOffset expires, DateTimeOffset? revoked = null) => new()
        {
            Name = "t",
            TokenHash = "h",
            Prefix = "aft_pat_abcd",
            Scope = "read",
            ExpiresAt = expires,
            RevokedAt = revoked,
        };

        Assert.True(Token(now.AddDays(1)).IsActive(now));
        Assert.False(Token(now).IsActive(now));
        Assert.False(Token(now.AddDays(1), now.AddMinutes(-1)).IsActive(now));
    }
}
