using WorkflowApp.Persistence.Sessions;

namespace WorkflowApp.Api.Auth;

/// <summary>Hourly deletion of expired sessions that were never presented again (see PostgresTicketStore).</summary>
public sealed class SessionPurgeService(PostgresTicketStore store, TimeProvider clock, ILogger<SessionPurgeService> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var purged = await store.PurgeExpiredAsync(stoppingToken);
                logger.LogInformation("Purged {Count} expired sessions", purged);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The next tick retries; a failed purge must not stop the host.
                logger.LogError(exception, "Purging expired sessions failed");
            }
        }
    }
}
