// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;

namespace Aftory.Worker;

/// <summary>
/// Placeholder loop proving the worker process runs next to the API and reaches the database.
/// The durable PostgreSQL queue, outbox, leases and retries arrive with PSCP-006.
/// </summary>
internal sealed partial class HeartbeatService(
    IServiceScopeFactory scopeFactory,
    IClock clock,
    IConfiguration configuration,
    ILogger<HeartbeatService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(configuration.GetValue("Worker:HeartbeatSeconds", 30));
        using var timer = new PeriodicTimer(interval);

        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
                var reachable = await db.Database.CanConnectAsync(stoppingToken);
                LogHeartbeat(logger, clock.UtcNow, reachable);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailure(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Worker heartbeat at {At}; database reachable: {Reachable}")]
    private static partial void LogHeartbeat(ILogger logger, DateTimeOffset at, bool reachable);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker heartbeat failed")]
    private static partial void LogFailure(ILogger logger, Exception ex);
}
