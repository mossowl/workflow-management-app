using Microsoft.Extensions.DependencyInjection;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Notifications;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

/// <summary>Seeds Acme tickets with one "assigned" event each and a pending work row per event for a recipient.</summary>
public static class WorkFixtures
{
    public static async Task InsertPendingWorkAsync(TestDatabase database, int count, Guid recipient)
    {
        await database.ExecuteAsync($"""
            WITH t AS (
                INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
                SELECT gen_random_uuid(), '{Acme}', 'Work ' || n, '', 'open', NULL, '{Ada}', 1, now(), now()
                FROM generate_series(1, {count}) AS n
                RETURNING id
            ), e AS (
                INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
                SELECT gen_random_uuid(), '{Acme}', t.id, '{Ada}', 'assigned', jsonb_build_object('assigneeId', '{recipient}'), now()
                FROM t
                RETURNING id
            )
            INSERT INTO notification_work (id, org_id, event_id, recipient_id, state, attempts, next_attempt_at, created_at, updated_at)
            SELECT gen_random_uuid(), '{Acme}', e.id, '{recipient}', 'pending', 0, now(), now(), now() FROM e;
            """);
    }

    public static Task<List<(string State, int Attempts)>> WorkAsync(TestDatabase database) =>
        database.RowsAsync("SELECT state, attempts FROM notification_work ORDER BY created_at, id", r => (r.GetString(0), r.GetInt32(1)));

    public static Task<long> CountAsync(TestDatabase database, string sql) => database.ScalarAsync<long>(sql);

    /// <summary>Runs worker passes until nothing is due.</summary>
    public static async Task DrainAsync(AppFactory factory)
    {
        var pump = factory.Services.GetRequiredService<NotificationPump>();
        while (await pump.RunOnceAsync(TestContext.Current.CancellationToken) > 0)
        {
        }
    }
}
