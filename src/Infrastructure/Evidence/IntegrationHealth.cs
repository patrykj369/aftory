// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Integrations;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

/// <summary>States of an evidence source as the integration status shows it, in wire spelling (docs/40).</summary>
public static class SourceHealthStates
{
    public const string NotActivated = "not_activated";
    public const string Suspended = "suspended";
    public const string Revoked = "revoked";
    /// <summary>Active, but no credential of it has ever been used.</summary>
    public const string AwaitingFirstContact = "awaiting_first_contact";
    /// <summary>The integration has called Aftory, but has sent no event yet.</summary>
    public const string AwaitingFirstEvent = "awaiting_first_event";
    /// <summary>Everything it sent in the window landed in quarantine: it talks, but nothing counts.</summary>
    public const string Quarantining = "quarantining";
    /// <summary>No call at all for longer than the silence threshold.</summary>
    public const string Silent = "silent";
    /// <summary>Some events counted, but others were quarantined or refused in the window.</summary>
    public const string Degraded = "degraded";
    public const string Healthy = "healthy";

    /// <summary>States that need someone; the rest are fine or waiting on the integration.</summary>
    public static bool NeedsAttention(string state) => state is Quarantining or Silent or Degraded or Suspended or NotActivated or AwaitingFirstContact;
}

/// <summary>States of a Dependency-Track mapping's synchronisation, in wire spelling (docs/40).</summary>
public static class SyncHealthStates
{
    public const string NeverSynced = "never_synced";
    public const string Healthy = "healthy";
    /// <summary>The last attempt failed for a reason that usually goes away; it is tried again soon by itself.</summary>
    public const string Retrying = "retrying";
    /// <summary>The last attempt failed for a reason a person has to fix (key, permissions, project, address).</summary>
    public const string NeedsAction = "needs_action";
    public const string Disabled = "disabled";
}

public sealed record OnboardingStep(string Step, bool Done);

public sealed record LastDenial(DateTimeOffset At, string Reason);

public sealed record SourceHealth(
    Guid SourceId,
    string Name,
    string Type,
    string Status,
    string State,
    IReadOnlyList<OnboardingStep> Onboarding,
    DateTimeOffset? LastContactAt,
    DateTimeOffset? LastAcceptedAt,
    DateTimeOffset? LastQuarantinedAt,
    IReadOnlyList<string> LastQuarantineReasons,
    int Accepted,
    int Quarantined,
    LastDenial? LastDenial);

public sealed record SyncHealth(
    Guid MappingId,
    Guid ReleaseId,
    string ProjectName,
    string State,
    DateTimeOffset? LastSyncAt,
    DateTimeOffset? LastSuccessAt,
    string? LastError,
    int ConsecutiveFailures,
    DateTimeOffset? NextAttemptAt);

public sealed record DependencyTrackHealth(bool Enabled, string BaseUrl, int SyncIntervalMinutes, IReadOnlyList<SyncHealth> Mappings);

public sealed record IntegrationStatus(DateTimeOffset EvaluatedAt, int WindowHours, IReadOnlyList<SourceHealth> Sources, DependencyTrackHealth? DependencyTrack);

