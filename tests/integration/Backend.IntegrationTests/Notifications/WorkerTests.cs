using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Notifications;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

/// <summary>The worker turns committed work into exactly one notification per (event, recipient) (R22–R24, KTD12).</summary>
public sealed class WorkerTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private readonly DatabaseCommandCounter _counter = new();
    private AppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        _factory = new AppFactory(database.AppConnectionString,
            new Dictionary<string, string?> { ["Testing:ResetEndpoint"] = "true" }, _counter.Attach);
        await _factory.ResetAsync();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private NotificationPump Pump => _factory.Services.GetRequiredService<NotificationPump>();

    private WorkProcessor NewProcessor(IServiceScope scope) => scope.ServiceProvider.GetRequiredService<WorkProcessor>();

    [Fact]
    public async Task Pending_work_for_a_current_member_becomes_one_notification_and_the_row_is_done()
    {
        await WorkFixtures.InsertPendingWorkAsync(database, 3, Ben);

        Assert.Equal(3, await Pump.RunOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal([("done", 1), ("done", 1), ("done", 1)], await WorkFixtures.WorkAsync(database));
        Assert.Equal(3L, await database.ScalarAsync<long>($"SELECT count(*) FROM notifications WHERE recipient_id = '{Ben}'"));
        Assert.Equal(0, await Pump.RunOnceAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_recipient_removed_after_the_work_was_written_is_skipped_and_gets_nothing()
    {
        // Covers AE7 and R23.
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        await database.ExecuteAsync($"DELETE FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}'");

        await Pump.RunOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal([("skipped", 1)], await WorkFixtures.WorkAsync(database));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    [Fact]
    public async Task The_recheck_waits_for_a_removal_in_progress_then_skips_through_MembershipLocks()
    {
        // KTD6: the recheck takes the recipient's membership FOR SHARE, so a removal holding it FOR UPDATE wins.
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        await using var removal = await LockHolder.BeginAsync(database);
        await removal.ExecuteAsync($"SELECT 1 FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}' FOR UPDATE");

        var pass = Pump.RunOnceAsync(TestContext.Current.CancellationToken);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Assert.False(pass.IsCompleted, "the worker must wait for the membership lock");
        await removal.ExecuteAsync($"DELETE FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}'");
        await removal.CommitAsync();
        await pass;

        Assert.Equal([("skipped", 1)], await WorkFixtures.WorkAsync(database));
        Assert.Equal(1, _counter.ShareLockStatements); // one attempt, no retry
    }

    [Fact]
    public async Task An_item_that_waits_in_its_batch_renews_its_claim_so_a_second_worker_cannot_take_it()
    {
        // The batch's claim nearly ran out before this item's turn; it then waits on the membership lock.
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        await using var scope = _factory.Services.CreateAsyncScope();
        var work = Assert.Single(await scope.ServiceProvider.GetRequiredService<WorkClaimer>().ClaimAsync(TestContext.Current.CancellationToken));
        await database.ExecuteAsync("UPDATE notification_work SET claimed_until = now() + interval '300 milliseconds'");
        await using var removal = await LockHolder.BeginAsync(database);
        await removal.ExecuteAsync($"SELECT 1 FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}' FOR UPDATE");

        var delivery = NewProcessor(scope).ProcessAsync(work, TestContext.Current.CancellationToken);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        var secondWorker = await Pump.RunOnceAsync(TestContext.Current.CancellationToken);
        await removal.RollbackAsync();

        Assert.Equal(0, secondWorker);
        Assert.Equal(ProcessOutcome.Done, await delivery);
        Assert.Equal([("done", 1)], await WorkFixtures.WorkAsync(database));
    }

    [Fact]
    public async Task A_late_worker_whose_claim_was_taken_over_rolls_back_without_touching_the_row()
    {
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        await using var scope = _factory.Services.CreateAsyncScope();
        var first = Assert.Single(await scope.ServiceProvider.GetRequiredService<WorkClaimer>().ClaimAsync(TestContext.Current.CancellationToken));
        await database.ExecuteAsync("UPDATE notification_work SET claimed_until = now() - interval '1 second'");
        await using var otherScope = _factory.Services.CreateAsyncScope();
        var second = Assert.Single(await otherScope.ServiceProvider.GetRequiredService<WorkClaimer>().ClaimAsync(TestContext.Current.CancellationToken));

        var lateOutcome = await NewProcessor(scope).ProcessAsync(first, TestContext.Current.CancellationToken);

        Assert.Equal(ProcessOutcome.LostClaim, lateOutcome);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        Assert.Equal(second.ClaimToken, await database.ScalarAsync<Guid>("SELECT claim_token FROM notification_work"));
        Assert.Equal(ProcessOutcome.Done, await NewProcessor(otherScope).ProcessAsync(second, TestContext.Current.CancellationToken));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    [Fact]
    public async Task Two_workers_over_200_rows_process_each_row_once()
    {
        await WorkFixtures.InsertPendingWorkAsync(database, 200, Ben);

        await Task.WhenAll(DrainAsync(), DrainAsync());

        var work = await WorkFixtures.WorkAsync(database);
        Assert.Equal(200, work.Count);
        Assert.All(work, row => Assert.Equal(("done", 1), row));
        Assert.Equal(200L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        Assert.Equal(200L, await database.ScalarAsync<long>("SELECT count(DISTINCT (event_id, recipient_id)) FROM notifications"));
    }

    [Fact]
    public async Task An_expired_claim_with_max_attempts_used_becomes_failed_and_is_not_reclaimed()
    {
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        await database.ExecuteAsync("""
            UPDATE notification_work SET state = 'claimed', attempts = 5, claim_token = gen_random_uuid(),
                claimed_until = now() - interval '1 second'
            """);

        Assert.Equal(0, await Pump.RunOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal([("failed", 5)], await WorkFixtures.WorkAsync(database));
        Assert.Equal("claim expired after max attempts", await database.ScalarAsync<string>("SELECT last_error FROM notification_work"));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    [Fact]
    public async Task An_item_that_always_fails_backs_off_then_fails_after_5_attempts_while_others_flow()
    {
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Cy);
        await using (var migrator = database.CreateMigratorContext())
        {
            // DDL cannot take parameters; the only interpolated value is a fixed seed ID.
            var ddl = $"""
                CREATE FUNCTION fail_for_cy() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.recipient_id = '{Cy}' THEN RAISE EXCEPTION 'simulated delivery failure'; END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER notifications_fail_for_cy BEFORE INSERT ON notifications FOR EACH ROW EXECUTE FUNCTION fail_for_cy();
                """;
            await migrator.Database.ExecuteSqlRawAsync(ddl, TestContext.Current.CancellationToken);
        }
        try
        {
            var delays = new List<double>();
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben); // other work keeps arriving
                await database.ExecuteAsync($"UPDATE notification_work SET next_attempt_at = now() WHERE recipient_id = '{Cy}' AND state = 'pending'");
                await Pump.RunOnceAsync(TestContext.Current.CancellationToken);
                if (attempt < 5)
                {
                    delays.Add(await database.ScalarAsync<double>(
                        $"SELECT extract(epoch FROM next_attempt_at - updated_at)::float8 FROM notification_work WHERE recipient_id = '{Cy}'"));
                }
            }

            Assert.Equal(delays.Order(), delays); // backoff grows: about 2, 4, 8, 16 s with ±20% jitter
            Assert.InRange(delays[0], 1.6, 2.4);
            Assert.Equal(("failed", 5), (await database.RowsAsync($"SELECT state, attempts FROM notification_work WHERE recipient_id = '{Cy}'",
                r => (r.GetString(0), r.GetInt32(1))))[0]);
            Assert.Contains("simulated delivery failure", await database.ScalarAsync<string>($"SELECT last_error FROM notification_work WHERE recipient_id = '{Cy}'"));
            Assert.Equal(5L, await database.ScalarAsync<long>($"SELECT count(*) FROM notifications WHERE recipient_id = '{Ben}'"));
        }
        finally
        {
            await using var migrator = database.CreateMigratorContext();
            await migrator.Database.ExecuteSqlRawAsync(
                "DROP TRIGGER notifications_fail_for_cy ON notifications; DROP FUNCTION fail_for_cy();", TestContext.Current.CancellationToken);
        }
    }

    private Task DrainAsync() => WorkFixtures.DrainAsync(_factory);
}
