using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Notifications;

public enum ProcessOutcome
{
    Done,
    Skipped,
    LostClaim,
    Retrying,
    Failed,
}

/// <summary>Thrown only by the test fault hook, to stand in for a worker process dying mid-item.</summary>
public sealed class InjectedWorkerCrashException() : Exception("Injected crash after the notification committed (test fault hook).");

/// <summary>
/// Delivers one claimed item in one transaction (KTD12): recheck the recipient's membership through MembershipLocks
/// (gone: skipped, R23), insert the notification idempotently on (event, recipient) (R22), and complete the row only
/// while the claim token still matches; otherwise roll everything back. A failure is recorded with backoff, and after
/// the last attempt the row stays failed for an operator (R24).
/// </summary>
public sealed class WorkProcessor(
    AppDbContext db, IServiceScopeFactory scopes, IOptions<NotificationOptions> options, ILogger<WorkProcessor> logger)
{
    public async Task<ProcessOutcome> ProcessAsync(ClaimedWork work, CancellationToken cancellationToken)
    {
        try
        {
            return await DeliverAsync(work, cancellationToken);
        }
        catch (Exception exception) when (exception is not (InjectedWorkerCrashException or OperationCanceledException))
        {
            logger.LogWarning(exception, "Notification work {WorkId} attempt {Attempt} failed", work.Id, work.Attempts);
            return await RecordFailureAsync(work, exception, cancellationToken);
        }
    }

    private async Task<ProcessOutcome> DeliverAsync(ClaimedWork work, CancellationToken cancellationToken)
    {
        // The batch shares one claim deadline, and this item may have waited for the ones before it. Renew the claim
        // (or find it taken over) on its own, before the transaction: holding the work row's lock while waiting for
        // the membership share lock would invert the KTD6 order (memberships first) and could deadlock.
        var renewed = await db.Database.ExecuteSqlAsync($"""
            UPDATE notification_work SET claimed_until = now() + {options.Value.ClaimDuration}
            WHERE id = {work.Id} AND claim_token = {work.ClaimToken}
            """, cancellationToken);
        if (renewed == 0)
        {
            logger.LogWarning("Notification work {WorkId} attempt {Attempt}: claim taken over before delivery started", work.Id, work.Attempts);
            return ProcessOutcome.LostClaim;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var members = await MembershipLocks.ShareMembershipsAsync(db, work.OrgId, [work.RecipientId], cancellationToken);
        if (!members.Contains(work.RecipientId))
        {
            return await CompleteAsync(work, NotificationWorkState.Skipped, transaction, cancellationToken);
        }

        if (options.Value.FaultInjection == NotificationOptions.CrashAfterNotification)
        {
            await InsertNotificationInOwnTransactionAsync(work, cancellationToken);
            throw new InjectedWorkerCrashException();
        }

        await InsertNotificationAsync(db, work, cancellationToken);
        return await CompleteAsync(work, NotificationWorkState.Done, transaction, cancellationToken);
    }

    private async Task<ProcessOutcome> CompleteAsync(
        ClaimedWork work, NotificationWorkState state, IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        var completed = await db.Database.ExecuteSqlAsync($"""
            UPDATE notification_work
            SET state = {StoredEnum.Name(state)}, claim_token = NULL, claimed_until = NULL, updated_at = now()
            WHERE id = {work.Id} AND claim_token = {work.ClaimToken}
            """, cancellationToken);
        if (completed == 0)
        {
            // Another worker took the item over after our claim expired; leave everything to it.
            await transaction.RollbackAsync(cancellationToken);
            logger.LogWarning("Notification work {WorkId} attempt {Attempt}: claim taken over during delivery; rolled back", work.Id, work.Attempts);
            return ProcessOutcome.LostClaim;
        }
        await transaction.CommitAsync(cancellationToken);
        return state == NotificationWorkState.Done ? ProcessOutcome.Done : ProcessOutcome.Skipped;
    }

    private static Task InsertNotificationAsync(AppDbContext context, ClaimedWork work, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync($"""
            INSERT INTO notifications (id, org_id, recipient_id, event_id, ticket_id, created_at)
            SELECT {Guid.CreateVersion7()}, e.org_id, {work.RecipientId}, e.id, e.ticket_id, clock_timestamp()
            FROM activity_events e
            WHERE e.org_id = {work.OrgId} AND e.id = {work.EventId}
            ON CONFLICT (event_id, recipient_id) DO NOTHING
            """, cancellationToken);

    private async Task InsertNotificationInOwnTransactionAsync(ClaimedWork work, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await InsertNotificationAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), work, cancellationToken);
    }

    private async Task<ProcessOutcome> RecordFailureAsync(ClaimedWork work, Exception exception, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var exhausted = work.Attempts >= settings.MaxAttempts;
        var state = exhausted ? NotificationWorkState.Failed : NotificationWorkState.Pending;
        await using var scope = scopes.CreateAsyncScope();
        var updated = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlAsync($"""
            UPDATE notification_work
            SET state = {StoredEnum.Name(state)}, next_attempt_at = now() + {Backoff(work.Attempts, settings)},
                last_error = {Truncate(exception.Message)}, claim_token = NULL, claimed_until = NULL, updated_at = now()
            WHERE id = {work.Id} AND claim_token = {work.ClaimToken}
            """, cancellationToken);
        return updated == 0 ? ProcessOutcome.LostClaim : exhausted ? ProcessOutcome.Failed : ProcessOutcome.Retrying;
    }

    /// <summary><c>min(2^attempts s, MaxBackoff)</c> with ±20% jitter.</summary>
    public static TimeSpan Backoff(int attempts, NotificationOptions settings)
    {
        var seconds = Math.Min(Math.Pow(2, attempts), settings.MaxBackoff.TotalSeconds);
        return TimeSpan.FromSeconds(seconds * (0.8 + Random.Shared.NextDouble() * 0.4));
    }

    private static string Truncate(string message) => message.Length <= 1000 ? message : message[..1000];
}
