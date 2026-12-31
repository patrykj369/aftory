// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text.Json;
using Aftory.Domain.Environments;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Licensing;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.InstalledBase;

public enum CommitOutcome
{
    Accepted,
    NotFound,
    HasErrors,
    Expired,
    /// <summary>Already committed or failed; nothing more to do.</summary>
    Finished,
}

public sealed record CommitResult(CommitOutcome Outcome, InstallationImport? Import = null, Job? Job = null);

/// <summary>A planned change as shown in the preview and the report.</summary>
public sealed record PlannedChange(string File, int Row, string ExternalId, string Kind, IReadOnlyDictionary<string, FieldChange>? Fields, string? Note);

/// <summary>
/// CSV or Excel import of customers, installations and nodes (FR-023, T-REG-03). Preview validates every
/// row against the template and the current installed base and writes nothing but the import
/// record and the original files. Commit is allowed only for a preview without errors; a job then
/// re-plans against the data as it is at that moment and applies everything in one transaction.
/// </summary>
public sealed class InstallationImports(AftoryDbContext db, ITenantScope scope, RawDocumentStore store, JobScheduler jobs, AuditLog audit, IClock clock,
    Licenses licenses)
{
    public const string JobType = "installation_import.commit";
    public static readonly TimeSpan PreviewLifetime = TimeSpan.FromHours(24);
    internal const int MaxStoredErrors = 1000;
    internal const int MaxStoredChanges = 500;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Installation import used outside a tenant scope.");

    public async Task<InstallationImport> PreviewAsync(IReadOnlyDictionary<string, byte[]> files, Guid? actor, CancellationToken ct, Guid? sourceId = null)
    {
        var spec = CsvSpec.V1;
        var parsed = files.ToDictionary(f => f.Key, f => CsvTemplates.Validate(spec, f.Key, f.Value));
        var plan = ImportPlanner.Plan(parsed, await SnapshotAsync(db, parsed, ct), clock.UtcNow, await licenses.AllowsAddingAsync(ct));

        var hashes = new Dictionary<string, string>();
        var stored = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, content) in files)
        {
            var sha = Convert.ToHexStringLower(SHA256.HashData(content));
            if (stored.Add(sha))
            {
                using var stream = new MemoryStream(content, writable: false);
                await store.PutAsync(Tenant, stream, Workbooks.IsWorkbook(content) ? Workbooks.ContentType : "text/csv", ct);
            }

            hashes[name] = sha;
        }

        var now = clock.UtcNow;
        var import = new InstallationImport
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Status = InstallationImportStatus.Previewed,
            CustomersSha256 = hashes.GetValueOrDefault("customers"),
            InstallationsSha256 = hashes.GetValueOrDefault("installations"),
            NodesSha256 = hashes.GetValueOrDefault("nodes"),
            EnvironmentSha256 = hashes.GetValueOrDefault("environment"),
            Counts = Json(plan.Counts),
            ErrorCount = plan.Errors.Count,
            Errors = Json(plan.Errors.Take(MaxStoredErrors)),
            Changes = Json(Changes(plan).Take(MaxStoredChanges)),
            CreatedAt = now,
            CreatedBy = actor,
            SourceId = sourceId,
            ExpiresAt = now + PreviewLifetime,
        };
        db.InstallationImports.Add(import);
        audit.Add("installation_import.previewed", Tenant, objectType: "installation_import", objectId: import.Id.ToString(),
            details: new { files = hashes.Keys, plan.Counts, errors = plan.Errors.Count, sourceId });
        await db.SaveChangesAsync(ct);
        return import;
    }

    /// <summary>
    /// The source's newest import when it holds the same files and still means something: a preview not yet expired, a
    /// commit under way or done. A CRM that sends an unchanged export every night gets that import back instead of a new one.
    /// </summary>
    public async Task<InstallationImport?> SameFromSourceAsync(Guid sourceId, IReadOnlyDictionary<string, byte[]> files, CancellationToken ct)
    {
        string? Sha(string name) => files.TryGetValue(name, out var content) ? Convert.ToHexStringLower(SHA256.HashData(content)) : null;
        var newest = await db.InstallationImports.AsNoTracking().Where(i => i.SourceId == sourceId)
            .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).FirstOrDefaultAsync(ct);
        var same = newest is not null && newest.CustomersSha256 == Sha("customers") && newest.InstallationsSha256 == Sha("installations")
            && newest.NodesSha256 == Sha("nodes") && newest.EnvironmentSha256 == Sha("environment");
        return same && newest!.Status is not InstallationImportStatus.Failed && !IsExpired(newest) ? newest : null;
    }

    public Task<InstallationImport?> FindAsync(Guid importId, CancellationToken ct) =>
        db.InstallationImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == importId, ct);

    public async Task<IReadOnlyList<InstallationImport>> RecentAsync(CancellationToken ct) =>
        await db.InstallationImports.AsNoTracking().OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(20).ToListAsync(ct);

    public bool IsExpired(InstallationImport import) => import.Status == InstallationImportStatus.Previewed && import.ExpiresAt <= clock.UtcNow;

    /// <summary>Queues the commit once; asking again returns the same job.</summary>
    public async Task<CommitResult> CommitAsync(Guid importId, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.installation_imports WHERE tenant_id = {Tenant} AND id = {importId} FOR UPDATE", ct);
        var import = await db.InstallationImports.SingleOrDefaultAsync(i => i.Id == importId, ct);
        if (import is null)
        {
            return new(CommitOutcome.NotFound);
        }

        if (import.Status == InstallationImportStatus.Committing)
        {
            return new(CommitOutcome.Accepted, import, await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == import.JobId, ct));
        }

        if (import.Status != InstallationImportStatus.Previewed)
        {
            return new(CommitOutcome.Finished, import);
        }

        if (import.ErrorCount > 0)
        {
            return new(CommitOutcome.HasErrors, import);
        }

        if (IsExpired(import))
        {
            return new(CommitOutcome.Expired, import);
        }

        var job = await jobs.EnqueueAsync(Tenant, JobType, new { importId }, idempotencyKey: importId.ToString("N"), maxAttempts: 3, ct: ct);
        import.Status = InstallationImportStatus.Committing;
        import.JobId = job.Id;
        import.CommittedBy = actor;
        audit.Add("installation_import.commit_requested", Tenant, objectType: "installation_import", objectId: import.Id.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(CommitOutcome.Accepted, import, job);
    }

    internal static async Task<ImportSnapshot> SnapshotAsync(AftoryDbContext db, IReadOnlyDictionary<string, CsvFileResult> files, CancellationToken ct)
    {
        IEnumerable<CsvRecord> Rows(string file) => files.GetValueOrDefault(file)?.Records ?? [];
        var customerIds = Rows("customers").Select(r => r["customer_external_id"]).Concat(Rows("installations").Select(r => r["customer_external_id"])).Distinct().ToList();
        var productIds = Rows("installations").Select(r => r["product_external_id"]).Distinct().ToList();
        var installationIds = Rows("installations").Select(r => r["installation_external_id"]).Concat(Rows("nodes").Select(r => r["installation_external_id"]))
            .Concat(Rows("environment").Select(r => r["installation_external_id"])).Distinct().ToList();

        var customers = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.ExternalId))
            .ToDictionaryAsync(c => c.ExternalId, c => new SnapCustomer(c.Id, c.ExternalId, c.Name, c.CrmRef, c.Status == CustomerStatus.Archived), StringComparer.Ordinal, ct);
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.ExternalId))
            .ToDictionaryAsync(p => p.ExternalId, p => new SnapProduct(p.Id, p.ExternalId, p.Status == Domain.Products.ProductStatus.Archived), StringComparer.Ordinal, ct);
        var installations = await (from i in db.Installations.AsNoTracking()
                                   join c in db.Customers on i.CustomerId equals c.Id
                                   join p in db.Products on i.ProductId equals p.Id
                                   where installationIds.Contains(i.ExternalId)
                                   select new { i, Customer = c.ExternalId, Product = p.ExternalId }).ToListAsync(ct);
        var ids = installations.Select(x => x.i.Id).ToList();
        var nodes = await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId)).ToListAsync(ct);
        var nodeNames = nodes.ToDictionary(n => n.Id, n => n.ExternalId);
        var latest = (await db.TopologyObservations.AsNoTracking().Include(o => o.Nodes)
                .Where(o => ids.Contains(o.InstallationId)
                    && o.Revision == db.TopologyObservations.Where(x => x.InstallationId == o.InstallationId).Max(x => x.Revision))
                .ToListAsync(ct))
            .ToDictionary(o => o.InstallationId);
        var byId = installations.ToDictionary(x => x.i.Id, x => x.i.ExternalId);
        var components = new Dictionary<Guid, string>();
        var facts = new Dictionary<(string, string, string), SnapFact>();
        if (files.ContainsKey("environment"))
        {
            components = await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null).ToDictionaryAsync(c => c.Id, c => c.Key, ct);
            foreach (var f in (await db.EnvironmentFacts.AsNoTracking().Where(f => ids.Contains(f.InstallationId) && f.SourceId == null).ToListAsync(ct))
                .Where(f => components.ContainsKey(f.ComponentId)).OrderBy(f => f.RecordedAt).ThenBy(f => f.Id))
            {
                facts[(byId[f.InstallationId], f.NodeId is { } n ? nodeNames[n] : "", components[f.ComponentId])] = new(f.Value, f.ObservedAt);
            }
        }

        return new ImportSnapshot(
            customers,
            products,
            installations.ToDictionary(x => x.i.ExternalId, x =>
            {
                var o = latest.GetValueOrDefault(x.i.Id);
                var topology = o is null ? null : new SnapTopology(o.Source, o.ConfirmedAt, o.ValidUntil, o.Note,
                    o.Nodes.Select(n => nodeNames[n.NodeId]).ToHashSet(StringComparer.Ordinal));
                return new SnapInstallation(x.i.Id, x.i.ExternalId, x.Customer, x.Product, x.i.Environment, x.i.ProcessOwnerRef, x.i.Status, topology);
            }, StringComparer.Ordinal),
            nodes.ToDictionary(n => (byId[n.InstallationId], n.ExternalId), n => new SnapNode(n.Id, byId[n.InstallationId], n.ExternalId, n.Type, n.Role, n.Status)))
        {
            Components = components.Values.ToHashSet(StringComparer.Ordinal),
            Facts = facts,
        };
    }

    internal static IEnumerable<PlannedChange> Changes(ImportPlan plan) =>
        plan.Customers.Where(c => c.Kind != RowKind.Unchanged).Select(c => new PlannedChange("customers", c.Row, c.ExternalId, Kind(c.Kind), c.Changes, null))
            .Concat(plan.Installations.Where(i => i.Kind != RowKind.Unchanged).Select(i => new PlannedChange("installations", i.Row, i.ExternalId, Kind(i.Kind), i.Changes,
                i.Topology is null ? null : $"topology confirmed: {i.Topology.NodeExternalIds.Count} nodes")))
            .Concat(plan.Nodes.Where(n => n.Kind != RowKind.Unchanged).Select(n => new PlannedChange("nodes", n.Row, $"{n.InstallationExternalId}/{n.ExternalId}", Kind(n.Kind), n.Changes,
                n.Transition == NodeTransition.RequestWithdrawal ? "withdrawal requested; stays in scope until decommissioned with evidence" : null)))
            .Concat(plan.Environment.Where(e => e.Kind != RowKind.Unchanged).Select(e => new PlannedChange("environment", e.Row,
                $"{e.InstallationExternalId}{(e.NodeExternalId is null ? "" : "/" + e.NodeExternalId)}: {e.ComponentKey}", Kind(e.Kind), e.Changes, null)));

    private static string Kind(RowKind kind) => kind == RowKind.New ? "new" : "changed";

    internal static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
}

