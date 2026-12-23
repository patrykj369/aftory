// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Communications;
using Aftory.Domain.Findings;
using Aftory.Domain.PublicAdvisories;
using Aftory.Infrastructure.PublicAdvisories;
using Org.BouncyCastle.Bcpg;

namespace Aftory.UnitTests;

/// <summary>PSCP-100: the public text without customers, the CSAF 2.0 document, its page and the detached signature (docs/82).</summary>
public class PublicAdvisoryTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    internal static readonly CsafAdvisory Example = new("LAB-SA-2026-0001", 2026, "en",
        new CsafPublisher("Lab Org", "https://lab.example.test/", "https://lab.example.test/advisories/", "security@lab.example.test"),
        "Lab App: vulnerability GHSA-5crp-9r3c-p9vr",
        "Deeply nested JSON uses up the stack and stops the process.", "lab-app", "Lab App",
        [new("1.0", AssessmentOutcome.Affected), new("1.1", AssessmentOutcome.Affected), new("0.9", AssessmentOutcome.NotAffected), new("1.2", AssessmentOutcome.Fixed),
         new("2.0-beta", AssessmentOutcome.Unknown)],
        "GHSA-5crp-9r3c-p9vr", ["CVE-2024-21907"], "CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:N/I:N/A:H", "https://github.com/advisories/GHSA-5crp-9r3c-p9vr",
        RemediationKind.VendorFix, "Update to version 1.2.", "https://lab.example.test/downloads",
        [new(1, At, "First release."), new(2, At.AddDays(2), "Version 1.2 contains the fix.")]);

    private static readonly CsafAdvisory Polish = Example with
    {
        TrackingId = "LAB-SA-2026-0002",
        Language = "pl",
        Title = "Lab App: podatność GHSA-5crp-9r3c-p9vr",
        Description = "Głęboko zagnieżdżony JSON wyczerpuje stos i zatrzymuje proces.",
        Products = [new("1.0", AssessmentOutcome.Affected)],
        Remediation = RemediationKind.NoneAvailable,
        RemediationText = "Nie ma jeszcze zweryfikowanej poprawki.",
        RemediationUrl = null,
        Revisions = [new(1, At, "Pierwsze wydanie.")],
    };

    private static JsonNode Parse(CsafAdvisory a) => JsonNode.Parse(CsafDocuments.Write(a))!;

    private static string[] Of(JsonNode? list) => [.. (list as JsonArray ?? []).Select(x => x!.GetValue<string>())];

    [Fact]
    public async Task A_document_is_deterministic_and_passes_the_official_schema()
    {
        var schema = new CsafSchema();
        foreach (var a in new[] { Example, Polish })
        {
            var bytes = CsafDocuments.Write(a);
            Assert.Equal(bytes, CsafDocuments.Write(a));
            Assert.Empty(await schema.ProblemsAsync(bytes, CancellationToken.None));
        }

        Assert.NotEmpty(await schema.ProblemsAsync(Encoding.UTF8.GetBytes("""{"document":{}}"""), CancellationToken.None));
        // The CVSS part comes from a schema of its own, which has to be really applied.
        var broken = Parse(Example);
        broken["vulnerabilities"]![0]!["scores"]![0]!["cvss_v3"]!["vectorString"] = "CVSS:3.1/nonsense";
        Assert.NotEmpty(await schema.ProblemsAsync(Encoding.UTF8.GetBytes(broken.ToJsonString()), CancellationToken.None));
    }

    [Fact]
    public void A_document_says_each_version_once_and_scores_only_versions_with_the_problem()
    {
        var doc = Parse(Example);
        var v = doc["vulnerabilities"]![0]!;
        Assert.Equal("CVE-2024-21907", v["cve"]!.GetValue<string>());
        Assert.Equal("GHSA-5crp-9r3c-p9vr", v["ids"]![0]!["text"]!.GetValue<string>());
        var status = v["product_status"]!;
        Assert.Equal(["lab-app@1.0", "lab-app@1.1"], Of(status["known_affected"]));
        Assert.Equal(["lab-app@1.2"], Of(status["fixed"]));
        Assert.Equal(["lab-app@0.9"], Of(status["known_not_affected"]));
        Assert.Equal(["lab-app@2.0-beta"], Of(status["under_investigation"]));
        Assert.Equal(["lab-app@1.0", "lab-app@1.1", "lab-app@2.0-beta"], Of(v["scores"]![0]!["products"]));
        Assert.Equal(7.5, v["scores"]![0]!["cvss_v3"]!["baseScore"]!.GetValue<double>());
        Assert.Equal(["vendor_fix", "none_available"], v["remediations"]!.AsArray().Select(r => r!["category"]!.GetValue<string>()));
        var tracking = doc["document"]!["tracking"]!;
        Assert.Equal(("2", "2026-12-23T09:00:00Z", "2026-12-25T09:00:00Z"), (tracking["version"]!.GetValue<string>(),
            tracking["initial_release_date"]!.GetValue<string>(), tracking["current_release_date"]!.GetValue<string>()));
        Assert.Equal("https://lab.example.test/advisories/2026/lab-sa-2026-0001.json", doc["document"]!["references"]![0]!["url"]!.GetValue<string>());
    }

    [Fact]
    public void Two_cve_aliases_are_not_turned_into_one_name()
    {
        var v = Parse(Example with { Aliases = ["CVE-2024-21907", "CVE-2024-21908"] })["vulnerabilities"]![0]!;
        Assert.Null(v["cve"]);
        Assert.Null(Parse(Example with { CvssVector = "CVSS:4.0/AV:N" })["vulnerabilities"]![0]!["scores"]);
    }

    [Theory]
    [InlineData("LAB-SA-2026-0001", "lab-sa-2026-0001.json")]
    [InlineData("2022_#01-A", "2022_01-a.json")]
    public void The_file_name_follows_the_standard(string id, string name) => Assert.Equal(name, CsafDocuments.FileName(id));

    [Theory]
    [InlineData("1.2.3", true)]
    [InlineData("b101", true)]
    [InlineData("2.0-beta", true)]
    [InlineData("< 2.0", false)]
    [InlineData("1.0 and earlier", false)]
    [InlineData("all", false)]
    [InlineData("vers:npm/1.0", false)]
    public void A_range_is_not_a_version(string name, bool one) => Assert.Equal(one, CsafDocuments.NamesOneVersion(name));

    [Fact]
    public void The_page_encodes_everything_and_loads_nothing()
    {
        var html = AdvisoryPages.Html(Example with { Title = "<script>alert(1)</script>", Description = "a & b <img src=x>" }, new string('a', 64));
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("src=\"", html, StringComparison.Ordinal);
        Assert.Contains("a &amp; b &lt;img src=x&gt;", html, StringComparison.Ordinal);
        Assert.Contains("Under investigation", html, StringComparison.Ordinal);
        var polish = AdvisoryPages.Html(Polish, new string('a', 64));
        Assert.StartsWith("<!doctype html>\n<html lang=\"pl\">", polish, StringComparison.Ordinal);
        Assert.Contains("Brak poprawki", polish, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void The_starting_text_keeps_nothing_written_to_a_customer(string language)
    {
        var facts = new NoticeFacts("GHSA-5crp-9r3c-p9vr", ["CVE-2024-21907"], "Lab App", "Deep nesting stops the process.", "https://example.test/a", "high", 7.5,
            ["1.0"], "1.2", At, "security@lab.example.test", false);
        foreach (var f in new[] { facts, facts with { FollowUp = true, FixedVersion = null, ReplyTo = null } })
        {
            var draft = PublicTexts.Draft(Notices.Render(language, f), "Lab App", "GHSA-5crp-9r3c-p9vr", f.FixedVersion, language);
            Assert.Contains("Deep nesting stops the process.", draft.Description, StringComparison.Ordinal);
            foreach (var gone in new[] { "{{", "Hello", "Dzień dobry", "Your ", "your ", "Państwa", "message", "wiadomoś", "@" })
            {
                Assert.DoesNotContain(gone, draft.Description, StringComparison.Ordinal);
            }

            Assert.Equal(f.FixedVersion is null ? RemediationKind.NoneAvailable : RemediationKind.VendorFix, draft.Remediation);
            Assert.Null(PublicTexts.Problem(draft.Title, draft.Description, draft.RemediationText));
        }

        // What a person added to the notice stays, and an all-template letter still gives a usable text.
        var edited = PublicTexts.Draft(new NoticeText("s", "Hello {{customer}},\n\nThe parser now stops at depth 64."), "Lab App", "CVE-2026-1", null, language);
        Assert.Equal("The parser now stops at depth 64.", edited.Description);
        Assert.Contains("CVE-2026-1", PublicTexts.Draft(new NoticeText("s", "Hello {{customer}},"), "Lab App", "CVE-2026-1", null, language).Description,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Customer_names_addresses_and_placeholders_are_found_as_whole_words()
    {
        (string, string)[] names = [("Żubr Sp. z o.o.", "customer"), ("ACME", "customer"), ("AB", "customer"), ("100", "customer_id"), ("acme-prod-01", "installation"),
            ("Jan Testowy", "contact")];
        string[] texts = ["Reported at żubr sp. z o.o. on acme-prod-01, 100 hosts, AB test, acmeology.", "Write to jan@acme-customer.test or security@lab.example.test. {{customer}}"];
        var found = PublicTexts.Mentions(texts, names, "Security desk, security@lab.example.test", []);
        Assert.Equal(["ACME", "acme-prod-01", "jan@acme-customer.test", "{{", "Żubr Sp. z o.o."], found.Select(f => f.Word).Order(StringComparer.Ordinal));
        Assert.Equal(["jan@acme-customer.test", "{{"],
            PublicTexts.Mentions(texts, names, "security@lab.example.test", ["acme", "ACME-PROD-01", "żubr sp. z o.o.", "{{", "jan@acme-customer.test"]).Select(f => f.Word).Order(StringComparer.Ordinal));
        Assert.Empty(PublicTexts.Mentions(["The parser stops at depth 64."], names, null, []));
    }

    [Fact]
    public void A_good_signature_of_exactly_these_bytes_is_accepted_and_nothing_else()
    {
        var pgp = new TestPgp();
        var document = CsafDocuments.Write(Example);
        var now = DateTimeOffset.UtcNow;
        var (key, problem) = OpenPgp.ReadKey(pgp.PublicKey, now);
        Assert.Null(problem);
        Assert.Equal(["Lab Org Security <security@example.test>"], key!.UserIds);
        Assert.Equal(40, key.Fingerprint.Length);

        Assert.Null(OpenPgp.SignatureProblem(pgp.PublicKey, document, pgp.Sign(document), now));
        Assert.Contains("does not match", OpenPgp.SignatureProblem(pgp.PublicKey, [.. document, 10], pgp.Sign(document), now), StringComparison.Ordinal);
        Assert.Contains("different key", OpenPgp.SignatureProblem(pgp.PublicKey, document, new TestPgp().Sign(document), now), StringComparison.Ordinal);
        Assert.Contains("outdated hash", OpenPgp.SignatureProblem(pgp.PublicKey, document, pgp.Sign(document, HashAlgorithmTag.Sha1), now), StringComparison.Ordinal);
        foreach (var junk in new[] { null, "", "signature", "-----BEGIN PGP SIGNATURE-----\n\nnonsense\n-----END PGP SIGNATURE-----", new string('x', OpenPgp.MaxSignatureLength + 1) })
        {
            Assert.NotNull(OpenPgp.SignatureProblem(pgp.PublicKey, document, junk, now));
        }
    }

    [Fact]
    public void A_key_that_cannot_be_trusted_is_refused()
    {
        var now = DateTimeOffset.UtcNow;
        var expired = new TestPgp(now.AddDays(-10), TimeSpan.FromDays(5));
        Assert.Contains("expired", OpenPgp.ReadKey(expired.PublicKey, now).Problem, StringComparison.Ordinal);
        Assert.Contains("expired", OpenPgp.SignatureProblem(expired.PublicKey, [1], expired.Sign([1]), now), StringComparison.Ordinal);
        Assert.Contains("Exactly one", OpenPgp.ReadKey(new TestPgp(secondKey: true).PublicKey, now).Problem, StringComparison.Ordinal);
        Assert.Contains("private key", OpenPgp.ReadKey(new TestPgp().PublicKey.Replace("PUBLIC", "PRIVATE", StringComparison.Ordinal), now).Problem, StringComparison.Ordinal);
        foreach (var junk in new[] { null, "", "key", "-----BEGIN PGP PUBLIC KEY BLOCK-----\n\nAAAA\n-----END PGP PUBLIC KEY BLOCK-----" })
        {
            Assert.NotNull(OpenPgp.ReadKey(junk, now).Problem);
        }
    }

    /// <summary>Made with GnuPG 2.4.4 and throwaway keys: an Ed25519 key, and an RSA key whose signing subkey is separate.</summary>
    [Theory]
    [InlineData(GpgKey, GpgSignature)]
    [InlineData(GpgRsaKey, GpgRsaSignature)]
    public void Signatures_of_gnupg_are_accepted(string key, string signature)
    {
        var now = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        Assert.Null(OpenPgp.ReadKey(key, now).Problem);
        Assert.Null(OpenPgp.SignatureProblem(key, Encoding.ASCII.GetBytes("Aftory signature check\n"), signature, now));
        Assert.NotNull(OpenPgp.SignatureProblem(key, Encoding.ASCII.GetBytes("Aftory signature check"), signature, now));
    }

    /// <summary>
    /// The examples in contracts/fixtures/csaf are what the code writes; the contract test runs them through the CSAF
    /// validator library. With AFTORY_WRITE_DOCS=1 the files are rewritten for review.
    /// </summary>
    [Fact]
    public void Contract_examples_match_the_writer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        foreach (var a in new[] { Example, Polish })
        {
            var path = Path.Combine(dir.FullName, "contracts", "fixtures", "csaf", CsafDocuments.FileName(a.TrackingId));
            var expected = Encoding.UTF8.GetString(CsafDocuments.Write(a));
            if (Environment.GetEnvironmentVariable("AFTORY_WRITE_DOCS") == "1")
            {
                File.WriteAllText(path, expected);
                continue;
            }

            Assert.True(File.Exists(path) && File.ReadAllText(path) == expected,
                $"{path} differs from the writer. Run the unit tests with AFTORY_WRITE_DOCS=1 and review the diff.");
        }
    }

    private const string GpgKey = """
        -----BEGIN PGP PUBLIC KEY BLOCK-----

        mDMEayubrhYJKwYBBAHaRw8BAQdAvnogzJnn6uN6j4Bzb3Io1JYaT5dGLiN1K0ni
        k6eHYp20KExhYiBPcmcgU2VjdXJpdHkgPHNlY3VyaXR5QGV4YW1wbGUudGVzdD6I
        kwQTFgoAOxYhBA+8Z+1RCB+HdxGAsgCf13iR0QJfBQJrK5uuAhsDBQsJCAcCAiIC
        BhUKCQgLAgQWAgMBAh4HAheAAAoJEACf13iR0QJfoaoA/iXnLcMXFlyO94pxhsYO
        g0X6+F9r3u3OG1iZjN995zZDAPwJJ5XaOIfNVAtjHegqWtYUlvkfG3cjJrY89KgF
        oFraBA==
        =FJgD
        -----END PGP PUBLIC KEY BLOCK-----
        """;

    private const string GpgSignature = """
        -----BEGIN PGP SIGNATURE-----

        iHUEABYKAB0WIQQPvGftUQgfh3cRgLIAn9d4kdECXwUCayub6QAKCRAAn9d4kdEC
        X0yMAQDQFmHw6U7gUTyI3wW2UFvLJs/QvVjgrIp1ltmMySrlhgEA2bI/0Bmc0vEL
        sKW/XClkMjR0F0gJlS7vGo8Qi9v+igQ=
        =4wDw
        -----END PGP SIGNATURE-----
        """;

    private const string GpgRsaKey = """
        -----BEGIN PGP PUBLIC KEY BLOCK-----

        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
        LMDamfpbnXI4qWU5IEQpVtZbNbynITLNFRJj
        =I853
        -----END PGP PUBLIC KEY BLOCK-----
        """;

    private const string GpgRsaSignature = """
        -----BEGIN PGP SIGNATURE-----

        iQGzBAABCgAdFiEEtQPCTHCB/DalsXMvN7Tl//vravIFAmsrm+kACgkQN7Tl//vr
        avIQYgv+PKtLCg2HNFbgaxiNId5wx3sVJ/BmqmBp2tgD7PDBM0ZWjUVjLUCYBWq1
        g0Pmlf+KVCN+VmiiNFVhLprdnWwN+qifFxGVKzd5V7ps9o7VE2Tix9CkwzLQj5i6
        lM644EZ0viMf1OaueUlgbNj92geKeOgwUWdGL2aNKF5zPXsac4mjqqRa2AsBjJeq
        YYVxjSnQ6YFt/jXIji8hs3K2weEsLF2jZaShCqL6UrLGeJA8BEk9Uy9iTR3lx1wi
        PX6WCwcrKVPXDtyZDNGiH0sI1kGcLvkADqnUPFDUYyxaLfWD4ga3ihfJfKm/pMg4
        UqaWnzbuDIkVBeZEhPEJmWanNZHxVtnO/Q0qBszqZVBNavuxa1E99/2Plq4Kx9aW
        5LUVkmi04sQ5BbfjgoFvO0F//+KNJdSAThR2yzYNd8r9Wd9bhfOTeMW/da30KNc0
        h+2KIKvmN0ExpwUvjkkknljL4zAvE6xun6J8lnFVuwj7XhSjgNrD4J4xb5Rv4IB+
        KMeBsatI
        =1I1K
        -----END PGP SIGNATURE-----
        """;
}
