// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Endpoints;
using Aftory.Api.ReleaseNotes;

namespace Aftory.UnitTests;

/// <summary>PSCP-081: CHANGELOG.md is compiled into the API; its format is checked here so a broken section fails the gate.</summary>
public class ChangelogTests
{
    [Fact]
    public void The_embedded_changelog_parses_with_english_and_polish_items_for_every_section()
    {
        var releases = Changelog.Releases;

        Assert.NotEmpty(releases);
        Assert.All(releases, r =>
        {
            Assert.NotEmpty(r.Items["en"]);
            Assert.NotEmpty(r.Items["pl"]);
            Assert.Equal(r.Items["en"].Count, r.Items["pl"].Count);
        });
        Assert.All(releases.Skip(1), r => Assert.NotNull(r.Version));
        Assert.Equal(releases.Where(r => r.Version is not null).OrderByDescending(r => r.Date).Select(r => r.Version),
            releases.Where(r => r.Version is not null).Select(r => r.Version));
    }

    [Fact]
    public void Sections_items_and_continuation_lines_are_read()
    {
        var releases = Changelog.Parse("""
            # Title
            Intro text.

            ## Unreleased

            ### en

            - One
              continues here.
            - Two

            ## 1.2.0-rc.1 (2026-12-01)

            ### en

            - Only English
            """);

        Assert.Equal(2, releases.Count);
        Assert.Null(releases[0].Version);
        Assert.Equal(["One continues here.", "Two"], releases[0].Items["en"]);
        Assert.Equal("1.2.0-rc.1", releases[1].Version);
        Assert.Equal(new DateOnly(2026, 12, 1), releases[1].Date);
        Assert.False(releases[1].Items.ContainsKey("pl"));
    }

    [Theory]
    [InlineData("## 1.0.0\n### en\n- x")]                              // no date
    [InlineData("## 1.0.0 (2026-13-40)\n### en\n- x")]                 // impossible date
    [InlineData("## v1 (2026-12-01)\n### en\n- x")]                    // not a version
    [InlineData("## 1.0.0 (2026-12-01)\n### pl\n- x")]                 // no English
    [InlineData("## 1.0.0 (2026-12-01)\n### en\n")]                    // no items
    [InlineData("## 1.0.0 (2026-12-01)\n### de\n- x")]                 // unknown language
    [InlineData("## 1.0.0 (2026-12-01)\n### en\n- x\n### en\n- y")]    // language twice
    [InlineData("## 1.0.0 (2026-12-01)\n### en\nfree text")]           // stray text
    [InlineData("## 1.0.0 (2026-12-01)\n### en\n- x\n## Unreleased\n### en\n- y")] // Unreleased not first
    [InlineData("## 1.0.0 (2026-12-01)\n### en\n- x\n## 1.0.0 (2026-12-02)\n### en\n- y")] // version twice
    public void Sections_the_parser_does_not_understand_are_refused(string text) =>
        Assert.Throws<FormatException>(() => Changelog.Parse(text));

    [Theory]
    [InlineData("0.2.0", "0.2.0", true)]
    [InlineData("0.2.0", "0.2.0-rc.1", true)]
    [InlineData("0.2.0", "0.2.1", false)]
    [InlineData("0.2.0-rc.1", "0.2.0", false)]
    public void A_pre_release_build_belongs_to_its_release_section(string section, string running, bool same) =>
        Assert.Equal(same, ReleaseNotesEndpoints.SameRelease(section, running));
}
