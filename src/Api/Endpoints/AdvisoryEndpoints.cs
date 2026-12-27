// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Advisory monitoring (PSCP-090, docs/68): the installation's advisory sources and their health, the organisation's
/// correlation and coverage, its matches with their history, and the review of candidates. A match is never an
/// assessment; matched and confirmed findings go to the Finding Registry, where assessments review them as before.
/// </summary>
internal static class AdvisoryEndpoints
{
    private static readonly Role[] Reviewers = [Role.Administrator, Role.SecurityManager];

    public sealed record SyncRunDto(DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? Outcome, int Listed, int New, int Revised, int Unchanged,
        int Withdrawn, int Rejected, string? Error);

    public sealed record SourceDto(string Id, string Kind, string? Ecosystem, string Health, DateTimeOffset? LastAttemptAt, DateTimeOffset? LastSuccessAt,
        DateTimeOffset? NextAttemptAt, int ConsecutiveFailures, string? LastError, DateTimeOffset? NewestModifiedAt, int Records, SyncRunDto? LastRun);

    public sealed record CorrelationDto(DateTimeOffset? LastRunAt, DateTimeOffset? LastFullAt, bool FullRequested, string? PendingJob);

    public sealed record CoverageDto(int Releases, int ReleasesWithSbom, int Components, int Compared, int Products, int ListOnly, int NotMonitored);

    public sealed record MonitoringDto(IReadOnlyList<SourceDto> Sources, bool FeedConfigured, bool MirrorConfigured, CorrelationDto Correlation,
        IReadOnlyDictionary<string, int> Counts, CoverageDto Coverage, IReadOnlyList<string> Products);

    public sealed record AdvisoryDto(Guid Id, string Identifier, IReadOnlyList<string> Aliases, string? Summary, string Severity, double? CvssScore,
        string? CvssVector, string? Url, DateTimeOffset? PublishedAt, DateTimeOffset ModifiedAt, DateTimeOffset? WithdrawnAt, int Revision, string SourceId);

    public sealed record ReleaseRefDto(Guid Id, string ExternalId, string VersionLabel, Guid ProductId, string ProductName);

    public sealed record MatchDto(Guid Id, string State, string Reason, string ComponentKey, string ComponentName, string? ComponentVersion, string Ecosystem,
        int AdvisoryRevision, Guid SbomRevisionId, DateTimeOffset FirstMatchedAt, DateTimeOffset ChangedAt, DateTimeOffset EvaluatedAt, Guid? ReviewedBy,
        DateTimeOffset? ReviewedAt, string? ReviewNote, AdvisoryDto Advisory, ReleaseRefDto Release);

    public sealed record MatchPage(IReadOnlyList<MatchDto> Items, ProductEndpoints.PageInfo Page);

    public sealed record MatchEventDto(DateTimeOffset At, string State, string Reason, int AdvisoryRevision, Guid SbomRevisionId, Guid? Actor, string? Note);

    public sealed record RevisionDto(int Revision, DateTimeOffset ModifiedAt, DateTimeOffset? WithdrawnAt, string DocumentSha256, string SourceId, DateTimeOffset FetchedAt);

    public sealed record MatchDetailDto(MatchDto Match, IReadOnlyList<MatchEventDto> Events, IReadOnlyList<RevisionDto> Revisions);

    public sealed record ReviewRequest(string? Decision, string? Note, int? AdvisoryRevision);

