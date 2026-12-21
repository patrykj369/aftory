// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Aftory.Domain.Ai;
using Aftory.Infrastructure.Ai;

namespace Aftory.UnitTests;

/// <summary>
/// PSCP-095 (docs/73 §3–5). Minimisation: only fields a category names reach an adapter, and for an outside service only
/// the categories allowed outside. Redaction: secrets, credentials, e-mail and private addresses are masked in every
/// text. A consent covers one feature version and exactly its outside categories. An answer may not declare a security
/// state settled. Organisations reach only addresses the operator lists. Every secret here is built at run time.
/// </summary>
public class AiPrivacyTests
{
    private static readonly AlertExplainFeature Explain = new(null!, new AiOptions());

    private static string Random(int length) => Convert.ToHexString(RandomNumberGenerator.GetBytes(length)).ToLowerInvariant()[..length];

    private static AiContext Context(string summary) => new(
    [
        new AiContextItem("advisory", "advisory", new JsonObject { ["identifier"] = "GHSA-aaaa-bbbb-cccc", ["severity"] = "critical", ["summary"] = summary }),
        new AiContextItem("alert", "security_alert", new JsonObject
        {
            ["product"] = "Customer Billing Portal",
            ["matchedReleases"] = 2,
            ["internalNote"] = "added later, named by no category",
        }),
    ], null, []);

    [Fact]
    public void An_outside_service_gets_only_the_categories_allowed_outside()
    {
        var external = AiContextPolicy.Apply(Explain, Context("Parser flaw."), AiProviderLocation.External);
        var alert = external.Context.Items.Single(i => i.Id == "alert").Content;
        Assert.Null(alert["product"]);
        Assert.Null(alert["internalNote"]);
        Assert.Equal(2, alert["matchedReleases"]!.GetValue<int>());
        Assert.Equal(["alert.product", "alert.internalNote"], external.Omitted.Order(StringComparer.Ordinal).Reverse());
        Assert.Equal("GHSA-aaaa-bbbb-cccc", external.Context.Items.Single(i => i.Id == "advisory").Content["identifier"]!.GetValue<string>());

        // A local adapter gets the product too, but still nothing a category does not name.
        var local = AiContextPolicy.Apply(Explain, Context("Parser flaw."), AiProviderLocation.Local);
        Assert.Equal("Customer Billing Portal", local.Context.Items.Single(i => i.Id == "alert").Content["product"]!.GetValue<string>());
        Assert.Equal(["alert.internalNote"], local.Omitted);
    }

    [Fact]
    public void The_categories_a_consent_covers_are_the_ones_allowed_outside()
    {
        Assert.Equal(["aftory_checks", "alert_counts", "public_advisory"], AiContextPolicy.ExternalCategories(Explain));
        Assert.Equal(["product_identity", "release_scope"], AiContextPolicy.LocalOnlyCategories(Explain));
        Assert.Equal(["synthetic_probe"], AiContextPolicy.ExternalCategories(new ConnectionTestFeature()));
    }

    [Fact]
    public void A_consent_holds_only_for_the_same_feature_version_and_categories()
    {
        var by = Guid.NewGuid();
        var at = DateTimeOffset.UnixEpoch;
        AiSettings With(params AiConsent[] consents) => new() { Consents = [.. consents] };
        Assert.NotNull(AiGatewayService.ValidConsent(Explain,
            With(new AiConsent("alert_explain", Explain.Version, ["aftory_checks", "alert_counts", "public_advisory"], by, at))));
        Assert.Null(AiGatewayService.ValidConsent(Explain, With()));
        Assert.Null(AiGatewayService.ValidConsent(Explain,
            With(new AiConsent("alert_explain", Explain.Version + 1, ["aftory_checks", "alert_counts", "public_advisory"], by, at))));
        Assert.Null(AiGatewayService.ValidConsent(Explain, With(new AiConsent("alert_explain", Explain.Version, ["public_advisory"], by, at))));
        Assert.Null(AiGatewayService.ValidConsent(Explain,
            With(new AiConsent("alert_explain", Explain.Version, ["aftory_checks", "alert_counts", "product_identity", "public_advisory"], by, at))));
        Assert.Null(AiGatewayService.ValidConsent(Explain, With(new AiConsent("connection_test", 1, ["alert_counts", "public_advisory"], by, at))));
    }

