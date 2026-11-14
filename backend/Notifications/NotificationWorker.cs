using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace WorkflowApp.Notifications;

/// <summary>
/// The in-process worker (A3): runs passes back to back while work is due and polls every 2 s when idle. Stopping
/// leaves claims to expire, so another pass picks the items up (KTD12).
/// </summary>
public sealed class NotificationWorker(NotificationPump pump, IOptions<NotificationOptions> options, ILogger<NotificationWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            int claimed;
            try
            {
                claimed = await pump.RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // A failed claim (database unavailable) must not stop the worker; try again after the idle delay.
                logger.LogError(exception, "Notification worker pass failed");
                claimed = 0;
            }
            if (claimed == 0)
            {
                try
                {
                    await Task.Delay(options.Value.IdleDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
