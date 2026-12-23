// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Domain.TechnicalFiles;
using Aftory.Infrastructure.TechnicalFiles;

namespace Aftory.UnitTests;

/// <summary>PSCP-102: the readiness list never turns a gap into a good answer, and what goes into a package is safe to unpack.</summary>
public class TechnicalFileTests
{
    private static readonly DateTimeOffset Now = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly ReadinessFacts Good = new(Now, Now, 3, 42, VulnerabilityCheck.Current, Now, 0, 0, 0, 0, 0, true, [Now.AddYears(5)], true, true, Now.AddDays(30), []);

    private static TechnicalDocument Document(TechnicalDocumentKind kind, TechnicalDocumentForm form = TechnicalDocumentForm.File, Guid? id = null, int version = 1) => new()
    {
        Id = Guid.NewGuid(),
        DocumentId = id ?? Guid.NewGuid(),
        Version = version,
        Kind = kind,
        Form = form,
        Title = "Title",
    };

    private static ReadinessItem Item(ReadinessFacts facts, string code) => Readiness.Evaluate(facts).Single(i => i.Code == code);

    private static (ReadinessState, string) Result(ReadinessFacts facts, string code) => (Item(facts, code).State, Item(facts, code).Reason);

    [Fact]
    public void An_empty_release_has_no_ready_point_except_its_files()
    {
        var items = Readiness.Evaluate(new(Now, Now, 1, null, VulnerabilityCheck.None, null, 0, 0, 0, 0, 0, false, [], false, false, null, []));
        Assert.Equal(17, items.Count);
        Assert.Equal(["release_identity"], items.Where(i => i.State == ReadinessState.Ready).Select(i => i.Code));
        // Nothing reported and never checked is not "nothing to decide".
        Assert.Equal(["vulnerability_decisions:not_checked", "known_vulnerabilities:not_checked"],
            items.Where(i => i.State == ReadinessState.Attention).Select(i => $"{i.Code}:{i.Reason}"));
        Assert.Equal(14, items.Count(i => i.State == ReadinessState.Missing));
    }

    [Fact]
    public void Everything_recorded_leaves_only_the_documents_open()
    {
        Assert.All(Readiness.Evaluate(Good).Take(7), i => Assert.Equal(ReadinessState.Ready, i.State));
        Assert.All(Readiness.Evaluate(Good).Skip(7), i => Assert.Equal((ReadinessState.Missing, "no_document"), (i.State, i.Reason)));
    }

    [Fact]
    public void Vulnerabilities_without_a_decision_and_affected_ones_are_never_ready()
    {
        Assert.Equal((ReadinessState.Missing, "undecided"), Result(Good with { Undecided = 2, UndecidedExploited = 1, UnclearMatches = 5 }, "vulnerability_decisions"));
        Assert.Equal(1, Item(Good with { Undecided = 2, UndecidedExploited = 1 }, "vulnerability_decisions").Exploited);
        Assert.Equal((ReadinessState.Attention, "unclear_matches"), Result(Good with { UnclearMatches = 5 }, "vulnerability_decisions"));
        Assert.Equal((ReadinessState.Attention, "affected"), Result(Good with { Affected = 1 }, "known_vulnerabilities"));
        Assert.Equal((ReadinessState.Attention, "older_sbom"), Result(Good with { Check = VulnerabilityCheck.OlderSbom }, "vulnerability_check"));
        Assert.Equal((ReadinessState.Attention, "no_components"), Result(Good with { SbomComponents = 0 }, "sbom"));
    }

    [Fact]
    public void The_earliest_end_of_support_counts()
    {
        (ReadinessState, string) Support(bool listed, params DateTimeOffset?[] ends) => Result(Good with { InSupportPolicy = listed, SupportEnds = ends }, "support_period");
        Assert.Equal((ReadinessState.Missing, "not_in_policy"), Support(false));
        Assert.Equal((ReadinessState.Missing, "no_end_date"), Support(true, [null]));
        Assert.Equal((ReadinessState.Missing, "no_end_date_in_a_channel"), Support(true, Now.AddYears(6), null));
        Assert.Equal((ReadinessState.Attention, "support_ended"), Support(true, Now, Now.AddYears(6)));
        Assert.Equal((ReadinessState.Attention, "channels_differ"), Support(true, Now.AddYears(5), Now.AddYears(6)));
        Assert.Equal((ReadinessState.Attention, "under_five_years"), Support(true, Now.AddYears(5).AddDays(-1)));
        Assert.Equal((ReadinessState.Ready, "end_date_set"), Support(true, Now.AddYears(5), Now.AddYears(5)));
        Assert.Equal(Now.AddYears(5), Item(Good with { SupportEnds = [Now.AddYears(6), Now.AddYears(5)] }, "support_period").Date);
    }

