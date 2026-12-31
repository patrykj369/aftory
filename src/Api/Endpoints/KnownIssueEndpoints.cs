// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Environments;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.KnownIssues;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>Known issues of a product: the register, the releases that have the fault, links to other systems (FR-105/106, PSCP-176, docs/114).</summary>
internal static class KnownIssueEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ContentBody(string? Category, string? Severity, string? Title, string? Symptoms, string? BusinessImpact, string? Workaround,
        string? WorkaroundText, List<string>? ComponentPurls, List<Guid>? RelatedIssueIds, string? ConditionNote,
        List<ComponentRangeInput>? Conditions);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CreateBody(Guid? ProductId, string? ExternalId, ContentBody? Content);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReasonBody(string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AssessmentItem(Guid? ReleaseId, int? Revision, string? Outcome, string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AssessBody(List<AssessmentItem>? Items, bool? Approve, int? IssueRevision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ApprovalItem(Guid? ReleaseId, int? Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ApproveBody(List<ApprovalItem>? Items);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReviewBody(Guid? ReleaseId, int? Revision, string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReferenceBody(string? System, string? Key, string? Url);

    public sealed record NamedDto(Guid Id, string Name);

    public sealed record ContentDto(string Category, string Severity, string Title, string Symptoms, string? BusinessImpact, string Workaround,
        string? WorkaroundText, IReadOnlyList<string> ComponentPurls, string? ConditionNote, IReadOnlyList<ComponentRange> Conditions);

    public sealed record IssueDto(Guid Id, string ExternalId, NamedDto Product, string Status, int Revision, int? ApprovedRevision, bool ChangesWaiting,
        ContentDto Content, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? WithdrawnAt, string? WithdrawnReason);

    public sealed record RelatedDto(Guid Id, string ExternalId, string Title, NamedDto Product, string Status, bool Own, bool Waiting);

    public sealed record ReferenceDto(Guid Id, string System, string Key, string Url, DateTimeOffset CreatedAt);

    public sealed record DetailDto(IssueDto Issue, ContentDto? Waiting, IReadOnlyList<RelatedDto> Related, int RelatedElsewhere, IReadOnlyList<ReferenceDto> References);

    public sealed record IssueAssessmentDto(Guid Id, Guid ReleaseId, int Revision, string Outcome, string Reason, string Status, DateTimeOffset CreatedAt,
        DateTimeOffset? ApprovedAt, string? ReviewReason, DateTimeOffset? ReviewRequiredAt, DateTimeOffset? SupersededAt);

    public sealed record IssueReleaseDto(Guid ReleaseId, string ReleaseExternalId, string VersionLabel, DateTimeOffset? PublishedAt, DateTimeOffset RegisteredAt,
        IssueAssessmentDto? Counting, IssueAssessmentDto? Draft, int LatestRevision, bool? ContainsComponent);

    public sealed record IssueRevisionDto(int Number, ContentDto Content, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? ApprovedAt, string? ApprovedBy);

    public sealed record IssueAssessmentHistoryDto(IssueAssessmentDto Assessment, string VersionLabel, string? CreatedBy, string? ApprovedBy, string? ReviewRequiredBy);

    public sealed record HistoryDto(IReadOnlyList<IssueRevisionDto> Revisions, IReadOnlyList<IssueAssessmentHistoryDto> Assessments);

    public sealed record CountsDto(IReadOnlyDictionary<string, int> Installations, IReadOnlyDictionary<string, int> Customers, IReadOnlyDictionary<string, int> Nodes);

    /// <summary>Counts are null for an issue nobody approved, a withdrawn one, and a product with more installations than one answer reads.</summary>
    public sealed record ListedIssueDto(IssueDto Issue, CountsDto? Counts, IssueCampaign? Campaign);

    public sealed record IssuePageDto(IReadOnlyList<ListedIssueDto> Items, int Total, bool MoreThanListed, string? NextCursor);

    public sealed record IssueReleaseRefDto(Guid Id, string ReleaseExternalId, string VersionLabel);

    public sealed record IssueInstallationDto(Guid InstallationId, string InstallationExternalId, NamedDto Customer, string Environment, string Group, string Reason,
        string EvidenceState, IReadOnlyList<string> Gaps, IReadOnlyList<IssueReleaseRefDto> Releases, IReadOnlyList<int> AssessmentRevisions,
        DateTimeOffset? ObservedAt, DateTimeOffset? ValidUntil, IReadOnlyList<string> DeclaredVersions, int NodesInScope, IReadOnlyList<Guid> InputObservationIds,
        IReadOnlyList<ConditionDto> Conditions);

    // How one condition came out there: met, not_met or undecided with the reason, the class of the data and the versions they hold ("" says the component is absent).
    public sealed record ConditionDto(ComponentRange Condition, string Result, string Gap, string DataClass, IReadOnlyList<string> Values);

    public sealed record ImpactDto(Guid IssueId, string ExternalId, int IssueRevision, CountsDto Counts, int Total, bool Truncated,
        IReadOnlyList<IssueInstallationDto> Items, string? NextCursor, string Algorithm, int PolicyRevision, DateTimeOffset EvaluatedAt);

    public sealed record InstallationIssueDto(IssueDto Issue, IssueInstallationDto State);

    public sealed record ReleaseIssueDto(IssueDto Issue, IssueAssessmentDto Assessment);

    internal static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];
    internal static readonly Role[] Approvers = [Role.Administrator, Role.SecurityManager];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record StatementBody(Guid? InstallationId, string? Kind, DateTimeOffset? StatedAt, string? Source, string? Note);

    public sealed record StatementDto(Guid Id, Guid InstallationId, string InstallationExternalId, string CustomerName, string Kind, DateTimeOffset StatedAt,
        string Source, string? Note, DateTimeOffset RecordedAt, string? RecordedByName);

    /// <summary>A customer still has the problem on a release that was decided to have the fix.</summary>
    public sealed record ReviewRequestDto(Guid IssueId, string IssueNumber, Guid StatementId, Guid InstallationId, string InstallationExternalId, string CustomerName,
        DateTimeOffset StatedAt, IReadOnlyList<Guid> ReleaseIds);

    /// <summary>What customers say now, one voice per installation, and everything they said, newest first.</summary>
    public sealed record StatementsDto(int Confirmed, int StillOccurs, int Reported, IReadOnlyList<StatementDto> Items, IReadOnlyList<ReviewRequestDto> ToReview);

    public static IEndpointRouteBuilder MapKnownIssueEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/known-issues", async (Guid? productId, string? category, string? severity, string? status, string? q, string? cursor, int? limit,
                KnownIssueRegistry issues, KnownIssueImpact impact, CancellationToken ct) =>
            {
                if (!Wanted<KnownIssueCategory>(category, out var kind) || !Wanted<KnownIssueSeverity>(severity, out var weight) || !Wanted<KnownIssueStatus>(status, out var stands))
                {
                    return Problems.Validation("filter", "Not a category, severity or status of known issues.");
                }

                if (!TryOffset(cursor, out var offset))
                {
                    return Problems.Validation("cursor", "Not a cursor from this list.");
                }

                var all = await issues.ListAsync(new KnownIssueFilter(productId, kind, weight, stands, q), ct);
                var more = all.Count > KnownIssueRegistry.MaxListed;
                var listed = all.Take(KnownIssueRegistry.MaxListed).ToList();
                var take = Math.Clamp(limit ?? 50, 1, 100);
                var page = listed.Skip(offset).Take(take).ToList();
                var counts = await impact.CountsAsync(page, ct);
                var campaigns = await issues.CampaignsAsync([.. page.Select(i => i.Issue.Id)], ct);
                return TypedResults.Ok(new IssuePageDto([.. page.Select(i => new ListedIssueDto(ToDto(i), counts.GetValueOrDefault(i.Issue.Id) is { } c ? ToDto(c) : null, campaigns.GetValueOrDefault(i.Issue.Id)))],
                    listed.Count, more, Next(offset, take, listed.Count)));
            })
            .WithName("ListKnownIssues").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/known-issues/{issueId:guid}/impact", async (Guid issueId, Guid? customerId, string? group, string? cursor, int? limit,
                KnownIssueRegistry issues, KnownIssueImpact impact, CancellationToken ct) =>
            {
                if (!Wanted<IssueGroup>(group, out var wanted))
                {
                    return Problems.Validation("group", "One of in_scope, possibly_in_scope, insufficient_data, out_of_scope.");
                }

                if (!TryOffset(cursor, out var offset))
                {
                    return Problems.Validation("cursor", "Not a cursor from this list.");
                }

                if (await impact.ForAsync(issueId, customerId, ct) is not { } view)
                {
                    return await NoImpactAsync(issues, issueId, ct);
                }

                var rows = view.Rows.Where(r => wanted is null || r.Group == wanted).ToList();
                var take = Math.Clamp(limit ?? 50, 1, 200);
                return TypedResults.Ok(new ImpactDto(issueId, view.Issue.Issue.ExternalId, view.Issue.Counting.Number, ToDto(view.Counts), rows.Count, view.Truncated,
                    [.. rows.Skip(offset).Take(take).Select(ToDto)], Next(offset, take, rows.Count), KnownIssueScope.Algorithm, view.PolicyRevision, view.EvaluatedAt));
            })
            .WithName("GetKnownIssueImpact").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/known-issues/{issueId:guid}/impact/export", async (Guid issueId, Guid? customerId, string? group, KnownIssueRegistry issues,
                KnownIssueImpact impact, CancellationToken ct) =>
            {
                if (!Wanted<IssueGroup>(group, out var wanted))
                {
                    return Problems.Validation("group", "One of in_scope, possibly_in_scope, insufficient_data, out_of_scope.");
                }

                return await impact.ForAsync(issueId, customerId, ct) is { } view
                    ? TypedResults.File(Encoding.UTF8.GetBytes(KnownIssueImpact.Csv(view, view.Rows.Where(r => wanted is null || r.Group == wanted))),
                        "text/csv; charset=utf-8", $"known-issue-{view.Issue.Issue.ExternalId}.csv")
                    : await NoImpactAsync(issues, issueId, ct);
            })
            .WithName("ExportKnownIssueImpact").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/known-issues", async (Guid installationId, KnownIssueImpact impact, CancellationToken ct) =>
                await impact.InstallationAsync(installationId, ct) is { } rows
                    ? TypedResults.Ok(new { items = rows.Select(r => new InstallationIssueDto(ToDto(r.Issue), ToDto(r))).ToList() })
                    : Problems.NotFound())
            .WithName("ListInstallationKnownIssues").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/releases/{releaseId:guid}/known-issues", async (Guid releaseId, KnownIssueImpact impact, CancellationToken ct) =>
                await impact.ReleaseAsync(releaseId, ct) is { } rows
                    ? TypedResults.Ok(new { items = rows.Select(r => new ReleaseIssueDto(ToDto(r.Issue), ToDto(r.Assessment))).ToList() })
                    : Problems.NotFound())
            .WithName("ListReleaseKnownIssues").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/known-issues/{issueId:guid}", async (Guid issueId, HttpResponse response, KnownIssueRegistry issues, CancellationToken ct) =>
            {
                if (await issues.DetailAsync(issueId, ct) is not { } detail)
                {
                    return Problems.NotFound();
                }

                Revisions.Tag(response, detail.Issue.Issue.Revision);
                return TypedResults.Ok(new DetailDto(ToDto(detail.Issue), detail.Issue.ChangesWaiting ? ToDto(detail.Issue.Latest) : null,
                    [.. detail.Related.Select(r => new RelatedDto(r.Id, r.ExternalId, r.Title, new NamedDto(r.ProductId, r.ProductName), SnakeEnumPublic.ToWire(r.Status), r.Own, r.Waiting))],
                    detail.RelatedElsewhere, [.. detail.References.Select(ToDto)]));
            })
            .WithName("GetKnownIssue").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/known-issues", async (CreateBody body, HttpResponse response, MemberContext member, KnownIssueRegistry issues, CancellationToken ct) =>
            {
                if (body.ProductId is not { } product)
                {
                    return Problems.Validation("productId", "Not a product of this organisation.");
                }

                var change = await issues.CreateAsync(product, body.ExternalId, Content(body.Content), member.UserId, ct);
                return Revisions.Answer(response, change, issue =>
                {
                    Revisions.Tag(response, issue.Revision);
                    return TypedResults.Created($"/api/v1/known-issues/{issue.Id}", new { issue.Id, issue.ExternalId, issue.Revision });
                });
            })
            .WithName("CreateKnownIssue").WithTags("Known issues").RequireTenant(Writers).WithinProducts();

        app.MapPut("/api/v1/known-issues/{issueId:guid}", async (Guid issueId, ContentBody body, HttpRequest request, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
                Revisions.IfMatch(request) is { } expected
                    ? await SavedAsync(issues, response, await issues.ReviseAsync(issueId, expected, Content(body), member.UserId, ct), ct)
                    : Revisions.Required())
            .WithName("ReviseKnownIssue").WithTags("Known issues").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/known-issues/{issueId:guid}/approve", async (Guid issueId, HttpRequest request, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
                Revisions.IfMatch(request) is { } expected
                    ? await SavedAsync(issues, response, await issues.ApproveAsync(issueId, expected, member.UserId, ct), ct)
                    : Revisions.Required())
            .WithName("ApproveKnownIssue").WithTags("Known issues").RequireTenant(Approvers).WithinProducts();

        app.MapPost("/api/v1/known-issues/{issueId:guid}/withdraw", async (Guid issueId, ReasonBody body, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
                await SavedAsync(issues, response, await issues.WithdrawAsync(issueId, body.Reason, member.UserId, ct), ct))
            .WithName("WithdrawKnownIssue").WithTags("Known issues").RequireTenant(Approvers).WithinProducts();

        app.MapGet("/api/v1/known-issues/{issueId:guid}/releases", async (Guid issueId, KnownIssueRegistry issues, CancellationToken ct) =>
                await issues.ReleasesAsync(issueId, ct) is { } releases
                    ? TypedResults.Ok(new { items = releases.Select(ToDto).ToList() })
                    : Problems.NotFound())
            .WithName("ListKnownIssueReleases").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/known-issues/{issueId:guid}/assessments", async (Guid issueId, AssessBody body, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
            {
                var approve = body.Approve == true;
                if (approve && (member.Roles & (Role.Administrator | Role.SecurityManager)) == 0)
                {
                    return Problems.Forbidden("Only an Administrator or a Security Manager approves. Save a draft instead.");
                }

                var change = await issues.AssessAsync(issueId, [.. (body.Items ?? []).Select(i => new IssueAssessmentInput(i?.ReleaseId ?? Guid.Empty, i?.Revision ?? 0,
                    SnakeEnumPublic.Parse<AssessmentOutcome>(i?.Outcome) ?? 0, i?.Reason ?? ""))], approve, body.IssueRevision, member.UserId, ct);
                return Revisions.Answer(response, change, written => TypedResults.Ok(new { items = written.Select(ToDto).ToList() }));
            })
            .WithName("AssessKnownIssueReleases").WithTags("Known issues").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/known-issues/{issueId:guid}/assessments/approve", async (Guid issueId, ApproveBody body, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
            {
                var change = await issues.ApproveAssessmentsAsync(issueId,
                    [.. (body.Items ?? []).Select(i => new IssueAssessmentApproval(i?.ReleaseId ?? Guid.Empty, i?.Revision ?? 0))], member.UserId, ct);
                return Revisions.Answer(response, change, approved => TypedResults.Ok(new { items = approved.Select(ToDto).ToList() }));
            })
            .WithName("ApproveKnownIssueAssessments").WithTags("Known issues").RequireTenant(Approvers).WithinProducts();

        app.MapPost("/api/v1/known-issues/{issueId:guid}/assessments/review", async (Guid issueId, ReviewBody body, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
                Revisions.Answer(response, await issues.RequireReviewAsync(issueId, body.ReleaseId ?? Guid.Empty, body.Revision ?? 0, body.Reason, member.UserId, ct),
                    a => TypedResults.Ok(ToDto(a))))
            .WithName("ReviewKnownIssueAssessment").WithTags("Known issues").RequireTenant(Approvers).WithinProducts();

        app.MapGet("/api/v1/known-issues/{issueId:guid}/history", async (Guid issueId, KnownIssueRegistry issues, CancellationToken ct) =>
            {
                if (await issues.HistoryAsync(issueId, ct) is not { } history)
                {
                    return Problems.NotFound();
                }

                string? Name(Guid? id) => id is { } person ? history.People.GetValueOrDefault(person) : null;
                return TypedResults.Ok(new HistoryDto(
                    [.. history.Revisions.Select(r => new IssueRevisionDto(r.Number, ToDto(r), r.CreatedAt, Name(r.CreatedBy), r.ApprovedAt, Name(r.ApprovedBy)))],
                    [.. history.Assessments.Select(a => new IssueAssessmentHistoryDto(ToDto(a), history.Releases.GetValueOrDefault(a.ReleaseId) ?? "",
                        Name(a.CreatedBy), Name(a.ApprovedBy), Name(a.ReviewRequiredBy)))]));
            })
            .WithName("GetKnownIssueHistory").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/known-issues/{issueId:guid}/statements", async (Guid issueId, KnownIssueStatements statements, CancellationToken ct) =>
                await statements.ListAsync(issueId, ct) is { } said
                    ? TypedResults.Ok(new StatementsDto(said.Counts.Confirmed, said.Counts.StillOccurs, said.Counts.Reported, [.. said.Items.Select(ToDto)],
                        [.. said.ToReview.Select(ToDto)]))
                    : Problems.NotFound())
            .WithName("ListKnownIssueStatements").WithTags("Known issues").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/known-issues/{issueId:guid}/statements", async (Guid issueId, StatementBody body, HttpResponse response, MemberContext member,
                KnownIssueStatements statements, CancellationToken ct) =>
                Revisions.Answer(response, await statements.AddAsync(issueId, new(body.InstallationId, SnakeEnumPublic.Parse<IssueStatementKind>(body.Kind), body.StatedAt,
                    body.Source, body.Note), member.UserId, ct), s => TypedResults.Created($"/api/v1/known-issues/{issueId}/statements", new { id = s.Id })))
            .WithName("AddKnownIssueStatement").WithTags("Known issues").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/known-issues/{issueId:guid}/references", async (Guid issueId, ReferenceBody body, HttpResponse response, MemberContext member,
                KnownIssueRegistry issues, CancellationToken ct) =>
                Revisions.Answer(response, await issues.AddReferenceAsync(issueId, SnakeEnumPublic.Parse<IssueReferenceSystem>(body.System), body.Key, body.Url, member.UserId, ct),
                    r => TypedResults.Created($"/api/v1/known-issues/{issueId}/references/{r.Id}", ToDto(r))))
            .WithName("AddKnownIssueReference").WithTags("Known issues").RequireTenant(Writers).WithinProducts();

        app.MapDelete("/api/v1/known-issues/{issueId:guid}/references/{referenceId:guid}", async (Guid issueId, Guid referenceId, HttpResponse response,
                MemberContext member, KnownIssueRegistry issues, CancellationToken ct) =>
                Revisions.Answer(response, await issues.RemoveReferenceAsync(issueId, referenceId, member.UserId, ct), _ => TypedResults.NoContent()))
            .WithName("RemoveKnownIssueReference").WithTags("Known issues").RequireTenant(Writers).WithinProducts();

        return app;
    }

    private static StatementDto ToDto(StatementView v) => new(v.Statement.Id, v.Statement.InstallationId, v.InstallationExternalId, v.CustomerName,
        SnakeEnumPublic.ToWire(v.Statement.Kind), v.Statement.StatedAt, v.Statement.Source, v.Statement.Note, v.Statement.RecordedAt, v.RecordedByName);

    private static ReviewRequestDto ToDto(ReviewRequest r) => new(r.IssueId, r.IssueNumber, r.StatementId, r.InstallationId, r.InstallationExternalId, r.CustomerName, r.StatedAt, r.ReleaseIds);

    /// <summary>A filter that was not given is no filter; one that names nothing is refused.</summary>
    private static bool Wanted<T>(string? wire, out T? value) where T : struct, Enum
    {
        value = wire is null ? null : SnakeEnumPublic.Parse<T>(wire);
        return wire is null || value is not null;
    }

    private static bool TryOffset(string? cursor, out int offset)
    {
        offset = 0;
        return cursor is null || (Cursor.Decode(cursor, 1) is [var o] && int.TryParse(o, out offset) && offset >= 0);
    }

    private static string? Next(int offset, int take, int total) =>
        offset + take < total ? Cursor.Encode((offset + take).ToString(CultureInfo.InvariantCulture)) : null;

    private static async Task<IResult> NoImpactAsync(KnownIssueRegistry issues, Guid issueId, CancellationToken ct) =>
        await issues.FindAsync(issueId, ct) is null
            ? Problems.NotFound()
            : Problems.Conflict("known_issue_not_approved", "Only an approved issue has an impact. Approve it first.");

    private static async Task<IResult> SavedAsync(KnownIssueRegistry issues, HttpResponse response, Aftory.Infrastructure.Platform.Change<KnownIssue> change,
        CancellationToken ct)
    {
        if (change.Outcome != Aftory.Infrastructure.Platform.ChangeOutcome.Done)
        {
            return Revisions.Answer(response, change, _ => Problems.NotFound());
        }

        Revisions.Tag(response, change.Value!.Revision);
        return TypedResults.Ok(ToDto((await issues.FindAsync(change.Value.Id, ct))!));
    }

    private static KnownIssueContent Content(ContentBody? b) => new(SnakeEnumPublic.Parse<KnownIssueCategory>(b?.Category),
        SnakeEnumPublic.Parse<KnownIssueSeverity>(b?.Severity), b?.Title, b?.Symptoms, b?.BusinessImpact, b?.Workaround is null ? null : SnakeEnumPublic.Parse<WorkaroundState>(b.Workaround) ?? 0,
        b?.WorkaroundText, b?.ComponentPurls, b?.RelatedIssueIds, b?.ConditionNote, b?.Conditions);

    internal static IssueDto ToDto(KnownIssueView v) => new(v.Issue.Id, v.Issue.ExternalId, new NamedDto(v.Issue.ProductId, v.ProductName),
        SnakeEnumPublic.ToWire(v.Issue.Status), v.Issue.Revision, v.Issue.ApprovedRevision, v.ChangesWaiting, ToDto(v.Counting), v.Issue.CreatedAt, v.Issue.UpdatedAt,
        v.Issue.WithdrawnAt, v.Issue.WithdrawnReason);

    private static ContentDto ToDto(KnownIssueRevision r) => new(SnakeEnumPublic.ToWire(r.Category), SnakeEnumPublic.ToWire(r.Severity), r.Title, r.Symptoms,
        r.BusinessImpact, SnakeEnumPublic.ToWire(r.Workaround), r.WorkaroundText, r.ComponentPurls, r.ConditionNote, r.Conditions);

    private static CountsDto ToDto(IssueCounts c)
    {
        static Dictionary<string, int> Wire(IReadOnlyDictionary<IssueGroup, int> counts) => KnownIssueScope.Order.ToDictionary(SnakeEnumPublic.ToWire, g => counts[g]);
        return new(Wire(c.Installations), Wire(c.Customers), Wire(c.Nodes));
    }

    private static IssueInstallationDto ToDto(IssueInstallation r)
    {
        var i = r.Exposure.Installation;
        return new(i.Installation.Id, i.Installation.ExternalId, new NamedDto(i.Installation.CustomerId, i.CustomerName), SnakeEnumPublic.ToWire(i.Installation.Environment),
            SnakeEnumPublic.ToWire(r.Group), r.Reason, SnakeEnumPublic.ToWire(r.Exposure.Result.State), [.. r.Exposure.Result.Gaps.Select(g => g.Reason).Distinct()],
            [.. r.Releases.Select(x => new IssueReleaseRefDto(x.Id, x.ExternalId, x.VersionLabel))], r.AssessmentRevisions, r.ObservedAt, r.Exposure.Result.ValidUntil,
            r.Declared, i.NodesInScope, r.Exposure.Result.Inputs,
            [.. r.Conditions.Select(c => new ConditionDto(c.Condition, SnakeEnumPublic.ToWire(c.Result), SnakeEnumPublic.ToWire(c.Gap), SnakeEnumPublic.ToWire(c.Class), c.Values))]);
    }

    private static ReferenceDto ToDto(KnownIssueReference r) => new(r.Id, SnakeEnumPublic.ToWire(r.System), r.Key, r.Url, r.CreatedAt);

    private static IssueReleaseDto ToDto(IssueRelease r) => new(r.ReleaseId, r.ExternalId, r.VersionLabel, r.PublishedAt, r.RegisteredAt,
        r.Counting is null ? null : ToDto(r.Counting), r.Draft is null ? null : ToDto(r.Draft), r.LatestRevision, r.ContainsComponent);

    internal static IssueAssessmentDto ToDto(KnownIssueAssessment a) => new(a.Id, a.ReleaseId, a.Revision, SnakeEnumPublic.ToWire(a.Outcome), a.Reason,
        SnakeEnumPublic.ToWire(a.Status), a.CreatedAt, a.ApprovedAt, a.ReviewReason, a.ReviewRequiredAt, a.SupersededAt);
}
