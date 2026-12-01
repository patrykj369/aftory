// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Endpoints;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;

namespace Aftory.UnitTests;

public class IdentityRulesTests
{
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
