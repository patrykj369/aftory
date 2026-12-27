// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>Assessments of a release per vulnerability: revisions, approval and review (FR-031/032, PSCP-015).</summary>
internal static class AssessmentEndpoints
{
    public sealed record AssessmentBody(string? Outcome, string? Reason, IReadOnlyList<string>? EvidenceRefs);

    public sealed record AssessmentDto(Guid Id, Guid ReleaseId, string VulnerabilityId, int Revision, string Outcome, string Reason,
        IReadOnlyList<string> EvidenceRefs, string Status, Guid? SbomRevisionId, DateTimeOffset CreatedAt, DateTimeOffset? ApprovedAt,
        Guid? ApprovedBy, string? ReviewReason, DateTimeOffset? ReviewRequiredAt, DateTimeOffset? SupersededAt);

    public sealed record FindingCountsDto(int Reported, int NotReported);

    public sealed record OverviewDto(string VulnerabilityId, string State, string EffectiveOutcome, FindingCountsDto Findings, string? HighestSeverity,
        AssessmentDto? Current, AssessmentDto? Latest, ExploitDataEndpoints.ExploitationDto? Exploitation, IReadOnlyList<LinkedAssessmentDto> Linked);

    /// <summary>Another identifier a source links by an alias (PSCP-120), with its approved assessment for this release.</summary>
    public sealed record LinkedAssessmentDto(string VulnerabilityId, AssessmentDto? Approved, bool Confirmed);

