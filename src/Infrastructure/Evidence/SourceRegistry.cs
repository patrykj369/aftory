// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Evidence;

public enum SourceOutcome
{
    Ok,
    Created,
    NotFound,
    Invalid,
    Conflict,
}

public sealed record SourceResult<T>(SourceOutcome Outcome, T? Value = default, IReadOnlyDictionary<string, string>? Errors = null, string? Problem = null)
{
    public bool Ok => Outcome is SourceOutcome.Ok or SourceOutcome.Created;
}

public static class SourceResults
{
    public static SourceResult<T> Invalid<T>(string field, string message) => new(SourceOutcome.Invalid, Errors: new Dictionary<string, string> { [field] = message });

    public static SourceResult<T> Conflict<T>(string problem) => new(SourceOutcome.Conflict, Problem: problem);

    public static SourceResult<T> NotFound<T>() => new(SourceOutcome.NotFound);
}

public sealed record SourceInput(string Name, SourceType Type, string? Description, IReadOnlyList<string> AllowedKinds, bool ApplyInstalledBase = false);

public sealed record SourceSummary(Source Source, int ScopeEntries, int UsableCredentials, int NodeIdentities);

public sealed record ScopeEntryView(Guid InstallationId, string InstallationExternalId, Guid? NodeId, string? NodeExternalId);

public sealed record NodeIdentityView(SourceNodeIdentity Identity, string NodeExternalId, Guid InstallationId, string InstallationExternalId);

public sealed record SourceDetail(Source Source, IReadOnlyList<ScopeEntryView> Scope, IReadOnlyList<NodeIdentityView> NodeIdentities,
    IReadOnlyList<SourceCredential> Credentials);

public sealed record IssuedCredential(SourceCredential Credential, string Token);

/// <summary>
/// Evidence sources (FR-040, PSCP-020). A new source is pending and trusted with nothing: an administrator gives it a
/// scope of installations or nodes and the observation kinds it may send, then activates it. Every change of trust is
/// audited and announced on the outbox (<c>source.trust_changed</c>) so dependent results can be re-evaluated (T-EV-09).
/// </summary>
public sealed class SourceRegistry(AftoryDbContext db, ITenantScope scope, AuditLog audit, Outbox outbox, IClock clock)
{
    public const int MaxUsableCredentials = 2;
    public const int MaxScopeEntries = 1000;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Source registry used outside a tenant scope.");

