// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

public enum SourceAuthFailure
{
    Malformed,
    Unknown,
    CredentialRevoked,
    CredentialExpired,
    SourceRevoked,
}

public sealed record SourceAuthResult(Source? Source, SourceCredential? Credential, SourceAuthFailure? Failure);

/// <summary>
/// Authenticates an integration by its bearer token (T-SEC-02). Runs before any tenant is known, so it reads across
/// tenants by the token hash only; the tenant then comes from the credential, never from the request. Every refusal
/// is audited without the token.
/// </summary>
public sealed class SourceAuthenticator(AftoryDbContext db, Identity.TenantScope scope, AuditLog audit, IClock clock)
{
    /// <summary>Last-use stamps are written at most this often, so a busy collector does not write on every call.</summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    public async Task<SourceAuthResult> AuthenticateAsync(string? token, CancellationToken ct)
    {
        if (!SourceTokens.LooksValid(token))
        {
            return await DenyAsync(null, null, SourceAuthFailure.Malformed, ct);
        }

        var hash = SourceTokens.Hash(token!);
        using var crossTenant = scope.CrossTenant();
        var credential = await db.SourceCredentials.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.TokenHash == hash, ct);
        if (credential is null)
        {
            return await DenyAsync(null, null, SourceAuthFailure.Unknown, ct);
        }

        var source = await db.Sources.IgnoreQueryFilters().SingleAsync(s => s.TenantId == credential.TenantId && s.Id == credential.SourceId, ct);
        var now = clock.UtcNow;
        SourceAuthFailure? failure = source.Status == SourceStatus.Revoked ? SourceAuthFailure.SourceRevoked
            : credential.RevokedAt is not null ? SourceAuthFailure.CredentialRevoked
            : credential.ExpiresAt is { } expires && expires <= now ? SourceAuthFailure.CredentialExpired
            : null;
        if (failure is { } f)
        {
            return await DenyAsync(source, credential, f, ct);
        }

        if (credential.LastUsedAt is null || now - credential.LastUsedAt > TouchInterval)
        {
            // Plain UPDATEs: no concurrency token in play, and a lost stamp is harmless.
            await db.SourceCredentials.IgnoreQueryFilters().Where(c => c.Id == credential.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.LastUsedAt, now), ct);
            await db.Sources.IgnoreQueryFilters().Where(s => s.TenantId == source.TenantId && s.Id == source.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastSeenAt, now), ct);
            credential.LastUsedAt = now;
            source.LastSeenAt = now;
        }

        return new SourceAuthResult(source, credential, null);
    }

    private async Task<SourceAuthResult> DenyAsync(Source? source, SourceCredential? credential, SourceAuthFailure failure, CancellationToken ct)
    {
        await audit.AppendAsync("integration.denied", source?.TenantId, AuditOutcome.Denied, objectType: source is null ? null : "source",
            objectId: source?.Id.ToString(),
            details: new { reason = Persistence.Configurations.SnakeEnumPublic.ToWire(failure), credentialPrefix = credential?.Prefix }, ct: ct);
        return new SourceAuthResult(source, credential, failure);
    }
}

public enum NodeResolutionStatus
{
    Resolved,
    /// <summary>Neither a mapping of the source nor the registry knows these identifiers.</summary>
    Unmapped,
    /// <summary>A mapping names a node of another installation than the one the event claims.</summary>
    Mismatch,
    /// <summary>The node exists but the source has no scope over it.</summary>
    OutOfScope,
}

public sealed record NodeResolution(NodeResolutionStatus Status, Guid? NodeId, Guid? InstallationId, string? Via);

/// <summary>
/// Answers, for the ingest (PSCP-021), which node an event is about and whether its source may speak about it (FR-040,
/// FR-042). An explicit mapping of the source wins over the registry's external ids. Nothing here creates a mapping:
/// unknown identifiers stay unknown and go to quarantine.
/// </summary>
public sealed class SourceDirectory(AftoryDbContext db)
{
    public async Task<NodeResolution> ResolveNodeAsync(Guid sourceId, string installationExternalId, string nodeExternalId, CancellationToken ct)
    {
        var mapped = await (from m in db.SourceNodeIdentities.AsNoTracking()
                            where m.SourceId == sourceId && m.ExternalRef == nodeExternalId && m.RemovedAt == null
                            join n in db.Nodes.AsNoTracking() on m.NodeId equals n.Id
                            join i in db.Installations.AsNoTracking() on n.InstallationId equals i.Id
                            select new { NodeId = n.Id, InstallationId = i.Id, InstallationExternalId = i.ExternalId })
            .SingleOrDefaultAsync(ct);
        (Guid NodeId, Guid InstallationId, string Via)? found = null;
        if (mapped is not null)
        {
            if (mapped.InstallationExternalId != installationExternalId)
            {
                return new(NodeResolutionStatus.Mismatch, mapped.NodeId, mapped.InstallationId, "identity");
            }

            found = (mapped.NodeId, mapped.InstallationId, "identity");
        }
        else
        {
            var registry = await (from i in db.Installations.AsNoTracking()
                                  where i.ExternalId == installationExternalId
                                  join n in db.Nodes.AsNoTracking() on i.Id equals n.InstallationId
                                  where n.ExternalId == nodeExternalId
                                  select new { NodeId = n.Id, InstallationId = i.Id })
                .SingleOrDefaultAsync(ct);
            if (registry is not null)
            {
                found = (registry.NodeId, registry.InstallationId, "registry");
            }
        }

        if (found is not { } f)
        {
            return new(NodeResolutionStatus.Unmapped, null, null, null);
        }

        var inScope = await db.SourceScope.AnyAsync(e => e.SourceId == sourceId && e.InstallationId == f.InstallationId && (e.NodeId == null || e.NodeId == f.NodeId), ct);
        return new(inScope ? NodeResolutionStatus.Resolved : NodeResolutionStatus.OutOfScope, f.NodeId, f.InstallationId, f.Via);
    }