    [Fact]
    public void A_contact_needs_a_disclosure_policy_or_a_handling_document()
    {
        Assert.Equal((ReadinessState.Missing, "no_contact"), Result(Good with { HasContact = false }, "vulnerability_contact"));
        Assert.Equal((ReadinessState.Attention, "security_txt_expired"), Result(Good with { SecurityTxtExpiresAt = Now }, "vulnerability_contact"));
        var without = Good with { HasDisclosurePolicy = false };
        Assert.Equal((ReadinessState.Attention, "no_disclosure_policy"), Result(without, "vulnerability_contact"));
        Assert.Equal((ReadinessState.Ready, "contact_set"), Result(without with { Documents = [Document(TechnicalDocumentKind.VulnerabilityHandling)] }, "vulnerability_contact"));
        // Another document, or a statement that the point does not apply, is no policy.
        Assert.Equal((ReadinessState.Attention, "no_disclosure_policy"), Result(without with
        {
            Documents = [Document(TechnicalDocumentKind.Architecture, TechnicalDocumentForm.Link), Document(TechnicalDocumentKind.VulnerabilityHandling, TechnicalDocumentForm.NotApplicable)],
        }, "vulnerability_contact"));
    }

    [Fact]
    public void A_file_counts_before_a_link_and_a_link_before_a_statement()
    {
        (ReadinessState, string) Tests(params TechnicalDocumentForm[] forms) =>
            Result(Good with { Documents = [.. forms.Select(f => Document(TechnicalDocumentKind.TestReports, f))] }, "test_reports");
        Assert.Equal((ReadinessState.Ready, "document_added"), Tests(TechnicalDocumentForm.NotApplicable, TechnicalDocumentForm.Link, TechnicalDocumentForm.File));
        Assert.Equal((ReadinessState.Ready, "link_only"), Tests(TechnicalDocumentForm.NotApplicable, TechnicalDocumentForm.Link));
        Assert.Equal((ReadinessState.NotApplicable, "not_applicable"), Tests(TechnicalDocumentForm.NotApplicable, TechnicalDocumentForm.Withdrawn));
        Assert.Equal((ReadinessState.Missing, "no_document"), Tests(TechnicalDocumentForm.Withdrawn));
    }

    [Fact]
    public void Only_the_newest_version_of_a_document_is_current()
    {
        var id = Guid.NewGuid();
        var current = Readiness.Current([Document(TechnicalDocumentKind.Standards, id: id), Document(TechnicalDocumentKind.Standards, TechnicalDocumentForm.Withdrawn, id, 2)]);
        Assert.Equal((2, TechnicalDocumentForm.Withdrawn), (Assert.Single(current).Version, current[0].Form));
    }

    [Theory]
    [InlineData("../../etc/Ocena ryzyka (źdźbło).PDF", "Ocena ryzyka (źdźbło).PDF", "v3-Ocena_ryzyka_zdzblo.pdf")]
    [InlineData("C:\\Users\\x\\CON.txt", "CON.txt", "v3-CON.txt")]
    [InlineData("..hidden.md", "..hidden.md", "v3-hidden.md")]
    [InlineData("测试.pdf", "测试.pdf", "v3-document.pdf")]
    [InlineData("a\u202Efdp.txt", "afdp.txt", "v3-afdp.txt")]
    public void A_file_name_cannot_leave_its_folder(string raw, string kept, string packed)
    {
        Assert.Equal(kept, TechnicalDocuments.FileName(raw));
        Assert.Equal(packed, TechnicalDocuments.PackageName(3, kept));
    }

    [Theory]
    [InlineData("")]
    [InlineData("folder/")]
    [InlineData("..")]
    [InlineData(null)]
    public void A_name_that_is_no_name_is_refused(string? raw) => Assert.Null(TechnicalDocuments.FileName(raw));

