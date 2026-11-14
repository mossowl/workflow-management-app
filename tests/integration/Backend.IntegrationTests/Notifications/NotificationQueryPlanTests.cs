using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using WorkflowApp.Application.Notifications;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Notifications;
using WorkflowApp.Persistence;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

/// <summary>
/// The reader's list and unread count, and the worker's claim, use their M4 indexes (see <see cref="ExplainInterceptor"/>).
/// </summary>
public sealed class NotificationQueryPlanTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await database.EnsureSeededAsync();
        if (await database.ScalarAsync<long>("SELECT count(*) FROM notification_work") > 0)
        {
            return;
        }
        // 2,000 delivered items with a notification each, 5% unread; then 20 pending items. Done rows are kept forever,
        // so the claim must not scan them.
        await WorkFixtures.InsertPendingWorkAsync(database, 2000, Ben);
        await database.ExecuteAsync($"""
            INSERT INTO notifications (id, org_id, recipient_id, event_id, ticket_id, created_at, read_at)
            SELECT gen_random_uuid(), w.org_id, w.recipient_id, w.event_id, e.ticket_id, now() - n * interval '1 minute',
                   CASE WHEN n % 20 = 0 THEN NULL ELSE now() END
            FROM (SELECT *, row_number() OVER (ORDER BY id) AS n FROM notification_work) AS w
            JOIN activity_events e ON e.id = w.event_id;
            UPDATE notification_work SET state = 'done';
            """);
        await WorkFixtures.InsertPendingWorkAsync(database, 20, Ben);
        // Statistics need the table owner; the app role's ANALYZE would be skipped.
        await using var migrator = database.CreateMigratorContext();
        await migrator.Database.ExecuteSqlRawAsync("ANALYZE notifications; ANALYZE notification_work");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_list_scans_the_reader_index_without_sorting()
    {
        var (db, explain) = Explaining("FROM notifications");
        await using (db)
        {
            var result = await new NotificationQueries(db, new FakeTimeProvider()).ListAsync(Acme, Ben, null, TestContext.Current.CancellationToken);
            Assert.Null(result.Problem);
        }

        Assert.True(explain.Plan!.Contains("\"IX_notifications_org_id_recipient_id_created_at_id\"", StringComparison.Ordinal), explain.Plan);
        Assert.DoesNotContain("\"Sort\"", explain.Plan);
    }

    [Fact]
    public async Task The_unread_count_uses_the_partial_unread_index()
    {
        var (db, explain) = Explaining("FROM notifications");
        await using (db)
        {
            Assert.Equal(100, await new NotificationQueries(db, new FakeTimeProvider()).UnreadCountAsync(Acme, Ben, TestContext.Current.CancellationToken));
        }

        Assert.True(explain.Plan!.Contains("\"IX_notifications_unread\"", StringComparison.Ordinal), explain.Plan);
    }

    [Fact]
    public async Task The_claim_uses_the_partial_work_indexes()
    {
        var (db, explain) = Explaining("FOR UPDATE SKIP LOCKED");
        await using (db)
        {
            await new WorkClaimer(db, Options.Create(new NotificationOptions())).ClaimAsync(TestContext.Current.CancellationToken);
        }

        Assert.True(explain.Plan!.Contains("\"IX_notification_work_due\"", StringComparison.Ordinal), explain.Plan);
        Assert.True(explain.Plan.Contains("\"IX_notification_work_claimed_until\"", StringComparison.Ordinal), explain.Plan);
    }

    private (AppDbContext Db, ExplainInterceptor Explain) Explaining(string marker)
    {
        var explain = new ExplainInterceptor(marker);
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(database.AppConnectionString)
            .AddInterceptors(explain)
            .Options);
        return (db, explain);
    }
}
