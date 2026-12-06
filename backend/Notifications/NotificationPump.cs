using Microsoft.Extensions.DependencyInjection;

namespace WorkflowApp.Notifications;

/// <summary>One worker pass: claim a batch, then deliver each item in its own scope and transaction.</summary>
public sealed class NotificationPump(IServiceScopeFactory scopes)
{
    /// <summary>Returns how many items were claimed (0 when nothing was due).</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        List<ClaimedWork> claimed;
        await using (var scope = scopes.CreateAsyncScope())
        {
            claimed = await scope.ServiceProvider.GetRequiredService<WorkClaimer>().ClaimAsync(cancellationToken);
        }
        foreach (var work in claimed)
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<WorkProcessor>().ProcessAsync(work, cancellationToken);
        }
        return claimed.Count;
    }
}
