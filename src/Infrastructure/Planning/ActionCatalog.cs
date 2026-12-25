// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Planning;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Planning;

public enum CatalogOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
    Unchanged,
}

public sealed record CatalogResult<T>(CatalogOutcome Outcome, T? Value, IDictionary<string, string[]>? Errors = null, string? Detail = null);

internal static class CatalogResult
{
    public static CatalogResult<T> Invalid<T>(string field, string message) =>
        new(CatalogOutcome.Invalid, default, new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>Everything an action is made of; for an update, null leaves a value and the Clear flags empty a selector.</summary>
public sealed record ActionInput(
    string? Name,
    ActionType? Type,
    string? OwnerRef,
    IReadOnlyList<string>? Resolutions,
    ActionCostMode? CostMode,
    int? ExpectedMinutes,
    int? WaitHours,
    bool? RequiresCustomerContact,
    bool? OfflineReport,
    Guid? SourceId,
    Guid? ProductId,
    Guid? CustomerId,
    InstallationEnvironment? Environment,
    bool? Active,
    bool ClearWaitHours = false,
    bool ClearSource = false,
    bool ClearProduct = false,
    bool ClearCustomer = false,
    bool ClearEnvironment = false);

public sealed record ConstraintInput(ConstraintKind Kind, Guid? CustomerId, Guid? InstallationId, Guid? ActionId, string Reason, DateTimeOffset? ValidUntil);

/// <summary>Gaps of a campaign's scope against the catalogue, with what each action costs and why some cannot be used.</summary>
public sealed record CampaignCoverage(Guid CampaignId, string VulnerabilityIdentifier, CoverageResult Result, IReadOnlyDictionary<Guid, CatalogAction> Actions,
    int PolicyRevision, DateTimeOffset EvaluatedAt);

/// <summary>
/// The action catalogue and planning constraints (FR-051). Every change raises the action's revision and is kept
/// as history, so a plan can say which costs it used (FR-055). Nothing here plans or runs anything.
/// </summary>
public sealed class ActionCatalog(AftoryDbContext db, CampaignService campaigns, AuditLog audit, Outbox outbox, IClock clock)
{
    public const int MaxMinutes = 100_000;

    private Guid Tenant => db.CurrentTenantId;

    public Task<List<CatalogAction>> ListAsync(CancellationToken ct) =>
        db.CatalogActions.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id).Take(500).ToListAsync(ct);

    public Task<CatalogAction?> FindAsync(Guid actionId, CancellationToken ct) =>
        db.CatalogActions.AsNoTracking().SingleOrDefaultAsync(a => a.Id == actionId, ct);

    public Task<List<CatalogActionRevision>> RevisionsAsync(Guid actionId, CancellationToken ct) =>
        db.CatalogActionRevisions.AsNoTracking().Where(r => r.ActionId == actionId).OrderByDescending(r => r.Revision).Take(100).ToListAsync(ct);

    public async Task<CatalogResult<CatalogAction>> CreateAsync(ActionInput input, Guid? actor, CancellationToken ct)
    {
        var type = input.Type!.Value;
        var action = new CatalogAction
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Name = input.Name!,
            Type = type,
            OwnerRef = input.OwnerRef!,
            Resolutions = [.. (input.Resolutions is { Count: > 0 } r ? r : CoverageBuilder.SuggestedResolutions(type)).Distinct().Order(StringComparer.Ordinal)],
            CostMode = input.CostMode ?? ActionCostMode.PerInstallation,
            ExpectedMinutes = input.ExpectedMinutes!.Value,
            WaitHours = input.WaitHours,
            RequiresCustomerContact = input.RequiresCustomerContact ?? type == ActionType.CustomerReport,
            OfflineReport = input.OfflineReport ?? type == ActionType.CustomerReport,
            SourceId = input.SourceId,
            ProductId = input.ProductId,
            CustomerId = input.CustomerId,
            Environment = input.Environment,
            Active = input.Active ?? true,
            Revision = 1,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
            UpdatedAt = clock.UtcNow,
        };
        if (await ReferenceProblemAsync(action, ct) is { } problem)
        {
            return problem;
        }

        db.CatalogActions.Add(action);
        Revision(action, [], actor);
        audit.Add("action.created", Tenant, objectType: "catalog_action", objectId: action.Id.ToString(),
            details: new { action.Name, type = SnakeEnum.ToWire(action.Type), action.ExpectedMinutes });
        outbox.Add("action.changed", Tenant, new { actionId = action.Id, revision = action.Revision });
        return await SaveAsync(action, ct);
    }