    /// <summary>Only an active source, and only for the kinds an administrator allowed.</summary>
    public static bool Permits(Source source, string kind) =>
        source.Status == SourceStatus.Active && source.AllowedKinds.Contains(kind, StringComparer.Ordinal);
}

public sealed record EvidencePolicyInput(int RuntimeValidityHours, int FutureToleranceSeconds, int ConflictWindowMinutes, IReadOnlyList<string> RuntimeMethods,
    string? Note, bool SignedOfflineReports = false);

public sealed record PolicyResult(SourceOutcome Outcome, EvidencePolicy? Policy, int CurrentRevision, IReadOnlyDictionary<string, string>? Errors = null);

/// <summary>
/// The tenant's evidence policy as revisions (FR-040, FR-046). Until an administrator writes one, revision 0 carries the
/// documented defaults. A new revision is announced on the outbox (<c>policy.changed</c>) for re-evaluation.
/// </summary>
public sealed class EvidencePolicies(AftoryDbContext db, ITenantScope scope, AuditLog audit, Outbox outbox, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Evidence policy used outside a tenant scope.");

    public async Task<EvidencePolicy> CurrentAsync(CancellationToken ct) =>
        await db.EvidencePolicies.AsNoTracking().OrderByDescending(p => p.Revision).FirstOrDefaultAsync(ct) ?? Default(Tenant);

    public Task<List<EvidencePolicy>> HistoryAsync(CancellationToken ct) =>
        db.EvidencePolicies.AsNoTracking().OrderByDescending(p => p.Revision).Take(50).ToListAsync(ct);

    public async Task<PolicyResult> ReviseAsync(int expectedRevision, EvidencePolicyInput input, Guid? actor, CancellationToken ct)
    {
        var errors = Validate(input);
        var current = await CurrentAsync(ct);
        if (errors.Count > 0)
        {
            return new(SourceOutcome.Invalid, null, current.Revision, errors);
        }

        if (current.Revision != expectedRevision)
        {
            return new(SourceOutcome.Conflict, null, current.Revision);
        }

        var policy = new EvidencePolicy
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Revision = current.Revision + 1,
            RuntimeValidityHours = input.RuntimeValidityHours,
            FutureToleranceSeconds = input.FutureToleranceSeconds,
            ConflictWindowMinutes = input.ConflictWindowMinutes,
            RuntimeMethods = input.RuntimeMethods.Select(m => m.Trim()).Distinct().ToList(),
            SignedOfflineReports = input.SignedOfflineReports,
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.EvidencePolicies.Add(policy);
        var change = new
        {
            policy.Revision,
            runtimeValidityHours = new { from = current.RuntimeValidityHours, to = policy.RuntimeValidityHours },
            futureToleranceSeconds = new { from = current.FutureToleranceSeconds, to = policy.FutureToleranceSeconds },
            conflictWindowMinutes = new { from = current.ConflictWindowMinutes, to = policy.ConflictWindowMinutes },
            runtimeMethods = new { from = current.RuntimeMethods, to = policy.RuntimeMethods },
            signedOfflineReports = new { from = current.SignedOfflineReports, to = policy.SignedOfflineReports },
        };
        audit.Add("evidence_policy.revised", Tenant, objectType: "evidence_policy", objectId: policy.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            details: change);
        outbox.Add("policy.changed", Tenant, new { policyId = policy.Id, policy.Revision });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return new(SourceOutcome.Conflict, null, (await CurrentAsync(ct)).Revision);
        }

        return new(SourceOutcome.Created, policy, policy.Revision);
    }

    public static EvidencePolicy Default(Guid tenantId) => new()
    {
        Id = Guid.Empty,
        TenantId = tenantId,
        Revision = 0,
        RuntimeValidityHours = EvidencePolicy.Defaults.RuntimeValidityHours,
        FutureToleranceSeconds = EvidencePolicy.Defaults.FutureToleranceSeconds,
        ConflictWindowMinutes = EvidencePolicy.Defaults.ConflictWindowMinutes,
        RuntimeMethods = [.. EvidencePolicy.Defaults.RuntimeMethods],
        Note = null,
        CreatedAt = DateTimeOffset.UnixEpoch,
    };

    private static Dictionary<string, string> Validate(EvidencePolicyInput input)
    {
        var errors = new Dictionary<string, string>();
        if (input.RuntimeValidityHours is < 1 or > 720)
        {
            errors["runtimeValidityHours"] = "Between 1 and 720 hours.";
        }

        if (input.FutureToleranceSeconds is < 0 or > 3600)
        {
            errors["futureToleranceSeconds"] = "Between 0 and 3600 seconds.";
        }

        if (input.ConflictWindowMinutes is < 1 or > 1440)
        {
            errors["conflictWindowMinutes"] = "Between 1 and 1440 minutes.";
        }

        if (input.RuntimeMethods.Count is < 1 or > 20 || input.RuntimeMethods.Any(m => !IsMethod(m.Trim())))
        {
            errors["runtimeMethods"] = "1–20 method names as in the ingest contract: lower case letters, digits, . and -, at most 64 characters.";
        }

        if (input.Note is { Length: > 1000 })
        {
            errors["note"] = "At most 1000 characters.";
        }

        return errors;
    }

    private static bool IsMethod(string m) =>
        m.Length is >= 1 and <= 64 && (char.IsAsciiLetterLower(m[0]) || char.IsAsciiDigit(m[0]))
        && m.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-');
}