    [Fact]
    public void The_start_of_a_file_has_to_fit_its_type()
    {
        Assert.True(TechnicalDocuments.LooksLike("pdf", "%PDF-1.7"u8));
        Assert.False(TechnicalDocuments.LooksLike("pdf", "MZ\u0090"u8));
        Assert.True(TechnicalDocuments.LooksLike("docx", "PK\u0003\u0004"u8));
        Assert.False(TechnicalDocuments.LooksLike("docx", "%PDF-1.7"u8));
        Assert.True(TechnicalDocuments.LooksLike("md", Encoding.UTF8.GetBytes("# Źródło")));
        Assert.False(TechnicalDocuments.LooksLike("md", [0x4D, 0x5A, 0x00]));
        Assert.DoesNotContain(TechnicalDocuments.Extensions, e => e is "html" or "svg" or "zip" or "exe" or "docm" or "js");
        // Every accepted type has a rule: an unknown one is refused, not let through.
        Assert.False(TechnicalDocuments.LooksLike("exe", "MZ"u8));
    }

    [Theory]
    [InlineData("https://docs.example.test/a?b=1", true)]
    [InlineData("http://docs.example.test/a", false)]
    [InlineData("https://user:pw@docs.example.test/a", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://docs.example.test/a b", false)]
    [InlineData("/relative", false)]
    public void Only_plain_https_addresses_are_links(string url, bool accepted) => Assert.Equal(accepted, TechnicalDocuments.Url(url) is not null);

    [Fact]
    public void Every_reason_has_a_text_in_both_languages_and_none_claims_conformity()
    {
        ReadinessFacts[] all =
        [
            Good, Good with { Artifacts = 0, SbomComponents = 0, Check = VulnerabilityCheck.OlderSbom, CheckedAt = Now, UnclearMatches = 1, Affected = 1, SupportEnds = [Now], HasContact = false },
            Good with { SbomComponents = null, Check = VulnerabilityCheck.None, InSupportPolicy = false, SecurityTxtExpiresAt = Now },
            Good with { Undecided = 1, SupportEnds = [null], HasDisclosurePolicy = false }, Good with { SupportEnds = [null, Now] }, Good with { SupportEnds = [Now.AddYears(6), Now.AddYears(5)] },
            Good with { SupportEnds = [Now.AddYears(1)], Documents = [Document(TechnicalDocumentKind.Standards), Document(TechnicalDocumentKind.Architecture, TechnicalDocumentForm.Link),
                Document(TechnicalDocumentKind.TestReports, TechnicalDocumentForm.NotApplicable)] },
        ];
        var items = all.SelectMany(Readiness.Evaluate).ToList();
        Assert.Equal(TechnicalFileTexts.KnownReasons.Order(), items.Select(i => i.Reason).Distinct().Order());
        foreach (var language in new[] { "en", "pl" })
        {
            foreach (var item in items)
            {
                var text = $"{TechnicalFileTexts.Title(item.Code, language)}: {TechnicalFileTexts.Reason(item, language)}";
                Assert.DoesNotContain("{", text, StringComparison.Ordinal);
                Assert.DoesNotContain("?", text, StringComparison.Ordinal);
                Assert.DoesNotContain("compliant", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("zgodne z", text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void The_page_encodes_what_people_wrote()
    {
        const string bad = "<img src=x onerror=alert(1)>";
        var manifest = new PackageManifest(1, "aftory-technical-file", Guid.NewGuid(), 1, Now, "pl", new(bad, bad, bad, bad, bad), TechnicalFileTexts.Statement("pl"), new(1, 0, 1, 0),
            [new("documents/architecture/v1-a.pdf", new string('a', 64), 5, "document", "architecture", bad, bad, 1)],
            [new("test_reports", "annex VII (6)", "link_only", "Raporty", bad, "https://docs.example.test/\"><script>", bad)], TechnicalFileTexts.Limits("pl"));
        var html = TechnicalFileTexts.Html(manifest, Readiness.Evaluate(Good));
        Assert.DoesNotContain("<img", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
        Assert.Contains("lang=\"pl\"", html, StringComparison.Ordinal);
        Assert.Contains("Czego ta paczka nie zawiera", html, StringComparison.Ordinal);
    }
}
