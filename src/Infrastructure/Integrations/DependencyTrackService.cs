// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Integrations;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.Infrastructure.Integrations;

public enum IntegrationOutcome
{
    Ok = 1,
    NotFound,
    Invalid,
    Conflict,
    /// <summary>Dependency-Track could not be asked or refused; the code says why.</summary>
    Unavailable,
}

public sealed record IntegrationResult<T>(IntegrationOutcome Outcome, T? Value, string? Field = null, string? Detail = null, string? Code = null);

public sealed record ProjectView(DtProject Project, DependencyTrackMapping? Mapping);

public sealed record MappingView(DependencyTrackMapping Mapping, string ReleaseExternalId, string ReleaseVersionLabel, Guid ProductId, string ProductName,
    DependencyTrackSync? LastSync);

/// <summary>
/// The Dependency-Track adapter (FR-071, docs/37): the connection, project-to-release mappings that a Security Manager
/// or administrator approves, and synchronisation through the findings import (PSCP-014). A failed synchronisation
/// is recorded and shown; it never removes or changes what an earlier one imported.
/// </summary>
public sealed class DependencyTrackService(AftoryDbContext db, DependencyTrackClient client, DependencyTrackOptions options, IDataProtectionProvider protection,
    FindingImports findings, JobScheduler jobs, AuditLog audit, IClock clock)
{
    public const string JobType = "dependency_track.sync";

    private const string Purpose = "Aftory.DependencyTrack.ApiKey.v1";

    private Guid Tenant => db.CurrentTenantId;

    private IDataProtector Protector => protection.CreateProtector(Purpose);

    public Task<DependencyTrackConnection?> ConnectionAsync(CancellationToken ct) =>
        db.DependencyTrackConnections.AsNoTracking().SingleOrDefaultAsync(ct);

    /// <summary>Sets or replaces the server and key. The server must answer with the key before anything is stored.</summary>
    public async Task<IntegrationResult<DependencyTrackConnection>> ConnectAsync(string? baseUrl, string? apiKey, int? intervalMinutes, Guid? actor,
        CancellationToken ct)
    {
        var url = DependencyTrackOptions.Normalise(baseUrl);
        if (url is null)
        {
            return new(IntegrationOutcome.Invalid, null, "baseUrl", "An absolute http(s) URL without credentials, query or fragment.");
        }

        if (!options.IsAllowed(url))
        {
            return new(IntegrationOutcome.Invalid, null, "baseUrl",
                "This server is not on the list this Aftory installation may connect to (DependencyTrack:AllowedBaseUrls).");
        }

        var key = apiKey?.Trim() ?? "";
        if (key.Length is < 8 or > 500)
        {
            return new(IntegrationOutcome.Invalid, null, "apiKey", "The API key of a Dependency-Track team, 8–500 characters.");
        }

        if (intervalMinutes is < 15 or > 10080)
        {
            return new(IntegrationOutcome.Invalid, null, "syncIntervalMinutes", "Between 15 minutes and 7 days.");
        }

        DtVersion version;
        try
        {
            version = await client.VersionAsync(url, key, ct);
            // The version endpoint is public; a project listing proves the key and its permission.
            await client.ProjectsAsync(url, key, 1, ct);
        }
        catch (DependencyTrackException ex)
        {
            audit.Add("dependency_track.connect_failed", Tenant, AuditOutcome.Failed, "dependency_track_connection", null, new { baseUrl = url, ex.Code });
            await db.SaveChangesAsync(ct);
            return new(IntegrationOutcome.Unavailable, null, Detail: ex.Message, Code: ex.Code);
        }

        var now = clock.UtcNow;
        var connection = await db.DependencyTrackConnections.SingleOrDefaultAsync(ct);
        if (connection is null)
        {
            connection = new DependencyTrackConnection
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                BaseUrl = url,
                ApiKeyProtected = Protector.Protect(key),
                ApiKeyHint = key[^4..],
                CreatedAt = now,
                CreatedBy = actor,
            };
            db.DependencyTrackConnections.Add(connection);
        }
        else
        {
            connection.BaseUrl = url;
            connection.ApiKeyProtected = Protector.Protect(key);
            connection.ApiKeyHint = key[^4..];
        }

        connection.Enabled = true;
        connection.SyncIntervalMinutes = intervalMinutes ?? connection.SyncIntervalMinutes;
        connection.ServerVersion = version.Version;
        connection.LastCheckedAt = now;
        connection.LastCheckError = null;
        connection.UpdatedAt = now;
        connection.UpdatedBy = actor;
        // Never the key, not even masked: the hint is enough to tell keys apart.
        audit.Add("dependency_track.connected", Tenant, objectType: "dependency_track_connection", objectId: connection.Id.ToString(),
            details: new { baseUrl = url, version.Version, keyHint = connection.ApiKeyHint });
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, connection);
    }

    public async Task<IntegrationResult<DependencyTrackConnection>> UpdateAsync(bool? enabled, int? intervalMinutes, Guid? actor, CancellationToken ct)
    {
        var connection = await db.DependencyTrackConnections.SingleOrDefaultAsync(ct);
        if (connection is null)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        if (intervalMinutes is < 15 or > 10080)
        {
            return new(IntegrationOutcome.Invalid, null, "syncIntervalMinutes", "Between 15 minutes and 7 days.");
        }

        connection.Enabled = enabled ?? connection.Enabled;
        connection.SyncIntervalMinutes = intervalMinutes ?? connection.SyncIntervalMinutes;
        connection.UpdatedAt = clock.UtcNow;
        connection.UpdatedBy = actor;
        audit.Add("dependency_track.updated", Tenant, objectType: "dependency_track_connection", objectId: connection.Id.ToString(),
            details: new { connection.Enabled, connection.SyncIntervalMinutes });
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, connection);
    }

    /// <summary>Active projects of the server, one page, each with its mapping in Aftory if there is one.</summary>
    public async Task<IntegrationResult<(IReadOnlyList<ProjectView> Items, int Total)>> ProjectsAsync(int page, CancellationToken ct)
    {
        if (await ConnectionAsync(ct) is not { } connection)
        {
            return new(IntegrationOutcome.NotFound, default);
        }

        DtProjectPage projects;
        try
        {
            projects = await client.ProjectsAsync(connection.BaseUrl, Protector.Unprotect(connection.ApiKeyProtected), page, ct);
        }
        catch (DependencyTrackException ex)
        {
            return new(IntegrationOutcome.Unavailable, default, Detail: ex.Message, Code: ex.Code);
        }

        var uuids = projects.Items.Select(p => p.Uuid).ToList();
        var mappings = await db.DependencyTrackMappings.AsNoTracking().Where(m => uuids.Contains(m.ProjectUuid) && m.Status != MappingStatus.Retired)
            .ToDictionaryAsync(m => m.ProjectUuid, ct);
        return new(IntegrationOutcome.Ok, ([.. projects.Items.Select(p => new ProjectView(p, mappings.GetValueOrDefault(p.Uuid)))], projects.Total));
    }

    public async Task<IReadOnlyList<MappingView>> MappingsAsync(CancellationToken ct)
    {
        var mappings = await db.DependencyTrackMappings.AsNoTracking().OrderBy(m => m.Status).ThenByDescending(m => m.ProposedAt).Take(500).ToListAsync(ct);
        return await ViewsAsync(mappings, ct);
    }

    public async Task<MappingView?> MappingAsync(Guid mappingId, CancellationToken ct) =>
        await db.DependencyTrackMappings.AsNoTracking().SingleOrDefaultAsync(m => m.Id == mappingId, ct) is { } m ? (await ViewsAsync([m], ct))[0] : null;

    public Task<List<DependencyTrackSync>> SyncsAsync(Guid mappingId, CancellationToken ct) =>
        db.DependencyTrackSyncs.AsNoTracking().Where(s => s.MappingId == mappingId).OrderByDescending(s => s.StartedAt).ThenByDescending(s => s.Id)
            .Take(50).ToListAsync(ct);

    /// <summary>Names a release for a project. Nothing is imported until the mapping is approved.</summary>
    public async Task<IntegrationResult<DependencyTrackMapping>> ProposeAsync(Guid projectUuid, Guid releaseId, Guid? actor, CancellationToken ct)
    {
        if (await ConnectionAsync(ct) is not { } connection)
        {
            return new(IntegrationOutcome.Invalid, null, "connection", "Connect a Dependency-Track server first.");
        }

        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return new(IntegrationOutcome.Invalid, null, "releaseId", "No such release in this organisation.");
        }

        DtProject project;
        try
        {
            project = await client.ProjectAsync(connection.BaseUrl, Protector.Unprotect(connection.ApiKeyProtected), projectUuid, ct);
        }
        catch (DependencyTrackException ex) when (ex.Code == "not_found")
        {
            return new(IntegrationOutcome.Invalid, null, "projectUuid", "Dependency-Track has no such project.");
        }
        catch (DependencyTrackException ex)
        {
            return new(IntegrationOutcome.Unavailable, null, Detail: ex.Message, Code: ex.Code);
        }

        var mapping = new DependencyTrackMapping
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ConnectionId = connection.Id,
            ProjectUuid = project.Uuid,
            ProjectName = Cut(project.Name, 255),
            ProjectVersion = project.Version is null ? null : Cut(project.Version, 255),
            ReleaseId = releaseId,
            ProposedAt = clock.UtcNow,
            ProposedBy = actor,
        };
        db.DependencyTrackMappings.Add(mapping);
        audit.Add("dependency_track.mapping_proposed", Tenant, objectType: "dependency_track_mapping", objectId: mapping.Id.ToString(),
            details: new { projectUuid, releaseId, project = mapping.ProjectName, mapping.ProjectVersion });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(IntegrationOutcome.Conflict, null, Detail: "The project or the release already has a mapping that is not retired.");
        }

        return new(IntegrationOutcome.Ok, mapping);
    }

    /// <summary>Approves a proposed mapping and starts its first synchronisation.</summary>
    public async Task<IntegrationResult<DependencyTrackMapping>> ApproveAsync(Guid mappingId, Guid? actor, CancellationToken ct)
    {
        var mapping = await db.DependencyTrackMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct);
        if (mapping is null)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        if (mapping.Status != MappingStatus.Proposed)
        {
            return new(IntegrationOutcome.Conflict, null, Detail: "Only a proposed mapping can be approved.");
        }

        mapping.Status = MappingStatus.Approved;
        mapping.ApprovedAt = clock.UtcNow;
        mapping.ApprovedBy = actor;
        audit.Add("dependency_track.mapping_approved", Tenant, objectType: "dependency_track_mapping", objectId: mapping.Id.ToString(),
            details: new { mapping.ProjectUuid, mapping.ReleaseId });
        await EnqueueAsync(mapping.Id, ct);
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, mapping);
    }

    /// <summary>Stops synchronising a mapping. Findings it imported stay; a reason is required.</summary>
    public async Task<IntegrationResult<DependencyTrackMapping>> RetireAsync(Guid mappingId, string? reason, Guid? actor, CancellationToken ct)
    {
        var text = reason?.Trim() ?? "";
        if (text.Length is < 1 or > 500)
        {
            return new(IntegrationOutcome.Invalid, null, "reason", "Why the mapping ends, 1–500 characters.");
        }

        var mapping = await db.DependencyTrackMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct);
        if (mapping is null)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        if (mapping.Status == MappingStatus.Retired)
        {
            return new(IntegrationOutcome.Conflict, null, Detail: "The mapping is already retired.");
        }

        mapping.Status = MappingStatus.Retired;
        mapping.RetiredAt = clock.UtcNow;
        mapping.RetiredBy = actor;
        mapping.RetireReason = text;
        audit.Add("dependency_track.mapping_retired", Tenant, objectType: "dependency_track_mapping", objectId: mapping.Id.ToString(), details: new { reason = text });
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, mapping);
    }

    public async Task<IntegrationResult<Job>> RequestSyncAsync(Guid mappingId, CancellationToken ct)
    {
        var mapping = await db.DependencyTrackMappings.AsNoTracking().SingleOrDefaultAsync(m => m.Id == mappingId, ct);
        if (mapping is null)
        {
            return new(IntegrationOutcome.NotFound, null);
        }

        if (mapping.Status != MappingStatus.Approved)
        {
            return new(IntegrationOutcome.Conflict, null, Detail: "Only an approved mapping is synchronised.");
        }

        var job = await EnqueueAsync(mappingId, ct);
        await db.SaveChangesAsync(ct);
        return new(IntegrationOutcome.Ok, job);
    }

    /// <summary>One job per mapping and minute, so repeated clicks and the scheduler do not stack up runs.</summary>
    internal Task<Job> EnqueueAsync(Guid mappingId, CancellationToken ct, string? key = null) =>
        jobs.EnqueueAsync(Tenant, JobType, new { mappingId }, key ?? $"dtrack:{mappingId:N}:{clock.UtcNow.UtcDateTime:yyyyMMddHHmm}", ct: ct);

    /// <summary>
    /// Reads the project and its findings and hands them to the findings import as one report. Every attempt is
    /// recorded with its outcome. On failure nothing else changes: earlier findings and their history stay.
    /// </summary>
    public async Task<DependencyTrackSync?> SyncAsync(Guid mappingId, CancellationToken ct)
    {
        var mapping = await db.DependencyTrackMappings.SingleOrDefaultAsync(m => m.Id == mappingId, ct);
        if (mapping is null || mapping.Status != MappingStatus.Approved)
        {
            return null;
        }

        var connection = await db.DependencyTrackConnections.SingleAsync(c => c.Id == mapping.ConnectionId, ct);
        var release = await db.Releases.AsNoTracking().Where(r => r.Id == mapping.ReleaseId).Select(r => r.ExternalId).SingleAsync(ct);
        var started = clock.UtcNow;
        DependencyTrackSync Record(SyncOutcome outcome, string? error = null, string? detail = null, MappedReport? report = null, Guid? importId = null,
            string? version = null) => new()
            {
                Id = Guid.CreateVersion7(),
                TenantId = Tenant,
                MappingId = mapping.Id,
                StartedAt = started,
                FinishedAt = clock.UtcNow,
                Outcome = outcome,
                Error = error,
                Detail = detail is null ? null : Cut(detail, 500),
                Findings = report?.Findings ?? 0,
                Suppressed = report?.Suppressed ?? 0,
                Skipped = report?.Skipped ?? 0,
                FindingImportId = importId,
                ServerVersion = version,
                AnalysedAt = report?.ScannedAt,
            };

        DependencyTrackSync sync;
        if (!connection.Enabled)
        {
            sync = Record(SyncOutcome.Failed, "disabled", "The connection is disabled.");
        }
        else
        {
            sync = await FetchAndImportAsync(connection, mapping, release, Record, ct);
        }

        db.DependencyTrackSyncs.Add(sync);
        mapping.LastSyncAt = sync.FinishedAt;
        if (sync.Outcome == SyncOutcome.Failed)
        {
            mapping.LastError = sync.Error;
            mapping.ConsecutiveFailures++;
            mapping.RetryAt = SyncFailures.IsTemporary(sync.Error)
                ? sync.FinishedAt + SyncFailures.RetryDelay(mapping.ConsecutiveFailures, connection.SyncIntervalMinutes)
                : null;
        }
        else
        {
            mapping.LastSuccessAt = sync.FinishedAt;
            mapping.LastError = null;
            mapping.ConsecutiveFailures = 0;
            mapping.RetryAt = null;
        }

        Platform.AftoryMetrics.Sync(sync.Outcome.ToString().ToLowerInvariant());
        audit.Add(sync.Outcome == SyncOutcome.Failed ? "dependency_track.sync_failed" : "dependency_track.synced", Tenant,
            sync.Outcome == SyncOutcome.Failed ? AuditOutcome.Failed : AuditOutcome.Succeeded, "dependency_track_mapping", mapping.Id.ToString(),
            new { outcome = sync.Outcome.ToString(), sync.Error, sync.Findings, sync.FindingImportId });
        await db.SaveChangesAsync(ct);
        return sync;
    }

    private async Task<DependencyTrackSync> FetchAndImportAsync(DependencyTrackConnection connection, DependencyTrackMapping mapping, string releaseExternalId,
        Func<SyncOutcome, string?, string?, MappedReport?, Guid?, string?, DependencyTrackSync> record, CancellationToken ct)
    {
        string key;
        try
        {
            key = Protector.Unprotect(connection.ApiKeyProtected);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return record(SyncOutcome.Failed, "key_unreadable", "The stored API key cannot be decrypted; connect again with the key.", null, null, null);
        }

        DtVersion version;
        DtProject project;
        List<DtFinding> found;
        try
        {
            version = await client.VersionAsync(connection.BaseUrl, key, ct);
            project = await client.ProjectAsync(connection.BaseUrl, key, mapping.ProjectUuid, ct);
            found = await client.FindingsAsync(connection.BaseUrl, key, mapping.ProjectUuid, ct);
        }
        catch (DependencyTrackException ex)
        {
            return record(SyncOutcome.Failed, ex.Code, ex.Message, null, null, null);
        }

        connection.ServerVersion = version.Version;
        if (DependencyTrackMapper.Map(releaseExternalId, project, version.Version, found) is not { } report)
        {
            return record(SyncOutcome.Failed, "not_analysed", "Dependency-Track has not analysed this project yet; its finding list would mean nothing.",
                null, null, version.Version);
        }

        var result = await findings.SubmitAsync(mapping.ReleaseId, report.Document, null, ct);
        return result.Outcome switch
        {
            FindingSubmitOutcome.Queued => record(SyncOutcome.Imported, null, null, report, result.Import!.Import.Id, version.Version),
            FindingSubmitOutcome.Duplicate => record(SyncOutcome.Unchanged, null, null, report, result.Import!.Import.Id, version.Version),
            FindingSubmitOutcome.Invalid => record(SyncOutcome.Failed, "rejected",
                string.Join("; ", (result.Issues ?? []).Take(3).Select(i => $"{i.Path}: {i.Message}")), report, null, version.Version),
            _ => record(SyncOutcome.Failed, "conflict", "An import with the same id but different content exists.", report, result.Import?.Import.Id,
                version.Version),
        };
    }

    private async Task<IReadOnlyList<MappingView>> ViewsAsync(IReadOnlyList<DependencyTrackMapping> mappings, CancellationToken ct)
    {
        var releaseIds = mappings.Select(m => m.ReleaseId).Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Join(db.Products.AsNoTracking(), r => r.ProductId, p => p.Id, (r, p) => new { r.Id, r.ExternalId, r.VersionLabel, ProductId = p.Id, p.Name })
            .ToDictionaryAsync(r => r.Id, ct);
        var ids = mappings.Select(m => m.Id).ToList();
        var last = await db.DependencyTrackSyncs.AsNoTracking().Where(s => ids.Contains(s.MappingId))
            .GroupBy(s => s.MappingId).Select(g => g.OrderByDescending(s => s.StartedAt).First()).ToListAsync(ct);
        var lastById = last.ToDictionary(s => s.MappingId);
        return [.. mappings.Select(m =>
        {
            var r = releases[m.ReleaseId];
            return new MappingView(m, r.ExternalId, r.VersionLabel, r.ProductId, r.Name, lastById.GetValueOrDefault(m.Id));
        })];
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}

