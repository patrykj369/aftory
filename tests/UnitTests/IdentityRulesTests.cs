// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Endpoints;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;

namespace Aftory.UnitTests;

public class IdentityRulesTests
{
    [Theory]
    [InlineData("https://aftory.example.test/", "https://aftory.example.test/invite#token=abc")]
    [InlineData(" https://aftory.example.test:8443 ", "https://aftory.example.test:8443/invite#token=abc")]
    [InlineData("", "/invite#token=abc")]
    [InlineData(null, "/invite#token=abc")]
    public void The_invitation_carries_the_address_of_the_installation(string? publicUrl, string expected) =>
        Assert.Equal(expected, Aftory.Api.Commands.CreateTenantCommand.InvitationAddress(publicUrl, "abc"));

    [Fact]
    public void Roles_round_trip_through_wire_names()
    {
        Assert.True(Roles.TryParse(["security-manager", "viewer"], out var roles));
        Assert.Equal(Role.SecurityManager | Role.Viewer, roles);
        Assert.Equal(["security-manager", "viewer"], Roles.Names(roles));
    }

    [Theory]
    [InlineData]
    [InlineData("Administrator")]
    [InlineData("viewer", "owner")]
    [InlineData("")]
    public void Unknown_or_empty_roles_are_rejected(params string[] names)
    {
        Assert.False(Roles.TryParse(names, out var roles));
        Assert.Equal(Role.None, roles);
    }

    [Fact]
    public void Administrator_does_not_imply_security_manager()
    {
        Assert.False(Role.Administrator.HasFlag(Role.SecurityManager));
    }

    [Fact]
    public void Invitation_tokens_are_random_and_hashed()
    {
        var a = InvitationTokens.Create();
        var b = InvitationTokens.Create();

        Assert.NotEqual(a, b);
        Assert.True(InvitationTokens.LooksValid(a));
        Assert.Equal(64, InvitationTokens.Hash(a).Length);
        Assert.NotEqual(a, InvitationTokens.Hash(a));
        Assert.False(InvitationTokens.LooksValid("short"));
        Assert.False(InvitationTokens.LooksValid(new string('/', 43)));
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("/members", "/members")]
    [InlineData("/invite?x=1", "/invite?x=1")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("/ok\r\nSet-Cookie:x", "/")]
    public void Return_url_after_login_is_always_local(string? input, string expected)
    {
        Assert.Equal(expected, AuthEndpoints.SafeReturnUrl(input));
    }
}

public class PlatformRulesTests
{
    [Fact]
    public void Canonical_hash_ignores_key_order_and_whitespace_but_not_values()
    {
        static string H(string json) => Aftory.Infrastructure.Platform.CanonicalJson.Hash(System.Text.Json.JsonDocument.Parse(json).RootElement);

        Assert.Equal(H("{\"a\":1,\"b\":{\"y\":[1,2],\"x\":\"é\"}}"), H("{ \"b\": {\"x\":\"\\u00e9\", \"y\":[1, 2]}, \"a\": 1 }"));
        Assert.NotEqual(H("{\"a\":1}"), H("{\"a\":2}"));
        Assert.NotEqual(H("{\"a\":[1,2]}"), H("{\"a\":[2,1]}"));
        Assert.NotEqual(H("{\"a\":\"1\"}"), H("{\"a\":1}"));
    }

    [Fact]
    public void Backoff_grows_and_is_capped()
    {
        var b = TimeSpan.FromSeconds(10);
        var max = TimeSpan.FromMinutes(15);

        Assert.InRange(Aftory.Infrastructure.Platform.Backoff.Delay(1, b, max).TotalSeconds, 8, 12);
        Assert.InRange(Aftory.Infrastructure.Platform.Backoff.Delay(3, b, max).TotalSeconds, 32, 48);
        Assert.True(Aftory.Infrastructure.Platform.Backoff.Delay(30, b, max) <= max);
    }
}
