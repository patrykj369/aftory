// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>FR-040, T-SEC-02: source tokens and the rule that only an active source may send an allowed kind.</summary>
public class SourceRulesTests
{
    [Fact]
    public void Tokens_are_random_recognisable_and_stored_only_as_a_hash()
    {
        var a = SourceTokens.Create();
        var b = SourceTokens.Create();

        Assert.NotEqual(a, b);
        Assert.True(SourceTokens.LooksValid(a));
        Assert.Equal(51, a.Length);
        Assert.Equal("aft_src_", a[..8]);
        Assert.Equal(64, SourceTokens.Hash(a).Length);
        Assert.Equal(SourceTokens.Hash(a), SourceTokens.Hash(a));
        Assert.DoesNotContain(a[8..], SourceTokens.Hash(a), StringComparison.Ordinal);
        Assert.Equal(a[..12], SourceTokens.PrefixOf(a));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aft_src_short")]
    [InlineData("aft_inv_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aft_src_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Malformed_tokens_are_refused_before_any_lookup(string? token) => Assert.False(SourceTokens.LooksValid(token));

    [Theory]
    [InlineData(SourceStatus.Active, "runtime", true)]
    [InlineData(SourceStatus.Active, "download", false)]
    [InlineData(SourceStatus.Pending, "runtime", false)]
    [InlineData(SourceStatus.Suspended, "runtime", false)]
    [InlineData(SourceStatus.Revoked, "runtime", false)]
    public void Only_an_active_source_may_send_a_kind_it_was_allowed(SourceStatus status, string kind, bool permitted)
    {
        var source = new Source { Name = "Lab collector", Status = status, AllowedKinds = [EvidenceKinds.Runtime, EvidenceKinds.Change] };

        Assert.Equal(permitted, SourceDirectory.Permits(source, kind));
    }

    [Fact]
    public void Credentials_stop_at_revocation_or_expiry()
    {
        var now = DateTimeOffset.Parse("2026-12-02T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        SourceCredential Credential(DateTimeOffset? expires, DateTimeOffset? revoked) =>
            new() { Prefix = "aft_src_AAAA", TokenHash = new string('0', 64), ExpiresAt = expires, RevokedAt = revoked };

        Assert.True(Credential(null, null).IsUsable(now));
        Assert.True(Credential(now.AddMinutes(1), null).IsUsable(now));
        Assert.False(Credential(now, null).IsUsable(now));
        Assert.False(Credential(null, now.AddDays(-1)).IsUsable(now));
    }
}