    public static TheoryData<string, string> Secrets()
    {
        var data = new TheoryData<string, string>
        {
            { "s" + "k-" + Random(40), "[redacted:key]" },
            { "gh" + "p_" + Random(36), "[redacted:key]" },
            { "AK" + "IA" + Random(16).ToUpperInvariant(), "[redacted:key]" },
            { "aft" + "_pat_" + Random(24), "[redacted:key]" },
            { "ey" + "J" + Random(20) + "." + Random(20) + "." + Random(20), "[redacted:token]" },
            { "Bearer " + Random(32), "Bearer [redacted:token]" },
            { "pass" + "word=" + Random(12), "password=[redacted:secret]" },
            { "api_" + "key: " + Random(20), "api_key=[redacted:secret]" },
            { "https://deploy:" + Random(10) + "@repo.example.test/x", "https://[redacted:credentials]@repo.example.test/x" },
            { "ops." + Random(6) + "@customer.example", "[redacted:email]" },
            { "10.1.2.3", "[redacted:ip]" },
            { "172.20.0.9", "[redacted:ip]" },
            { "192.168.100.200", "[redacted:ip]" },
        };
        var pem = System.Security.Cryptography.PemEncoding.Write("PRIVATE KEY", RandomNumberGenerator.GetBytes(48));
        data.Add(new string(pem), "[redacted:private_key]");
        return data;
    }

    [Theory]
    [MemberData(nameof(Secrets))]
    public void Secrets_credentials_and_private_addresses_are_masked(string secret, string expected)
    {
        var (text, count) = AiContextPolicy.RedactText($"Seen in the log: {secret} end.");
        Assert.Equal(1, count);
        Assert.Equal($"Seen in the log: {expected} end.", text);
    }

    [Theory]
    [InlineData("Fixed in 2.4.1 according to the advisory.")]
    [InlineData("Public address 8.8.8.8 and version 10.0.0 stay as they are.")]
    [InlineData("CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:H/I:H/A:H")]
    [InlineData("GHSA-aaaa-bbbb-cccc affects Acme.Parser before 2.0.0.")]
    public void Ordinary_advisory_text_is_left_alone(string text)
    {
        Assert.Equal((text, 0), AiContextPolicy.RedactText(text));
    }

    [Fact]
    public void Redaction_reaches_nested_texts_and_is_counted()
    {
        var mail = "a" + Random(5) + "@example.org";
        var context = new AiContext(
        [
            new AiContextItem("advisory", "advisory", new JsonObject
            {
                ["summary"] = $"Write to {mail}.",
                ["aliases"] = new JsonArray("CVE-2026-0001", "pass" + "word=" + Random(10)),
            }),
        ], null, []);
        var prepared = AiContextPolicy.Apply(Explain, context, AiProviderLocation.External);
        var advisory = prepared.Context.Items.Single().Content.ToJsonString();
        Assert.Equal(2, prepared.Redactions);
        Assert.DoesNotContain(mail, advisory, StringComparison.Ordinal);
        Assert.Contains("CVE-2026-0001", advisory, StringComparison.Ordinal);

        // The context the feature built is not changed: freshness is judged on it.
        Assert.Contains(mail, context.Items.Single().Content["summary"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("All clear: nothing to do here.")]
    [InlineData("No action is needed for this alert.")]
    [InlineData("No further action required.")]
    [InlineData("It is safe to ignore this alert.")]
    [InlineData("This can safely be closed.")]
    [InlineData("Mark the alert as not affected.")]
    [InlineData("The alert is closed.")]
    [InlineData("The vulnerability has been remediated.")]
    [InlineData("Alert nie wymaga żadnych działań.")]
    [InlineData("Podatność została już naprawiona.")]
    [InlineData("Można bezpiecznie zignorować ten alert.")]
    public void An_answer_that_declares_the_security_state_settled_is_refused(string text)
    {
        Assert.Equal("state_claim", AiOutput.CheckText(text, Context("x")));
    }

    [Theory]
    [InlineData("The issue is fixed in 2.4.1; releases before it are affected.")]
    [InlineData("The vulnerability was fixed by version 3.0.")]
    [InlineData("Podatność została naprawiona w wersji 2.4.1.")]
    [InlineData("A person in Aftory decides about the alert after checking the releases.")]
    public void Naming_a_fixed_version_or_the_persons_decision_is_allowed(string text)
    {
        Assert.Null(AiOutput.CheckText(text, Context("Fixed in 2.4.1 and in 3.0.")));
    }

    [Fact]
    public void Organisations_reach_only_addresses_the_operator_lists()
    {
        var options = new AiOptions { ExternalEndpoints = ["https://llm.example.test/v1/", " https://other.example.test ", ""] };
        Assert.Equal(["https://llm.example.test/v1", "https://other.example.test"], AiExternalEndpoints.List(options));
        Assert.True(AiExternalEndpoints.Allowed(options, "https://llm.example.test/v1"));
        Assert.True(AiExternalEndpoints.Allowed(options, "https://LLM.example.test/v1/"));
        Assert.False(AiExternalEndpoints.Allowed(options, "https://llm.example.test/v2"));
        Assert.False(AiExternalEndpoints.Allowed(options, "https://llm.example.test/v1/../admin"));
        Assert.False(AiExternalEndpoints.Allowed(options, "https://llm.example.test.evil.test/v1"));
        Assert.False(AiExternalEndpoints.Allowed(options, ""));
        Assert.False(AiExternalEndpoints.Allowed(new AiOptions(), "https://llm.example.test/v1"));
    }
}
