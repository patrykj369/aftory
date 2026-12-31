// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Notifications;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.Infrastructure.Campaigns;

/// <summary>How one installation counts for closing a campaign (FR-063).</summary>
public static class ClosureVerdicts
{
    /// <summary>The evidence engine says fixed or not affected, and that result is still valid.</summary>
    public const string Verified = "verified";
    /// <summary>Not resolved, but an exception in force covers it; reported apart from verified closure.</summary>
    public const string Exception = "exception";
    /// <summary>Not resolved and not excepted: blocks every closure.</summary>
    public const string Blocking = "blocking";
}

/// <summary>Why the system reopened a closed campaign (FR-064).</summary>
public static class ReopenCauses
{
    public const string InstallationNotResolved = "installation_not_resolved";
    public const string ExceptionLapsed = "exception_lapsed";
    public const string NewInstallation = "new_installation";
}

public sealed record ClosureUnit(Guid InstallationId, string InstallationExternalId, string State, string Reason, DateTimeOffset? ValidUntil,
    Guid? ExceptionId, string Verdict, IReadOnlyList<Guid> InputObservationIds);

/// <summary>Whether a campaign can be closed now and how: every unit's verdict, the undecided new installations and the result.</summary>
public sealed record ClosureCheck(IReadOnlyList<ClosureUnit> Units, IReadOnlyList<Guid> NewInstallationIds, CampaignStatus? Result, int PolicyRevision,
    DateTimeOffset EvaluatedAt)
{
    public bool Holds => Result is not null;
}

public enum ClosureOutcome
{
    Ok = 1,
    NotFound,
    Invalid,
    Conflict,
    /// <summary>Closure conditions are not met; the check says which units block (T-CAM-01).</summary>
    Blocked,
}

public sealed record ClosureResult<T>(ClosureOutcome Outcome, T? Value, string? Field = null, string? Detail = null, ClosureCheck? Check = null);

public sealed record CommunicationInput(Guid InstallationId, CommunicationChannel Channel, string? RecipientRef, DateTimeOffset OccurredAt, string Outcome);

public sealed record ExceptionInput(Guid InstallationId, string Reason, DateTimeOffset ExpiresAt);

