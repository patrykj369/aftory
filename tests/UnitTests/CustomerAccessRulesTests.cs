// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Findings;

namespace Aftory.UnitTests;

/// <summary>PSCP-103: the code of a customer's link, when a link works, and which decisions a customer may read (docs/84).</summary>
public class CustomerAccessRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_code_is_marked_random_and_only_its_hash_and_prefix_are_kept()
    {
        var a = CustomerAccessRules.Create();

        Assert.NotEqual(a, CustomerAccessRules.Create());
        Assert.True(CustomerAccessRules.LooksValid(a));
        Assert.Equal(a[..12], CustomerAccessRules.PrefixOf(a));
        Assert.Equal(64, CustomerAccessRules.Hash(a).Length);
        Assert.DoesNotContain(a[8..], CustomerAccessRules.Hash(a), StringComparison.Ordinal);
        Assert.False(ApiTokenRules.IsPersonalToken(a));
        Assert.False(ApiTokenRules.LooksValid(a));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aft_cus_")]
    [InlineData("aft_pat_0123456789012345678901234567890123456789012")]
    [InlineData("aft_cus_012345678901234567890123456789012345678901")]
    [InlineData("aft_cus_01234567890123456789012345678901234567890 2")]
    [InlineData("aft_cus_0123456789012345678901234567890123456789ąęć")]
    public void Anything_else_is_not_a_code(string? value) => Assert.False(CustomerAccessRules.LooksValid(value));

    [Fact]
    public void A_link_works_until_the_moment_it_expires_or_is_withdrawn()
    {
        var link = Link();
        Assert.True(link.IsActive(Now));
        Assert.False(link.IsActive(link.ExpiresAt));

        link.RevokedAt = Now;
        Assert.False(link.IsActive(Now));
    }

    [Fact]
    public void Every_lifetime_on_offer_ends_within_a_year()
    {
        Assert.Contains(CustomerAccessRules.DefaultLifetimeDays, CustomerAccessRules.LifetimeDays);
        Assert.All(CustomerAccessRules.LifetimeDays, d => Assert.InRange(d, 1, 365));
    }

    [Fact]
    public void A_customer_reads_not_affected_and_otherwise_only_what_it_was_told()
    {
        var told = Guid.NewGuid();
        var untold = Guid.NewGuid();
        HashSet<Guid> disclosed = [told];

        foreach (var outcome in Enum.GetValues<AssessmentOutcome>())
        {
            Assert.True(VexService.ForCustomer(outcome, told, disclosed));
            Assert.Equal(outcome == AssessmentOutcome.NotAffected, VexService.ForCustomer(outcome, untold, disclosed));
        }
    }

    private static CustomerAccessLink Link() => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        CustomerId = Guid.NewGuid(),
        Label = "IT",
        CodeHash = "",
        Prefix = "",
        CreatedAt = Now,
        ExpiresAt = Now.AddDays(7),
    };
}
