// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Identity;
using Aftory.Domain.Upgrades;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Aftory.Infrastructure.Upgrades;

namespace Aftory.Api.Endpoints;

/// <summary>Requirements of releases, upgrade paths, the readiness of the installed base and customer plans (FR-114 to FR-121, docs/115).</summary>
internal static class UpgradeEndpoints
{
    public sealed record NeedBody(List<ComponentRangeInput>? AnyOf, string? Role);

    public sealed record ProductNeedBody(Guid? ProductId, List<Guid>? ReleaseIds);

    public sealed record RequirementsBody(Guid? ReleaseId, bool? Complete, List<NeedBody?>? Needs, List<ProductNeedBody?>? Products);

    public sealed record TransitionBody(Guid? FromReleaseId, Guid? ToReleaseId, string? Rule, string? SchemaMigration, string? Reversible, string? Note);

    public sealed record PolicyBody(List<RequirementsBody?>? Releases, List<TransitionBody?>? Transitions, string? Note);

    public sealed record SimulationBody(Guid? TargetReleaseId, bool? AllowUnsupported, PolicyBody? Policy);

    public sealed record PlanBody(Guid? TargetReleaseId, bool? AllowUnsupported);

    public sealed record PlanStepBody(Guid? InstallationId, Guid? FromReleaseId, Guid? ToReleaseId, string? Type);

    public sealed record PlanTasksBody(Guid? CampaignId, List<PlanStepBody?>? Steps, string? Lang, string? PreviewSha256);

    public sealed record LinkBody(Guid? UsesInstallationId);

    public sealed record RangeDto(string ComponentKey, string ComponentName, string? From, string? Below, IReadOnlyList<string>? Versions);

    public sealed record NeedDto(IReadOnlyList<RangeDto> AnyOf, string? Role);

    public sealed record ProductNeedDto(Guid ProductId, string ProductName, IReadOnlyList<Guid> ReleaseIds);

    // HiddenProducts: needs of products the reader has no access to; they stay in the policy when the reader saves it.
    public sealed record RequirementsDto(Guid ReleaseId, bool Complete, IReadOnlyList<NeedDto> Needs, IReadOnlyList<ProductNeedDto> Products, int HiddenProducts);

    public sealed record TransitionDto(Guid FromReleaseId, Guid ToReleaseId, string Rule, string SchemaMigration, string Reversible, string? Note);

    public sealed record PolicyDto(int Revision, IReadOnlyList<RequirementsDto> Releases, IReadOnlyList<TransitionDto> Transitions, string? Note, DateTimeOffset? CreatedAt, string? ApprovedByName);

    public sealed record PolicyRevisionDto(int Revision, string? Note, DateTimeOffset CreatedAt, string? ApprovedByName);

    public sealed record PolicyViewDto(PolicyDto Policy, IReadOnlyList<PolicyRevisionDto> Revisions);

    public sealed record PathDto(UpgradeAnswer Answer, InstallationUpgrade Installation);

    public sealed record ReadinessDto(UpgradeAnswer Answer, IReadOnlyDictionary<string, int> Groups, IReadOnlyDictionary<string, int> DeclaredBasis, int Total, bool Truncated,
        IReadOnlyList<Obstacle> Obstacles, IReadOnlyList<Obstacle> Gaps, int Matching, IReadOnlyList<InstallationUpgrade> Items, string? NextCursor);

    public sealed record SimulationDto(UpgradeAnswer Answer, IReadOnlyDictionary<string, int> Before, IReadOnlyDictionary<string, int> After, int Total, bool Truncated,
        IReadOnlyList<Obstacle> Obstacles, IReadOnlyList<Obstacle> Gaps, IReadOnlyList<GroupChange> Changed);

    // DataChanged null: the reader sees other products than the author did, so Aftory cannot tell.
    public sealed record PlanSummaryDto(Guid Id, Guid CustomerId, string CustomerName, Guid ProductId, string ProductName, UpgradeReleaseRef Target, int Installations, bool? DataChanged,
        bool Readable, string Sha256, DateTimeOffset CreatedAt, string? CreatedByName);

    public sealed record PlanDto(PlanSummaryDto Summary, UpgradePlanDocument Document);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    private static readonly Role[] Approvers = [Role.Administrator, Role.SecurityManager];

    public static IEndpointRouteBuilder MapUpgradeEndpoints(this IEndpointRouteBuilder app)
    {
        MapPolicy(app);
        MapPaths(app);
        MapPlans(app);
        return app;
    }