    public static IEndpointRouteBuilder MapAdvisoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/advisory-monitoring", async (AdvisoryMonitoring monitoring, CancellationToken ct) =>
            {
                var s = await monitoring.StatusAsync(ct);
                var c = s.Correlation;
                return TypedResults.Ok(new MonitoringDto(
                    [.. s.Sources.Select(v => new SourceDto(v.Source.Id, SnakeEnumPublic.ToWire(v.Source.Kind), v.Source.Ecosystem, SnakeEnumPublic.ToWire(v.Health),
                        v.Source.LastAttemptAt, v.Source.LastSuccessAt, v.Source.Enabled ? v.Source.NextAttemptAt : null, v.Source.ConsecutiveFailures, v.Source.LastError,
                        v.Source.NewestModifiedAt, v.Source.Records, v.LastRun is { } r ? new SyncRunDto(r.StartedAt, r.FinishedAt,
                            r.Outcome is { } o ? SnakeEnumPublic.ToWire(o) : null, r.Listed, r.New, r.Revised, r.Unchanged, r.Withdrawn, r.Rejected, r.Error) : null))],
                    s.FeedConfigured, s.MirrorConfigured,
                    new CorrelationDto(c?.LastRunAt, c?.LastFullAt, c?.FullRequested ?? false, s.PendingJob is { } j ? SnakeEnumPublic.ToWire(j) : null),
                    Enum.GetValues<AdvisoryMatchState>().ToDictionary(st => SnakeEnumPublic.ToWire(st), st => s.Counts.GetValueOrDefault(st)),
                    new CoverageDto(s.Coverage.Releases, s.Coverage.ReleasesWithSbom, s.Coverage.Components, s.Coverage.Compared,
                        s.Coverage.Products, s.Coverage.ListOnly, s.Coverage.NotMonitored), s.Products));
            })
            .WithName("GetAdvisoryMonitoring").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/advisory-monitoring/check", async (AdvisoryMonitoring monitoring, CancellationToken ct) =>
            {
                await monitoring.RequestFullAsync(ct);
                return TypedResults.Accepted("/api/v1/advisory-monitoring");
            })
            .WithName("RequestAdvisoryCheck").WithTags("Findings and assessments").RequireTenant(Reviewers);

        app.MapGet("/api/v1/advisory-matches", async (string? state, Guid? releaseId, string? cursor, int? limit, AdvisoryMonitoring monitoring,
                CancellationToken ct) =>
            {
                var take = limit ?? 100;
                if (take is < 1 or > 500)
                {
                    return Problems.Validation("limit", "Between 1 and 500.");
                }

                var skip = 0;
                if (cursor is not null && (Cursor.Decode(cursor, 1) is not [var offset] || !int.TryParse(offset, CultureInfo.InvariantCulture, out skip) || skip < 0))
                {
                    return Problems.Validation("cursor", "Invalid cursor.");
                }

                var states = new List<AdvisoryMatchState>();
                foreach (var part in (state ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!Enum.GetValues<AdvisoryMatchState>().Any(s => SnakeEnumPublic.ToWire(s) == part))
                    {
                        return Problems.Validation("state", "Comma-separated: matched, candidate, confirmed, dismissed, resolved.");
                    }

                    states.Add(Enum.GetValues<AdvisoryMatchState>().Single(s => SnakeEnumPublic.ToWire(s) == part));
                }

                var (items, total) = await monitoring.MatchesAsync(states, releaseId, skip, take, ct);
                var next = skip + items.Count < total ? Cursor.Encode((skip + items.Count).ToString(CultureInfo.InvariantCulture)) : null;
                return TypedResults.Ok(new MatchPage([.. items.Select(ToDto)], new ProductEndpoints.PageInfo(total, next)));
            })
            .WithName("ListAdvisoryMatches").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/advisory-matches/{matchId:guid}", async (Guid matchId, AdvisoryMonitoring monitoring, CancellationToken ct) =>
                await monitoring.MatchAsync(matchId, ct) is { } d
                    ? TypedResults.Ok(new MatchDetailDto(ToDto(d.View),
                        [.. d.Events.Select(e => new MatchEventDto(e.At, SnakeEnumPublic.ToWire(e.State), e.Reason, e.AdvisoryRevision, e.SbomRevisionId, e.Actor, e.Note))],
                        [.. d.Revisions.Select(r => new RevisionDto(r.Revision, r.ModifiedAt, r.WithdrawnAt, r.DocumentSha256, r.SourceId, r.FetchedAt))]))
                    : Problems.NotFound())
            .WithName("GetAdvisoryMatch").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/advisory-matches/{matchId:guid}/revisions/{revision:int}", async (Guid matchId, int revision, AdvisoryMonitoring monitoring,
                CancellationToken ct) =>
                await monitoring.RevisionDocumentAsync(matchId, revision, ct) is { } document
                    // The advisory as received: untrusted text, so a download (attachment), never rendered as a page.
                    ? TypedResults.File(System.Text.Encoding.UTF8.GetBytes(document), "application/json", $"advisory-r{revision.ToString(CultureInfo.InvariantCulture)}.json")
                    : Problems.NotFound())
            .WithName("DownloadAdvisoryRevision").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/advisory-matches/{matchId:guid}/review", async (Guid matchId, ReviewRequest body, MemberContext member,
                AdvisoryMonitoring monitoring, CancellationToken ct) =>
            {
                var (outcome, detail) = await monitoring.ReviewAsync(matchId, body.Decision, body.Note, body.AdvisoryRevision, member.UserId, ct);
                return outcome switch
                {
                    AdvisoryReviewOutcome.NotFound => Problems.NotFound(),
                    AdvisoryReviewOutcome.Invalid => Problems.Validation(detail!.Split(':')[0], detail.Split(": ", 2)[1]),
                    AdvisoryReviewOutcome.Conflict => Problems.Conflict(detail!),
                    _ => await monitoring.MatchAsync(matchId, ct) is { } d ? TypedResults.Ok(ToDto(d.View)) : Problems.NotFound(),
                };
            })
            .WithName("ReviewAdvisoryMatch").WithTags("Findings and assessments").RequireTenant(Reviewers).WithinProducts();

        return app;
    }

    private static MatchDto ToDto(AdvisoryMatchView v)
    {
        var m = v.Match;
        var a = v.Advisory;
        return new MatchDto(m.Id, SnakeEnumPublic.ToWire(m.State), m.Reason, m.ComponentKey, m.ComponentName, m.ComponentVersion, m.Ecosystem, m.AdvisoryRevision,
            m.SbomRevisionId, m.FirstMatchedAt, m.ChangedAt, m.EvaluatedAt, m.ReviewedBy, m.ReviewedAt, m.ReviewNote,
            new AdvisoryDto(a.Id, a.Identifier, a.Aliases, a.Summary, SnakeEnumPublic.ToWire(a.Severity), a.CvssScore, a.CvssVector, a.Url, a.PublishedAt,
                a.ModifiedAt, a.WithdrawnAt, a.Revision, a.SourceId),
            new ReleaseRefDto(m.ReleaseId, v.ReleaseExternalId, v.ReleaseVersion, v.ProductId, v.ProductName));
    }
}
