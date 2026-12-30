// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Planning;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Planning;

namespace Aftory.Api.Endpoints;

/// <summary>Action catalogue, planning constraints and gap coverage of a campaign (FR-051, PSCP-031).</summary>
internal static class PlanningEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    private static readonly string[] Clearable = ["waitHours", "sourceId", "productId", "customerId", "environment"];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ActionRequest(string? Name, string? Type, string? OwnerRef, string[]? Resolutions, string? CostMode, int? ExpectedMinutes,
        int? WaitHours, bool? RequiresCustomerContact, bool? OfflineReport, Guid? SourceId, Guid? ProductId, Guid? CustomerId, string? Environment,
        bool? Active, int? Revision, string[]? Clear);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ConstraintRequest(string? Kind, Guid? CustomerId, Guid? InstallationId, Guid? ActionId, string? Reason, string? ValidUntil);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record RemoveRequest(string? Reason);

    public sealed record ActionDto(Guid Id, string Name, string Type, string OwnerRef, IReadOnlyList<string> Resolutions, string CostMode,
        int ExpectedMinutes, int? WaitHours, bool RequiresCustomerContact, bool OfflineReport, Guid? SourceId, Guid? ProductId, Guid? CustomerId,
        string? Environment, bool Active, int Revision, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

    public sealed record ActionListDto(IReadOnlyList<ActionDto> Items);

    public sealed record RevisionDto(int Revision, JsonElement Changes, int ExpectedMinutes, Guid? ActorId, DateTimeOffset OccurredAt);

    public sealed record RevisionListDto(IReadOnlyList<RevisionDto> Items);

    public sealed record ConstraintDto(Guid Id, string Kind, Guid? CustomerId, Guid? InstallationId, Guid? ActionId, string Reason,
        DateTimeOffset? ValidUntil, bool InForce, DateTimeOffset CreatedAt, DateTimeOffset? RemovedAt, string? RemovalReason);

    public sealed record ConstraintListDto(IReadOnlyList<ConstraintDto> Items);

    public sealed record ActionRef(Guid Id, string Name, string Type, int Revision, bool RequiresCustomerContact, bool OfflineReport);

    public sealed record CoverageGapDto(Guid Id, Guid InstallationId, string InstallationExternalId, Guid? NodeId, string? NodeExternalId,
        string Reason, string Resolution, IReadOnlyList<string> CoveredBy);

    public sealed record CandidateDto(string Id, ActionRef Action, Guid? InstallationId, string? InstallationExternalId, int Minutes,
        IReadOnlyList<Guid> GapIds);

    public sealed record ExclusionDto(ActionRef Action, Guid? InstallationId, string? InstallationExternalId, string Reason, IReadOnlyList<Guid> GapIds);

    public sealed record CoverageTotals(int Gaps, int Coverable, int Uncovered);

    public sealed record CoverageDto(Guid CampaignId, SubjectRef Subject, string? VulnerabilityId, CoverageTotals Totals, IReadOnlyList<CoverageGapDto> Gaps,
        IReadOnlyList<CandidateDto> Candidates, IReadOnlyList<ExclusionDto> Exclusions, IReadOnlyList<Guid> UncoveredGapIds, int PolicyRevision,
        DateTimeOffset EvaluatedAt);

    public static IEndpointRouteBuilder MapPlanningEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/actions", async (ActionCatalog catalog, CancellationToken ct) =>
                TypedResults.Ok(new ActionListDto([.. (await catalog.ListAsync(ct)).Select(ToDto)])))
            .WithName("ListActions").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/actions", async (ActionRequest input, MemberContext member, ActionCatalog catalog, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var parsed = Parse(input, creating: true, errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await catalog.CreateAsync(parsed, member.UserId, ct);
                return result.Outcome switch
                {
                    CatalogOutcome.Ok => TypedResults.Created($"/api/v1/actions/{result.Value!.Id}", ToDto(result.Value)),
                    CatalogOutcome.Conflict => Problems.Conflict(result.Detail!),
                    _ => TypedResults.ValidationProblem(result.Errors!),
                };
            })
            .WithName("CreateAction").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/actions/{actionId:guid}", async (Guid actionId, ActionCatalog catalog, CancellationToken ct) =>
                await catalog.FindAsync(actionId, ct) is { } action ? TypedResults.Ok(ToDto(action)) : Problems.NotFound())
            .WithName("GetAction").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        app.MapPatch("/api/v1/actions/{actionId:guid}", async (Guid actionId, ActionRequest input, MemberContext member, ActionCatalog catalog,
                CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                if (input.Revision is null)
                {
                    errors["revision"] = ["Required: the revision you are changing."];
                }

                var parsed = Parse(input, creating: false, errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await catalog.UpdateAsync(actionId, input.Revision!.Value, parsed, member.UserId, ct);
                return result.Outcome switch
                {
                    CatalogOutcome.Ok or CatalogOutcome.Unchanged => TypedResults.Ok(ToDto(result.Value!)),
                    CatalogOutcome.NotFound => Problems.NotFound(),
                    CatalogOutcome.Conflict => Problems.Conflict(result.Detail!),
                    _ => TypedResults.ValidationProblem(result.Errors!),
                };
            })
            .WithName("UpdateAction").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/actions/{actionId:guid}/revisions", async (Guid actionId, ActionCatalog catalog, CancellationToken ct) =>
            {
                if (await catalog.FindAsync(actionId, ct) is null)
                {
                    return Problems.NotFound();
                }

                var revisions = await catalog.RevisionsAsync(actionId, ct);
                return TypedResults.Ok(new RevisionListDto([.. revisions.Select(r =>
                    new RevisionDto(r.Revision, JsonDocument.Parse(r.Changes).RootElement.Clone(), r.ExpectedMinutes, r.ActorId, r.OccurredAt))]));
            })
            .WithName("ListActionRevisions").WithTags("Planner").RequireTenant(Roles.All);

        app.MapGet("/api/v1/planning-constraints", async (bool? includeRemoved, ActionCatalog catalog, Domain.Time.IClock clock, CancellationToken ct) =>
            {
                var now = clock.UtcNow;
                var list = await catalog.ConstraintsAsync(includeRemoved ?? false, ct);
                return TypedResults.Ok(new ConstraintListDto([.. list.Select(c => ToDto(c, now))]));
            })
            .WithName("ListPlanningConstraints").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/planning-constraints", async (ConstraintRequest input, MemberContext member, ActionCatalog catalog, Domain.Time.IClock clock,
                CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var kind = Enum<ConstraintKind>(input.Kind, "kind", errors);
                if (input.CustomerId is null && input.InstallationId is null)
                {
                    errors["customerId"] = ["Name a customer or an installation."];
                }

                if (kind == ConstraintKind.ActionUnavailable && input.ActionId is null)
                {
                    errors["actionId"] = ["Required: which action is unavailable."];
                }

                var reason = Text(input.Reason, 500, "reason", errors) ?? Required("reason", errors);
                DateTimeOffset? validUntil = null;
                if (!string.IsNullOrEmpty(input.ValidUntil))
                {
                    validUntil = ReleaseManifest.ParseTimestamp(input.ValidUntil);
                    if (validUntil is null)
                    {
                        errors["validUntil"] = ["An RFC 3339 timestamp with an offset."];
                    }
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await catalog.AddConstraintAsync(new ConstraintInput(kind!.Value, input.CustomerId, input.InstallationId, input.ActionId, reason!,
                    validUntil?.ToUniversalTime()), member.UserId, ct);
                return result.Outcome == CatalogOutcome.Ok
                    ? TypedResults.Created($"/api/v1/planning-constraints/{result.Value!.Id}", ToDto(result.Value, clock.UtcNow))
                    : (IResult)TypedResults.ValidationProblem(result.Errors!);
            })
            .WithName("CreatePlanningConstraint").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/planning-constraints/{constraintId:guid}/remove", async (Guid constraintId, RemoveRequest input, MemberContext member,
                ActionCatalog catalog, Domain.Time.IClock clock, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var reason = Text(input.Reason, 500, "reason", errors) ?? Required("reason", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await catalog.RemoveConstraintAsync(constraintId, reason!, member.UserId, ct);
                return result.Outcome == CatalogOutcome.NotFound ? Problems.NotFound() : TypedResults.Ok(ToDto(result.Value!, clock.UtcNow));
            })
            .WithName("RemovePlanningConstraint").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/coverage", async (Guid campaignId, ActionCatalog catalog, CancellationToken ct) =>
            {
                var coverage = await catalog.CoverageAsync(campaignId, ct);
                return coverage is null ? Problems.NotFound() : TypedResults.Ok(ToDto(coverage));
            })
            .WithName("GetCampaignCoverage").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static ActionInput Parse(ActionRequest input, bool creating, Dictionary<string, string[]> errors)
    {
        var name = Text(input.Name, 200, "name", errors);
        var owner = Text(input.OwnerRef, 200, "ownerRef", errors);
        ActionType? type = input.Type is null && !creating ? null : Enum<ActionType>(input.Type, "type", errors);
        ActionCostMode? costMode = input.CostMode is null ? null : Enum<ActionCostMode>(input.CostMode, "costMode", errors);
        InstallationEnvironment? environment = input.Environment is null ? null : Enum<InstallationEnvironment>(input.Environment, "environment", errors);
        if (creating)
        {
            if (name is null)
            {
                Required("name", errors);
            }

            if (owner is null)
            {
                errors.TryAdd("ownerRef", ["Required: who carries the action out."]);
            }

            if (input.ExpectedMinutes is null)
            {
                errors["expectedMinutes"] = ["Required: estimated minutes of work."];
            }
        }
        else if ((input.Name is not null && name is null) || (input.OwnerRef is not null && owner is null))
        {
            errors.TryAdd(input.Name is not null && name is null ? "name" : "ownerRef", ["Cannot be empty."]);
        }

        // Cost is never negative (FR-051): a negative estimate would make an action look like a saving.
        if (input.ExpectedMinutes is < 0 or > ActionCatalog.MaxMinutes)
        {
            errors["expectedMinutes"] = [$"0–{ActionCatalog.MaxMinutes} minutes."];
        }

        if (input.WaitHours is < 0 or > 10_000)
        {
            errors["waitHours"] = ["0–10000 hours."];
        }

        if (input.Resolutions is { Length: 0 } && !creating)
        {
            errors["resolutions"] = ["At least one resolution."];
        }

        if (input.Resolutions is { } resolutions && resolutions.Any(r => !CoverageBuilder.AllResolutions.Contains(r)))
        {
            errors["resolutions"] = [$"Each one of {string.Join(", ", CoverageBuilder.AllResolutions)}."];
        }

        var clear = input.Clear ?? [];
        if (creating && clear.Length > 0)
        {
            errors["clear"] = ["Only for an update."];
        }
        else if (clear.Any(c => !Clearable.Contains(c)))
        {
            errors["clear"] = [$"Each one of {string.Join(", ", Clearable)}."];
        }

        if (input.Revision is not null && creating)
        {
            errors["revision"] = ["Only for an update."];
        }

        return new ActionInput(name, type, owner, input.Resolutions, costMode, input.ExpectedMinutes, input.WaitHours, input.RequiresCustomerContact,
            input.OfflineReport, input.SourceId, input.ProductId, input.CustomerId, environment, input.Active,
            clear.Contains("waitHours"), clear.Contains("sourceId"), clear.Contains("productId"), clear.Contains("customerId"), clear.Contains("environment"));
    }

    internal static ActionDto ToDto(CatalogAction a) =>
        new(a.Id, a.Name, SnakeEnumPublic.ToWire(a.Type), a.OwnerRef, a.Resolutions, SnakeEnumPublic.ToWire(a.CostMode), a.ExpectedMinutes, a.WaitHours,
            a.RequiresCustomerContact, a.OfflineReport, a.SourceId, a.ProductId, a.CustomerId, a.Environment is { } e ? SnakeEnumPublic.ToWire(e) : null,
            a.Active, a.Revision, a.CreatedAt, a.UpdatedAt);

    private static ConstraintDto ToDto(PlanningConstraint c, DateTimeOffset now) =>
        new(c.Id, SnakeEnumPublic.ToWire(c.Kind), c.CustomerId, c.InstallationId, c.ActionId, c.Reason, c.ValidUntil, c.InForceAt(now), c.CreatedAt,
            c.RemovedAt, c.RemovalReason);

    private static CoverageDto ToDto(CampaignCoverage coverage)
    {
        var r = coverage.Result;
        var names = r.Gaps.GroupBy(g => g.InstallationId).ToDictionary(g => g.Key, g => g.First().InstallationExternalId);
        ActionRef Ref(Guid id)
        {
            var a = coverage.Actions[id];
            return new ActionRef(a.Id, a.Name, SnakeEnumPublic.ToWire(a.Type), a.Revision, a.RequiresCustomerContact, a.OfflineReport);
        }

        string? Name(Guid? installation) => installation is { } i ? names.GetValueOrDefault(i) : null;
        var gaps = r.Gaps.Select(g => new CoverageGapDto(g.Gap.Id, g.InstallationId, g.InstallationExternalId, g.Gap.NodeId, g.NodeExternalId, g.Gap.Reason,
            g.Gap.Resolution, [.. r.CoveredBy(g.Gap.Id)])).ToList();
        return new CoverageDto(coverage.CampaignId, coverage.Subject.Ref, coverage.Subject.VulnerabilityId,
            new CoverageTotals(r.Gaps.Count, r.Gaps.Count - r.Uncovered.Count, r.Uncovered.Count), gaps,
            [.. r.Candidates.Select(c => new CandidateDto(c.Id, Ref(c.ActionId), c.InstallationId, Name(c.InstallationId), c.Minutes, c.GapIds))],
            [.. r.Exclusions.Select(e => new ExclusionDto(Ref(e.ActionId), e.InstallationId, Name(e.InstallationId), e.Reason, e.GapIds))],
            r.Uncovered, coverage.PolicyRevision, coverage.EvaluatedAt);
    }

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

    private static T? Enum<T>(string? wire, string field, Dictionary<string, string[]> errors) where T : struct, System.Enum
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