    private static void MapPolicy(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/products/{productId:guid}/upgrade-policy", async (Guid productId, int? revision, HttpResponse response, UpgradePolicies policies, CancellationToken ct) =>
            {
                if (await policies.GetAsync(productId, revision, ct) is not { } view)
                {
                    return Problems.NotFound();
                }

                var revisions = await policies.RevisionsAsync(productId, ct);
                Revisions.Tag(response, revisions.Count == 0 ? 0 : revisions[0].Revision);
                return TypedResults.Ok(new PolicyViewDto(ToDto(view), [.. revisions.Select(r => new PolicyRevisionDto(r.Revision, r.Note, r.CreatedAt, r.CreatedByName))]));
            })
            .WithName("GetUpgradePolicy").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/products/{productId:guid}/upgrade-policy", async (Guid productId, PolicyBody body, HttpRequest request, HttpResponse response, MemberContext member,
                UpgradePolicies policies, CancellationToken ct) =>
                Revisions.IfMatch(request) is not { } revision ? Revisions.Required()
                    : Wrong(body, "") is { } errors ? TypedResults.ValidationProblem(errors)
                    : Revisions.Answer(response, await policies.ReviseAsync(productId, revision, Input(body), member.UserId, ct), view =>
                    {
                        Revisions.Tag(response, view.Policy!.Revision);
                        return TypedResults.Ok(ToDto(view));
                    }))
            .WithName("ReviseUpgradePolicy").WithTags("Upgrades").RequireTenant(Approvers).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/links", async (Guid installationId, InstallationLinkService links, CancellationToken ct) =>
                await links.GetAsync(installationId, ct) is { } view ? TypedResults.Ok(view) : Problems.NotFound())
            .WithName("GetInstallationLinks").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/installations/{installationId:guid}/links", async (Guid installationId, LinkBody body, HttpResponse response, MemberContext member, InstallationLinkService links,
                CancellationToken ct) => Revisions.Answer(response, await links.AddAsync(installationId, body.UsesInstallationId, member.UserId, ct), TypedResults.Ok))
            .WithName("AddInstallationLink").WithTags("Upgrades").RequireTenant(Writers).WithinProducts();

        app.MapDelete("/api/v1/installations/{installationId:guid}/links/{linkId:guid}", async (Guid installationId, Guid linkId, HttpResponse response, MemberContext member,
                InstallationLinkService links, CancellationToken ct) => Revisions.Answer(response, await links.RemoveAsync(installationId, linkId, member.UserId, ct), TypedResults.Ok))
            .WithName("RemoveInstallationLink").WithTags("Upgrades").RequireTenant(Writers).WithinProducts();
    }

    private static void MapPaths(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/installations/{installationId:guid}/upgrade-path", async (Guid installationId, Guid? targetReleaseId, bool? allowUnsupported, HttpResponse response,
                UpgradeEvaluator evaluator, CancellationToken ct) =>
                targetReleaseId is not { } target ? Problems.Validation("targetReleaseId", "A registered release of this product.")
                    : Revisions.Answer(response, await evaluator.InstallationAsync(installationId, target, allowUnsupported == true, ct), r => TypedResults.Ok(new PathDto(r.Answer, r.Installation))))
            .WithName("GetInstallationUpgradePath").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/products/{productId:guid}/upgrade-readiness", async (Guid productId, Guid? targetReleaseId, bool? allowUnsupported, string? group, string? cursor, int? limit,
                HttpResponse response, UpgradeEvaluator evaluator, CancellationToken ct) =>
            {
                if (targetReleaseId is not { } target)
                {
                    return Problems.Validation("targetReleaseId", "A registered release of this product.");
                }

                if (group is not null && SnakeEnumPublic.Parse<UpgradeOutcome>(group) is null)
                {
                    return Problems.Validation("group", $"One of {string.Join(", ", Enum.GetValues<UpgradeOutcome>().Select(SnakeEnumPublic.ToWire))}.");
                }

                var skip = 0;
                if (cursor is not null && (!int.TryParse(cursor, System.Globalization.CultureInfo.InvariantCulture, out skip) || skip < 0))
                {
                    return Problems.Validation("cursor", "Not a cursor of this list.");
                }

                var take = Math.Clamp(limit ?? 50, 1, 200);
                return Revisions.Answer(response, await evaluator.ReadinessAsync(productId, target, null, allowUnsupported == true, ct), r =>
                {
                    var rows = r.Rows.Where(x => group is null || x.Outcome == group).ToList();
                    return TypedResults.Ok(new ReadinessDto(r.Answer, r.Groups, r.DeclaredBasis, r.Total, r.Truncated, r.Obstacles, r.Gaps, rows.Count, [.. rows.Skip(skip).Take(take)],
                        skip + take < rows.Count ? (skip + take).ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
                });
            })
            .WithName("GetUpgradeReadiness").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        // "content=actions": what to do at every customer, one line per action.
        app.MapGet("/api/v1/products/{productId:guid}/upgrade-readiness/export", async (Guid productId, Guid? targetReleaseId, bool? allowUnsupported, string? group, string? content, string? lang,
                HttpResponse response, UpgradeEvaluator evaluator, ITenantScope tenant, AftoryDbContext db, AuditLog audit, CancellationToken ct) =>
            {
                if (targetReleaseId is not { } target)
                {
                    return Problems.Validation("targetReleaseId", "A registered release of this product.");
                }

                if (group is not null && SnakeEnumPublic.Parse<UpgradeOutcome>(group) is null)
                {
                    return Problems.Validation("group", $"One of {string.Join(", ", Enum.GetValues<UpgradeOutcome>().Select(SnakeEnumPublic.ToWire))}.");
                }

                if (content is not (null or "installations" or "actions"))
                {
                    return Problems.Validation("content", "One of installations, actions.");
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return Problems.Validation("lang", "One of en, pl.");
                }

                var result = await evaluator.ReadinessAsync(productId, target, null, allowUnsupported == true, ct);
                if (result.Value is { } readiness)
                {
                    audit.Add("upgrade_readiness.exported", tenant.TenantId, objectType: "product", objectId: productId.ToString(),
                        details: new { targetReleaseId = target, content = content ?? "installations", group, readiness.Total });
                    await db.SaveChangesAsync(ct);
                }

                return Revisions.Answer(response, result, r =>
                {
                    var rows = r.Rows.Where(x => group is null || x.Outcome == group);
                    var csv = content == "actions" ? UpgradeWords.ActionsCsv(r.Answer, rows, new(language)) : UpgradeEvaluator.Csv(r, rows, new(language));
                    return TypedResults.File(Encoding.UTF8.GetBytes(csv), "text/csv", $"aftory-upgrade-{content ?? "installations"}-{target:N}.csv");
                });
            })
            .WithName("ExportUpgradeReadiness").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/products/{productId:guid}/upgrade-simulations", async (Guid productId, SimulationBody body, HttpResponse response, UpgradeEvaluator evaluator, CancellationToken ct) =>
                body.TargetReleaseId is not { } target ? Problems.Validation("targetReleaseId", "A registered release of this product.")
                    : body.Policy is null ? Problems.Validation("policy", "The policy to try.")
                    : Wrong(body.Policy, "policy.") is { } errors ? TypedResults.ValidationProblem(errors)
                    : Revisions.Answer(response, await evaluator.SimulateAsync(productId, target, Input(body.Policy), body.AllowUnsupported == true, ct), s =>
                        TypedResults.Ok(new SimulationDto(s.After.Answer with { PolicyRevision = s.Before.Answer.PolicyRevision }, s.Before.Groups, s.After.Groups, s.After.Total, s.After.Truncated,
                            s.After.Obstacles, s.After.Gaps, s.Changed))))
            .WithName("SimulateUpgradePolicy").WithTags("Upgrades").RequireTenant(Writers).WithinProducts();
    }

    private static void MapPlans(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/customers/{customerId:guid}/upgrade-plans", async (Guid customerId, UpgradePlans plans, CancellationToken ct) =>
                await plans.ListAsync(customerId, ct) is { } list ? TypedResults.Ok(list.Select(ToDto).ToList()) : Problems.NotFound())
            .WithName("ListUpgradePlans").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/customers/{customerId:guid}/upgrade-plans", async (Guid customerId, PlanBody body, HttpResponse response, MemberContext member, UpgradePlans plans,
                CancellationToken ct) =>
                Revisions.Answer(response, await plans.CreateAsync(customerId, body.TargetReleaseId, body.AllowUnsupported == true, member.UserId, ct), v =>
                    TypedResults.Created($"/api/v1/upgrade-plans/{v.Summary.Plan.Id}", new PlanDto(ToDto(v.Summary), v.Document))))
            .WithName("CreateUpgradePlan").WithTags("Upgrades").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/upgrade-plans/{upgradePlanId:guid}", async (Guid upgradePlanId, UpgradePlans plans, CancellationToken ct) =>
                await plans.FindAsync(upgradePlanId, ct) is { } v ? TypedResults.Ok(new PlanDto(ToDto(v.Summary), v.Document)) : Problems.NotFound())
            .WithName("GetUpgradePlan").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/upgrade-plans/{upgradePlanId:guid}/export", async (Guid upgradePlanId, string? format, string? lang, HttpResponse response, UpgradePlans plans, CancellationToken ct) =>
            {
                if (format is not ("json" or "csv" or "html" or "pdf"))
                {
                    return Problems.Validation("format", "One of json, csv, html, pdf.");
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return Problems.Validation("lang", "One of en, pl.");
                }

                if (await plans.ReadableAsync(upgradePlanId, ct) is not { } sha256)
                {
                    return Problems.NotFound();
                }

                if (await plans.ExportAsync(upgradePlanId, format, language, ct) is not { } file)
                {
                    return TypedResults.Problem(statusCode: 500, title: "Upgrade plan integrity check failed",
                        detail: "The stored plan no longer matches its SHA-256 and is not handed out. The attempt is audited.");
                }

                if (format == "html")
                {
                    response.Headers.ContentSecurityPolicy = ReportEndpoints.HtmlPolicy;
                }

                response.Headers["X-Aftory-Report-Sha256"] = sha256;
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportUpgradePlan").WithTags("Upgrades").RequireTenant(Roles.All).WithinProducts();

        // Without previewSha256 nothing is saved: the answer is the list that a second call confirms.
        app.MapPost("/api/v1/upgrade-plans/{upgradePlanId:guid}/tasks", async (Guid upgradePlanId, PlanTasksBody body, HttpResponse response, MemberContext member, UpgradePlans plans,
                CancellationToken ct) =>
                ReportWords.Parse(body.Lang) is not { } language ? Problems.Validation("lang", "One of en, pl.")
                    : Revisions.Answer(response, await plans.TasksAsync(upgradePlanId, body.CampaignId, body.Steps?.Select(s => s is null ? null : new PlanTaskInput(s.InstallationId, s.FromReleaseId,
                        s.ToReleaseId, SnakeEnumPublic.Parse<CampaignTaskType>(s.Type))).ToList(), language, body.PreviewSha256, member.UserId, ct), TypedResults.Ok))
            .WithName("AddUpgradePlanTasks").WithTags("Upgrades").RequireTenant(Writers).WithinProducts();
    }

    /// <summary>Words outside the lists, named by their field, before the rest is checked.</summary>
    internal static Dictionary<string, string[]>? Wrong(PolicyBody body, string prefix)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var (t, i) in (body.Transitions ?? []).Select((t, i) => (t, i)))
        {
            void Check<T>(string? value, string field)
                where T : struct, Enum
            {
                if (value is not null && SnakeEnumPublic.Parse<T>(value) is null)
                {
                    errors[$"{prefix}transitions[{i}].{field}"] = [$"One of {string.Join(", ", Enum.GetValues<T>().Select(SnakeEnumPublic.ToWire))}."];
                }
            }

            Check<TransitionRule>(t?.Rule, "rule");
            Check<SchemaMigration>(t?.SchemaMigration, "schemaMigration");
            Check<Reversibility>(t?.Reversible, "reversible");
        }

        return errors.Count == 0 ? null : errors;
    }

    internal static UpgradePolicyInput Input(PolicyBody body) => new(
        body.Releases?.Select(r => r is null ? null : new RequirementsInput(r.ReleaseId, r.Complete, r.Needs?.Select(n => n is null ? null : new NeedInput(n.AnyOf, n.Role)).ToList(),
            r.Products?.Select(p => p is null ? null : new ProductNeedInput(p.ProductId, p.ReleaseIds)).ToList())).ToList(),
        body.Transitions?.Select(t => t is null ? null : new TransitionInput(t.FromReleaseId, t.ToReleaseId, SnakeEnumPublic.Parse<TransitionRule>(t.Rule),
            SnakeEnumPublic.Parse<SchemaMigration>(t.SchemaMigration), SnakeEnumPublic.Parse<Reversibility>(t.Reversible), t.Note)).ToList(),
        body.Note);

    private static PolicyDto ToDto(UpgradePolicyView v) => v.Policy is not { } p ? new(0, [], [], null, null, null) : new(p.Revision,
        [.. p.Releases.Select(r => new RequirementsDto(r.ReleaseId, r.Complete,
            [.. r.Needs.Select(n => new NeedDto([.. n.AnyOf.Select(a => new RangeDto(a.Key, a.Name, a.From, a.Below, a.Versions))], n.Role))],
            [.. r.Products.Where(x => v.Products.ContainsKey(x.ProductId)).Select(x => new ProductNeedDto(x.ProductId, v.Products[x.ProductId], x.ReleaseIds))], v.HiddenNeeds.GetValueOrDefault(r.ReleaseId)))],
        [.. p.Transitions.Select(t => new TransitionDto(t.FromReleaseId, t.ToReleaseId, SnakeEnumPublic.ToWire(t.Rule), SnakeEnumPublic.ToWire(t.Schema), SnakeEnumPublic.ToWire(t.Reversible), t.Note))],
        p.Note, p.CreatedAt, v.ApprovedByName);

    private static PlanSummaryDto ToDto(UpgradePlanSummary s) => new(s.Plan.Id, s.Plan.CustomerId, s.CustomerName, s.Plan.ProductId, s.ProductName, s.Target, s.Plan.Installations, s.DataChanged,
        s.Readable, s.Plan.Sha256, s.Plan.CreatedAt, s.CreatedByName);
}
