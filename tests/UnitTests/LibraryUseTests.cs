// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;

namespace Aftory.UnitTests;

/// <summary>Whether the vulnerable library was seen loaded (PSCP-166, docs/108, T-USE-01/02). Every doubt ends in "unknown".</summary>
public class LibraryUseTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static ReleaseFile File(string name, params string[] components) => new(name, components);

    private static LoadedFile Loaded(string name, double day = 0) => new() { Id = Guid.CreateVersion7(), Name = name, SeenAt = Start.AddDays(day), ObservationId = Guid.CreateVersion7() };

    private static ProcessWatch Watch(double from, double to, bool started = true) =>
        new() { ProcessStartedAt = started ? Start.AddDays(from) : null, WatchedFrom = Start.AddDays(from), LastLookAt = Start.AddDays(to), Looks = 1 };

    private static LibraryFiles Files(params string[] names) => new(names, LibraryFilesBasis.Complete, null);

    [Theory]
    [InlineData("pkg:npm/lodash@4.17.20", "tree:lodash@4.17.20")]
    [InlineData("pkg:npm/%40babel/core@7.24.0", "tree:@babel+core@7.24.0")]
    [InlineData("pkg:pypi/Jinja2@3.1.5", "tree:jinja2@3.1.5")]
    [InlineData("pkg:pypi/typing_extensions@4.12.0", "tree:typing-extensions@4.12.0")]
    [InlineData("pkg:composer/twig/twig@v3.8.0", "tree:twig+twig@3.8.0")]
    [InlineData("pkg:maven/org.yaml/snakeyaml@1.33", "snakeyaml-1.33.jar")]
    [InlineData("pkg:maven/io.netty/netty-transport@4.1.100", "netty-transport-4.1.100-linux-x86_64.jar")]
    public void The_name_of_the_file_says_which_library_it_is(string purl, string file)
    {
        var found = LibraryFiles.Of(purl, [File("tree:app"), File("App.dll"), File(file)]);

        Assert.Equal((file, LibraryFilesBasis.Complete, null), (Assert.Single(found.Files), found.Basis, found.Missing));
    }

    [Theory]
    [InlineData("pkg:npm/lodash@4.17.20", "tree:lodash@4.17.21")]
    [InlineData("pkg:npm/lodash@4.17.20", "tree:lodash.merge@4.17.20")]
    [InlineData("pkg:maven/org.yaml/snakeyaml@1.3", "snakeyaml-1.33.jar")]
    [InlineData("pkg:npm/app", "tree:app")]
    [InlineData("pkg:generic/zlib@1.2.11", "zlib1.dll")]
    [InlineData("not a package url", "Newtonsoft.Json.dll")]
    [InlineData(null, "Newtonsoft.Json.dll")]
    public void Another_version_or_name_is_no_match_and_no_match_is_unknown(string? purl, string file)
    {
        var found = LibraryFiles.Of(purl, [File(file)]);

        Assert.Equal((0, LibraryUseReasons.NoFile), (found.Files.Count, found.Missing));
        var use = LibraryUse.Of(found, [Loaded(file)], [Watch(0, 30)]);
        Assert.Equal((LibraryUseState.Unknown, LibraryUseReasons.NoFile), (use.State, use.Reason));
    }

    [Theory]
    [InlineData("pkg:golang/golang.org/x/net@v0.17.0")]
    [InlineData("pkg:cargo/openssl@0.10.55")]
    public void What_is_compiled_into_the_program_cannot_be_seen(string purl) =>
        Assert.Equal(LibraryUseReasons.BuiltIn, LibraryFiles.Of(purl, [File("server")]).Missing);

    [Fact]
    public void The_manifest_names_all_files_of_a_NuGet_package_and_the_file_name_only_the_main_one()
    {
        const string Purl = "pkg:nuget/Acme.Pdf@2.1.0";
        var named = LibraryFiles.Of(Purl, [File("Acme.Pdf.dll", "pkg:nuget/acme.pdf@2.1.0"), File("Acme.Pdf.Fonts.dll", Purl), File("Other.dll", "pkg:nuget/Other@1.0.0")]);
        Assert.Equal((LibraryFilesBasis.Complete, "Acme.Pdf.dll,Acme.Pdf.Fonts.dll"), (named.Basis, string.Join(',', named.Files)));
        // Its second file is loaded and the main one is not: the library runs.
        Assert.Equal(LibraryUseState.Loaded, LibraryUse.Of(named, [Loaded("Acme.Pdf.Fonts.dll")], [Watch(0, 1)]).State);

        var guessed = LibraryFiles.Of(Purl, [File("Acme.Pdf.dll"), File("Acme.Pdf.Fonts.dll")]);
        Assert.Equal((LibraryFilesBasis.MainFile, "Acme.Pdf.dll"), (guessed.Basis, Assert.Single(guessed.Files)));
        Assert.Equal(LibraryUseState.Loaded, LibraryUse.Of(guessed, [Loaded("acme.pdf.dll")], [Watch(0, 1)]).State);
        var unseen = LibraryUse.Of(guessed, [Loaded("Acme.Pdf.Fonts.dll")], [Watch(0, 30)]);
        Assert.Equal((LibraryUseState.Unknown, LibraryUseReasons.OnlyMainFileKnown), (unseen.State, unseen.Reason));
    }

    [Fact]
    public void A_file_that_holds_several_libraries_says_nothing_about_one_of_them_while_it_is_loaded()
    {
        var shaded = LibraryFiles.Of("pkg:maven/org.yaml/snakeyaml@1.33", [File("shop-all.jar", "pkg:maven/com.acme/shop@3.0", "pkg:maven/org.yaml/snakeyaml@1.33")]);

        var use = LibraryUse.Of(shaded, [Loaded("shop-all.jar")], [Watch(0, 30)]);
        Assert.Equal((LibraryUseState.Unknown, LibraryUseReasons.SharedFile), (use.State, use.Reason));
        Assert.Equal(LibraryUseState.NotSeen, LibraryUse.Of(shaded, [], [Watch(0, 30)]).State);
        // One name, but a file with the name of the application: it holds more than it says.
        Assert.Equal(LibraryFilesBasis.Shared, LibraryFiles.Of("pkg:maven/org.yaml/snakeyaml@1.33", [File("shop.jar", "pkg:maven/org.yaml/snakeyaml@1.33")]).Basis);
        Assert.Equal(LibraryFilesBasis.Complete, LibraryFiles.Of("pkg:maven/org.yaml/snakeyaml@1.33", [File("snakeyaml.jar", "pkg:maven/org.yaml/snakeyaml@1.33")]).Basis);
    }

    [Theory]
    [InlineData(0, LibraryUseState.TooEarly)]
    [InlineData(6.99, LibraryUseState.TooEarly)]
    [InlineData(7, LibraryUseState.NotSeen)]
    public void Not_seen_needs_a_whole_week(double days, LibraryUseState expected) =>
        Assert.Equal(expected, LibraryUse.Of(Files("Lib.dll"), [Loaded("Other.dll")], [Watch(0, days)]).State);

    [Fact]
    public void Without_a_watched_process_nothing_is_said()
    {
        var use = LibraryUse.Of(Files("Lib.dll"), [], []);
        Assert.Equal((LibraryUseState.Unknown, LibraryUseReasons.NotWatched), (use.State, use.Reason));
    }

    [Fact]
    public void Time_counts_once_and_gaps_do_not_count()
    {
        Assert.Equal(TimeSpan.FromDays(5), LibraryUse.Covered([Watch(4, 6), Watch(0, 2), Watch(1, 3), Watch(1, 2)]));
        // Nobody knows when the process started, so two looks may be two processes.
        Assert.Equal(TimeSpan.Zero, LibraryUse.Covered([Watch(0, 30, started: false)]));
    }

    [Fact]
    public void The_earliest_observation_that_shows_it_is_the_one_named()
    {
        var (late, early) = (Loaded("Lib.dll", 3), Loaded("Lib.dll", 1));
        var use = LibraryUse.Of(Files("Lib.dll"), [late, early], [Watch(0, 4)]);
        Assert.Equal((LibraryUseState.Loaded, early.SeenAt, early.ObservationId), (use.State, use.SeenAt!.Value, use.ObservationId!.Value));
    }

    [Fact]
    public void One_server_that_has_it_loaded_decides_and_one_that_is_unknown_forbids_not_seen()
    {
        var loaded = new LibraryUseResult(LibraryUseState.Loaded, LibraryUseReasons.SeenLoaded, TimeSpan.FromDays(1), Start, Guid.CreateVersion7());
        var unknown = new LibraryUseResult(LibraryUseState.Unknown, LibraryUseReasons.NotWatched, TimeSpan.Zero);
        var early = new LibraryUseResult(LibraryUseState.TooEarly, LibraryUseReasons.WatchedTooShort, TimeSpan.FromDays(3));
        var notSeen = new LibraryUseResult(LibraryUseState.NotSeen, LibraryUseReasons.NotSeenLoaded, TimeSpan.FromDays(20));

        Assert.Null(LibraryUse.Combine([]));
        Assert.Equal(loaded, LibraryUse.Combine([notSeen, unknown, loaded]));
        Assert.Equal(unknown, LibraryUse.Combine([notSeen, unknown, early]));
        Assert.Equal(early, LibraryUse.Combine([notSeen, early]));
        Assert.Equal(TimeSpan.FromDays(8), LibraryUse.Combine([notSeen, notSeen with { WatchedFor = TimeSpan.FromDays(8) }])!.WatchedFor);
    }
}
