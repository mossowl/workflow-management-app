using Microsoft.EntityFrameworkCore;

namespace WorkflowApp.Persistence.Seed;

/// <summary>
/// <c>seed --perf n</c> (KTD19): n tickets split evenly across Acme and Globex, on top of the demo seed. The data is a
/// pure function of n and the demo memberships: IDs are md5 hashes of the ticket number, timestamps count from a
/// fixed instant, and statuses, assignees (the organization's members, administrator first, then by user ID) and
/// comments follow the number. Every run, and a run on a fresh database, produces the same rows. Existing rows are
/// kept (ON CONFLICT DO NOTHING), so running it again adds nothing.
/// </summary>
public sealed class PerfSeed(AppDbContext db)
{
    // One statement writes up to 10,000 tickets with their events and comments; the request bound of 30 s
    // (PersistenceSetup) is for requests, not for this operator command.
    private const string OperatorStatementTimeout = "SET LOCAL statement_timeout = '10min'";

    /// <summary>Returns the total number of tickets afterwards.</summary>
    /// <exception cref="InvalidOperationException">Not all n perf tickets exist afterwards (no demo memberships).</exception>
    public async Task<int> RunAsync(int tickets, CancellationToken cancellationToken = default)
    {
        var (acme, globex) = (DemoSeed.OrganizationIds[0], DemoSeed.OrganizationIds[1]);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(OperatorStatementTimeout, cancellationToken);
        await db.Database.ExecuteSqlAsync($"""
            WITH members AS (
                -- Slot 0 is the administrator (the creator of every ticket), then the members by user ID.
                SELECT org_id, user_id, (row_number() OVER (PARTITION BY org_id ORDER BY (role <> 'admin'), user_id) - 1)::int AS slot
                FROM memberships WHERE org_id IN ({acme}, {globex})
            ), plan AS (
                SELECT n,
                       md5('perf-ticket-' || n)::uuid AS id,
                       CASE WHEN n % 2 = 0 THEN {acme} ELSE {globex} END AS org_id,
                       CASE WHEN n % 20 < 3 THEN 'open' WHEN n % 20 < 8 THEN 'in_progress' ELSE 'resolved' END AS status,
                       n % 4 AS assignee_slot, -- slot 3: unassigned
                       timestamptz '2026-01-01 00:00:00Z' + n * interval '37 seconds' AS created_at
                FROM generate_series(1, {tickets}) AS n
            ), inserted AS (
                INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
                SELECT p.id, p.org_id, 'Perf ticket ' || p.n, 'Generated for performance measurement, ticket ' || p.n || '.',
                       p.status, a.user_id, c.user_id, 1, p.created_at, p.created_at
                FROM plan p
                JOIN members c ON c.org_id = p.org_id AND c.slot = 0
                LEFT JOIN members a ON a.org_id = p.org_id AND a.slot = p.assignee_slot
                ON CONFLICT (id) DO NOTHING
                RETURNING id
            ), created AS (
                INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
                SELECT md5('perf-created-' || p.n)::uuid, p.org_id, p.id, c.user_id, 'created', jsonb_build_object(), p.created_at
                FROM plan p JOIN members c ON c.org_id = p.org_id AND c.slot = 0
                ON CONFLICT (id) DO NOTHING
            ), assigned AS (
                INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
                SELECT md5('perf-assigned-' || p.n)::uuid, p.org_id, p.id, c.user_id, 'assigned',
                       jsonb_build_object('assigneeId', a.user_id, 'previousAssigneeId', NULL), p.created_at
                FROM plan p
                JOIN members c ON c.org_id = p.org_id AND c.slot = 0
                JOIN members a ON a.org_id = p.org_id AND a.slot = p.assignee_slot
                ON CONFLICT (id) DO NOTHING
            ), comment_plan AS (
                -- Every fifth ticket has three comments, one minute apart, from its organization's members in turn.
                SELECT p.n, k, p.id AS ticket_id, p.org_id, md5('perf-comment-' || p.n || '-' || k)::uuid AS id,
                       w.user_id AS author_id, p.created_at + k * interval '1 minute' AS created_at
                FROM plan p CROSS JOIN generate_series(1, 3) AS k
                JOIN members w ON w.org_id = p.org_id AND w.slot = k - 1
                WHERE p.n % 5 = 0
            ), comments_written AS (
                INSERT INTO comments (id, org_id, ticket_id, author_id, body, created_at)
                SELECT id, org_id, ticket_id, author_id, 'Perf comment ' || k || ' on ticket ' || n || '.', created_at FROM comment_plan
                ON CONFLICT (id) DO NOTHING
            )
            INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
            SELECT md5('perf-commented-' || n || '-' || k)::uuid, org_id, ticket_id, author_id, 'commented',
                   jsonb_build_object('commentId', id), created_at
            FROM comment_plan
            ON CONFLICT (id) DO NOTHING
            """, cancellationToken);
        // Without the demo memberships the joins above insert nothing, silently; refuse that outcome.
        var present = await db.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM tickets
            WHERE id IN (SELECT md5('perf-ticket-' || n)::uuid FROM generate_series(1, {tickets}) AS n)
            """).SingleAsync(cancellationToken);
        if (present != tickets)
        {
            throw new InvalidOperationException(
                $"seed --perf found {present} of {tickets} perf tickets afterwards; are the demo organizations and memberships seeded?");
        }
        var count = await db.Tickets.CountAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return count;
    }
}
