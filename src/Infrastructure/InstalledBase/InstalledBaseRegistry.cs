// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Licensing;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.InstalledBase;

public enum BaseOutcome
{
    Created,
    Updated,
    /// <summary>Nothing changed: the request matches the current state.</summary>
    Unchanged,
    NotFound,
    DuplicateExternalId,
    CustomerArchived,
    ProductArchived,
    /// <summary>A customer with installations still in scope cannot be archived.</summary>
    CustomerHasInstallations,
    /// <summary>A decommissioned installation accepts no new nodes, node changes or topology confirmations.</summary>
    InstallationDecommissioned,
    /// <summary>Over the licence limit for more than 90 days: no further production installations (docs/91 §3).</summary>
    LicenseLimit,
    /// <summary>The request names something that does not fit the current state; see the errors.</summary>
    Invalid,
}

public sealed record BaseResult<T>(BaseOutcome Outcome, T? Value, IDictionary<string, string[]>? Errors = null)
{
    public bool Ok => Outcome is BaseOutcome.Created or BaseOutcome.Updated or BaseOutcome.Unchanged;
}

public sealed record CustomerView(Customer Customer, int InstallationsInScope, int InstallationsTotal);

public sealed record InstallationView(Installation Installation, string CustomerExternalId, string CustomerName, string ProductExternalId,
    string ProductName, int NodesInScope, TopologyObservation? LatestTopology, TopologyAssessment Topology, IReadOnlyList<string> MissingNodeExternalIds);

public sealed record TopologyObservationView(TopologyObservation Observation, IReadOnlyList<string> NodeExternalIds);

public sealed record BasePage<T>(IReadOnlyList<T> Items, int Total, bool HasMore);

public sealed record InstallationFilter(Guid? CustomerId, Guid? ProductId, bool IncludeDecommissioned, UnitStatus? Status = null);

public sealed record TopologyInput(IReadOnlyList<string> NodeExternalIds, TopologySource Source, DateTimeOffset ConfirmedAt, DateTimeOffset? ValidUntil, string? Note);

/// <summary>A version a person says runs on a node: a registered release or, without one, their own words. Exactly one is set.</summary>
public sealed record VersionDeclaration(Guid? ReleaseId, string? Version, DateOnly? InstalledOn);

/// <summary>
/// Installed base: customers, installations, nodes and confirmed topology (FR-020–022/024).
/// Writes stamp the tenant of the request scope. Lifecycle changes lock the row they depend on,
/// so archiving a customer cannot race a new installation, nor decommissioning an installation a
/// new node or topology confirmation. History is append-only; nothing here deletes.
/// </summary>
public sealed class InstalledBaseRegistry(AftoryDbContext db, ITenantScope scope, AuditLog audit, Outbox outbox, IClock clock, Licenses licenses)
{
    /// <summary>A confirmation stamped further in the future than this is refused as a clock error.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    public const int MaxTopologyNodes = 5000;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Installed base used outside a tenant scope.");

    // ---------------------------------------------------------------- customers

    public async Task<BasePage<CustomerView>> ListCustomersAsync(bool includeArchived, string? search, (string Name, Guid Id)? after, int take, CancellationToken ct)
    {
        var all = db.Customers.AsNoTracking().Where(c => includeArchived || c.Status == CustomerStatus.Active);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SqlPattern.Holding(search);
            var plain = SqlPattern.Plain(pattern);
            all = all.Where(c => EF.Functions.ILike(SqlPattern.Plain(c.Name), plain, SqlPattern.Escape) || EF.Functions.ILike(c.ExternalId, pattern, SqlPattern.Escape));
        }

        var query = all;
        if (after is { } a)
        {
            query = query.Where(c => string.Compare(c.Name, a.Name) > 0 || (c.Name == a.Name && c.Id.CompareTo(a.Id) > 0));
        }