    public async Task<CatalogResult<CatalogAction>> UpdateAsync(Guid actionId, int expectedRevision, ActionInput input, Guid? actor, CancellationToken ct)
    {
        var action = await db.CatalogActions.SingleOrDefaultAsync(a => a.Id == actionId, ct);
        if (action is null)
        {
            return new(CatalogOutcome.NotFound, null);
        }

        if (action.Revision != expectedRevision)
        {
            return new(CatalogOutcome.Conflict, action, Detail: "The action changed meanwhile. Reload and try again.");
        }

        var changes = new Dictionary<string, object?[]>();
        void Set<T>(string field, T current, T next, Action<T> apply)
        {
            if (!EqualityComparer<T>.Default.Equals(current, next))
            {
                changes[field] = [Wire(current), Wire(next)];
                apply(next);
            }
        }

        Set("name", action.Name, input.Name ?? action.Name, v => action.Name = v);
        Set("type", action.Type, input.Type ?? action.Type, v => action.Type = v);
        Set("ownerRef", action.OwnerRef, input.OwnerRef ?? action.OwnerRef, v => action.OwnerRef = v);
        if (input.Resolutions is { Count: > 0 } resolutions)
        {
            var next = resolutions.Distinct().Order(StringComparer.Ordinal).ToList();
            if (!next.SequenceEqual(action.Resolutions))
            {
                changes["resolutions"] = [action.Resolutions, next];
                action.Resolutions = next;
            }
        }

        Set("costMode", action.CostMode, input.CostMode ?? action.CostMode, v => action.CostMode = v);
        Set("expectedMinutes", action.ExpectedMinutes, input.ExpectedMinutes ?? action.ExpectedMinutes, v => action.ExpectedMinutes = v);
        Set("waitHours", action.WaitHours, input.ClearWaitHours ? null : input.WaitHours ?? action.WaitHours, v => action.WaitHours = v);
        Set("requiresCustomerContact", action.RequiresCustomerContact, input.RequiresCustomerContact ?? action.RequiresCustomerContact,
            v => action.RequiresCustomerContact = v);
        Set("offlineReport", action.OfflineReport, input.OfflineReport ?? action.OfflineReport, v => action.OfflineReport = v);
        Set("sourceId", action.SourceId, input.ClearSource ? null : input.SourceId ?? action.SourceId, v => action.SourceId = v);
        Set("productId", action.ProductId, input.ClearProduct ? null : input.ProductId ?? action.ProductId, v => action.ProductId = v);
        Set("customerId", action.CustomerId, input.ClearCustomer ? null : input.CustomerId ?? action.CustomerId, v => action.CustomerId = v);
        Set("environment", action.Environment, input.ClearEnvironment ? null : input.Environment ?? action.Environment, v => action.Environment = v);
        Set("active", action.Active, input.Active ?? action.Active, v => action.Active = v);
        if (changes.Count == 0)
        {
            return new(CatalogOutcome.Unchanged, action);
        }

        if (await ReferenceProblemAsync(action, ct) is { } problem)
        {
            return problem;
        }

        action.Revision++;
        action.UpdatedAt = clock.UtcNow;
        Revision(action, changes, actor);
        audit.Add("action.updated", Tenant, objectType: "catalog_action", objectId: action.Id.ToString(),
            details: new { revision = action.Revision, changes });
        outbox.Add("action.changed", Tenant, new { actionId = action.Id, revision = action.Revision });
        return await SaveAsync(action, ct);
    }

    public Task<List<PlanningConstraint>> ConstraintsAsync(bool includeRemoved, CancellationToken ct) =>
        db.PlanningConstraints.AsNoTracking().Where(c => includeRemoved || c.RemovedAt == null)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Take(500).ToListAsync(ct);

    public async Task<CatalogResult<PlanningConstraint>> AddConstraintAsync(ConstraintInput input, Guid? actor, CancellationToken ct)
    {
        if (input.CustomerId is { } customer && !await db.Customers.AnyAsync(c => c.Id == customer, ct))
        {
            return CatalogResult.Invalid<PlanningConstraint>("customerId", "Not a customer of this organisation.");
        }

        if (input.InstallationId is { } installation && !await db.Installations.AnyAsync(i => i.Id == installation, ct))
        {
            return CatalogResult.Invalid<PlanningConstraint>("installationId", "Not an installation of this organisation.");
        }

        if (input.ActionId is { } action && !await db.CatalogActions.AnyAsync(a => a.Id == action, ct))
        {
            return CatalogResult.Invalid<PlanningConstraint>("actionId", "Not an action of this catalogue.");
        }

        var constraint = new PlanningConstraint
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Kind = input.Kind,
            CustomerId = input.CustomerId,
            InstallationId = input.InstallationId,
            ActionId = input.Kind == ConstraintKind.ActionUnavailable ? input.ActionId : null,
            Reason = input.Reason,
            ValidUntil = input.ValidUntil,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.PlanningConstraints.Add(constraint);
        audit.Add("constraint.created", Tenant, objectType: "planning_constraint", objectId: constraint.Id.ToString(),
            details: new { kind = SnakeEnum.ToWire(constraint.Kind), constraint.CustomerId, constraint.InstallationId, constraint.ActionId });
        outbox.Add("constraint.changed", Tenant, new { constraintId = constraint.Id });
        await db.SaveChangesAsync(ct);
        return new(CatalogOutcome.Ok, constraint);
    }

