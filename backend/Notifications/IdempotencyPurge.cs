using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WorkflowApp.Application.Idempotency;
using WorkflowApp.Persistence;

namespace WorkflowApp.Notifications;

/// <summary>Hourly deletion of idempotency records past their 24-hour retention (KTD9), in the worker's host.</summary>
public sealed class IdempotencyPurge(IServiceScopeFactory scopes, TimeProvider clock, ILogger<IdempotencyPurge> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken)
    {
        var expiredBefore = clock.GetUtcNow() - IdempotencyGate.Retention;
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().IdempotencyRecords
            .Where(r => r.CreatedAt < expiredBefore)
            .ExecuteDeleteAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                logger.LogInformation("Purged {Count} expired idempotency records", await PurgeExpiredAsync(stoppingToken));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Purging idempotency records failed");
            }
        }
    }
}