    public async Task<IReadOnlyList<SourceSummary>> ListAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return await db.Sources.AsNoTracking()
            .OrderBy(s => s.Status == SourceStatus.Revoked).ThenBy(s => s.Name).ThenBy(s => s.Id)
            .Select(s => new SourceSummary(s,
                db.SourceScope.Count(e => e.SourceId == s.Id),
                db.SourceCredentials.Count(c => c.SourceId == s.Id && c.RevokedAt == null && (c.ExpiresAt == null || c.ExpiresAt > now)),
                db.SourceNodeIdentities.Count(i => i.SourceId == s.Id && i.RemovedAt == null)))
            .ToListAsync(ct);
    }

    public async Task<SourceDetail?> FindAsync(Guid sourceId, CancellationToken ct)
    {
        var source = await db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return null;
        }

        var entries = await (from e in db.SourceScope.AsNoTracking()
                             where e.SourceId == sourceId
                             join i in db.Installations.AsNoTracking() on e.InstallationId equals i.Id
                             join n in db.Nodes.AsNoTracking() on e.NodeId equals n.Id into nodes
                             from n in nodes.DefaultIfEmpty()
                             orderby i.ExternalId, n.ExternalId
                             select new ScopeEntryView(i.Id, i.ExternalId, e.NodeId, n == null ? null : n.ExternalId))
            .ToListAsync(ct);
        var identities = await (from m in db.SourceNodeIdentities.AsNoTracking()
                                where m.SourceId == sourceId && m.RemovedAt == null
                                join n in db.Nodes.AsNoTracking() on m.NodeId equals n.Id
                                join i in db.Installations.AsNoTracking() on n.InstallationId equals i.Id
                                orderby m.ExternalRef
                                select new NodeIdentityView(m, n.ExternalId, i.Id, i.ExternalId))
            .ToListAsync(ct);
        var credentials = await db.SourceCredentials.AsNoTracking().Where(c => c.SourceId == sourceId)
            .OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        return new SourceDetail(source, entries, identities, credentials);
    }

    public async Task<SourceResult<Source>> CreateAsync(SourceInput input, Guid? actor, CancellationToken ct)
    {
        if (Validate(input) is { } invalid)
        {
            return invalid;
        }

        var now = clock.UtcNow;
        var source = new Source
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Name = input.Name.Trim(),
            Type = input.Type,
            Description = Blank(input.Description),
            AllowedKinds = Distinct(input.AllowedKinds),
            ApplyInstalledBase = input.ApplyInstalledBase,
            CreatedAt = now,
            CreatedBy = actor,
            StatusChangedAt = now,
            StatusChangedBy = actor,
        };
        db.Sources.Add(source);
        audit.Add("source.created", Tenant, objectType: "source", objectId: source.Id.ToString(),
            details: new { source.Name, type = SnakeEnumWire(source.Type), allowedKinds = source.AllowedKinds, source.ApplyInstalledBase });
        return await SaveAsync(source, ct) ?? new(SourceOutcome.Created, source);
    }

    public async Task<SourceResult<Source>> UpdateAsync(Guid sourceId, SourceInput input, Guid? actor, CancellationToken ct)
    {
        if (Validate(input) is { } invalid)
        {
            return invalid;
        }

        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<Source>();
        }

        if (source.Status == SourceStatus.Revoked)
        {
            return SourceResults.Conflict<Source>("A revoked source cannot change.");
        }

        var kinds = Distinct(input.AllowedKinds);
        var removed = source.AllowedKinds.Except(kinds).ToList();
        var added = kinds.Except(source.AllowedKinds).ToList();
        var changes = new Dictionary<string, object?>();
        if (source.Name != input.Name.Trim())
        {
            changes["name"] = new { from = source.Name, to = input.Name.Trim() };
            source.Name = input.Name.Trim();
        }

        if (source.Type != input.Type)
        {
            changes["type"] = new { from = SnakeEnumWire(source.Type), to = SnakeEnumWire(input.Type) };
            source.Type = input.Type;
        }

        if (source.Description != Blank(input.Description))
        {
            changes["description"] = true;
            source.Description = Blank(input.Description);
        }

        if (removed.Count > 0 || added.Count > 0)
        {
            changes["allowedKinds"] = new { from = source.AllowedKinds, to = kinds };
            source.AllowedKinds = kinds;
            TrustChanged(source, "kinds_changed", new { added, removed });
        }

        if (source.ApplyInstalledBase != input.ApplyInstalledBase)
        {
            changes["applyInstalledBase"] = new { from = source.ApplyInstalledBase, to = input.ApplyInstalledBase };
            source.ApplyInstalledBase = input.ApplyInstalledBase;
        }

        if (changes.Count == 0)
        {
            return new(SourceOutcome.Ok, source);
        }

        audit.Add("source.updated", Tenant, objectType: "source", objectId: source.Id.ToString(), details: changes);
        return await SaveAsync(source, ct) ?? new(SourceOutcome.Ok, source);
    }

    /// <summary>Replaces the scope. Node entries must name nodes of the registry; their installation is taken from the node.</summary>
    public async Task<SourceResult<Source>> SetScopeAsync(Guid sourceId, IReadOnlyList<Guid> installationIds, IReadOnlyList<Guid> nodeIds, Guid? actor,
        CancellationToken ct)
    {
        if (installationIds.Count + nodeIds.Count > MaxScopeEntries)
        {
            return SourceResults.Invalid<Source>("scope", $"At most {MaxScopeEntries} entries.");
        }

        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<Source>();
        }

        if (source.Status == SourceStatus.Revoked)
        {
            return SourceResults.Conflict<Source>("A revoked source cannot change.");
        }

        var installations = installationIds.Distinct().ToList();
        var nodes = nodeIds.Distinct().ToList();
        var foundInstallations = await db.Installations.Where(i => installations.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct);
        if (installations.Except(foundInstallations).FirstOrDefault() is var missingInstallation && missingInstallation != Guid.Empty)
        {
            return SourceResults.Invalid<Source>("installationIds", $"Unknown installation {missingInstallation}.");
        }

        var foundNodes = await db.Nodes.Where(n => nodes.Contains(n.Id)).Select(n => new { n.Id, n.InstallationId }).ToListAsync(ct);
        if (nodes.Except(foundNodes.Select(n => n.Id)).FirstOrDefault() is var missingNode && missingNode != Guid.Empty)
        {
            return SourceResults.Invalid<Source>("nodeIds", $"Unknown node {missingNode}.");
        }

        var wanted = installations.Select(i => (Installation: i, Node: (Guid?)null))
            .Concat(foundNodes.Where(n => !installations.Contains(n.InstallationId)).Select(n => (Installation: n.InstallationId, Node: (Guid?)n.Id)))
            .ToHashSet();
        var current = await db.SourceScope.Where(e => e.SourceId == sourceId).ToListAsync(ct);
        var drop = current.Where(e => !wanted.Contains((e.InstallationId, e.NodeId))).ToList();
        var add = wanted.Where(w => !current.Any(e => e.InstallationId == w.Installation && e.NodeId == w.Node)).ToList();
        if (drop.Count == 0 && add.Count == 0)
        {
            return new(SourceOutcome.Ok, source);
        }

        db.SourceScope.RemoveRange(drop);
        var now = clock.UtcNow;
        db.SourceScope.AddRange(add.Select(w => new SourceScopeEntry
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            SourceId = sourceId,
            InstallationId = w.Installation,
            NodeId = w.Node,
            AddedAt = now,
            AddedBy = actor,
        }));
        var details = new
        {
            added = add.Select(a => new { installationId = a.Installation, nodeId = a.Node }),
            removed = drop.Select(d => new { installationId = d.InstallationId, nodeId = d.NodeId }),
        };
        audit.Add("source.scope_changed", Tenant, objectType: "source", objectId: sourceId.ToString(), details: details);
        TrustChanged(source, "scope_changed", details);
        return await SaveAsync(source, ct) ?? new(SourceOutcome.Ok, source);
    }

    public async Task<SourceResult<Source>> ActivateAsync(Guid sourceId, Guid? actor, CancellationToken ct)
    {
        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<Source>();
        }

        if (source.Status == SourceStatus.Active)
        {
            return new(SourceOutcome.Ok, source);
        }

        if (source.Status == SourceStatus.Revoked)
        {
            return SourceResults.Conflict<Source>("A revoked source cannot be activated again. Register a new source.");
        }

        if (source.AllowedKinds.Count == 0)
        {
            return SourceResults.Conflict<Source>("Choose the observation kinds this source may send before activating it.");
        }

        // Customers and installations from a CRM describe no node, so a source that only sends them needs no scope.
        if (source.AllowedKinds.Any(EvidenceKinds.IsEvidence) && !await db.SourceScope.AnyAsync(e => e.SourceId == sourceId, ct))
        {
            return SourceResults.Conflict<Source>("Give the source a scope of installations or nodes before activating it.");
        }

        return await ChangeStatusAsync(source, SourceStatus.Active, null, actor, ct);
    }

    public async Task<SourceResult<Source>> SuspendAsync(Guid sourceId, string reason, Guid? actor, CancellationToken ct)
    {
        if (ReasonError(reason) is { } error)
        {
            return SourceResults.Invalid<Source>("reason", error);
        }

        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<Source>();
        }

        return source.Status switch
        {
            SourceStatus.Suspended => new(SourceOutcome.Ok, source),
            SourceStatus.Revoked => SourceResults.Conflict<Source>("The source is revoked."),
            _ => await ChangeStatusAsync(source, SourceStatus.Suspended, reason.Trim(), actor, ct),
        };
    }

    /// <summary>Final: every credential stops working at once.</summary>
    public async Task<SourceResult<Source>> RevokeAsync(Guid sourceId, string reason, Guid? actor, CancellationToken ct)
    {
        if (ReasonError(reason) is { } error)
        {
            return SourceResults.Invalid<Source>("reason", error);
        }

        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<Source>();
        }

        if (source.Status == SourceStatus.Revoked)
        {
            return new(SourceOutcome.Ok, source);
        }

        var now = clock.UtcNow;
        foreach (var credential in await db.SourceCredentials.Where(c => c.SourceId == sourceId && c.RevokedAt == null).ToListAsync(ct))
        {
            credential.RevokedAt = now;
            credential.RevokedBy = actor;
        }

        return await ChangeStatusAsync(source, SourceStatus.Revoked, reason.Trim(), actor, ct);
    }

    /// <summary>
    /// A new bearer secret, shown once. Rotation is issue-then-revoke: at most two usable credentials, so the old one
    /// keeps working until the integration has switched.
    /// </summary>
    public async Task<SourceResult<IssuedCredential>> IssueCredentialAsync(Guid sourceId, int? expiresInDays, Guid? actor, CancellationToken ct)
    {
        if (expiresInDays is < 1 or > 730)
        {
            return SourceResults.Invalid<IssuedCredential>("expiresInDays", "Between 1 and 730 days, or none.");
        }

        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<IssuedCredential>();
        }

        if (source.Status == SourceStatus.Revoked)
        {
            return SourceResults.Conflict<IssuedCredential>("The source is revoked.");
        }

        var now = clock.UtcNow;
        var usable = await db.SourceCredentials.CountAsync(c => c.SourceId == sourceId && c.RevokedAt == null && (c.ExpiresAt == null || c.ExpiresAt > now), ct);
        if (usable >= MaxUsableCredentials)
        {
            return SourceResults.Conflict<IssuedCredential>($"The source already has {MaxUsableCredentials} usable credentials. Revoke the old one first.");
        }

        var token = SourceTokens.Create();
        var credential = new SourceCredential
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            SourceId = sourceId,
            Prefix = SourceTokens.PrefixOf(token),
            TokenHash = SourceTokens.Hash(token),
            CreatedAt = now,
            CreatedBy = actor,
            ExpiresAt = expiresInDays is { } days ? now.AddDays(days) : null,
        };
        db.SourceCredentials.Add(credential);
        audit.Add("source.credential_issued", Tenant, objectType: "source", objectId: sourceId.ToString(),
            details: new { credentialId = credential.Id, credential.Prefix, credential.ExpiresAt });
        await db.SaveChangesAsync(ct);
        return new(SourceOutcome.Created, new IssuedCredential(credential, token));
    }

    public async Task<SourceResult<SourceCredential>> RevokeCredentialAsync(Guid sourceId, Guid credentialId, Guid? actor, CancellationToken ct)
    {
        var credential = await db.SourceCredentials.SingleOrDefaultAsync(c => c.Id == credentialId && c.SourceId == sourceId, ct);
        if (credential is null)
        {
            return SourceResults.NotFound<SourceCredential>();
        }

        if (credential.RevokedAt is not null)
        {
            return new(SourceOutcome.Ok, credential);
        }

        credential.RevokedAt = clock.UtcNow;
        credential.RevokedBy = actor;
        audit.Add("source.credential_revoked", Tenant, objectType: "source", objectId: sourceId.ToString(),
            details: new { credentialId, credential.Prefix });
        await db.SaveChangesAsync(ct);
        return new(SourceOutcome.Ok, credential);
    }

    /// <summary>Maps the source's own name for a node to a registry node. Only nodes inside the scope can be mapped.</summary>
    public async Task<SourceResult<SourceNodeIdentity>> AddNodeIdentityAsync(Guid sourceId, string externalRef, Guid nodeId, Guid? actor, CancellationToken ct)
    {
        if (!ReleaseManifest.IsExternalId(externalRef))
        {
            return SourceResults.Invalid<SourceNodeIdentity>("externalRef", "1–128 characters: letters, digits and . _ : / -, starting with a letter or digit.");
        }

        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (source is null)
        {
            return SourceResults.NotFound<SourceNodeIdentity>();
        }

        if (source.Status == SourceStatus.Revoked)
        {
            return SourceResults.Conflict<SourceNodeIdentity>("The source is revoked.");
        }

        var node = await db.Nodes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == nodeId, ct);
        if (node is null)
        {
            return SourceResults.Invalid<SourceNodeIdentity>("nodeId", "Unknown node.");
        }

        if (!await InScopeAsync(sourceId, node.InstallationId, node.Id, ct))
        {
            return SourceResults.Invalid<SourceNodeIdentity>("nodeId", "The node is outside the source's scope. Widen the scope first.");
        }

        if (await db.SourceNodeIdentities.AnyAsync(m => m.SourceId == sourceId && m.ExternalRef == externalRef && m.RemovedAt == null, ct))
        {
            return SourceResults.Conflict<SourceNodeIdentity>($"{externalRef} is already mapped for this source. Remove that mapping first.");
        }

        var mapping = new SourceNodeIdentity
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            SourceId = sourceId,
            ExternalRef = externalRef,
            NodeId = nodeId,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.SourceNodeIdentities.Add(mapping);
        audit.Add("source.node_identity_added", Tenant, objectType: "source", objectId: sourceId.ToString(),
            details: new { mappingId = mapping.Id, externalRef, nodeId });
        TrustChanged(source, "node_identity_added", new { externalRef, nodeId });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return SourceResults.Conflict<SourceNodeIdentity>($"{externalRef} is already mapped for this source. Remove that mapping first.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return SourceResults.Conflict<SourceNodeIdentity>("The source changed meanwhile. Reload and try again.");
        }

        return new(SourceOutcome.Created, mapping);
    }

    public async Task<SourceResult<SourceNodeIdentity>> RemoveNodeIdentityAsync(Guid sourceId, Guid mappingId, Guid? actor, CancellationToken ct)
    {
        var mapping = await db.SourceNodeIdentities.SingleOrDefaultAsync(m => m.Id == mappingId && m.SourceId == sourceId && m.RemovedAt == null, ct);
        var source = await db.Sources.SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        if (mapping is null || source is null)
        {
            return SourceResults.NotFound<SourceNodeIdentity>();
        }

        mapping.RemovedAt = clock.UtcNow;
        mapping.RemovedBy = actor;
        audit.Add("source.node_identity_removed", Tenant, objectType: "source", objectId: sourceId.ToString(),
            details: new { mappingId, mapping.ExternalRef, mapping.NodeId });
        TrustChanged(source, "node_identity_removed", new { mapping.ExternalRef, mapping.NodeId });
        return await SaveAsync(source, ct) is { } failed ? new(failed.Outcome, Problem: failed.Problem) : new(SourceOutcome.Ok, mapping);
    }

    internal Task<bool> InScopeAsync(Guid sourceId, Guid installationId, Guid nodeId, CancellationToken ct) =>
        db.SourceScope.AnyAsync(e => e.SourceId == sourceId && e.InstallationId == installationId && (e.NodeId == null || e.NodeId == nodeId), ct);

    private async Task<SourceResult<Source>> ChangeStatusAsync(Source source, SourceStatus status, string? reason, Guid? actor, CancellationToken ct)
    {
        var from = source.Status;
        source.Status = status;
        source.StatusChangedAt = clock.UtcNow;
        source.StatusChangedBy = actor;
        source.StatusReason = reason;
        var action = status switch
        {
            SourceStatus.Active => "source.activated",
            SourceStatus.Suspended => "source.suspended",
            _ => "source.revoked",
        };
        audit.Add(action, Tenant, objectType: "source", objectId: source.Id.ToString(),
            details: new { from = SnakeEnumWire(from), to = SnakeEnumWire(status), reason });
        TrustChanged(source, "status_changed", new { from = SnakeEnumWire(from), to = SnakeEnumWire(status) });
        return await SaveAsync(source, ct) ?? new(SourceOutcome.Ok, source);
    }

    /// <summary>Raises the trust revision and tells the evaluation (PSCP-023+) to look again at what this source said.</summary>
    private void TrustChanged(Source source, string reason, object details)
    {
        source.TrustRevision++;
        outbox.Add("source.trust_changed", Tenant, new { sourceId = source.Id, source.TrustRevision, status = SnakeEnumWire(source.Status), reason, details });
    }

    private async Task<SourceResult<Source>?> SaveAsync(Source source, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return SourceResults.Conflict<Source>($"Another source is already called {source.Name}.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return SourceResults.Conflict<Source>("The source changed meanwhile. Reload and try again.");
        }
    }

    private static SourceResult<Source>? Validate(SourceInput input)
    {
        var name = input.Name.Trim();
        if (name.Length is < 1 or > 200)
        {
            return SourceResults.Invalid<Source>("name", "1–200 characters.");
        }

        if (input.Description is { Length: > 2000 })
        {
            return SourceResults.Invalid<Source>("description", "At most 2000 characters.");
        }

        if (input.AllowedKinds.FirstOrDefault(k => !EvidenceKinds.IsKnown(k)) is { } unknown)
        {
            return SourceResults.Invalid<Source>("allowedKinds", $"Unknown kind {unknown}. One of {string.Join(", ", EvidenceKinds.All)}.");
        }

        if (input.ApplyInstalledBase && !input.AllowedKinds.Contains(EvidenceKinds.InstalledBase))
        {
            return SourceResults.Invalid<Source>("applyInstalledBase", "Only a source allowed to send installed-base can have its imports applied.");
        }

        return null;
    }

    private static string? ReasonError(string reason) => reason.Trim().Length is < 3 or > 1000 ? "3–1000 characters." : null;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string> Distinct(IReadOnlyList<string> kinds) => EvidenceKinds.All.Where(kinds.Contains).ToList();

    private static string SnakeEnumWire<T>(T value) where T : struct, Enum => Persistence.Configurations.SnakeEnumPublic.ToWire(value);
}

/// <summary>Source tokens: <c>aft_src_</c> plus 256 random bits in base64url. Only the SHA-256 is stored.</summary>
public static class SourceTokens
{
    public const string Marker = "aft_src_";

    public static string Create() =>
        Marker + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string PrefixOf(string token) => token[..(Marker.Length + 4)];

    public static bool LooksValid(string? token) =>
        token is { Length: 51 } && token.StartsWith(Marker, StringComparison.Ordinal)
        && token[Marker.Length..].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
