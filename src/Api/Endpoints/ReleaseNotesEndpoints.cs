// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.ReleaseNotes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>
/// In-app changelog (PSCP-081, docs/49 §6a): the version this instance runs, its upgrade history and the release notes
/// of this build. Instance data, no tenant: any signed-in user may read it. Nothing here contacts the internet.
/// </summary>
internal static class ReleaseNotesEndpoints
{
    public sealed record InstalledDto(string Version, string? Revision, DateTimeOffset InstalledAt);

    public sealed record ReleaseDto(string? Version, DateOnly? Date, string Language, IReadOnlyList<string> Items, bool Current);

    public sealed record ReleaseNotesDto(string Version, string? Revision, IReadOnlyList<InstalledDto> Installed,
        IReadOnlyList<ReleaseDto> Releases, string? SeenVersion, bool Notice);

    public static IEndpointRouteBuilder MapReleaseNotesEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/system/release-notes", async (string? lang, HttpContext http, AftoryDbContext db, IdentityService identity, CancellationToken ct) =>
            {
                var userId = http.User.UserId()!.Value;
                var language = lang is not null && Changelog.Languages.Contains(lang) ? lang : "en";
                var installed = await db.InstanceVersions.AsNoTracking().OrderByDescending(v => v.InstalledAt).ThenByDescending(v => v.Version)
                    .Select(v => new InstalledDto(v.Version, v.Revision, v.InstalledAt)).ToListAsync(ct);
                var seen = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.ReleaseNotesSeen).SingleOrDefaultAsync(ct);
                var current = AftoryVersion.Current;

                // The notice is for administrators after an upgrade: a first installation has nothing to announce.
                var upgraded = installed.Count > 1 && installed[0].Version == current;
                var notice = upgraded && seen != current
                    && (await identity.ActiveMembershipsAsync(userId, ct)).Any(m => m.Roles.HasFlag(Role.Administrator));

                var releases = Changelog.Releases.Select(r =>
                {
                    var lng = r.Items.ContainsKey(language) ? language : "en";
                    return new ReleaseDto(r.Version, r.Date, lng, r.Items[lng], r.Version is not null && SameRelease(r.Version, current));
                }).ToList();
                return TypedResults.Ok(new ReleaseNotesDto(current, AftoryVersion.Revision, installed, releases, seen, notice));
            })
            .WithName("GetReleaseNotes").WithTags("System").RequireAuthorization();

        app.MapPost("/api/v1/system/release-notes/seen", async (HttpContext http, AftoryDbContext db, CancellationToken ct) =>
            {
                var userId = http.User.UserId()!.Value;
                await db.Users.Where(u => u.Id == userId)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.ReleaseNotesSeen, AftoryVersion.Current), ct);
                return TypedResults.NoContent();
            })
            .WithName("MarkReleaseNotesSeen").WithTags("System").RequireAuthorization();

        return app;
    }

    /// <summary>A build of 0.2.0-rc.1 or 0.2.0 belongs to the 0.2.0 section.</summary>
    internal static bool SameRelease(string section, string running) =>
        section == running || section == running.Split('-', '+')[0];
}
