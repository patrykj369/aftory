// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Domain.Upgrades;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Upgrades;

public sealed record PlanParty(Guid Id, string ExternalId, string Name);

/// <summary>What a plan holds, version 1. The sentence about the missing guarantee is part of it in both languages.</summary>
public sealed record UpgradePlanDocument(int SchemaVersion, Guid PlanId, DateTimeOffset CreatedAt, PlanParty Customer, PlanParty Product, UpgradeAnswer Answer, IReadOnlyDictionary<string, int> Groups,
    IReadOnlyList<InstallationUpgrade> Installations, string StatementEn, string StatementPl);

/// <summary>Whether the data are still those the plan was made from. Null: this reader sees fewer or more products than the author did, so it cannot be told.</summary>
public sealed record UpgradePlanSummary(UpgradePlan Plan, string CustomerName, string ProductName, UpgradeReleaseRef Target, string? CreatedByName, bool? DataChanged, bool Readable);

public sealed record UpgradePlanView(UpgradePlanSummary Summary, UpgradePlanDocument Document);

public sealed record PlanFile(byte[] Content, string ContentType, string FileName);

/// <summary>A step a person chose: "update" carries out the step, "contact" agrees its environment work with the customer.</summary>
public sealed record PlanTaskInput(Guid? InstallationId, Guid? FromReleaseId, Guid? ToReleaseId, CampaignTaskType? Type);

/// <summary>
/// Upgrade plans of customers (FR-120, PSCP-187, docs/115 §9): written once, exported, and turned into tasks of a running
/// campaign when a person picks the steps. A finished task proves nothing; only evidence changes a result.
/// </summary>
public sealed class UpgradePlans(AftoryDbContext db, UpgradeEvaluator evaluator, CampaignTaskDrafts drafts, ITenantScope scope, AuditLog audit, IClock clock)
{
    public const int MaxListed = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Upgrade plans used outside a tenant scope.");

    public async Task<Change<UpgradePlanView>> CreateAsync(Guid customerId, Guid? targetReleaseId, bool allowUnsupported, Guid? actor, CancellationToken ct)
    {
        if (await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, ct) is not { } customer)
        {
            return Change.NotFound<UpgradePlanView>();
        }

        if (targetReleaseId is not { } target || await db.Releases.AsNoTracking().SingleOrDefaultAsync(r => r.Id == target, ct) is not { } release)
        {
            return Change.Invalid<UpgradePlanView>("targetReleaseId", "A registered release.");
        }

        var evaluated = await evaluator.ReadinessAsync(release.ProductId, target, customerId, allowUnsupported, ct);
        if (evaluated.Value is not { } now)
        {
            return evaluated.As<UpgradeReadiness, UpgradePlanView>();
        }

        if (now.Total == 0)
        {
            return Change.Conflict<UpgradePlanView>("This customer has no installation of that product in use.", "no_installations");
        }

