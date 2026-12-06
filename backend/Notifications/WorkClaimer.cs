using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkflowApp.Persistence;

namespace WorkflowApp.Notifications;

/// <summary>One claimed work row. The claim token fences every later write: a worker whose claim was taken over loses.</summary>
public sealed record ClaimedWork(Guid Id, Guid OrgId, Guid EventId, Guid RecipientId, Guid ClaimToken, int Attempts);

/// <summary>
/// Claims due work with SKIP LOCKED, on database time (KTD12): pending rows whose next attempt is due, and claimed rows
/// whose claim expired (a crashed worker). An expired claim that already used every attempt becomes failed instead of
/// being claimed again, so a crash-looping item cannot be retried forever.
/// </summary>
public sealed class WorkClaimer(AppDbContext db, IOptions<NotificationOptions> options)
{
    public const string ClaimExpiredAfterMaxAttempts = "claim expired after max attempts";

    public async Task<List<ClaimedWork>> ClaimAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        await db.Database.ExecuteSqlAsync($"""
            UPDATE notification_work
            SET state = 'failed', last_error = {ClaimExpiredAfterMaxAttempts}, claim_token = NULL, claimed_until = NULL, updated_at = now()
            WHERE state = 'claimed' AND claimed_until < now() AND attempts >= {settings.MaxAttempts}
            """, cancellationToken);

        return await db.Database.SqlQuery<ClaimedWork>($"""
            UPDATE notification_work AS w
            SET state = 'claimed', attempts = w.attempts + 1, claim_token = gen_random_uuid(),
                claimed_until = now() + {settings.ClaimDuration}, updated_at = now()
            FROM (
                SELECT id FROM notification_work
                WHERE (state = 'pending' AND next_attempt_at <= now())
                   OR (state = 'claimed' AND claimed_until < now() AND attempts < {settings.MaxAttempts})
                ORDER BY next_attempt_at, id
                LIMIT {settings.BatchSize}
                FOR UPDATE SKIP LOCKED
            ) AS due
            WHERE w.id = due.id
            RETURNING w.id AS "Id", w.org_id AS "OrgId", w.event_id AS "EventId", w.recipient_id AS "RecipientId",
                      w.claim_token AS "ClaimToken", w.attempts AS "Attempts"
            """).ToListAsync(cancellationToken);
    }
}
