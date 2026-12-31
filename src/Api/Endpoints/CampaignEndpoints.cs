// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using static Aftory.Api.Endpoints.ExposureEndpoints;
using static Aftory.Api.Endpoints.NodeEvidenceEndpoints;

namespace Aftory.Api.Endpoints;

/// <summary>Campaigns, their scope and tasks (FR-060, FR-061, PSCP-030).</summary>
internal static class CampaignEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CampaignRequest(Guid? ProductId, string? VulnerabilityId, string? Title, string? OwnerRef, string? DueAt, Guid? TargetReleaseId,
        Guid[]? InstallationIds, Guid? KnownIssueId);

    // Absent or null leaves a value; "" clears dueAt and targetReleaseId.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CampaignUpdate(string? Title, string? OwnerRef, string? DueAt, string? TargetReleaseId);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ScopeRequest(int? ScopeRevision, Guid[]? InstallationIds, string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TaskRequest(string? Type, string? Title, Guid? InstallationId, string? OwnerRef, string? DueAt);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TaskUpdate(string? Status, string? Result, string? OwnerRef, string? DueAt);

    // vulnerabilityId is null for a campaign about a known issue; subject names both kinds.
    public sealed record CampaignDto(Guid Id, Guid ProductId, string ProductName, SubjectRef Subject, string? VulnerabilityId, string Title, string OwnerRef,
        Guid? TargetReleaseId, DateTimeOffset? DueAt, string Status, int ScopeRevision, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    public sealed record CampaignSummaryDto(CampaignDto Campaign, int Included, int Excluded, int OpenTasks, ExploitDataEndpoints.ExploitationDto? Exploitation);

    /// <param name="Items">Campaigns in the order asked for.</param>
    /// <param name="Sort">newest (default) or priority: known exploited first, then by EPSS score, then newest (PSCP-083).</param>
    /// <param name="ExploitSources">The KEV and EPSS files the exploitation values come from.</param>
    public sealed record CampaignListDto(IReadOnlyList<CampaignSummaryDto> Items, string Sort, ExploitDataEndpoints.ExploitSourcesDto ExploitSources);

    // TargetRelease: where this installation goes, when that is not the target of the campaign (PSCP-192).
    public sealed record ScopeRowDto(ExposureRowDto Exposure, string InclusionReason, int IncludedInRevision, DateTimeOffset IncludedAt, ReleaseRef? TargetRelease);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TargetRequest(Guid[]? InstallationIds, string? TargetReleaseId);

    public sealed record ExcludedDto(Guid InstallationId, string InstallationExternalId, string? Reason, DateTimeOffset ExcludedAt);

    public sealed record TaskDto(Guid Id, Guid CampaignId, Guid? InstallationId, string Type, string Title, string? OwnerRef, DateTimeOffset? DueAt,
        string Status, string? Result, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? CompletedAt, Guid? PlanId);

    public sealed record CampaignDetailDto(CampaignDto Campaign, ReleaseRef? TargetRelease, IReadOnlyDictionary<string, int> Totals,
        IReadOnlyList<ScopeRowDto> Installations, IReadOnlyList<ExcludedDto> Excluded, IReadOnlyList<ExposureRowDto> NewInstallations,
        IReadOnlyList<TaskDto> Tasks, string Algorithm, int PolicyRevision, DateTimeOffset EvaluatedAt, ClosureDto Closure,
        IReadOnlyList<ExceptionDto> Exceptions, IReadOnlyList<ReleaseRef> TargetCandidates);

    public sealed record ClosureUnitDto(Guid InstallationId, string InstallationExternalId, string State, string Reason, DateTimeOffset? ValidUntil,
        Guid? ExceptionId, string Verdict);

    /// <summary>
    /// Whether the campaign could be closed now and as what (FR-063). reviewRequired: it is closed, but the live evaluation no
    /// longer supports that closure; shown at read time even before the worker reopens it (FR-064).
    /// </summary>
    public sealed record ClosureDto(string? Result, bool ReviewRequired, int Verified, int Excepted, IReadOnlyList<ClosureUnitDto> Blocking,
        IReadOnlyList<Guid> NewInstallationIds);

    public sealed record ExceptionDto(Guid Id, Guid InstallationId, string Reason, DateTimeOffset ExpiresAt, bool InForce, DateTimeOffset GrantedAt,
        Guid? GrantedBy, DateTimeOffset? RevokedAt, string? RevocationReason);

    public sealed record ScopeEventDto(int Revision, string Action, IReadOnlyList<Guid> InstallationIds, string? Reason, Guid? ActorId,
        DateTimeOffset OccurredAt);

    public sealed record ScopeHistoryDto(IReadOnlyList<ScopeEventDto> Items);

    public static IEndpointRouteBuilder MapCampaignEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/campaigns", async (string? sort, CampaignService campaigns, ExploitDataService exploitData, CancellationToken ct) =>
            {
                if (sort is not (null or "newest" or "priority"))
                {
                    return Problems.Validation("sort", "One of newest, priority.");
                }

                var list = await campaigns.ListAsync(ct);
                var signals = await exploitData.SignalsAsync([.. list.Select(s => s.Campaign.VulnerabilityId).OfType<Guid>()], ct);
                ExploitSignal? Signal(CampaignSummary s) => s.Campaign.VulnerabilityId is { } v ? signals.GetValueOrDefault(v) : null;
                IEnumerable<CampaignSummary> ordered = list;
                if (sort == "priority")
                {
                    // Only the order changes: the list is already newest first, and OrderBy keeps that within equal signals.
                    ordered = list.OrderBy(s => Signal(s), ExploitPriority.Comparer);
                }

                return Results.Ok(new CampaignListDto([.. ordered.Select(s => new CampaignSummaryDto(
                        ToDto(s.Campaign, s.ProductName, s.Subject), s.Included, s.Excluded, s.OpenTasks,
                        ExploitDataEndpoints.ToDto(Signal(s))))],
                    sort ?? "newest", await ExploitDataEndpoints.SourcesAsync(exploitData, ct)));
            })
            .WithName("ListCampaigns").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/campaigns", async (CampaignRequest input, MemberContext member, CampaignService campaigns, CampaignDetails details,
                CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                if (input.ProductId is null)
                {
                    errors["productId"] = ["Required."];
                }

                var vulnerability = input.VulnerabilityId?.Trim() ?? "";
                if (input.KnownIssueId is not null)
                {
                    if (input.VulnerabilityId is not null)
                    {
                        errors["knownIssueId"] = ["A campaign has one subject: a vulnerability or a known issue, not both."];
                    }
                }
                else if (vulnerability.Length is < 1 or > 100)
                {
                    errors["vulnerabilityId"] = ["1–100 characters."];
                }

                var title = Text(input.Title, 200, "title", errors);
                var owner = Text(input.OwnerRef, 200, "ownerRef", errors);
                if (owner is null && !errors.ContainsKey("ownerRef"))
                {
                    errors["ownerRef"] = ["Required: who leads the campaign."];
                }

                var due = Time(input.DueAt, "dueAt", errors);
                if (input.InstallationIds is { Length: 0 })
                {
                    errors["installationIds"] = ["Leave it out to take every installation of the product, or name at least one."];
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await campaigns.CreateAsync(new CampaignInput(input.ProductId!.Value, input.KnownIssueId is null ? vulnerability : null, title, owner!, due,
                    input.TargetReleaseId, input.InstallationIds, input.KnownIssueId), member.UserId, ct);
                return result.Outcome switch
                {
                    CampaignOutcome.Ok => TypedResults.Created($"/api/v1/campaigns/{result.Value!.Id}", await details.DetailAsync(result.Value.Id, ct)),
                    CampaignOutcome.Conflict => Problems.Conflict(result.Detail!),
                    _ => TypedResults.ValidationProblem(result.Errors!),
                };
            })
            .WithName("CreateCampaign").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}", async (Guid campaignId, CampaignDetails details, CancellationToken ct) =>
                await details.DetailAsync(campaignId, ct) is { } dto ? TypedResults.Ok(dto) : Problems.NotFound())
            .WithName("GetCampaign").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapPatch("/api/v1/campaigns/{campaignId:guid}", async (Guid campaignId, CampaignUpdate input, MemberContext member, CampaignService campaigns,
                CampaignDetails details, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var title = input.Title is null ? null : Text(input.Title, 200, "title", errors) ?? Required("title", errors);
                var owner = input.OwnerRef is null ? null : Text(input.OwnerRef, 200, "ownerRef", errors) ?? Required("ownerRef", errors);
                var due = input.DueAt is null or "" ? null : Time(input.DueAt, "dueAt", errors);
                Guid? target = null;
                if (input.TargetReleaseId is { Length: > 0 } t)
                {
                    if (Guid.TryParse(t, out var parsed))
                    {
                        target = parsed;
                    }
                    else
                    {
                        errors["targetReleaseId"] = ["A release id, or \"\" to clear it."];
                    }
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await campaigns.UpdateAsync(campaignId,
                    new CampaignChanges(title, owner, due, input.DueAt == "", target, input.TargetReleaseId == ""), member.UserId, ct);
                return await Answer(result, campaignId, details, ct);
            })
            .WithName("UpdateCampaign").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/scope/include", async (Guid campaignId, ScopeRequest input, MemberContext member,
                CampaignService campaigns, CampaignDetails details, CancellationToken ct) =>
                await ChangeScope(campaignId, input, include: true, member, campaigns, details, ct))
            .WithName("IncludeInCampaign").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/scope/exclude", async (Guid campaignId, ScopeRequest input, MemberContext member,
                CampaignService campaigns, CampaignDetails details, CancellationToken ct) =>
                await ChangeScope(campaignId, input, include: false, member, campaigns, details, ct))
            .WithName("ExcludeFromCampaign").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        // targetReleaseId "" takes the installations' own target away.
        app.MapPost("/api/v1/campaigns/{campaignId:guid}/scope/target", async (Guid campaignId, TargetRequest input, CampaignService campaigns, CampaignDetails details, CancellationToken ct) =>
            {
                if (input.InstallationIds is not { Length: > 0 and <= CampaignService.MaxScope })
                {
                    return Problems.Validation("installationIds", $"1–{CampaignService.MaxScope} installations.");
                }

                Guid? target = null;
                if (input.TargetReleaseId is not "")
                {
                    if (!Guid.TryParse(input.TargetReleaseId, out var id))
                    {
                        return Problems.Validation("targetReleaseId", "A release id, or \"\" to clear it.");
                    }

                    target = id;
                }

                return await Answer(await campaigns.TargetAsync(campaignId, input.InstallationIds, target, ct), campaignId, details, ct);
            })
            .WithName("SetCampaignInstallationTargets").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/scope-history", async (Guid campaignId, CampaignService campaigns, AftoryDbContext db,
                CancellationToken ct) =>
            {
                if (!await db.Campaigns.AnyAsync(c => c.Id == campaignId, ct))
                {
                    return Problems.NotFound();
                }

                var events = await campaigns.ScopeHistoryAsync(campaignId, ct);
                return TypedResults.Ok(new ScopeHistoryDto([.. events.Select(e =>
                    new ScopeEventDto(e.Revision, e.Action, e.InstallationIds, e.Reason, e.ActorId, e.OccurredAt))]));
            })
            .WithName("GetCampaignScopeHistory").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/tasks", async (Guid campaignId, TaskRequest input, MemberContext member, CampaignService campaigns,
                CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var type = Enum<CampaignTaskType>(input.Type, "type", errors);
                var title = Text(input.Title, 200, "title", errors) ?? Required("title", errors);
                var owner = Text(input.OwnerRef, 200, "ownerRef", errors);
                var due = Time(input.DueAt, "dueAt", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await campaigns.AddTaskAsync(campaignId, new TaskInput(type!.Value, title!, input.InstallationId, owner, due), member.UserId, ct);
                return result.Outcome switch
                {
                    CampaignOutcome.Ok => TypedResults.Created($"/api/v1/campaign-tasks/{result.Value!.Id}", ToDto(result.Value)),
                    CampaignOutcome.NotFound => Problems.NotFound(),
                    _ => TypedResults.ValidationProblem(result.Errors!),
                };
            })
            .WithName("CreateCampaignTask").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        app.MapPatch("/api/v1/campaign-tasks/{taskId:guid}", async (Guid taskId, TaskUpdate input, MemberContext member, CampaignService campaigns,
                CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var status = input.Status is null ? null : Enum<CampaignTaskStatus>(input.Status, "status", errors);
                var result = Text(input.Result, 2000, "result", errors);
                var owner = Text(input.OwnerRef, 200, "ownerRef", errors);
                var due = input.DueAt is null or "" ? null : Time(input.DueAt, "dueAt", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var answer = await campaigns.UpdateTaskAsync(taskId, new TaskChanges(status, result, owner, due, input.DueAt == ""), member.UserId, ct);
                return answer.Outcome switch
                {
                    CampaignOutcome.Ok or CampaignOutcome.Unchanged => TypedResults.Ok(ToDto(answer.Value!)),
                    CampaignOutcome.NotFound => Problems.NotFound(),
                    CampaignOutcome.Conflict => Problems.Conflict(answer.Detail!),
                    _ => TypedResults.ValidationProblem(answer.Errors!),
                };
            })
            .WithName("UpdateCampaignTask").WithTags("Campaigns").RequireTenant(Writers).WithinProducts();

        return app;
    }

    private static async Task<IResult> ChangeScope(Guid campaignId, ScopeRequest input, bool include, MemberContext member, CampaignService campaigns,
        CampaignDetails details, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (input.ScopeRevision is null)
        {
            errors["scopeRevision"] = ["Required: the revision you are changing."];
        }

        if (input.InstallationIds is not { Length: > 0 and <= CampaignService.MaxScope })
        {
            errors["installationIds"] = [$"1–{CampaignService.MaxScope} installations."];
        }

        var reason = Text(input.Reason, 500, "reason", errors);
        if (!include && reason is null && !errors.ContainsKey("reason"))
        {
            errors["reason"] = ["Required: say why the installation leaves the campaign."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await campaigns.ChangeScopeAsync(campaignId, input.ScopeRevision!.Value, include, input.InstallationIds!, reason, member.UserId, ct);
        return await Answer(result, campaignId, details, ct);
    }

    private static async Task<IResult> Answer(CampaignResult<Campaign> result, Guid campaignId, CampaignDetails details, CancellationToken ct) =>
        result.Outcome switch
        {
            CampaignOutcome.Ok or CampaignOutcome.Unchanged => TypedResults.Ok(await details.DetailAsync(campaignId, ct)),
            CampaignOutcome.NotFound => Problems.NotFound(),
            CampaignOutcome.Conflict => Problems.Conflict(result.Detail!),
            _ => TypedResults.ValidationProblem(result.Errors!),
        };

    internal static CampaignDto ToDto(Campaign c, string productName, CampaignSubject subject) =>
        new(c.Id, c.ProductId, productName, subject.Ref, subject.VulnerabilityId, c.Title, c.OwnerRef, c.TargetReleaseId, c.DueAt, SnakeEnumPublic.ToWire(c.Status),
            c.ScopeRevision, c.CreatedAt, c.UpdatedAt);

    internal static ClosureUnitDto ToDto(ClosureUnit u) =>
        new(u.InstallationId, u.InstallationExternalId, u.State, u.Reason, u.ValidUntil, u.ExceptionId, u.Verdict);

    internal static ExceptionDto ToDto(CampaignWaiver e, DateTimeOffset now) =>
        new(e.Id, e.InstallationId, e.Reason, e.ExpiresAt, e.InForceAt(now), e.GrantedAt, e.GrantedBy, e.RevokedAt, e.RevocationReason);

    internal static TaskDto ToDto(CampaignTask t) =>
        new(t.Id, t.CampaignId, t.InstallationId, SnakeEnumPublic.ToWire(t.Type), t.Title, t.OwnerRef, t.DueAt, SnakeEnumPublic.ToWire(t.Status), t.Result,
            t.CreatedAt, t.UpdatedAt, t.CompletedAt, t.PlanId);

    private static string? Text(string? value, int max, string field, Dictionary<string, string[]> errors)
    {
        var trimmed = value?.Trim();
        if (trimmed is { Length: > 0 } && (trimmed.Length > max || trimmed.Any(char.IsControl)))
        {
            errors[field] = [$"At most {max} characters, no control characters."];
        }

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static string? Required(string field, Dictionary<string, string[]> errors)
    {
        errors.TryAdd(field, ["Required."]);
        return null;
    }

    internal static DateTimeOffset? Time(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var parsed = ReleaseManifest.ParseTimestamp(value);
        if (parsed is null)
        {
            errors[field] = ["An RFC 3339 timestamp with an offset."];
        }

        return parsed;
    }

    internal static T? Enum<T>(string? wire, string field, Dictionary<string, string[]> errors) where T : struct, System.Enum
    {
        foreach (var value in System.Enum.GetValues<T>())
        {
            if (SnakeEnumPublic.ToWire(value) == wire)
            {
                return value;
            }
        }

        errors[field] = [$"One of {string.Join(", ", System.Enum.GetValues<T>().Select(SnakeEnumPublic.ToWire))}."];
        return null;
    }
}

/// <summary>Builds the campaign view: scope with live exposure, excluded rows, new installations and tasks.</summary>
internal sealed class CampaignDetails(CampaignService campaigns, EvidencePolicies policies, LibraryUses libraryUses, Domain.Time.IClock clock, AftoryDbContext db)
{
    public async Task<CampaignEndpoints.CampaignDetailDto?> DetailAsync(Guid campaignId, CancellationToken ct)
    {
        var view = await campaigns.FindAsync(campaignId, ct);
        if (view is null)
        {
            return null;
        }

        var scope = view.Scope.ToDictionary(s => s.InstallationId);
        var excludedIds = view.Scope.Where(s => s.Status == CampaignInstallationStatus.Excluded).Select(s => s.InstallationId).ToList();
        var names = await db.Installations.AsNoTracking().Where(i => excludedIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.ExternalId, ct);
        var policy = await policies.CurrentAsync(ct);
        var evaluatedAt = view.Exposure.Concat(view.NewInstallations).Select(e => (DateTimeOffset?)e.EvaluatedAt).FirstOrDefault() ?? clock.UtcNow;
        var now = clock.UtcNow;
        var exceptions = await db.CampaignExceptions.AsNoTracking().Where(e => e.CampaignId == campaignId).OrderByDescending(e => e.GrantedAt).ToListAsync(ct);
        var check = CampaignClosure.Check(view, exceptions, now);
        var closed = CampaignClosure.IsClosed(view.Campaign.Status);
        var reviewRequired = closed && !CampaignClosure.StillHolds(view.Campaign.Status, check);
        var closure = new CampaignEndpoints.ClosureDto(check.Result is { } result ? SnakeEnumPublic.ToWire(result) : null, reviewRequired,
            check.Units.Count(u => u.Verdict == ClosureVerdicts.Verified), check.Units.Count(u => u.Verdict == ClosureVerdicts.Exception),
            [.. check.Units.Where(u => u.Verdict == ClosureVerdicts.Blocking).Select(CampaignEndpoints.ToDto)], check.NewInstallationIds);
        var ownTargets = view.Scope.Select(s => s.TargetReleaseId).OfType<Guid>().Distinct().ToList();
        var targets = ownTargets.Count == 0 ? [] : await db.Releases.AsNoTracking().Where(x => ownTargets.Contains(x.Id)).Select(x => new ReleaseRef(x.Id, x.ExternalId, x.VersionLabel)).ToDictionaryAsync(x => x.Id, ct);
        // Who first (docs/108). Closing the campaign never looks at it.
        var use = view.Campaign.VulnerabilityId is { } v ? await libraryUses.ForAsync(v, view.Exposure, ct) : LibraryUseOverview.Empty;
        return new CampaignEndpoints.CampaignDetailDto(
            CampaignEndpoints.ToDto(view.Campaign, view.ProductName, view.Subject),
            view.TargetRelease is { } r ? new ReleaseRef(r.Id, r.ExternalId, r.VersionLabel) : null,
            ImpactView.Totals(view.Exposure),
            [.. ImpactView.Sort(view.Exposure, use.Installations).Select(e =>
            {
                var row = scope[e.Installation.Installation.Id];
                return new CampaignEndpoints.ScopeRowDto(ExposureEndpoints.Row(e, use.Installations.GetValueOrDefault(row.InstallationId)), row.InclusionReason, row.IncludedInRevision, row.IncludedAt,
                    row.TargetReleaseId is { } to ? targets.GetValueOrDefault(to) : null);
            })],
            [.. view.Scope.Where(s => s.Status == CampaignInstallationStatus.Excluded).OrderByDescending(s => s.ExcludedAt)
                .Select(s => new CampaignEndpoints.ExcludedDto(s.InstallationId, names.GetValueOrDefault(s.InstallationId, ""), s.ExclusionReason,
                    s.ExcludedAt!.Value))],
            [.. view.NewInstallations.Select(ExposureEndpoints.Row)],
            [.. view.Tasks.Select(CampaignEndpoints.ToDto)],
            InstallationAggregator.Algorithm, policy.Revision, evaluatedAt, closure, [.. exceptions.Select(e => CampaignEndpoints.ToDto(e, now))],
            [.. view.TargetCandidates.Select(c => new ReleaseRef(c.Id, c.ExternalId, c.VersionLabel))]);
    }
}