        if (now.Truncated)
        {
            return Change.Conflict<UpgradePlanView>($"A plan covers at most {UpgradeEvaluator.MaxInstallations} installations.", "too_many_installations");
        }

        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == release.ProductId, ct);
        var (id, at) = (Guid.CreateVersion7(), clock.UtcNow);
        var document = new UpgradePlanDocument(1, id, at, new(customer.Id, customer.ExternalId, customer.Name), new(product.Id, product.ExternalId, product.Name), now.Answer, now.Groups,
            [.. now.Rows.OrderBy(r => r.InstallationExternalId, StringComparer.Ordinal)], UpgradeWords.Statement(new("en")), UpgradeWords.Statement(new("pl")));
        var text = JsonSerializer.Serialize(document, Json);
        var needs = now.Rows.SelectMany(r => r.Paths.Concat(r.Indicative)).SelectMany(p => p.Steps).SelectMany(s => s.Needs).Where(n => n.Kind == "product").Select(n => n.Product!).ToList();
        var plan = new UpgradePlan
        {
            Id = id,
            TenantId = Tenant,
            CustomerId = customerId,
            ProductId = product.Id,
            TargetReleaseId = target,
            Document = text,
            Sha256 = Sha(text),
            InputSha256 = Inputs(now),
            Installations = now.Total,
            RelatedProducts = [.. needs.Select(n => n.ProductId).OfType<Guid>().Distinct().Order()],
            OutsideAccess = needs.Any(n => n.ProductId is null),
            CreatedAt = at,
            CreatedBy = actor,
        };
        db.UpgradePlans.Add(plan);
        audit.Add("upgrade_plan.created", Tenant, objectType: "upgrade_plan", objectId: id.ToString(),
            details: new { customerId, productId = product.Id, targetReleaseId = target, plan.Installations, now.Answer.PolicyRevision, plan.Sha256 });
        await db.SaveChangesAsync(ct);
        return Change.Done((await FindAsync(id, ct))!);
    }

    public async Task<IReadOnlyList<UpgradePlanSummary>?> ListAsync(Guid customerId, CancellationToken ct) =>
        await db.Customers.AnyAsync(c => c.Id == customerId, ct)
            ? await SummariesAsync(await db.UpgradePlans.AsNoTracking().Where(p => p.CustomerId == customerId).OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).Take(MaxListed).ToListAsync(ct), ct)
            : null;

    /// <summary>Null when there is no such plan, or it names a product this person may not see.</summary>
    public async Task<UpgradePlanView?> FindAsync(Guid planId, CancellationToken ct) =>
        await db.UpgradePlans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, ct) is { } plan && (await SummariesAsync([plan], ct))[0] is { Readable: true } summary && Read(plan) is { } document
            ? new(summary, document) : null;

    /// <summary>The checksum of a plan this person may read, also when the content no longer matches it.</summary>
    public async Task<string?> ReadableAsync(Guid planId, CancellationToken ct) =>
        await db.UpgradePlans.AsNoTracking().Where(p => p.Id == planId).Select(p => new { p.Sha256, p.RelatedProducts }).SingleOrDefaultAsync(ct) is { } plan
            && await db.Products.CountAsync(p => plan.RelatedProducts.Contains(p.Id), ct) == plan.RelatedProducts.Count ? plan.Sha256 : null;

    private static UpgradePlanDocument? Read(UpgradePlan plan) => Sha(plan.Document) == plan.Sha256 ? JsonSerializer.Deserialize<UpgradePlanDocument>(plan.Document, Json) : null;

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>What the plan stands on: the data of every installation, and the support dates it states.</summary>
    private static string Inputs(UpgradeReadiness r) => Sha(string.Join('\n', r.Rows.Select(x => $"{x.InstallationId} {x.InputSha256}")
        .Concat(r.Rows.SelectMany(x => x.Paths).SelectMany(p => p.Steps.Where(s => s.SupportEnded).Select(s => $"ended {s.To.Id}").Append($"support {p.From.Id} {p.SupportEnded} {p.SupportUntil?.UtcTicks}")).Distinct())
        .Append($"support {r.Answer.Target.Id} {r.Answer.TargetSupportEnded} {r.Answer.TargetSupportUntil?.UtcTicks}").Order(StringComparer.Ordinal).Prepend(r.Answer.Algorithm)));

    private async Task<IReadOnlyList<UpgradePlanSummary>> SummariesAsync(IReadOnlyList<UpgradePlan> plans, CancellationToken ct)
    {
        var customers = plans.Select(p => p.CustomerId).Distinct().ToList();
        var releases = plans.Select(p => p.TargetReleaseId).Distinct().ToList();
        var products = plans.Select(p => p.ProductId).Concat(plans.SelectMany(p => p.RelatedProducts)).Distinct().ToList();
        var customerNames = await db.Customers.AsNoTracking().Where(c => customers.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var targets = await UpgradeReleaseRef.ReadAsync(db, db.Releases.Where(r => releases.Contains(r.Id)), ct);
        var productNames = await db.Products.AsNoTracking().Where(p => products.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var people = await db.NamesAsync(plans.Select(p => p.CreatedBy), ct);
        var today = new Dictionary<(Guid, Guid), (string Inputs, bool Hidden)>();
        foreach (var (customer, product, target) in plans.Select(p => (p.CustomerId, p.ProductId, p.TargetReleaseId)).Distinct())
        {
            var now = (await evaluator.ReadinessAsync(product, target, customer, true, ct)).Value!;
            today[(customer, target)] = (Inputs(now), now.HiddenProducts);
        }

        return [.. plans.Select(p =>
        {
            var (inputs, hidden) = today[(p.CustomerId, p.TargetReleaseId)];
            bool? changed = inputs == p.InputSha256 ? false : hidden || p.OutsideAccess ? null : true;
            return new UpgradePlanSummary(p, customerNames[p.CustomerId], productNames[p.ProductId], targets[p.TargetReleaseId], p.CreatedBy is { } who ? people.GetValueOrDefault(who) : null,
                changed, p.RelatedProducts.All(productNames.ContainsKey));
        })];
    }

    // ---- export ------------------------------------------------------------------------------------------------------

    /// <summary>The stored plan in another form. Null after a failed integrity check, which is audited.</summary>
    public async Task<PlanFile?> ExportAsync(Guid planId, string format, string language, CancellationToken ct)
    {
        var plan = await db.UpgradePlans.AsNoTracking().SingleAsync(p => p.Id == planId, ct);
        var document = Read(plan);
        audit.Add("upgrade_plan.exported", Tenant, document is null ? AuditOutcome.Failed : AuditOutcome.Succeeded, "upgrade_plan", planId.ToString(), new { format, language, plan.Sha256 });
        await db.SaveChangesAsync(ct);
        if (document is null)
        {
            return null;
        }

        var name = $"aftory-upgrade-plan-{planId:N}";
        var words = new ReportWords(language);
        switch (format)
        {
            case "json":
                return new(Encoding.UTF8.GetBytes(plan.Document), "application/json", $"{name}.json");
            case "csv":
                return new(Encoding.UTF8.GetBytes(UpgradeWords.ActionsCsv(document.Answer, document.Installations, words)), "text/csv", $"{name}.csv");
            case "html":
                var page = new ReportPage(words, Title(document, words));
                Write(page, document, plan.Sha256, words);
                return new(Encoding.UTF8.GetBytes(page.ToHtml()), "text/html; charset=utf-8", $"{name}.html");
            default:
                var pdf = new PdfReport(Title(document, words), words.Language);
                Write(pdf, document, plan.Sha256, words);
                return new(pdf.ToBytes(), "application/pdf", $"{name}.pdf");
        }
    }

    private static string Title(UpgradePlanDocument d, ReportWords w) => w.T("Upgrade plan: ", "Plan aktualizacji: ") + d.Customer.Name;

    private static void Write(IReportCanvas c, UpgradePlanDocument d, string sha256, ReportWords w)
    {
        c.Title(Title(d, w));
        c.Muted($"{d.Product.Name} {d.Answer.Target.VersionLabel}");
        c.Statement(w.T(d.StatementEn, d.StatementPl));
        c.Facts(
        [
            (w.T("Made at", "Utworzono"), ReportWords.Time(d.CreatedAt)),
            (w.T("Target release", "Wydanie docelowe"), $"{d.Product.Name} {d.Answer.Target.VersionLabel}"),
            (w.T("Support of the target release", "Wsparcie wydania docelowego"), Support(d.Answer.TargetSupportEnded, d.Answer.TargetSupportUntil, w)),
            (w.T("Installations", "Instalacje"), d.Installations.Count.ToString(CultureInfo.InvariantCulture)),
            (w.T("Revision of the requirements", "Rewizja wymagań"), d.Answer.PolicyRevision?.ToString(CultureInfo.InvariantCulture) ?? w.None),
            (w.T("SHA-256 of the plan in JSON", "SHA-256 planu w JSON"), sha256),
        ]);
        c.Heading(w.T("Summary", "Podsumowanie"));
        c.Table([w.T("State", "Stan"), w.T("Installations", "Instalacje")], [3, 1],
            [.. d.Groups.Where(g => g.Value > 0).Select(g => new[] { w.Code("upgrade_outcome", g.Key), g.Value.ToString(CultureInfo.InvariantCulture) })]);
        foreach (var i in d.Installations)
        {
            c.Heading($"{i.InstallationExternalId} · {w.Code("environment", i.Environment)}");
            c.Text(w.Code("upgrade_outcome", i.Outcome) + (i.Basis == "declared" ? w.T(" (partly from data people entered)", " (częściowo z danych wpisanych przez ludzi)") : ""));
            foreach (var p in i.Paths)
            {
                c.Muted(w.T("Runs ", "Działa ") + $"{p.From.VersionLabel}. {w.T("Support: ", "Wsparcie: ")}{Support(p.SupportEnded, p.SupportUntil, w)}");
            }

            if (i.DependencyCycle)
            {
                c.Muted(w.T("The installations it uses lead back to it, so their order needs a decision of a person.", "Instalacje, z których korzysta, prowadzą z powrotem do niej, więc kolejność musi ustalić człowiek."));
            }

            var actions = UpgradeWords.Actions(i, d.Answer.Target, w);
            if (actions.Count > 0)
            {
                c.Table(["", w.T("Kind", "Rodzaj"), w.T("What", "Co"), w.T("Details", "Szczegóły")], [0.4, 1.5, 4, 3.5], [.. actions.Select(a => new[]
                {
                    a.Order.ToString(CultureInfo.InvariantCulture), w.Code("upgrade_action", a.Kind), a.What, Details(a, w),
                })]);
            }
        }

        c.Footer(w.Footer);
    }

    private static string Support(bool ended, DateTimeOffset? until, ReportWords w) => ended ? w.T("ended ", "skończyło się ") + ReportWords.Day(until!.Value)
        : until is { } u ? w.T("until ", "do ") + ReportWords.Day(u) : w.T("no end announced", "bez ogłoszonego końca");

    private static string Details(UpgradeAction a, ReportWords w) => string.Join("\n", new[]
    {
        // Two times: each version in "What" already says its own.
        a.Timing is { } t && !t.Contains('/') ? w.Code("work_timing", t) : null,
        a.Role is { } r ? w.T("Servers with the role ", "Serwery o roli ") + r : null,
        a.SchemaMigration is { } s ? w.Code("schema_migration", s) : null,
        a.Reversible is { } v ? w.Code("reversible", v) : null,
        a.SupportEnded ? w.T("Support of this release has ended", "Wsparcie tego wydania się skończyło") : null,
        a.Note,
    }.OfType<string>());

    // ---- tasks of a campaign -----------------------------------------------------------------------------------------

    /// <summary>
    /// First without <paramref name="confirmed"/>: what would be added. Then with the mark of that preview: the same list is
    /// worked out again, and only when nothing changed the tasks are created. A step that already has a task gets no second one.
    /// </summary>
    public async Task<Change<TaskDraftPreview>> TasksAsync(Guid planId, Guid? campaignId, IReadOnlyList<PlanTaskInput?>? chosen, string language, string? confirmed, Guid? actor, CancellationToken ct)
    {
        if (await FindAsync(planId, ct) is not { } view)
        {
            return Change.NotFound<TaskDraftPreview>();
        }

        if (chosen is not { Count: >= 1 and <= CampaignTaskDrafts.MaxTasks })
        {
            return Change.Invalid<TaskDraftPreview>("steps", $"Between 1 and {CampaignTaskDrafts.MaxTasks} steps.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await drafts.LockAsync(campaignId, view.Summary.Plan.ProductId, ct);
        if (locked.Value is not { } campaign)
        {
            return locked.As<Campaign, TaskDraftPreview>();
        }

        var words = new ReportWords(language);
        var installations = view.Document.Installations.ToDictionary(i => i.InstallationId);
        var tasks = new List<TaskDraft>();
        foreach (var (c, i) in chosen.Select((c, i) => (c, i)))
        {
            if (c?.InstallationId is not { } installationId || !installations.TryGetValue(installationId, out var installation)
                || installation.Paths.Where(p => c.FromReleaseId is null || p.Steps.Any(s => s.From.Id == c.FromReleaseId)).SelectMany(p => p.Steps)
                    .FirstOrDefault(s => s.To.Id == c.ToReleaseId && (c.FromReleaseId is null || s.From.Id == c.FromReleaseId)) is not { } step)
            {
                return Change.Invalid<TaskDraftPreview>($"steps[{i}]", "A step of this plan.");
            }

            if (c.Type is not (CampaignTaskType.Update or CampaignTaskType.Contact))
            {
                return Change.Invalid<TaskDraftPreview>($"steps[{i}].type", "One of update, contact.");
            }

            var title = c.Type == CampaignTaskType.Update
                ? words.T("Update ", "Aktualizacja ") + $"{step.From.VersionLabel} → {step.To.VersionLabel} · {installation.InstallationExternalId}"
                : words.T("Agree on the environment before ", "Uzgodnić środowisko przed ") + $"{step.To.VersionLabel} · {installation.InstallationExternalId}"
                    + (step.Work.Count == 0 ? "" : ": " + string.Join("; ", step.Work.Select(x => string.Join(words.T(" or ", " lub "), x.Options.Select(o => UpgradeWords.Range(o.Range, words))))));
            tasks.Add(new($"upgrade/{installationId:N}/{Sha($"{step.From.Id:N}/{step.To.Id:N}")[..32]}/{(c.Type == CampaignTaskType.Update ? 'u' : 'c')}", c.Type.Value, title, installationId, installation.InstallationExternalId));
        }

        var added = await drafts.AddAsync(campaign, "upgrade_plan", planId, tasks, confirmed, actor, ct);
        if (added.Value is not null && confirmed is not null)
        {
            await tx.CommitAsync(ct);
        }

        return added;
    }
}
