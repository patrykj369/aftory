// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.CustomerAccess;
using Aftory.Infrastructure.Findings;

namespace Aftory.UnitTests;

/// <summary>PSCP-103: when a link works, and which decisions a customer may read (docs/84).</summary>
public class CustomerAccessRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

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

    [Theory]
    [InlineData("", "", true)]
    [InlineData("https://customers.example.test", Token, true)]
    [InlineData("https://example.test/customers/", Token, true)]
    [InlineData("http://customers.example.test", Token, false)]
    [InlineData("customers.example.test", Token, false)]
    [InlineData("https://user@customers.example.test", Token, false)]
    [InlineData("https://customers.example.test/?a=b", Token, false)]
    [InlineData("https://customers.example.test", "", false)]
    [InlineData("https://customers.example.test", "short", false)]
    public void A_half_made_portal_setting_stops_the_start(string url, string token, bool ok)
    {
        var options = new CustomerPortalOptions { Url = url, Token = token };
        if (ok)
        {
            Assert.Equal(url.Length > 0, options.Validated().Enabled);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(options.Validated);
        }
    }

    [Fact]
    public void A_link_keeps_its_slot_and_key_behind_the_hash()
    {
        var options = new CustomerPortalOptions { Url = "https://example.test/customers/", Token = Token };

        var address = new Uri(options.LinkTo("0123", "key"));

        Assert.Equal("/customers/", address.PathAndQuery);
        Assert.Equal("#0123.key", address.Fragment);
    }

    private const string Token = "synthetic-synthetic-synthetic-synthetic";

    private static CustomerAccessLink Link() => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        CustomerId = Guid.NewGuid(),
        Label = "IT",
        PortalId = SnapshotSeal.NewPortalId(),
        CreatedAt = Now,
        ExpiresAt = Now.AddDays(7),
    };
}