/// <summary>
/// Communication, exceptions, closing and reopening of campaigns (FR-062–064, docs/35). Closing re-checks the live
/// evaluation: verified closure only when every installation in scope is fixed or not affected with a valid result and no
/// new installation waits for a decision; an exception in force lets a unit through as closed with exceptions. A closed
/// campaign is reviewed again on every evidence, assessment, scope or policy change and by a periodic sweep (expiry), and
/// reopened with its causes when the closure no longer holds. Nothing here changes an evidence state.
/// </summary>
public sealed class CampaignClosure(AftoryDbContext db, CampaignService campaigns, JoinedVulnerabilities joined, IssueCampaignScope scope, WebhookNotifier notifier, AuditLog audit,
    Outbox outbox, IClock clock)
{
    public const int MaxExceptionDays = 365;

    private Guid Tenant => db.CurrentTenantId;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public static bool IsClosed(CampaignStatus status) => status is CampaignStatus.VerifiedClosed or CampaignStatus.ClosedWithExceptions or CampaignStatus.ClosedWithoutScope;

    /// <summary>Whether a closed campaign may stay closed: verified must not have come to rest on an exception since.</summary>
    public static bool StillHolds(CampaignStatus status, ClosureCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.Holds && (status != CampaignStatus.VerifiedClosed || check.Result != CampaignStatus.ClosedWithExceptions);
    }

    /// <summary>The closure check of a campaign against its live evaluation and the exceptions in force now.</summary>
    public async Task<(CampaignView View, ClosureCheck Check, IReadOnlyList<CampaignWaiver> Exceptions)?> CheckAsync(Guid campaignId, CancellationToken ct)
    {
        var view = await campaigns.FindAsync(campaignId, ct);
        if (view is null)
        {
            return null;
        }

        var exceptions = await db.CampaignExceptions.AsNoTracking().Where(e => e.CampaignId == campaignId).OrderByDescending(e => e.GrantedAt).ToListAsync(ct);
        return (view, Check(view, exceptions, clock.UtcNow), exceptions);
    }

    public static ClosureCheck Check(CampaignView view, IReadOnlyList<CampaignWaiver> exceptions, DateTimeOffset now)
    {
        var inForce = exceptions.Where(e => e.InForceAt(now)).GroupBy(e => e.InstallationId).ToDictionary(g => g.Key, g => g.First());
        var units = view.Exposure.Select(e =>
        {
            var r = e.Result;
            var resolved = r.State is InstallationState.Fixed or InstallationState.NotAffected && (r.ValidUntil is null || r.ValidUntil > now);
            var exception = inForce.GetValueOrDefault(e.Installation.Installation.Id);
            var verdict = resolved ? ClosureVerdicts.Verified : exception is not null ? ClosureVerdicts.Exception : ClosureVerdicts.Blocking;
            return new ClosureUnit(e.Installation.Installation.Id, e.Installation.Installation.ExternalId, SnakeEnumPublic.ToWire(r.State), r.Reason,
                r.ValidUntil, resolved ? null : exception?.Id, verdict, r.Inputs);
        }).ToList();
        var fresh = view.NewInstallations.Select(n => n.Installation.Installation.Id).ToList();
        CampaignStatus? result = units.Any(u => u.Verdict == ClosureVerdicts.Blocking) || fresh.Count > 0 ? null
            : units.Count == 0 ? CampaignStatus.ClosedWithoutScope
            : units.Any(u => u.Verdict == ClosureVerdicts.Exception) ? CampaignStatus.ClosedWithExceptions
            : CampaignStatus.VerifiedClosed;
        var first = view.Exposure.Count > 0 ? view.Exposure[0] : null;
        return new ClosureCheck(units, fresh, result, first?.PolicyRevision ?? 0, first?.EvaluatedAt ?? now);
    }

    public async Task<ClosureResult<Campaign>> CloseAsync(Guid campaignId, string reason, Guid? actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000)
        {
            return new(ClosureOutcome.Invalid, null, "reason", "Say why the campaign can be closed (at most 2000 characters).");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Facts grow old without any event: what is not surely out of scope today counts before anything is closed.
        if (await db.Campaigns.AsNoTracking().Where(c => c.Id == campaignId && c.KnownIssueId != null).Select(c => (Guid?)c.ProductId).SingleOrDefaultAsync(ct) is { } product)
        {
            await scope.ReturnAsync(product, ct);
        }

        var campaign = await LockAsync(campaignId, ct);
        if (campaign is null)
        {
            return new(ClosureOutcome.NotFound, null);
        }

        if (IsClosed(campaign.Status))
        {
            return new(ClosureOutcome.Conflict, null, Detail: "The campaign is already closed.");
        }

        var checkedNow = (await CheckAsync(campaignId, ct))!.Value;
        if (!checkedNow.Check.Holds)
        {
            // Nothing is closed, but the installations that came back stay in the campaign.
            await tx.CommitAsync(ct);
            return new(ClosureOutcome.Blocked, null, Detail: "Closure conditions are not met: every installation in scope must be fixed or not affected "
                + "with valid evidence, or covered by an exception in force, and no new installation may wait for a decision.", Check: checkedNow.Check);
        }

        Transition(campaign, checkedNow.Check.Result!.Value, reason.Trim(), [], checkedNow.Check, actor);
        audit.Add("campaign.closed", Tenant, objectType: "campaign", objectId: campaign.Id.ToString(),
            details: new
            {
                status = SnakeEnumPublic.ToWire(campaign.Status),
                units = checkedNow.Check.Units.Count,
                exceptions = checkedNow.Check.Units.Count(u => u.Verdict == ClosureVerdicts.Exception)
            });
        outbox.Add("campaign.closed", Tenant, new { campaignId, status = SnakeEnumPublic.ToWire(campaign.Status) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(ClosureOutcome.Ok, campaign, Check: checkedNow.Check);
    }

    /// <summary>Reopens a closed campaign by hand, with a reason. 409 when another campaign for the same product and vulnerability runs.</summary>
    public async Task<ClosureResult<Campaign>> ReopenAsync(Guid campaignId, string reason, Guid? actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000)
        {
            return new(ClosureOutcome.Invalid, null, "reason", "Say why the campaign is reopened (at most 2000 characters).");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var campaign = await LockAsync(campaignId, ct);
        if (campaign is null)
        {
            return new(ClosureOutcome.NotFound, null);
        }

        if (!IsClosed(campaign.Status))
        {
            return new(ClosureOutcome.Conflict, null, Detail: "Only a closed campaign can be reopened.");
        }

        if (await OtherRunningAsync(campaign, ct))
        {
            return new(ClosureOutcome.Conflict, null, Detail: campaign.KnownIssueId is null
                ? "Another campaign for this product and vulnerability is running." : "Another campaign for this known issue is running.");
        }

        if (!await IssueCountsAsync(campaign, ct))
        {
            return new(ClosureOutcome.Conflict, null, Detail: "The known issue is withdrawn. Approve it again first.");
        }

        var checkedNow = (await CheckAsync(campaignId, ct))!.Value;
        Transition(campaign, CampaignStatus.Reopened, reason.Trim(), [], checkedNow.Check, actor);
        audit.Add("campaign.reopened", Tenant, objectType: "campaign", objectId: campaign.Id.ToString(), details: new { manual = true });
        outbox.Add("campaign.reopened", Tenant, new { campaignId, causes = Array.Empty<string>() });
        await ReturnedAsync(campaign, manual: true, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(ClosureOutcome.Ok, campaign);
    }

    /// <summary>
    /// Brings back installations that nothing keeps out of a campaign any more, then reviews the closed campaigns of the tenant (optionally of one product) and reopens those whose closure no longer
    /// holds (FR-064). Runs inside the caller's unit of work: the outbox dispatcher's transaction or the periodic sweep.
    /// </summary>
    public async Task<int> ReviewAsync(Guid? productId, CancellationToken ct)
    {
        await scope.ReturnAsync(productId, ct);
        var closed = await db.Campaigns.Where(c => (c.Status == CampaignStatus.VerifiedClosed || c.Status == CampaignStatus.ClosedWithExceptions || c.Status == CampaignStatus.ClosedWithoutScope)
                && (productId == null || c.ProductId == productId)
                // Nobody works on a withdrawn issue: what it said about releases no longer counts, which is not the fault coming back.
                && (c.KnownIssueId == null || db.KnownIssues.Any(i => i.Id == c.KnownIssueId && i.Status == KnownIssueStatus.Approved)))
            .Select(c => c.Id).ToListAsync(ct);
        var reopened = 0;
        foreach (var id in closed)
        {
            var campaign = await LockAsync(id, ct);
            if (campaign is null || !IsClosed(campaign.Status))
            {
                continue;
            }

            var (_, check, exceptions) = (await CheckAsync(id, ct))!.Value;
            if (StillHolds(campaign.Status, check))
            {
                continue;
            }

            if (!await IssueCountsAsync(campaign, ct))
            {
                continue;
            }

            var causes = Causes(check, exceptions, clock.UtcNow);
            if (await OtherRunningAsync(campaign, ct))
            {
                // The work goes on in the newer campaign; this one keeps its closure in history and says why in the audit.
                audit.Add("campaign.review_skipped", Tenant, objectType: "campaign", objectId: id.ToString(), details: new { causes });
                continue;
            }

            Transition(campaign, CampaignStatus.Reopened, "Reopened by the system: the closure no longer holds.", causes, check, null);
            audit.Add("campaign.reopened", Tenant, objectType: "campaign", objectId: id.ToString(), details: new { manual = false, causes });
            outbox.Add("campaign.reopened", Tenant, new { campaignId = id, causes });
            await ReturnedAsync(campaign, manual: false, ct);
            reopened++;
        }

        if (reopened > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return reopened;
    }

    /// <summary>Tells the subscribers that a known issue is back; a vulnerability has its own alerts.</summary>
    private async Task ReturnedAsync(Campaign campaign, bool manual, CancellationToken ct)
    {
        if (campaign.KnownIssueId is { } issueId)
        {
            await notifier.QueueAsync(WebhookTopic.KnownIssues, new WebhookEvent("known_issue.returned", clock.UtcNow,
                new Dictionary<string, object?> { ["issueId"] = issueId, ["productId"] = campaign.ProductId, ["campaignId"] = campaign.Id, ["manual"] = manual },
                $"/campaigns/{campaign.Id}"), ct);
        }
    }

    private static List<string> Causes(ClosureCheck check, IReadOnlyList<CampaignWaiver> exceptions, DateTimeOffset now)
    {
        var causes = new List<string>();
        var lapsed = check.Units.Where(u => u.Verdict == ClosureVerdicts.Blocking)
            .Any(u => exceptions.Any(e => e.InstallationId == u.InstallationId && !e.InForceAt(now)));
        if (lapsed)
        {
            causes.Add(ReopenCauses.ExceptionLapsed);
        }

        if (check.Units.Any(u => u.Verdict == ClosureVerdicts.Blocking))
        {
            causes.Add(ReopenCauses.InstallationNotResolved);
        }

        if (check.NewInstallationIds.Count > 0)
        {
            causes.Add(ReopenCauses.NewInstallation);
        }

        // Closed as verified, now only holding with exceptions: the verified claim is gone, so it is reviewed as well.
        if (causes.Count == 0)
        {
            causes.Add(ReopenCauses.InstallationNotResolved);
        }

        return causes;
    }

    public Task<List<CampaignStatusEvent>> HistoryAsync(Guid campaignId, CancellationToken ct) =>
        db.CampaignStatusEvents.AsNoTracking().Where(e => e.CampaignId == campaignId).OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Take(100).ToListAsync(ct);

    public Task<List<CampaignCommunication>> CommunicationsAsync(Guid campaignId, CancellationToken ct) =>
        db.CampaignCommunications.AsNoTracking().Where(c => c.CampaignId == campaignId).OrderByDescending(c => c.OccurredAt).ThenByDescending(c => c.Id)
            .Take(500).ToListAsync(ct);

    public async Task<ClosureResult<CampaignCommunication>> RecordCommunicationAsync(Guid campaignId, CommunicationInput input, Guid? actor,
        CancellationToken ct)
    {
        if (!await db.Campaigns.AnyAsync(c => c.Id == campaignId, ct))
        {
            return new(ClosureOutcome.NotFound, null);
        }

        var now = clock.UtcNow;
        if (input.OccurredAt > now.AddMinutes(5))
        {
            return new(ClosureOutcome.Invalid, null, "occurredAt", "Record what already happened, not a planned contact.");
        }

        if (!await InScopeAsync(campaignId, input.InstallationId, ct))
        {
            return new(ClosureOutcome.Invalid, null, "installationId", "Not an installation in the campaign's scope.");
        }

        var record = new CampaignCommunication
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CampaignId = campaignId,
            InstallationId = input.InstallationId,
            Channel = input.Channel,
            RecipientRef = string.IsNullOrWhiteSpace(input.RecipientRef) ? null : input.RecipientRef.Trim(),
            OccurredAt = input.OccurredAt.ToUniversalTime(),
            Outcome = input.Outcome.Trim(),
            RecordedAt = now,
            RecordedBy = actor,
        };
        db.CampaignCommunications.Add(record);
        audit.Add("campaign.communication_recorded", Tenant, objectType: "campaign", objectId: campaignId.ToString(),
            details: new { communicationId = record.Id, record.InstallationId, channel = SnakeEnumPublic.ToWire(record.Channel) });
        await db.SaveChangesAsync(ct);
        return new(ClosureOutcome.Ok, record);
    }

    public async Task<ClosureResult<CampaignWaiver>> GrantExceptionAsync(Guid campaignId, ExceptionInput input, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        if (input.Reason.Trim().Length < 10)
        {
            return new(ClosureOutcome.Invalid, null, "reason", "Explain the accepted risk (at least 10 characters).");
        }

        if (input.ExpiresAt <= now || input.ExpiresAt > now.AddDays(MaxExceptionDays))
        {
            return new(ClosureOutcome.Invalid, null, "expiresAt", $"In the future and at most {MaxExceptionDays} days ahead.");
        }

        if (!await db.Campaigns.AnyAsync(c => c.Id == campaignId, ct))
        {
            return new(ClosureOutcome.NotFound, null);
        }

        if (!await InScopeAsync(campaignId, input.InstallationId, ct))
        {
            return new(ClosureOutcome.Invalid, null, "installationId", "Not an installation in the campaign's scope.");
        }

        var current = await db.CampaignExceptions.SingleOrDefaultAsync(e => e.CampaignId == campaignId && e.InstallationId == input.InstallationId
            && e.RevokedAt == null, ct);
        if (current is not null && current.InForceAt(now))
        {
            return new(ClosureOutcome.Conflict, null, Detail: "An exception for this installation is in force. Revoke it first to change it.");
        }

        if (current is not null)
        {
            current.RevokedAt = now;
            current.RevokedBy = actor;
            current.RevocationReason = "Expired; replaced by a new exception.";
        }

        var exception = new CampaignWaiver
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CampaignId = campaignId,
            InstallationId = input.InstallationId,
            Reason = input.Reason.Trim(),
            ExpiresAt = input.ExpiresAt.ToUniversalTime(),
            GrantedAt = now,
            GrantedBy = actor,
        };
        db.CampaignExceptions.Add(exception);
        audit.Add("campaign.exception_granted", Tenant, objectType: "campaign", objectId: campaignId.ToString(),
            details: new { exceptionId = exception.Id, exception.InstallationId, exception.ExpiresAt });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(ClosureOutcome.Conflict, null, Detail: "An exception for this installation was granted meanwhile.");
        }

        return new(ClosureOutcome.Ok, exception);
    }

    /// <summary>Revokes an exception. A closed campaign that relied on it is reopened by the next review.</summary>
    public async Task<ClosureResult<CampaignWaiver>> RevokeExceptionAsync(Guid exceptionId, string reason, Guid? actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000)
        {
            return new(ClosureOutcome.Invalid, null, "reason", "Say why the exception is revoked (at most 2000 characters).");
        }

        var exception = await db.CampaignExceptions.SingleOrDefaultAsync(e => e.Id == exceptionId, ct);
        if (exception is null)
        {
            return new(ClosureOutcome.NotFound, null);
        }

        if (exception.RevokedAt is not null)
        {
            return new(ClosureOutcome.Conflict, null, Detail: "The exception is already revoked.");
        }

        exception.RevokedAt = clock.UtcNow;
        exception.RevokedBy = actor;
        exception.RevocationReason = reason.Trim();
        audit.Add("campaign.exception_revoked", Tenant, objectType: "campaign", objectId: exception.CampaignId.ToString(),
            details: new { exceptionId, exception.InstallationId });
        outbox.Add("campaign.exception_revoked", Tenant, new { campaignId = exception.CampaignId, exceptionId });
        await db.SaveChangesAsync(ct);
        return new(ClosureOutcome.Ok, exception);
    }

    private void Transition(Campaign campaign, CampaignStatus status, string reason, List<string> causes, ClosureCheck check, Guid? actor)
    {
        var now = clock.UtcNow;
        db.CampaignStatusEvents.Add(new CampaignStatusEvent
        {
            Id = Guid.CreateVersion7(),
            TenantId = campaign.TenantId,
            CampaignId = campaign.Id,
            Status = status,
            PreviousStatus = campaign.Status,
            Reason = reason,
            Causes = causes,
            Snapshot = JsonSerializer.Serialize(new { check.Units, check.NewInstallationIds, check.EvaluatedAt }, Json),
            ScopeRevision = campaign.ScopeRevision,
            PolicyRevision = check.PolicyRevision,
            ActorId = actor,
            OccurredAt = now,
        });
        campaign.Status = status;
        campaign.UpdatedAt = now;
    }

    /// <summary>Whether the known issue of the campaign still counts. It stays locked until the end, so nobody withdraws it while its campaign comes back.</summary>
    private async Task<bool> IssueCountsAsync(Campaign campaign, CancellationToken ct)
    {
        if (campaign.KnownIssueId is not { } issue)
        {
            return true;
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.known_issues WHERE id = {issue} FOR SHARE", ct);
        return await db.KnownIssues.AnyAsync(i => i.Id == issue && i.Status == KnownIssueStatus.Approved, ct);
    }

    private async Task<Campaign?> LockAsync(Guid campaignId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.campaigns WHERE id = {campaignId} FOR UPDATE", ct);
        var campaign = await db.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId, ct);
        if (campaign is not null)
        {
            await db.Entry(campaign).ReloadAsync(ct);
        }

        return campaign;
    }

    private async Task<bool> OtherRunningAsync(Campaign campaign, CancellationToken ct)
    {
        var others = db.Campaigns.Where(c => c.Id != campaign.Id && c.ProductId == campaign.ProductId
            && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened));
        if (campaign.VulnerabilityId is not { } vulnerabilityId)
        {
            return await others.AnyAsync(c => c.KnownIssueId == campaign.KnownIssueId, ct);
        }

        var same = (await joined.GroupAsync(vulnerabilityId, ct)).Ids;
        return await others.AnyAsync(c => c.VulnerabilityId != null && same.Contains(c.VulnerabilityId.Value), ct);
    }

    private Task<bool> InScopeAsync(Guid campaignId, Guid installationId, CancellationToken ct) =>
        db.CampaignInstallations.AnyAsync(s => s.CampaignId == campaignId && s.InstallationId == installationId
            && s.Status == CampaignInstallationStatus.Included, ct);
}