    public async Task<CatalogResult<PlanningConstraint>> RemoveConstraintAsync(Guid constraintId, string reason, Guid? actor, CancellationToken ct)
    {
        var constraint = await db.PlanningConstraints.SingleOrDefaultAsync(c => c.Id == constraintId, ct);
        if (constraint is null)
        {
            return new(CatalogOutcome.NotFound, null);
        }

        if (constraint.RemovedAt is not null)
        {
            return new(CatalogOutcome.Unchanged, constraint);
        }

        constraint.RemovedAt = clock.UtcNow;
        constraint.RemovedBy = actor;
        constraint.RemovalReason = reason;
        audit.Add("constraint.removed", Tenant, objectType: "planning_constraint", objectId: constraint.Id.ToString(), details: new { reason });
        outbox.Add("constraint.changed", Tenant, new { constraintId = constraint.Id });
        await db.SaveChangesAsync(ct);
        return new(CatalogOutcome.Ok, constraint);
    }

    /// <summary>Gaps of the installations in the campaign's scope matched against the catalogue (input of PSCP-032).</summary>
    public async Task<CampaignCoverage?> CoverageAsync(Guid campaignId, CancellationToken ct)
    {
        var view = await campaigns.FindAsync(campaignId, ct);
        if (view is null)
        {
            return null;
        }

        var inputs = await InputsAsync(ct);
        var result = CoverageBuilder.Build([.. Sites(view)], inputs.Actions, inputs.Constraints, inputs.ActiveSources);
        var first = view.Exposure.Count > 0 ? view.Exposure[0] : null;
        return new CampaignCoverage(campaignId, view.VulnerabilityIdentifier, result, inputs.Actions.ToDictionary(a => a.Id),
            first?.PolicyRevision ?? 0, first?.EvaluatedAt ?? clock.UtcNow);
    }

    /// <summary>Every gap in the scope of a campaign with the installation it sits in.</summary>
    internal static IEnumerable<GapSite> Sites(CampaignView view) => Sites(view.Exposure);

    internal static IEnumerable<GapSite> Sites(IEnumerable<InstallationExposure> exposure) => exposure.SelectMany(e =>
    {
        var i = e.Installation.Installation;
        var nodes = e.Nodes.ToDictionary(n => n.NodeId, n => n.ExternalId);
        return e.Result.Gaps.Select(g => new GapSite(g, i.Id, i.ExternalId, i.CustomerId, i.ProductId, i.Environment,
            g.NodeId is { } n ? nodes.GetValueOrDefault(n) : null));
    });

    /// <summary>What decides which action can cover which gap, whatever the campaign.</summary>
    internal async Task<(List<CatalogAction> Actions, List<PlanningConstraint> Constraints, HashSet<Guid> ActiveSources)> InputsAsync(CancellationToken ct)
    {
        var actions = await db.CatalogActions.AsNoTracking().ToListAsync(ct);
        var now = clock.UtcNow;
        var constraints = (await db.PlanningConstraints.AsNoTracking().Where(c => c.RemovedAt == null).ToListAsync(ct)).Where(c => c.InForceAt(now)).ToList();
        var sources = (await db.Sources.AsNoTracking().Where(s => s.Status == SourceStatus.Active).Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        return (actions, constraints, sources);
    }

    private async Task<CatalogResult<CatalogAction>?> ReferenceProblemAsync(CatalogAction action, CancellationToken ct)
    {
        if (action.Resolutions.Any(r => !CoverageBuilder.AllResolutions.Contains(r)))
        {
            return CatalogResult.Invalid<CatalogAction>("resolutions", $"Each one of {string.Join(", ", CoverageBuilder.AllResolutions)}.");
        }

        if (action.SourceId is { } source && !await db.Sources.AnyAsync(s => s.Id == source, ct))
        {
            return CatalogResult.Invalid<CatalogAction>("sourceId", "Not an evidence source of this organisation.");
        }

        if (action.ProductId is { } product && !await db.Products.AnyAsync(p => p.Id == product, ct))
        {
            return CatalogResult.Invalid<CatalogAction>("productId", "Not a product of this organisation.");
        }

        return action.CustomerId is { } customer && !await db.Customers.AnyAsync(c => c.Id == customer, ct)
            ? CatalogResult.Invalid<CatalogAction>("customerId", "Not a customer of this organisation.")
            : null;
    }

    private void Revision(CatalogAction action, Dictionary<string, object?[]> changes, Guid? actor) =>
        db.CatalogActionRevisions.Add(new CatalogActionRevision
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ActionId = action.Id,
            Revision = action.Revision,
            Changes = JsonSerializer.Serialize(changes),
            ExpectedMinutes = action.ExpectedMinutes,
            ActorId = actor,
            OccurredAt = clock.UtcNow,
        });

    private async Task<CatalogResult<CatalogAction>> SaveAsync(CatalogAction action, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return new(CatalogOutcome.Ok, action);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(CatalogOutcome.Conflict, null, Detail: "An action with this name already exists.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(CatalogOutcome.Conflict, null, Detail: "The action changed meanwhile. Reload and try again.");
        }
    }

    private static object? Wire<T>(T value) => value switch
    {
        null => null,
        ActionType t => SnakeEnum.ToWire(t),
        ActionCostMode m => SnakeEnum.ToWire(m),
        InstallationEnvironment e => SnakeEnum.ToWire(e),
        _ => value,
    };
}
