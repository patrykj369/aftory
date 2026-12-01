// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Http;

namespace Aftory.UnitTests;

public class CorrelationIdTests
{
    [Theory]
    [InlineData("0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("build-43.run_7")]
    public void Accepts_safe_identifiers(string value) => Assert.True(CorrelationIdMiddleware.IsSafe(value));

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("has space inside it")]
    [InlineData("line\nbreak-injection")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Rejects_unsafe_or_oversized_identifiers(string value) => Assert.False(CorrelationIdMiddleware.IsSafe(value));
}
