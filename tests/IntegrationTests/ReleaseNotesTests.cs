// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-081: the in-app changelog. Migrate records the version; the API shows the version, the upgrade history and the
/// notes of this build to any signed-in user, and an upgrade notice to administrators until they dismiss it.
/// </summary>
public class ReleaseNotesTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Installed(string Version, string? Revision, DateTimeOffset InstalledAt);
    private sealed record Release(string? Version, string? Date, string Language, string[] Items, bool Current);
    private sealed record Notes(string Version, string? Revision, Installed[] Installed, Release[] Releases, string? SeenVersion, bool Notice);

    private const string Path = "/api/v1/system/release-notes";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task Migrate_records_the_running_version_and_any_member_reads_the_notes_in_their_language()
    {
        var alice = await factory.UserAsync("alice");
        await factory.TenantAsync(alice);
        var client = await factory.SessionAsync(alice);

        var en = await client.GetFromJsonAsync<Notes>(U(Path));
        var pl = await client.GetFromJsonAsync<Notes>(U(Path + "?lang=pl"));
        var unknown = await client.GetFromJsonAsync<Notes>(U(Path + "?lang=xx"));

        Assert.Equal(AftoryVersion.Current, en!.Version);
        Assert.Contains(en.Installed, i => i.Version == AftoryVersion.Current);
        Assert.All(en.Releases.Skip(1), r => Assert.NotNull(r.Version)); // Only the first may be Unreleased; a release has none.
        Assert.All(en.Releases, r => Assert.NotEmpty(r.Items));
        Assert.All(en.Releases, r => Assert.Equal("en", r.Language));
        Assert.All(pl!.Releases, r => Assert.Equal("pl", r.Language));
        Assert.NotEqual(en.Releases[0].Items[0], pl.Releases[0].Items[0]);
        Assert.All(unknown!.Releases, r => Assert.Equal("en", r.Language));

        // Running migrate again adds nothing; the history cannot be rewritten.
        await factory.EnsureMigratedAsync();
        await Aftory.Infrastructure.Persistence.DatabaseMigrator.MigrateAsync(factory.Services);
        Assert.Single((await client.GetFromJsonAsync<Notes>(U(Path)))!.Installed, i => i.Version == AftoryVersion.Current);
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => factory.ExecuteAsOwnerAsync("UPDATE aftory.instance_versions SET revision = 'x'"));
        await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => factory.ExecuteAsOwnerAsync("DELETE FROM aftory.instance_versions"));
    }

    [Fact]
    public async Task Anonymous_callers_get_401()
    {
        var anonymous = factory.CreateBrowserClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(U(Path))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(U(Path + "/seen"), null)).StatusCode);
    }

    [Fact]
    public async Task After_an_upgrade_administrators_see_a_notice_until_they_dismiss_it()
    {
        var admin = await factory.UserAsync("admin");
        var other = await factory.UserAsync("other-admin");
        var viewer = await factory.UserAsync("viewer");
        var tenant = await factory.TenantAsync(admin);
        await factory.AddMemberAsync(tenant, other, Role.Administrator);
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var adminClient = await factory.SessionAsync(admin);
        Assert.False((await adminClient.GetFromJsonAsync<Notes>(U(Path)))!.Notice); // a first installation announces nothing

        // An earlier version ran before this one: this build is an upgrade.
        await factory.ExecuteAsOwnerAsync("""
            INSERT INTO aftory.instance_versions (version, revision, installed_at)
            VALUES ('0.0.1-earlier', 'abc1234', now() - interval '30 days') ON CONFLICT DO NOTHING
            """);

        var before = await adminClient.GetFromJsonAsync<Notes>(U(Path));
        Assert.True(before!.Notice);
        Assert.Equal(AftoryVersion.Current, before.Installed[0].Version);
        Assert.Equal("0.0.1-earlier", before.Installed[^1].Version);
        Assert.False((await (await factory.SessionAsync(viewer)).GetFromJsonAsync<Notes>(U(Path)))!.Notice);

        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PostAsync(U(Path + "/seen"), null)).StatusCode);

        var after = await adminClient.GetFromJsonAsync<Notes>(U(Path));
        Assert.False(after!.Notice);
        Assert.Equal(AftoryVersion.Current, after.SeenVersion);
        Assert.True((await (await factory.SessionAsync(other)).GetFromJsonAsync<Notes>(U(Path)))!.Notice);
    }

    [Fact]
    public async Task Dismissing_needs_the_sessions_csrf_token()
    {
        var user = await factory.UserAsync("csrf");
        var client = factory.CreateBrowserClient();
        (await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={user}"))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(U(Path + "/seen"), null)).StatusCode);
    }
}