        var rows = await CustomerViews(query.OrderBy(c => c.Name).ThenBy(c => c.Id).Take(take + 1)).ToListAsync(ct);
        var total = await all.CountAsync(ct);
        return new(rows.Take(take).ToList(), total, rows.Count > take);
    }

    public Task<CustomerView?> FindCustomerAsync(Guid customerId, CancellationToken ct) =>
        CustomerViews(db.Customers.AsNoTracking().Where(c => c.Id == customerId)).SingleOrDefaultAsync(ct);

    private IQueryable<CustomerView> CustomerViews(IQueryable<Customer> customers) =>
        customers.Select(c => new CustomerView(c,
            db.Installations.Count(i => i.CustomerId == c.Id && i.Status != UnitStatus.Decommissioned),
            db.Installations.Count(i => i.CustomerId == c.Id)));

    public async Task<BaseResult<Customer>> CreateCustomerAsync(string externalId, string name, string? crmRef, Guid? actor, CancellationToken ct)
    {
        if (await db.Customers.AnyAsync(c => c.ExternalId == externalId, ct))
        {
            return new(BaseOutcome.DuplicateExternalId, null);
        }

        var now = clock.UtcNow;
        var customer = new Customer { Id = Guid.CreateVersion7(), TenantId = Tenant, ExternalId = externalId, Name = name, CrmRef = crmRef, CreatedAt = now, CreatedBy = actor };
        db.Customers.Add(customer);
        History("customer", customer.Id, null, "created", null, null, new { externalId = Change(null, externalId), name = Change(null, name) }, actor);
        audit.Add("customer.created", Tenant, objectType: "customer", objectId: customer.Id.ToString(), details: new { externalId });
        return await SaveUniqueAsync(customer, ct);
    }

    public async Task<BaseResult<Customer>> UpdateCustomerAsync(Guid customerId, string? name, string? crmRef, bool setCrmRef, Guid? actor, CancellationToken ct)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var changes = new Dictionary<string, object?>();
        if (name is not null && name != customer.Name)
        {
            changes["name"] = Change(customer.Name, name);
            customer.Name = name;
        }

        if (setCrmRef && crmRef != customer.CrmRef)
        {
            changes["crmRef"] = Change(customer.CrmRef, crmRef);
            customer.CrmRef = crmRef;
        }

        if (changes.Count == 0)
        {
            return new(BaseOutcome.Unchanged, customer);
        }

        History("customer", customer.Id, null, "updated", null, null, changes, actor);
        audit.Add("customer.updated", Tenant, objectType: "customer", objectId: customer.Id.ToString(), details: new { fields = changes.Keys });
        await db.SaveChangesAsync(ct);
        return new(BaseOutcome.Updated, customer);
    }

    /// <summary>Archiving hides the customer from new work; its installations must be decommissioned first.</summary>
    public async Task<BaseResult<Customer>> SetCustomerArchivedAsync(Guid customerId, bool archived, string reason, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockCustomerAsync(customerId, exclusive: true, ct) is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var customer = await db.Customers.SingleAsync(c => c.Id == customerId, ct);
        var target = archived ? CustomerStatus.Archived : CustomerStatus.Active;
        if (customer.Status == target)
        {
            return new(BaseOutcome.Unchanged, customer);
        }

        if (archived && await db.Installations.AnyAsync(i => i.CustomerId == customerId && i.Status != UnitStatus.Decommissioned, ct))
        {
            return new(BaseOutcome.CustomerHasInstallations, customer);
        }

        customer.Status = target;
        customer.ArchivedAt = archived ? clock.UtcNow : null;
        if (archived)
        {
            await CustomerAccess.CustomerAccessService.RevokeForArchivedAsync(db, audit, customer.Id, actor, clock.UtcNow, ct);
        }

        History("customer", customer.Id, null, archived ? "archived" : "reactivated", reason, null, null, actor);
        audit.Add(archived ? "customer.archived" : "customer.reactivated", Tenant, objectType: "customer", objectId: customer.Id.ToString(), details: new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(BaseOutcome.Updated, customer);
    }

    // ---------------------------------------------------------------- installations

    public async Task<BasePage<InstallationView>> ListInstallationsAsync(InstallationFilter filter, (string ExternalId, Guid Id)? after, int take, CancellationToken ct)
    {
        var all = db.Installations.AsNoTracking()
            .Where(i => filter.Status == null ? filter.IncludeDecommissioned || i.Status != UnitStatus.Decommissioned : i.Status == filter.Status)
            .Where(i => filter.CustomerId == null || i.CustomerId == filter.CustomerId)
            .Where(i => filter.ProductId == null || i.ProductId == filter.ProductId);
        var query = all;
        if (after is { } a)
        {
            query = query.Where(i => string.Compare(i.ExternalId, a.ExternalId) > 0 || (i.ExternalId == a.ExternalId && i.Id.CompareTo(a.Id) > 0));
        }

        var rows = await query.OrderBy(i => i.ExternalId).ThenBy(i => i.Id).Take(take + 1).ToListAsync(ct);
        var views = await ViewsAsync(rows.Take(take).ToList(), ct);
        return new(views, await all.CountAsync(ct), rows.Count > take);
    }

    public async Task<InstallationView?> FindInstallationAsync(Guid installationId, CancellationToken ct)
    {
        var installation = await db.Installations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == installationId, ct);
        return installation is null ? null : (await ViewsAsync([installation], ct))[0];
    }

    /// <summary>Views of the given installations, in no particular order; unknown ids are left out.</summary>
    public async Task<IReadOnlyList<InstallationView>> FindInstallationsAsync(IReadOnlyCollection<Guid> installationIds, CancellationToken ct)
    {
        var installations = await db.Installations.AsNoTracking().Where(i => installationIds.Contains(i.Id)).ToListAsync(ct);
        return await ViewsAsync(installations, ct);
    }

    /// <summary>Builds views for a page in a fixed number of queries: names, nodes in scope and latest confirmations.</summary>
    private async Task<IReadOnlyList<InstallationView>> ViewsAsync(List<Installation> installations, CancellationToken ct)
    {
        if (installations.Count == 0)
        {
            return [];
        }

        var ids = installations.Select(i => i.Id).ToList();
        var customerIds = installations.Select(i => i.CustomerId).Distinct().ToList();
        var productIds = installations.Select(i => i.ProductId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var nodes = (await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId))
                .Select(n => new { n.Id, n.InstallationId, n.ExternalId, n.Status }).ToListAsync(ct))
            .ToLookup(n => n.InstallationId);
        var latest = (await db.TopologyObservations.AsNoTracking().Include(o => o.Nodes)
                .Where(o => ids.Contains(o.InstallationId)
                    && o.Revision == db.TopologyObservations.Where(x => x.InstallationId == o.InstallationId).Max(x => x.Revision))
                .ToListAsync(ct))
            .ToDictionary(o => o.InstallationId);
        var now = clock.UtcNow;

        return installations.Select(i =>
        {
            var own = nodes[i.Id].ToList();
            var inScope = own.Where(n => n.Status != UnitStatus.Decommissioned).Select(n => n.Id).ToList();
            var observation = latest.GetValueOrDefault(i.Id);
            var assessment = TopologyScope.Evaluate(observation?.Nodes.Select(n => n.NodeId).ToList(), observation?.ValidUntil, inScope, now);
            var names = own.ToDictionary(n => n.Id, n => n.ExternalId);
            var missing = assessment.MissingNodeIds.Select(id => names[id]).Order(StringComparer.Ordinal).ToList();
            var customer = customers[i.CustomerId];
            var product = products[i.ProductId];
            return new InstallationView(i, customer.ExternalId, customer.Name, product.ExternalId, product.Name, inScope.Count, observation, assessment, missing);
        }).ToList();
    }

    public async Task<BaseResult<Installation>> CreateInstallationAsync(string externalId, Guid customerId, Guid productId,
        InstallationEnvironment environment, string? processOwnerRef, Guid? actor, CancellationToken ct, string? channel = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var customerStatus = await LockCustomerAsync(customerId, exclusive: false, ct);
        var productStatus = await db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM aftory.products WHERE tenant_id = {Tenant} AND id = {productId} FOR SHARE")
            .SingleOrDefaultAsync(ct);
        var errors = new Dictionary<string, string[]>();
        if (customerStatus is null)
        {
            errors["customerId"] = ["No such customer."];
        }

        if (productStatus is null)
        {
            errors["productId"] = ["No such product."];
        }

        if (errors.Count > 0)
        {
            return new(BaseOutcome.Invalid, null, errors);
        }

        if (customerStatus != "active")
        {
            return new(BaseOutcome.CustomerArchived, null);
        }

        if (productStatus != "active")
        {
            return new(BaseOutcome.ProductArchived, null);
        }

        if (await db.Installations.AnyAsync(i => i.ExternalId == externalId, ct))
        {
            return new(BaseOutcome.DuplicateExternalId, null);
        }

        // Changing, reinstating or measuring an installation never asks this: only adding one does (ADR-034).
        if (environment == InstallationEnvironment.Production && !await licenses.AllowsAddingAsync(ct))
        {
            return new(BaseOutcome.LicenseLimit, null);
        }

        var now = clock.UtcNow;
        var installation = new Installation
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ExternalId = externalId,
            CustomerId = customerId,
            ProductId = productId,
            Environment = environment,
            ProcessOwnerRef = processOwnerRef,
            Channel = channel,
            CreatedAt = now,
            CreatedBy = actor,
            StatusChangedAt = now,
        };
        db.Installations.Add(installation);
        History("installation", installation.Id, installation.Id, "created", null, null,
            new { externalId = Change(null, externalId), environment = Change(null, Wire(environment)) }, actor);
        audit.Add("installation.created", Tenant, objectType: "installation", objectId: installation.Id.ToString(), details: new { externalId, customerId, productId });
        ScopeChanged(installation.Id, "created");
        var result = await SaveUniqueAsync(installation, ct);
        if (result.Ok)
        {
            await tx.CommitAsync(ct);
        }

        return result;
    }

    public async Task<BaseResult<Installation>> UpdateInstallationAsync(Guid installationId, InstallationEnvironment? environment, string? processOwnerRef,
        bool setProcessOwnerRef, Guid? actor, CancellationToken ct, string? channel = null, bool setChannel = false)
    {
        var installation = await db.Installations.SingleOrDefaultAsync(i => i.Id == installationId, ct);
        if (installation is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var changes = new Dictionary<string, object?>();
        if (environment is { } env && env != installation.Environment)
        {
            changes["environment"] = Change(Wire(installation.Environment), Wire(env));
            installation.Environment = env;
        }

        if (setProcessOwnerRef && processOwnerRef != installation.ProcessOwnerRef)
        {
            changes["processOwnerRef"] = Change(installation.ProcessOwnerRef, processOwnerRef);
            installation.ProcessOwnerRef = processOwnerRef;
        }

        // The channel decides which lifecycle rules apply (docs/42); null follows the policy's default channel.
        if (setChannel && channel != installation.Channel)
        {
            changes["channel"] = Change(installation.Channel, channel);
            installation.Channel = channel;
        }

        if (changes.Count == 0)
        {
            return new(BaseOutcome.Unchanged, installation);
        }

        History("installation", installation.Id, installation.Id, "updated", null, null, changes, actor);
        audit.Add("installation.updated", Tenant, objectType: "installation", objectId: installation.Id.ToString(), details: new { fields = changes.Keys });
        await db.SaveChangesAsync(ct);
        return new(BaseOutcome.Updated, installation);
    }

    /// <summary>
    /// Withdraws an installation (FR-024). Without evidence it only becomes withdrawal_pending and
    /// stays in campaign scope; with evidence it is decommissioned and leaves the scope.
    /// </summary>
    public async Task<BaseResult<Installation>> DecommissionInstallationAsync(Guid installationId, string reason, string? evidence, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockInstallationAsync(installationId, exclusive: true, ct) is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var installation = await db.Installations.SingleAsync(i => i.Id == installationId, ct);
        var result = Withdraw(installation, "installation", installation.Id, reason, evidence, actor, (s, at) => { installation.Status = s; installation.StatusChangedAt = at; });
        return await FinishAsync(result, installation, tx, ct);
    }

    public async Task<BaseResult<Installation>> ReinstateInstallationAsync(Guid installationId, string reason, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockInstallationAsync(installationId, exclusive: true, ct) is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var installation = await db.Installations.SingleAsync(i => i.Id == installationId, ct);
        var result = Reinstate(installation.Status, "installation", installation.Id, installation.Id, reason, actor,
            (s, at) => { installation.Status = s; installation.StatusChangedAt = at; });
        if (result == BaseOutcome.Updated && await LockCustomerAsync(installation.CustomerId, exclusive: false, ct) != "active")
        {
            return new(BaseOutcome.CustomerArchived, installation);
        }

        return await FinishAsync(result, installation, tx, ct);
    }

    // ---------------------------------------------------------------- nodes

    public async Task<BasePage<Node>?> ListNodesAsync(Guid installationId, (string ExternalId, Guid Id)? after, int take, CancellationToken ct)
    {
        if (!await db.Installations.AnyAsync(i => i.Id == installationId, ct))
        {
            return null;
        }

        var all = db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId);
        var query = all;
        if (after is { } a)
        {
            query = query.Where(n => string.Compare(n.ExternalId, a.ExternalId) > 0 || (n.ExternalId == a.ExternalId && n.Id.CompareTo(a.Id) > 0));
        }

        var rows = await query.OrderBy(n => n.ExternalId).ThenBy(n => n.Id).Take(take + 1).ToListAsync(ct);
        return new(rows.Take(take).ToList(), await all.CountAsync(ct), rows.Count > take);
    }

    public Task<Node?> FindNodeAsync(Guid nodeId, CancellationToken ct) =>
        db.Nodes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == nodeId, ct);

    public async Task<BaseResult<Node>> CreateNodeAsync(Guid installationId, string externalId, NodeType type, string? role, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var status = await LockInstallationAsync(installationId, exclusive: false, ct);
        if (status is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        if (status == Wire(UnitStatus.Decommissioned))
        {
            return new(BaseOutcome.InstallationDecommissioned, null);
        }

        if (await db.Nodes.AnyAsync(n => n.InstallationId == installationId && n.ExternalId == externalId, ct))
        {
            return new(BaseOutcome.DuplicateExternalId, null);
        }

        var now = clock.UtcNow;
        var node = new Node
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            InstallationId = installationId,
            ExternalId = externalId,
            Type = type,
            Role = role,
            CreatedAt = now,
            CreatedBy = actor,
            StatusChangedAt = now,
        };
        db.Nodes.Add(node);
        History("node", node.Id, installationId, "created", null, null, new { externalId = Change(null, externalId), nodeType = Change(null, Wire(type)) }, actor);
        audit.Add("node.created", Tenant, objectType: "node", objectId: node.Id.ToString(), details: new { installationId, externalId });
        ScopeChanged(installationId, "node_added");
        var result = await SaveUniqueAsync(node, ct);
        if (result.Ok)
        {
            await tx.CommitAsync(ct);
        }

        return result;
    }

    public async Task<BaseResult<Node>> UpdateNodeAsync(Guid nodeId, NodeType? type, string? role, bool setRole, Guid? actor, CancellationToken ct)
    {
        var node = await db.Nodes.SingleOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var changes = new Dictionary<string, object?>();
        if (type is { } t && t != node.Type)
        {
            changes["nodeType"] = Change(Wire(node.Type), Wire(t));
            node.Type = t;
        }

        if (setRole && role != node.Role)
        {
            changes["role"] = Change(node.Role, role);
            node.Role = role;
        }

        if (changes.Count == 0)
        {
            return new(BaseOutcome.Unchanged, node);
        }

        History("node", node.Id, node.InstallationId, "updated", null, null, changes, actor);
        audit.Add("node.updated", Tenant, objectType: "node", objectId: node.Id.ToString(), details: new { fields = changes.Keys });
        await db.SaveChangesAsync(ct);
        return new(BaseOutcome.Updated, node);
    }

    /// <summary>
    /// Records which version a person says runs on the node, or clears it (PSCP-163). Only a note next to the evidence: it
    /// publishes no event and changes no evaluation, exposure, gap or campaign (FR-043).
    /// </summary>
    public async Task<BaseResult<Node>> DeclareVersionAsync(Guid nodeId, VersionDeclaration? declaration, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM aftory.nodes WHERE tenant_id = {Tenant} AND id = {nodeId} FOR UPDATE").ToListAsync(ct);
        var node = await db.Nodes.SingleOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        var releaseIds = new[] { node.DeclaredReleaseId, declaration?.ReleaseId }.OfType<Guid>().ToList();
        var releases = await (from r in db.Releases.AsNoTracking()
                              join i in db.Installations on r.ProductId equals i.ProductId
                              where i.Id == node.InstallationId && releaseIds.Contains(r.Id)
                              select new { r.Id, r.ExternalId, r.VersionLabel }).ToDictionaryAsync(r => r.Id, r => $"{r.VersionLabel} ({r.ExternalId})", ct);
        if (declaration?.ReleaseId is { } wanted && !releases.ContainsKey(wanted))
        {
            return new(BaseOutcome.Invalid, null, new Dictionary<string, string[]> { ["releaseId"] = ["No such release of this installation's product."] });
        }

        var changes = new Dictionary<string, object?>();
        if (declaration?.ReleaseId != node.DeclaredReleaseId || declaration?.Version != node.DeclaredVersion)
        {
            changes["version"] = Change(node.DeclaredReleaseId is { } was ? releases[was] : node.DeclaredVersion,
                declaration?.ReleaseId is { } now ? releases[now] : declaration?.Version);
        }

        if (declaration?.InstalledOn != node.DeclaredInstalledOn)
        {
            changes["installedOn"] = Change(node.DeclaredInstalledOn, declaration?.InstalledOn);
        }

        if (changes.Count == 0)
        {
            return new(BaseOutcome.Unchanged, node);
        }

        node.DeclaredReleaseId = declaration?.ReleaseId;
        node.DeclaredVersion = declaration?.Version;
        node.DeclaredInstalledOn = declaration?.InstalledOn;
        node.DeclaredAt = declaration is null ? null : clock.UtcNow;
        node.DeclaredBy = declaration is null ? null : actor;
        History("node", node.Id, node.InstallationId, "version_declared", null, null, changes, actor);
        audit.Add("node.version_declared", Tenant, objectType: "node", objectId: node.Id.ToString(), details: new { fields = changes.Keys });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(BaseOutcome.Updated, node);
    }

    public async Task<BaseResult<Node>> DecommissionNodeAsync(Guid nodeId, string reason, string? evidence, Guid? actor, CancellationToken ct) =>
        await NodeTransitionAsync(nodeId, node =>
            Withdraw(node, "node", node.InstallationId, reason, evidence, actor, (s, at) => { node.Status = s; node.StatusChangedAt = at; }), ct);

    public async Task<BaseResult<Node>> ReinstateNodeAsync(Guid nodeId, string reason, Guid? actor, CancellationToken ct) =>
        await NodeTransitionAsync(nodeId, node =>
            Reinstate(node.Status, "node", node.Id, node.InstallationId, reason, actor, (s, at) => { node.Status = s; node.StatusChangedAt = at; }), ct);

    private async Task<BaseResult<Node>> NodeTransitionAsync(Guid nodeId, Func<Node, BaseOutcome> transition, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var installationId = await db.Nodes.AsNoTracking().Where(n => n.Id == nodeId).Select(n => (Guid?)n.InstallationId).SingleOrDefaultAsync(ct);
        if (installationId is not { } instId)
        {
            return new(BaseOutcome.NotFound, null);
        }

        // Installation first, then the node: the same order as every other path, so no deadlock.
        var installationStatus = await LockInstallationAsync(instId, exclusive: false, ct);
        await db.Database.SqlQuery<int>($"SELECT 1 AS \"Value\" FROM aftory.nodes WHERE tenant_id = {Tenant} AND id = {nodeId} FOR UPDATE").ToListAsync(ct);
        var node = await db.Nodes.SingleAsync(n => n.Id == nodeId, ct);
        if (installationStatus == Wire(UnitStatus.Decommissioned))
        {
            return new(BaseOutcome.InstallationDecommissioned, node);
        }

        return await FinishAsync(transition(node), node, tx, ct);
    }

    // ---------------------------------------------------------------- topology

    public async Task<IReadOnlyList<TopologyObservationView>?> ListTopologyAsync(Guid installationId, CancellationToken ct)
    {
        if (!await db.Installations.AnyAsync(i => i.Id == installationId, ct))
        {
            return null;
        }

        var observations = await db.TopologyObservations.AsNoTracking().Include(o => o.Nodes)
            .Where(o => o.InstallationId == installationId).OrderByDescending(o => o.Revision).Take(100).ToListAsync(ct);
        var names = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId).ToDictionaryAsync(n => n.Id, n => n.ExternalId, ct);
        return observations.Select(o => new TopologyObservationView(o, o.Nodes.Select(n => names[n.NodeId]).Order(StringComparer.Ordinal).ToList())).ToList();
    }

    /// <summary>
    /// Records who confirmed which nodes an installation has (FR-022). The same confirmation as the
    /// latest one is idempotent. Unknown or decommissioned nodes are refused rather than ignored.
    /// </summary>
    public async Task<BaseResult<TopologyObservationView>> RecordTopologyAsync(Guid installationId, TopologyInput input, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var status = await LockInstallationAsync(installationId, exclusive: true, ct);
        if (status is null)
        {
            return new(BaseOutcome.NotFound, null);
        }

        if (status == Wire(UnitStatus.Decommissioned))
        {
            return new(BaseOutcome.InstallationDecommissioned, null);
        }

        var nodes = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId).ToDictionaryAsync(n => n.ExternalId, StringComparer.Ordinal, ct);
        var problems = new List<string>();
        foreach (var externalId in input.NodeExternalIds)
        {
            if (!nodes.TryGetValue(externalId, out var node))
            {
                problems.Add($"Unknown node '{externalId}'. Register it first.");
            }
            else if (!node.InScope)
            {
                problems.Add($"Node '{externalId}' is decommissioned.");
            }

            if (problems.Count >= 50)
            {
                break;
            }
        }

        var now = clock.UtcNow;
        var errors = new Dictionary<string, string[]>();
        if (problems.Count > 0)
        {
            errors["nodeExternalIds"] = [.. problems];
        }

        if (input.ConfirmedAt > now + ClockSkew)
        {
            errors["confirmedAt"] = ["Cannot be in the future."];
        }

        if (input.ValidUntil is { } until && until <= now)
        {
            errors["validUntil"] = ["Already passed: the confirmation would be expired on arrival."];
        }

        if (errors.Count > 0)
        {
            return new(BaseOutcome.Invalid, null, errors);
        }

        var nodeIds = input.NodeExternalIds.Select(e => nodes[e].Id).ToHashSet();
        var latest = await db.TopologyObservations.AsNoTracking().Include(o => o.Nodes)
            .Where(o => o.InstallationId == installationId).OrderByDescending(o => o.Revision).FirstOrDefaultAsync(ct);
        if (latest is not null && latest.Source == input.Source && latest.ConfirmedAt == input.ConfirmedAt && latest.ValidUntil == input.ValidUntil
            && latest.Note == input.Note && latest.Nodes.Select(n => n.NodeId).ToHashSet().SetEquals(nodeIds))
        {
            return new(BaseOutcome.Unchanged, new TopologyObservationView(latest, [.. input.NodeExternalIds.Order(StringComparer.Ordinal)]));
        }

        var observation = new TopologyObservation
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            InstallationId = installationId,
            Revision = (latest?.Revision ?? 0) + 1,
            Source = input.Source,
            ConfirmedAt = input.ConfirmedAt,
            ValidUntil = input.ValidUntil,
            Note = input.Note,
            RecordedAt = now,
            RecordedBy = actor,
        };
        observation.Nodes.AddRange(nodeIds.Select(id => new TopologyObservationNode { TenantId = Tenant, ObservationId = observation.Id, NodeId = id }));
        db.TopologyObservations.Add(observation);
        History("installation", installationId, installationId, "topology_confirmed", null, null,
            new { revision = observation.Revision, source = Wire(input.Source), nodes = nodeIds.Count, validUntil = input.ValidUntil }, actor);
        audit.Add("topology.confirmed", Tenant, objectType: "installation", objectId: installationId.ToString(),
            details: new { revision = observation.Revision, source = Wire(input.Source), nodes = nodeIds.Count });
        ScopeChanged(installationId, "topology_confirmed");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(BaseOutcome.Created, new TopologyObservationView(observation, [.. input.NodeExternalIds.Order(StringComparer.Ordinal)]));
    }

    // ---------------------------------------------------------------- history

    /// <summary>History of an installation and its nodes (installationId) or of a customer, newest first.</summary>
    public async Task<BasePage<InstalledBaseEvent>?> HistoryAsync(string subjectType, Guid id, (DateTimeOffset At, Guid Id)? before, int take, CancellationToken ct)
    {
        IQueryable<InstalledBaseEvent> all;
        if (subjectType == "customer")
        {
            if (!await db.Customers.AnyAsync(c => c.Id == id, ct))
            {
                return null;
            }

            all = db.InstalledBaseEvents.AsNoTracking().Where(e => e.SubjectId == id);
        }
        else
        {
            if (!await db.Installations.AnyAsync(i => i.Id == id, ct))
            {
                return null;
            }

            all = db.InstalledBaseEvents.AsNoTracking().Where(e => e.InstallationId == id);
        }

        var query = all;
        if (before is { } b)
        {
            query = query.Where(e => e.OccurredAt < b.At || (e.OccurredAt == b.At && e.Id.CompareTo(b.Id) < 0));
        }

        var rows = await query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(take + 1).ToListAsync(ct);
        return new(rows.Take(take).ToList(), await all.CountAsync(ct), rows.Count > take);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> SubjectNamesAsync(IEnumerable<InstalledBaseEvent> events, CancellationToken ct)
    {
        var nodeIds = events.Where(e => e.SubjectType == "node").Select(e => e.SubjectId).Distinct().ToList();
        return nodeIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Nodes.AsNoTracking().Where(n => nodeIds.Contains(n.Id)).ToDictionaryAsync(n => n.Id, n => n.ExternalId, ct);
    }

    // ---------------------------------------------------------------- helpers

    private BaseOutcome Withdraw<T>(T unit, string subjectType, Guid installationId, string reason, string? evidence, Guid? actor, Action<UnitStatus, DateTimeOffset> set)
        where T : class
    {
        var (id, status) = unit switch
        {
            Installation i => (i.Id, i.Status),
            Node n => (n.Id, n.Status),
            _ => throw new ArgumentException("Not a unit.", nameof(unit)),
        };
        if (status == UnitStatus.Decommissioned || (status == UnitStatus.WithdrawalPending && evidence is null))
        {
            return BaseOutcome.Unchanged;
        }

        var now = clock.UtcNow;
        var target = evidence is null ? UnitStatus.WithdrawalPending : UnitStatus.Decommissioned;
        set(target, now);
        var kind = target == UnitStatus.Decommissioned ? "decommissioned" : "withdrawal_requested";
        History(subjectType, id, installationId, kind, reason, evidence, new { status = Change(Wire(status), Wire(target)) }, actor);
        audit.Add($"{subjectType}.{kind}", Tenant, objectType: subjectType, objectId: id.ToString(), details: new { reason, evidence = evidence is not null });
        if (target == UnitStatus.Decommissioned)
        {
            ScopeChanged(installationId, $"{subjectType}_decommissioned");
        }

        return BaseOutcome.Updated;
    }

    private BaseOutcome Reinstate(UnitStatus status, string subjectType, Guid id, Guid installationId, string reason, Guid? actor, Action<UnitStatus, DateTimeOffset> set)
    {
        if (status == UnitStatus.Active)
        {
            return BaseOutcome.Unchanged;
        }

        set(UnitStatus.Active, clock.UtcNow);
        History(subjectType, id, installationId, "reinstated", reason, null, new { status = Change(Wire(status), Wire(UnitStatus.Active)) }, actor);
        audit.Add($"{subjectType}.reinstated", Tenant, objectType: subjectType, objectId: id.ToString(), details: new { reason });
        if (status == UnitStatus.Decommissioned)
        {
            ScopeChanged(installationId, $"{subjectType}_reinstated");
        }

        return BaseOutcome.Updated;
    }

    private async Task<BaseResult<T>> FinishAsync<T>(BaseOutcome outcome, T value, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, CancellationToken ct)
    {
        if (outcome == BaseOutcome.Updated)
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return new(outcome, value);
    }

    private async Task<BaseResult<T>> SaveUniqueAsync<T>(T value, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return new(BaseOutcome.Created, value);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return new(BaseOutcome.DuplicateExternalId, default);
        }
    }

    private Task<string?> LockCustomerAsync(Guid id, bool exclusive, CancellationToken ct) => exclusive
        ? db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM aftory.customers WHERE tenant_id = {Tenant} AND id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
        : db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM aftory.customers WHERE tenant_id = {Tenant} AND id = {id} FOR SHARE").SingleOrDefaultAsync(ct);

    private Task<string?> LockInstallationAsync(Guid id, bool exclusive, CancellationToken ct) => exclusive
        ? db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM aftory.installations WHERE tenant_id = {Tenant} AND id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
        : db.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM aftory.installations WHERE tenant_id = {Tenant} AND id = {id} FOR SHARE").SingleOrDefaultAsync(ct);

    private void History(string subjectType, Guid subjectId, Guid? installationId, string kind, string? reason, string? evidence, object? changes, Guid? actor) =>
        db.InstalledBaseEvents.Add(new InstalledBaseEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            SubjectType = subjectType,
            SubjectId = subjectId,
            InstallationId = installationId,
            Kind = kind,
            Reason = reason,
            Evidence = evidence,
            Changes = changes is null ? null : JsonSerializer.Serialize(changes, JsonSerializerOptions.Web),
            OccurredAt = clock.UtcNow,
            ActorId = actor,
        });

    /// <summary>Campaign scope and exposure (PSCP-024/030) recompute from this event.</summary>
    private void ScopeChanged(Guid installationId, string reason) =>
        outbox.Add("installation.scope_changed", Tenant, new { installationId, reason });

    private static object Change(object? from, object? to) => new { from, to };

    private static string Wire<T>(T value) where T : struct, Enum => Persistence.Configurations.SnakeEnumPublic.ToWire(value);
}
