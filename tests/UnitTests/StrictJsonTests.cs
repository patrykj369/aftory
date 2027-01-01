// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;

namespace Aftory.UnitTests;

/// <summary>PSCP-194: a document from outside is refused while it is read, not when somebody first touches the broken text in it.</summary>
public class StrictJsonTests
{
    [Theory]
    [InlineData("""{"a":"\ud800"}""")]
    [InlineData("""{"a":"\uDC00 tail"}""")]
    [InlineData("""{"\ud800":1}""")]
    [InlineData("""[["\ud83d\u0041"]]""")]
    [InlineData("{")]
    [InlineData("")]
    public void Broken_documents_are_refused(string json) =>
        Assert.ThrowsAny<JsonException>(() => StrictJson.Parse(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("""{"a":"\ud83d\ude00"}""")]
    [InlineData("""{"a":"\\ud800"}""")]
    [InlineData("""{"a":"\u0000"}""")]
    public void Whole_characters_and_escaped_backslashes_pass(string json)
    {
        using var document = StrictJson.Parse(Encoding.UTF8.GetBytes(json));

        Assert.NotNull(document.RootElement.GetProperty("a").GetString());
        Assert.False(StrictJson.IsBroken(document.RootElement));
    }

    [Fact]
    public void A_document_read_by_the_framework_gets_the_same_check()
    {
        using var broken = JsonDocument.Parse("""{"a":"\ud800"}""");

        Assert.True(StrictJson.IsBroken(broken.RootElement));
        Assert.True(StrictJson.IsBroken(default));
    }

    [Fact]
    public void A_refusal_that_quotes_the_document_can_be_stored()
    {
        var issue = new SbomIssue("a\0", "b\0");

        Assert.Equal(("a\uFFFD", "b\uFFFD"), (issue.Path, issue.Message));
        Assert.True(StrictJson.HasZero("x", null, "y\0"));
        Assert.False(StrictJson.HasZero("x", null));
    }
}