/// <summary>Reviews closed campaigns after evidence, assessment, scope, policy or trust changes (FR-064).</summary>
public sealed class ReviewClosedCampaigns(AftoryDbContext db, CampaignClosure closure, string type) : IOutboxHandler
{
    public string Type => type;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        var payload = JsonDocument.Parse(message.Payload).RootElement;
        Guid? product = null;
        if (payload.TryGetProperty("installationId", out var i) && i.ValueKind == JsonValueKind.String)
        {
            var id = i.GetGuid();
            product = await db.Installations.Where(x => x.Id == id).Select(x => (Guid?)x.ProductId).SingleOrDefaultAsync(ct);
        }
        else if (payload.TryGetProperty("releaseId", out var r) && r.ValueKind == JsonValueKind.String)
        {
            var id = r.GetGuid();
            product = await db.Releases.Where(x => x.Id == id).Select(x => (Guid?)x.ProductId).SingleOrDefaultAsync(ct);
        }
        else if (payload.TryGetProperty("productId", out var p) && p.ValueKind == JsonValueKind.String)
        {
            product = p.GetGuid();
        }

        await closure.ReviewAsync(product, ct);
    }
}

/// <summary>
/// Periodic review of closed campaigns in every organisation: catches what no event announces, such as evidence or an
/// exception that simply expired (FR-064), or a fact that kept an installation out of a campaign and grew old (docs/114 §6). Each organisation is reviewed in its own scope and unit of work.
/// </summary>
public sealed class CampaignReviewSweep(IServiceScopeFactory scopes)
{
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        List<Guid> tenants;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            tenants = await db.Campaigns.IgnoreQueryFilters()
                .Where(c => c.Status == CampaignStatus.VerifiedClosed || c.Status == CampaignStatus.ClosedWithExceptions || c.Status == CampaignStatus.ClosedWithoutScope
                    // An open campaign too, when it left something out because of a fact that may have grown old.
                    || db.CampaignInstallations.IgnoreQueryFilters().Any(s => s.CampaignId == c.Id && s.Status == CampaignInstallationStatus.Excluded && s.ExclusionReason == ExclusionReasons.ConditionNotMet))
                .Select(c => c.TenantId).Distinct().ToListAsync(ct);
        }

        var reopened = 0;
        foreach (var tenant in tenants)
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<Identity.TenantScope>().Enter(tenant);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "sweep:campaign-review", null);
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            reopened += await scope.ServiceProvider.GetRequiredService<CampaignClosure>().ReviewAsync(null, ct);
            await tx.CommitAsync(ct);
        }

        return reopened;
    }
}
