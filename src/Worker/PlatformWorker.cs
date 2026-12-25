// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;

namespace Aftory.Worker;

/// <summary>
/// Delivers outbox events and runs due jobs. Several worker processes can run side by side (PSCP-082, docs/48 §5):
/// claims use row locks and leases, so each message and job is taken by one worker at a time; evaluations lock their
/// nodes and installations, and each periodic task below runs in one worker at a time (<see cref="WorkerLocks"/>).
/// Polls quickly while there is work and backs off to the idle interval when there is none. Every few minutes it also
/// reviews closed campaigns, which catches expiries that no event announces (FR-064), and evaluates the fleet again,
/// because observations expire and deadlines pass without an event (FR-026), and queues fleet report snapshots whose
/// schedule is due (FR-029), announces alerts and expiring results to the organisations' webhooks (PSCP-086), and queues
/// advisory correlation for organisations with new advisories or SBOM revisions (PSCP-090). Fetching advisories runs in
/// <see cref="AdvisoryWorker"/>, so a long first download never holds up this loop.
/// </summary>
internal sealed partial class PlatformWorker(
    OutboxDispatcher outbox,
    JobRunner jobs,
    CampaignReviewSweep campaigns,
    FleetSweep fleet,
    RetentionSweep retention,
    FleetReportScheduler reports,
    DependencyTrackScheduler dependencyTrack,
    DependencyTrackOptions dependencyTrackOptions,
    JiraScheduler jira,
    JiraOptions jiraOptions,
    WebhookSweep webhooks,
    WebhookOptions webhookOptions,
    AdvisoryCorrelationScheduler advisories,
    AdvisoryOptions advisoryOptions,
    AlertDeadlineSweep deadlines,
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    ILogger<PlatformWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromSeconds(configuration.GetValue("Worker:IdlePollSeconds", 2.0));
        var reviewEvery = TimeSpan.FromMinutes(configuration.GetValue("Worker:CampaignReviewMinutes", 5.0));
        var nextReview = DateTimeOffset.UtcNow;
        var fleetEvery = TimeSpan.FromMinutes(configuration.GetValue("Worker:FleetSweepMinutes", 15.0));
        var nextFleet = DateTimeOffset.UtcNow;
        var reportsEvery = TimeSpan.FromMinutes(configuration.GetValue("Worker:ReportSchedulerMinutes", 1.0));
        var nextReports = DateTimeOffset.UtcNow;
        var retentionEvery = TimeSpan.FromHours(configuration.GetValue("Worker:RetentionHours", 24.0));
        var nextRetention = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(10);
        var syncEvery = TimeSpan.FromMinutes(dependencyTrackOptions.SchedulerMinutes);
        var nextSync = DateTimeOffset.UtcNow;
        var jiraEvery = TimeSpan.FromMinutes(jiraOptions.SchedulerMinutes);
        var nextJira = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1);
        var webhooksEvery = TimeSpan.FromMinutes(webhookOptions.SweepMinutes);
        var nextWebhooks = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(1);
        var advisoriesEvery = TimeSpan.FromMinutes(Math.Max(0.1, advisoryOptions.CorrelationSchedulerMinutes));
        var nextAdvisories = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
        var deadlinesEvery = TimeSpan.FromMinutes(configuration.GetValue("Worker:AlertDeadlineMinutes", 5.0));
        var nextDeadlines = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(45);
        LogStarted(logger, jobs.WorkerId);

        var alive = WorkerAlive.PathOf(configuration);
        var roleChecked = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            // Production does no work as a role that escapes row-level security (docs/17 §2). The probe file stays
            // untouched meanwhile, so the container turns unhealthy and the install or upgrade stops with the reason logged.
            if (!roleChecked && !await RoleAcceptedAsync(stoppingToken))
            {
                await Task.Delay(idle * 5, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
                continue;
            }

            roleChecked = true;
            WorkerAlive.Touch(alive);
            var worked = 0;
            try
            {
                worked += await outbox.DispatchAsync(50, stoppingToken);
                worked += await jobs.RunDueAsync(20, stoppingToken);
                if (DateTimeOffset.UtcNow >= nextReview)
                {
                    nextReview = DateTimeOffset.UtcNow + reviewEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.CampaignReview, () => campaigns.SweepAsync(stoppingToken), stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextFleet)
                {
                    nextFleet = DateTimeOffset.UtcNow + fleetEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.FleetSweep, () => fleet.SweepAsync(stoppingToken), stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextReports)
                {
                    nextReports = DateTimeOffset.UtcNow + reportsEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.ReportSchedule, async () => worked += await reports.EnqueueDueAsync(stoppingToken),
                        stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextRetention)
                {
                    nextRetention = DateTimeOffset.UtcNow + retentionEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.Retention, () => retention.SweepAsync(stoppingToken), stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextSync)
                {
                    nextSync = DateTimeOffset.UtcNow + syncEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.DependencyTrackSchedule, () => dependencyTrack.EnqueueDueAsync(stoppingToken),
                        stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextJira)
                {
                    nextJira = DateTimeOffset.UtcNow + jiraEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.JiraSchedule, () => jira.EnqueueDueAsync(stoppingToken), stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextWebhooks)
                {
                    nextWebhooks = DateTimeOffset.UtcNow + webhooksEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.WebhookSweep, async () => worked += await webhooks.SweepAsync(stoppingToken),
                        stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextAdvisories)
                {
                    nextAdvisories = DateTimeOffset.UtcNow + advisoriesEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.AdvisoryCorrelation, async () => worked += await advisories.EnqueueDueAsync(stoppingToken),
                        stoppingToken);
                }

                if (DateTimeOffset.UtcNow >= nextDeadlines)
                {
                    nextDeadlines = DateTimeOffset.UtcNow + deadlinesEvery;
                    await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.AlertDeadlines, async () => worked += await deadlines.SweepAsync(stoppingToken), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Database outage and the like: keep the process alive and try again after the idle delay.
                LogLoopFailed(logger, ex);
            }

            if (worked == 0)
            {
                await Task.Delay(idle, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    private async Task<bool> RoleAcceptedAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var problem = await ProductionGuards.RoleProblemAsync(scope.ServiceProvider.GetRequiredService<AftoryDbContext>(), ct);
            if (problem is null)
            {
                return true;
            }

            if (environment.IsProduction())
            {
                LogRoleRefused(logger, problem);
                return false;
            }

            LogRoleWarning(logger, problem);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogLoopFailed(logger, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Worker refuses to run: {Problem}")]
    private static partial void LogRoleRefused(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Problem} Allowed outside Production only.")]
    private static partial void LogRoleWarning(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform worker {WorkerId} started")]
    private static partial void LogStarted(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker loop failed; retrying after the idle delay")]
    private static partial void LogLoopFailed(ILogger logger, Exception ex);
}
