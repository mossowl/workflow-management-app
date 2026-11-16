using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Migrations;

/// <summary>
/// KTD14: data written under the M2 schema survives every later migration field for field. The fixture database is
/// taken back down to <c>M2Baseline</c> (which also exercises the later migrations' Down steps), filled the way an M2
/// deployment would hold it, then migrated to head.
/// </summary>
public sealed class PriorSchemaTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private const string Baseline = "M2Baseline";

    [Fact]
    public async Task Tickets_comments_and_activity_written_at_M2Baseline_are_unchanged_after_migrating_to_head()
    {
        await using (var migrator = database.CreateMigratorContext())
        {
            await migrator.GetService<IMigrator>().MigrateAsync(Baseline, TestContext.Current.CancellationToken);
            var applied = await migrator.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken);
            Assert.EndsWith(Baseline, applied.Last());
        }
        await database.SeedAsync();
        await database.ExecuteAsync($"""
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
            SELECT md5('prior-ticket-' || n)::uuid, '{Acme}', 'Prior ' || n, repeat('d', n), (ARRAY['open', 'in_progress', 'resolved'])[1 + n % 3],
                   CASE WHEN n % 2 = 0 THEN '{Ben}'::uuid END, '{Ada}', n, timestamptz '2026-10-01 12:00:00.123456Z' + n * interval '1 minute',
                   timestamptz '2026-10-02 08:30:00.654321Z'
            FROM generate_series(1, 30) AS n;
            INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
            SELECT md5('prior-event-' || n)::uuid, '{Acme}', md5('prior-ticket-' || n)::uuid, '{Ada}', 'created', jsonb_build_object(),
                   timestamptz '2026-10-01 12:00:00.123456Z' + n * interval '1 minute'
            FROM generate_series(1, 30) AS n;
            INSERT INTO comments (id, org_id, ticket_id, author_id, body, created_at)
            SELECT md5('prior-comment-' || n)::uuid, '{Acme}', md5('prior-ticket-' || (1 + n % 30))::uuid, '{Ben}', 'Comment ' || n || ' – ünïcode',
                   timestamptz '2026-10-03 09:00:00.000001Z' + n * interval '1 second'
            FROM generate_series(1, 60) AS n;
            """);
        var before = await SnapshotAsync();

        await using (var migrator = database.CreateMigratorContext())
        {
            await migrator.Database.MigrateAsync(TestContext.Current.CancellationToken);
            Assert.Empty(await migrator.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
        }

        var after = await SnapshotAsync();
        Assert.Equal(30, before["tickets"].Count);
        Assert.Equal(60, before["comments"].Count);
        Assert.Equal(before, after);
    }

    /// <summary>Every row of each table as JSON, so any changed field, type or precision shows up.</summary>
    private async Task<Dictionary<string, List<string>>> SnapshotAsync()
    {
        var snapshot = new Dictionary<string, List<string>>();
        foreach (var table in new[] { "tickets", "comments", "activity_events", "memberships", "organizations" })
        {
            snapshot[table] = await database.RowsAsync($"SELECT row_to_json(t)::text FROM {table} t ORDER BY 1", r => r.GetString(0));
        }
        return snapshot;
    }
}