    public sealed record HistoryDto(string VulnerabilityId, int LatestRevision, IReadOnlyList<AssessmentDto> Revisions);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapAssessmentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/releases/{releaseId:guid}/assessments", async (Guid releaseId, ReleaseAssessments assessments, ExploitDataService exploitData,
                CancellationToken ct) =>
                await assessments.OverviewAsync(releaseId, ct) is { } list
                    ? TypedResults.Ok(new { items = list.Select(ToDto).ToList(), exploitSources = await ExploitDataEndpoints.SourcesAsync(exploitData, ct) })
                    : Problems.NotFound())
            .WithName("ListAssessments").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/releases/{releaseId:guid}/assessments/{vulnerabilityId}", async (Guid releaseId, string vulnerabilityId, HttpResponse response,
                ReleaseAssessments assessments, CancellationToken ct) =>
            {
                if (!ReleaseAssessments.IsVulnerabilityId(vulnerabilityId) || await assessments.HistoryAsync(releaseId, vulnerabilityId, ct) is not { } revisions)
                {
                    return Problems.NotFound();
                }

                var latest = revisions.Count == 0 ? 0 : revisions[0].Revision;
                response.Headers.ETag = Tag(latest);
                return TypedResults.Ok(new HistoryDto(vulnerabilityId, latest, revisions.Select(a => ToDto(a, vulnerabilityId)).ToList()));
            })
            .WithName("GetAssessmentHistory").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/releases/{releaseId:guid}/assessments/{vulnerabilityId}", async (Guid releaseId, string vulnerabilityId, AssessmentBody body,
                HttpRequest request, HttpResponse response, MemberContext member, ReleaseAssessments assessments, CancellationToken ct) =>
            {
                if (IfMatch(request) is not { } expected)
                {
                    return PreconditionRequired();
                }

                if (body.Outcome is null || !TryOutcome(body.Outcome, out var outcome))
                {
                    return Problems.Validation("outcome", "One of affected, fixed, not_affected, unknown.");
                }

                var result = await assessments.ReviseAsync(releaseId, vulnerabilityId, expected,
                    new AssessmentInput(outcome, body.Reason ?? "", body.EvidenceRefs ?? []), member.UserId, ct);
                switch (result.Outcome)
                {
                    case ReviseOutcome.NotFound:
                        return Problems.NotFound();
                    case ReviseOutcome.Invalid:
                        return TypedResults.ValidationProblem(result.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value }));
                    case ReviseOutcome.PreconditionFailed:
                        response.Headers.ETag = Tag(result.CurrentRevision);
                        return TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                            detail: $"The assessment changed meanwhile; the latest revision is {result.CurrentRevision}. Reload it and write your change on top.");
                    default:
                        response.Headers.ETag = Tag(result.Assessment!.Revision);
                        return TypedResults.Ok(ToDto(result.Assessment, vulnerabilityId));
                }
            })
            .WithName("ReviseAssessment").WithTags("Findings and assessments").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/assessments/{assessmentId:guid}/approve", async (Guid assessmentId, HttpRequest request, HttpResponse response,
                MemberContext member, ReleaseAssessments assessments, CancellationToken ct) =>
            {
                if (IfMatch(request) is not { } expected)
                {
                    return PreconditionRequired();
                }

                if (await assessments.FindAsync(assessmentId, ct) is not { } found)
                {
                    return Problems.NotFound();
                }

                var result = await assessments.ApproveAsync(assessmentId, expected, member.UserId, ct);
                return result.Outcome switch
                {
                    ApproveOutcome.NotFound => Problems.NotFound(),
                    ApproveOutcome.PreconditionFailed => TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                        detail: "If-Match does not name this revision."),
                    ApproveOutcome.Conflict => Problems.Conflict(result.Problem!),
                    _ => Approved(response, result.Assessment!, found.VulnerabilityId),
                };
            })
            .WithName("ApproveAssessment").WithTags("Findings and assessments").RequireTenant(Role.SecurityManager).WithinProducts();

        return app;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.Ok<AssessmentDto> Approved(HttpResponse response, Assessment a, string vulnerabilityId)
    {
        response.Headers.ETag = Tag(a.Revision);
        return TypedResults.Ok(ToDto(a, vulnerabilityId));
    }

    private static string Tag(int revision) => $"\"{revision.ToString(CultureInfo.InvariantCulture)}\"";

    /// <summary>The revision number from If-Match: "3", W/"3" or 3. Null when the header is missing or not a revision.</summary>
    private static int? IfMatch(HttpRequest request)
    {
        var value = request.Headers.IfMatch.ToString().Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        value = value.Trim('"');
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult PreconditionRequired() =>
        TypedResults.Problem(statusCode: 428, title: "Precondition required",
            detail: "Send If-Match with the latest revision you have seen (\"0\" when there is none yet), so two people cannot overwrite each other.");

    private static bool TryOutcome(string value, out AssessmentOutcome outcome)
    {
        foreach (var o in Enum.GetValues<AssessmentOutcome>())
        {
            if (SnakeEnumPublic.ToWire(o) == value)
            {
                outcome = o;
                return true;
            }
        }

        outcome = default;
        return false;
    }

    private static AssessmentDto ToDto(Assessment a, string vulnerabilityId) =>
        new(a.Id, a.ReleaseId, vulnerabilityId, a.Revision, SnakeEnumPublic.ToWire(a.Outcome), a.Reason, a.EvidenceRefs, SnakeEnumPublic.ToWire(a.Status),
            a.SbomRevisionId, a.CreatedAt, a.ApprovedAt, a.ApprovedBy, a.ReviewReason is { } r ? SnakeEnumPublic.ToWire(r) : null, a.ReviewRequiredAt,
            a.SupersededAt);

    /// <summary>The state of an assessment on the wire, from what counts for the release and whether a draft waits.</summary>
    internal static string StateOf(bool draftWaiting, EffectiveAssessment current) =>
        StateOf(draftWaiting, current.Disagree, current.ReviewRequired, current.Outcome is not null);

    private static string StateOf(bool draftWaiting, bool disagree, bool reviewRequired, bool approved) =>
        draftWaiting ? "draft" : disagree ? "disagree" : reviewRequired ? "review_required" : approved ? "approved" : "unassessed";

    private static OverviewDto ToDto(AssessmentOverview o)
    {
        var state = StateOf(o.Latest?.Status == AssessmentStatus.Draft, o.Disagree, o.Current?.Status == AssessmentStatus.ReviewRequired, o.Current is not null);
        // Only an approved assessment counts; a draft, a review or no assessment at all is unknown (docs/05 §4.3).
        var effective = o.Current?.Status == AssessmentStatus.Approved ? SnakeEnumPublic.ToWire(o.Current.Outcome) : "unknown";
        return new(o.VulnerabilityId, state, effective, new FindingCountsDto(o.ReportedFindings, o.NotReportedFindings),
            o.HighestSeverity is { } s ? SnakeEnumPublic.ToWire(s) : null,
            o.Current is null ? null : ToDto(o.Current, o.CurrentVulnerabilityId ?? o.VulnerabilityId), o.Latest is null ? null : ToDto(o.Latest, o.VulnerabilityId),
            ExploitDataEndpoints.ToDto(o.Exploitation),
            [.. o.Linked.Select(l => new LinkedAssessmentDto(l.VulnerabilityId, l.Approved is null ? null : ToDto(l.Approved, l.VulnerabilityId), l.Confirmed))]);
    }
}