/// <summary>Applies a committed import: re-plans against current data, then writes everything or nothing.</summary>
public sealed class InstallationImportHandler(AftoryDbContext db, RawDocumentStore store, AuditLog audit, Outbox outbox, IClock clock, Licenses licenses)
    : IJobHandler
{
    public string Type => InstallationImports.JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var importId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("importId").GetGuid();
        var import = await db.InstallationImports.SingleAsync(i => i.Id == importId, ct);
        if (import.Status != InstallationImportStatus.Committing)
        {
            return; // Decided by an earlier attempt whose completion was not recorded.
        }

        var files = new Dictionary<string, CsvFileResult>();
        foreach (var (name, sha) in new[] { ("customers", import.CustomersSha256), ("installations", import.InstallationsSha256), ("nodes", import.NodesSha256),
            ("environment", import.EnvironmentSha256) })
        {
            if (sha is null)
            {
                continue;
            }

            await using var stream = await store.OpenAsync(sha, ct) ?? throw new InvalidOperationException($"Raw document {sha} is missing.");
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            files[name] = CsvTemplates.Validate(CsvSpec.V1, name, buffer.ToArray());
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One import at a time per tenant: two imports naming the same ids would otherwise race on the unique keys.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"installation_import:" + import.TenantId}, 0))", ct);
        var now = clock.UtcNow;
        var plan = ImportPlanner.Plan(files, await InstallationImports.SnapshotAsync(db, files, ct), now, await licenses.AllowsAddingAsync(ct));
        if (plan.Errors.Count > 0)
        {
            import.Status = InstallationImportStatus.Failed;
            import.ErrorCount = plan.Errors.Count;
            import.Errors = InstallationImports.Json(plan.Errors.Take(InstallationImports.MaxStoredErrors));
            import.Counts = InstallationImports.Json(plan.Counts);
            import.CompletedAt = now;
            audit.Add("installation_import.failed", import.TenantId, AuditOutcome.Denied, "installation_import", import.Id.ToString(), new { errors = plan.Errors.Count });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return;
        }

        var writer = new Writer(db, import.TenantId, import.CommittedBy, now, $"CSV import {import.Id}");
        await writer.ApplyAsync(plan, ct);
        foreach (var installationId in writer.Touched)
        {
            outbox.Add("installation.scope_changed", import.TenantId, new { installationId, reason = "csv_import" });
        }

        if (writer.Environments.Count > 0)
        {
            outbox.Add(Aftory.Infrastructure.Environments.InstallationEnvironments.Changed, import.TenantId, new { installationIds = writer.Environments });
        }

        import.Status = InstallationImportStatus.Committed;
        import.Counts = InstallationImports.Json(plan.Counts);
        import.Changes = InstallationImports.Json(InstallationImports.Changes(plan).Take(InstallationImports.MaxStoredChanges));
        import.CompletedAt = now;
        audit.Add("installation_import.committed", import.TenantId, objectType: "installation_import", objectId: import.Id.ToString(), details: plan.Counts);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private sealed class Writer(AftoryDbContext db, Guid tenant, Guid? actor, DateTimeOffset now, string reason)
    {
        public HashSet<Guid> Touched { get; } = [];

        public HashSet<Guid> Environments { get; } = [];

        public async Task ApplyAsync(ImportPlan plan, CancellationToken ct)
        {
            var customerIds = plan.Customers.Select(c => c.ExternalId).Concat(plan.Installations.Select(i => i.CustomerExternalId)).Distinct().ToList();
            var customers = await db.Customers.Where(c => customerIds.Contains(c.ExternalId)).ToDictionaryAsync(c => c.ExternalId, StringComparer.Ordinal, ct);
            foreach (var a in plan.Customers.Where(c => c.Kind != RowKind.Unchanged))
            {
                if (a.Kind == RowKind.New)
                {
                    var c = new Customer { Id = Guid.CreateVersion7(), TenantId = tenant, ExternalId = a.ExternalId, Name = a.Name, CrmRef = a.CrmRef, CreatedAt = now, CreatedBy = actor };
                    db.Customers.Add(c);
                    customers[a.ExternalId] = c;
                    Event("customer", c.Id, null, "created", new { externalId = new FieldChange(null, a.ExternalId), name = new FieldChange(null, a.Name) });
                }
                else
                {
                    var c = customers[a.ExternalId];
                    c.Name = a.Name;
                    c.CrmRef = a.CrmRef;
                    Event("customer", c.Id, null, "updated", a.Changes);
                }
            }

            var productIds = plan.Installations.Select(i => i.ProductExternalId).Distinct().ToList();
            var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.ExternalId)).ToDictionaryAsync(p => p.ExternalId, p => p.Id, StringComparer.Ordinal, ct);
            var installationIds = plan.Installations.Select(i => i.ExternalId).Concat(plan.Nodes.Select(n => n.InstallationExternalId))
                .Concat(plan.Environment.Select(e => e.InstallationExternalId)).Distinct().ToList();
            var installations = await db.Installations.Where(i => installationIds.Contains(i.ExternalId)).ToDictionaryAsync(i => i.ExternalId, StringComparer.Ordinal, ct);
            foreach (var a in plan.Installations.Where(i => i.Kind != RowKind.Unchanged))
            {
                if (a.Kind == RowKind.New)
                {
                    var i = new Installation
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = tenant,
                        ExternalId = a.ExternalId,
                        CustomerId = customers[a.CustomerExternalId].Id,
                        ProductId = products[a.ProductExternalId],
                        Environment = a.Environment,
                        ProcessOwnerRef = a.ProcessOwnerRef,
                        CreatedAt = now,
                        CreatedBy = actor,
                        StatusChangedAt = now,
                    };
                    db.Installations.Add(i);
                    installations[a.ExternalId] = i;
                    Event("installation", i.Id, i.Id, "created", new { externalId = new FieldChange(null, a.ExternalId), environment = new FieldChange(null, ImportPlanner.Wire(a.Environment)) });
                    Touched.Add(i.Id);
                }
                else
                {
                    var i = installations[a.ExternalId];
                    var fields = a.Changes.Where(c => c.Key != "topology").ToDictionary();
                    if (fields.Count > 0)
                    {
                        i.Environment = a.Environment;
                        i.ProcessOwnerRef = a.ProcessOwnerRef;
                        Event("installation", i.Id, i.Id, "updated", fields);
                    }
                }
            }

            var touchedInstallations = installations.Values.Select(i => i.Id).ToList();
            var nodes = await db.Nodes.Where(n => touchedInstallations.Contains(n.InstallationId)).ToListAsync(ct);
            var nodeIndex = nodes.ToDictionary(n => (n.InstallationId, n.ExternalId));
            foreach (var a in plan.Nodes.Where(n => n.Kind != RowKind.Unchanged))
            {
                var installation = installations[a.InstallationExternalId];
                if (a.Kind == RowKind.New)
                {
                    var n = new Node
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = tenant,
                        InstallationId = installation.Id,
                        ExternalId = a.ExternalId,
                        Type = a.Type,
                        Role = a.Role,
                        CreatedAt = now,
                        CreatedBy = actor,
                        StatusChangedAt = now,
                    };
                    db.Nodes.Add(n);
                    nodeIndex[(installation.Id, a.ExternalId)] = n;
                    Event("node", n.Id, installation.Id, "created", new { externalId = new FieldChange(null, a.ExternalId), nodeType = new FieldChange(null, ImportPlanner.Wire(a.Type)) });
                    if (a.Transition == NodeTransition.RequestWithdrawal)
                    {
                        n.Status = UnitStatus.WithdrawalPending;
                        Event("node", n.Id, installation.Id, "withdrawal_requested", new { status = new FieldChange("active", "withdrawal_pending") }, reason);
                    }
                }
                else
                {
                    var n = nodeIndex[(installation.Id, a.ExternalId)];
                    var fields = a.Changes.Where(c => c.Key != "status").ToDictionary();
                    if (fields.Count > 0)
                    {
                        n.Type = a.Type;
                        n.Role = a.Role;
                        Event("node", n.Id, installation.Id, "updated", fields);
                    }

                    if (a.Transition != NodeTransition.None)
                    {
                        var target = a.Transition == NodeTransition.Reinstate ? UnitStatus.Active : UnitStatus.WithdrawalPending;
                        Event("node", n.Id, installation.Id, a.Transition == NodeTransition.Reinstate ? "reinstated" : "withdrawal_requested",
                            new { status = new FieldChange(ImportPlanner.Wire(n.Status), ImportPlanner.Wire(target)) }, reason);
                        n.Status = target;
                        n.StatusChangedAt = now;
                    }
                }

                Touched.Add(installation.Id);
            }

            foreach (var a in plan.Installations.Where(i => i.Topology is not null))
            {
                var installation = installations[a.ExternalId];
                var revision = (await db.TopologyObservations.Where(o => o.InstallationId == installation.Id).MaxAsync(o => (int?)o.Revision, ct) ?? 0) + 1;
                var observation = new TopologyObservation
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenant,
                    InstallationId = installation.Id,
                    Revision = revision,
                    Source = a.Topology!.Source,
                    ConfirmedAt = a.Topology.ConfirmedAt,
                    RecordedAt = now,
                    RecordedBy = actor,
                };
                observation.Nodes.AddRange(a.Topology.NodeExternalIds.Select(id => new TopologyObservationNode
                {
                    TenantId = tenant,
                    ObservationId = observation.Id,
                    NodeId = nodeIndex[(installation.Id, id)].Id,
                }));
                db.TopologyObservations.Add(observation);
                Event("installation", installation.Id, installation.Id, "topology_confirmed",
                    new { revision, source = ImportPlanner.Wire(a.Topology.Source), nodes = observation.Nodes.Count });
                Touched.Add(installation.Id);
            }

            var facts = plan.Environment.Where(e => e.Kind != RowKind.Unchanged).ToList();
            var components = facts.Count == 0 ? [] : await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null).ToDictionaryAsync(c => c.Key, c => c.Id, StringComparer.Ordinal, ct);
            foreach (var a in facts)
            {
                var installation = installations[a.InstallationExternalId];
                db.EnvironmentFacts.Add(new EnvironmentFact
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenant,
                    InstallationId = installation.Id,
                    NodeId = a.NodeExternalId is { } node ? nodeIndex[(installation.Id, node)].Id : null,
                    ComponentId = components[a.ComponentKey],
                    Value = a.Value,
                    Origin = FactOrigin.Import,
                    ObservedAt = a.ObservedAt,
                    RecordedAt = now,
                    RecordedBy = actor,
                });
                Environments.Add(installation.Id);
            }
        }

        private void Event(string subjectType, Guid subjectId, Guid? installationId, string kind, object changes, string? why = null) =>
            db.InstalledBaseEvents.Add(new InstalledBaseEvent
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                SubjectType = subjectType,
                SubjectId = subjectId,
                InstallationId = installationId,
                Kind = kind,
                Reason = why,
                Changes = InstallationImports.Json(changes),
                OccurredAt = now,
                ActorId = actor,
            });
    }
}
