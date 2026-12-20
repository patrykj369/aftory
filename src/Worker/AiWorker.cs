// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Ai;

namespace Aftory.Worker;

/// <summary>
/// Runs AI tasks (PSCP-093, docs/71 §3) in their own loops, apart from the main loop, so a slow or failing model never
/// holds up correlation, alerts or sending. <see cref="AiOptions.MaxConcurrent"/> loops each take one task at a time;
/// with AI switched off the loops only mark waiting tasks unavailable. Once an hour, tasks past retention are deleted.
/// </summary>
internal sealed partial class AiWorker(AiTaskRunner runner, AiOptions options, ILogger<AiWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loops = Enumerable.Range(0, Math.Max(1, options.MaxConcurrent)).Select(_ => LoopAsync(stoppingToken)).ToList();
        loops.Add(PurgeAsync(stoppingToken));
        return Task.WhenAll(loops);
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try
            {
                while (await runner.RunDueAsync(1, ct) > 0)
                {
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task PurgeAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await runner.PurgeExpiredAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(ct));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "AI task loop failed; retrying shortly")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