/// <summary>
/// The status of every integration of the organisation (FR-074): for each source when it last called, last delivered
/// something that counts and last failed, and why; for each Dependency-Track mapping the last success, the last error
/// and the next attempt. Computed on the server from stored facts, never in the browser, and never a reason for a
/// state elsewhere: a failing source only means Aftory knows less, so its evidence ages out instead of turning fixed.
/// </summary>
public sealed class IntegrationHealth(AftoryDbContext db, IClock clock)
{
    /// <summary>The window for counts and for "silent"; the same 24 hours the overview uses.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    public async Task<IntegrationStatus> GetAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var sources = await db.Sources.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var views = await SourcesAsync(sources, now, ct);
        return new IntegrationStatus(now, (int)Window.TotalHours, views, await DependencyTrackAsync(now, ct));
    }

    public async Task<SourceHealth?> SourceAsync(Guid sourceId, CancellationToken ct)
    {
        var source = await db.Sources.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sourceId, ct);
        return source is null ? null : (await SourcesAsync([source], clock.UtcNow, ct)).Single();
    }

    private async Task<List<SourceHealth>> SourcesAsync(List<Source> sources, DateTimeOffset now, CancellationToken ct)
    {
        var ids = sources.Select(s => s.Id).ToList();
        var since = now - Window;
        var counts = await db.Observations.AsNoTracking().Where(o => ids.Contains(o.SourceId) && o.ReceivedAt >= since)
            .GroupBy(o => new { o.SourceId, o.Validation }).Select(g => new { g.Key.SourceId, g.Key.Validation, Count = g.Count() }).ToListAsync(ct);
        var lastAccepted = await db.Observations.AsNoTracking().Where(o => ids.Contains(o.SourceId) && o.Validation == EvidenceValidation.Accepted)
            .GroupBy(o => o.SourceId).Select(g => new { g.Key, At = g.Max(o => o.ReceivedAt) }).ToDictionaryAsync(g => g.Key, g => g.At, ct);
        var lastQuarantined = (await db.Observations.AsNoTracking().Where(o => ids.Contains(o.SourceId) && o.Validation == EvidenceValidation.Quarantined)
                .GroupBy(o => o.SourceId).Select(g => g.OrderByDescending(o => o.ReceivedAt).ThenByDescending(o => o.Id).First()).ToListAsync(ct))
            .ToDictionary(o => o.SourceId);
        var anyObservation = await db.Observations.AsNoTracking().Where(o => ids.Contains(o.SourceId)).Select(o => o.SourceId).Distinct().ToListAsync(ct);
        // A CRM/ITSM source sends installed-base files, not events (PSCP-064): its imports count as what it sent.
        var imports = await db.InstallationImports.AsNoTracking().Where(i => i.SourceId != null && ids.Contains(i.SourceId.Value))
            .GroupBy(i => i.SourceId!.Value).Select(g => new { g.Key, At = g.Max(i => i.CreatedAt) }).ToDictionaryAsync(g => g.Key, g => g.At, ct);
        foreach (var (source, at) in imports)
        {
            if (!lastAccepted.TryGetValue(source, out var seen) || seen < at)
            {
                lastAccepted[source] = at;
            }
        }

        var scoped = await db.SourceScope.AsNoTracking().Where(e => ids.Contains(e.SourceId)).Select(e => e.SourceId).Distinct().ToListAsync(ct);
        var credentials = await db.SourceCredentials.AsNoTracking().Where(c => ids.Contains(c.SourceId)).Select(c => c.SourceId).Distinct().ToListAsync(ct);
        var tenant = db.CurrentTenantId;
        var idStrings = ids.Select(i => i.ToString()).ToList();
        // Refusals are audited, not stored as observations (docs/26); the newest per source within the window.
        var denials = (await db.AuditEvents.AsNoTracking()
                .Where(a => a.TenantId == tenant && (a.Action == "ingest.denied" || a.Action == "pipeline.denied" || a.Action == "installed_base.denied")
                    && a.ObjectType == "source"
                    && idStrings.Contains(a.ObjectId!) && a.OccurredAt >= since)
                .GroupBy(a => a.ObjectId).Select(g => g.OrderByDescending(a => a.OccurredAt).First()).ToListAsync(ct))
            .ToDictionary(a => a.ObjectId!, a => new LastDenial(a.OccurredAt, DenialReason(a.Action, a.Details)));

        return [.. sources.Select(s =>
        {
            var accepted = counts.Where(c => c.SourceId == s.Id && c.Validation == EvidenceValidation.Accepted).Sum(c => c.Count);
            var quarantined = counts.Where(c => c.SourceId == s.Id && c.Validation == EvidenceValidation.Quarantined).Sum(c => c.Count);
            var denial = denials.GetValueOrDefault(s.Id.ToString());
            var hasEvent = anyObservation.Contains(s.Id) || imports.ContainsKey(s.Id);
            var lastQ = lastQuarantined.GetValueOrDefault(s.Id);
            var onboarding = new List<OnboardingStep>
            {
                new("kinds", s.AllowedKinds.Count > 0),
                new("scope", scoped.Contains(s.Id) || !s.AllowedKinds.Any(EvidenceKinds.IsEvidence)),
                new("activated", s.Status is SourceStatus.Active or SourceStatus.Suspended),
                new("credential", credentials.Contains(s.Id)),
                new("first_contact", s.LastSeenAt is not null),
                new("first_event", hasEvent),
                new("first_accepted", lastAccepted.ContainsKey(s.Id)),
            };
            return new SourceHealth(s.Id, s.Name, Persistence.Configurations.SnakeEnumPublic.ToWire(s.Type), Persistence.Configurations.SnakeEnumPublic.ToWire(s.Status),
                State(s, hasEvent, accepted, quarantined, denial, now), onboarding, s.LastSeenAt, lastAccepted.TryGetValue(s.Id, out var la) ? la : null,
                lastQ?.ReceivedAt, lastQ?.ValidationReasons ?? [], accepted, quarantined, denial);
        })];
    }

    /// <summary>The first rule that holds decides; deterministic, so the same facts always give the same state.</summary>
    public static string State(Source source, bool hasEvent, int accepted, int quarantined, LastDenial? denial, DateTimeOffset now) => source.Status switch
    {
        SourceStatus.Revoked => SourceHealthStates.Revoked,
        SourceStatus.Suspended => SourceHealthStates.Suspended,
        SourceStatus.Pending => SourceHealthStates.NotActivated,
        _ when source.LastSeenAt is null => SourceHealthStates.AwaitingFirstContact,
        _ when source.LastSeenAt < now - Window => SourceHealthStates.Silent,
        _ when !hasEvent => SourceHealthStates.AwaitingFirstEvent,
        _ when quarantined > 0 && accepted == 0 => SourceHealthStates.Quarantining,
        _ when quarantined > 0 || denial is not null => SourceHealthStates.Degraded,
        _ => SourceHealthStates.Healthy,
    };

    private async Task<DependencyTrackHealth?> DependencyTrackAsync(DateTimeOffset now, CancellationToken ct)
    {
        var connection = await db.DependencyTrackConnections.AsNoTracking().SingleOrDefaultAsync(ct);
        if (connection is null)
        {
            return null;
        }

        var mappings = await db.DependencyTrackMappings.AsNoTracking().Where(m => m.Status == MappingStatus.Approved).OrderBy(m => m.ProjectName).ToListAsync(ct);
        return new DependencyTrackHealth(connection.Enabled, connection.BaseUrl, connection.SyncIntervalMinutes,
            [.. mappings.Select(m => Sync(m, connection, now))]);
    }

    public static SyncHealth Sync(DependencyTrackMapping m, DependencyTrackConnection connection, DateTimeOffset now)
    {
        var state = !connection.Enabled ? SyncHealthStates.Disabled
            : m.LastSyncAt is null ? SyncHealthStates.NeverSynced
            : m.LastError is null ? SyncHealthStates.Healthy
            : SyncFailures.IsTemporary(m.LastError) ? SyncHealthStates.Retrying
            : SyncHealthStates.NeedsAction;
        DateTimeOffset? next = !connection.Enabled ? null
            : m.LastSyncAt is null ? now
            : m.RetryAt is { } retry && retry < m.LastSyncAt.Value.AddMinutes(connection.SyncIntervalMinutes) ? retry
            : m.LastSyncAt.Value.AddMinutes(connection.SyncIntervalMinutes);
        return new SyncHealth(m.Id, m.ReleaseId, m.ProjectName, state, m.LastSyncAt, m.LastSuccessAt, m.LastError, m.ConsecutiveFailures, next);
    }

    private static string DenialReason(string action, string? details)
    {
        if (action == "pipeline.denied")
        {
            return "pipeline_not_allowed";
        }

        if (action == "installed_base.denied")
        {
            return "installed_base_not_allowed";
        }

        try
        {
            using var doc = JsonDocument.Parse(details ?? "{}");
            return doc.RootElement.TryGetProperty("reason", out var r) && r.GetString() is { Length: > 0 } reason ? reason : "denied";
        }
        catch (JsonException)
        {
            return "denied";
        }
    }
}