public sealed class DependencyTrackSyncHandler(DependencyTrackService service) : IJobHandler
{
    private sealed record Payload(Guid MappingId);

    public string Type => DependencyTrackService.JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var payload = System.Text.Json.JsonSerializer.Deserialize<Payload>(job.Payload, System.Text.Json.JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("Empty payload.");
        await service.SyncAsync(payload.MappingId, ct);
    }
}

/// <summary>Finds approved mappings whose interval has passed and queues their synchronisation, organisation by organisation.</summary>
public sealed class DependencyTrackScheduler(IServiceScopeFactory scopes, IClock clock)
{
    public async Task<int> EnqueueDueAsync(CancellationToken ct)
    {
        List<(Guid Tenant, Guid Mapping, string Key)> due;
        var now = clock.UtcNow;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var rows = await db.DependencyTrackMappings.IgnoreQueryFilters().Where(m => m.Status == MappingStatus.Approved)
                .Join(db.DependencyTrackConnections.IgnoreQueryFilters().Where(c => c.Enabled), m => m.ConnectionId, c => c.Id,
                    (m, c) => new { m.TenantId, m.Id, m.LastSyncAt, m.RetryAt, c.SyncIntervalMinutes })
                .ToListAsync(ct);
            // A temporary failure comes back sooner (RetryAt), everything else after the interval (FR-074). The key names the
            // last run, so a job queued and not yet run is not queued again on the next tick.
            due = [.. rows.Where(r => r.LastSyncAt is null || r.LastSyncAt.Value.AddMinutes(r.SyncIntervalMinutes) <= now || r.RetryAt <= now)
                .Select(r => (r.TenantId, r.Id, $"dtrack:{r.Id:N}:after:{r.LastSyncAt?.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "never"}"))];
        }

        foreach (var group in due.GroupBy(d => d.Tenant))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(group.Key);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "scheduler:dependency-track", null);
            var service = scope.ServiceProvider.GetRequiredService<DependencyTrackService>();
            foreach (var (_, mapping, key) in group)
            {
                await service.EnqueueAsync(mapping, ct, key);
            }

            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().SaveChangesAsync(ct);
        }

        return due.Count;
    }
}
