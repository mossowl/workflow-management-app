using Microsoft.Extensions.DependencyInjection;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Notifications;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

/// <summary>
/// F5: the worker crashes after committing a notification but before completing its work row. The test-only fault
/// hook (Notifications:FaultInjection) commits the notification separately and then "crashes".
/// </summary>
public sealed class WorkerCrashTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task A_crash_after_the_notification_commits_is_recovered_by_reclaim_with_exactly_one_notification()
    {
        await using (var reset = AppFactory.WithResetEndpoint(database.AppConnectionString))
        {
            await reset.ResetAsync();
        }
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        var ticketsBefore = await TicketsSnapshotAsync();

        await using (var crashing = new AppFactory(database.AppConnectionString,
            new Dictionary<string, string?> { ["Notifications:FaultInjection"] = NotificationOptions.CrashAfterNotification }))
        {
            await Assert.ThrowsAsync<InjectedWorkerCrashException>(
                () => crashing.Services.GetRequiredService<NotificationPump>().RunOnceAsync(TestContext.Current.CancellationToken));
        }
        Assert.Equal([("claimed", 1)], await WorkFixtures.WorkAsync(database));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));

        await using var healthy = new AppFactory(database.AppConnectionString);
        var pump = healthy.Services.GetRequiredService<NotificationPump>();
        Assert.Equal(0, await pump.RunOnceAsync(TestContext.Current.CancellationToken)); // the claim has not expired yet
        await database.ExecuteAsync("UPDATE notification_work SET claimed_until = now() - interval '1 second'");
        Assert.Equal(1, await pump.RunOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal([("done", 2)], await WorkFixtures.WorkAsync(database));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
        Assert.Equal(ticketsBefore, await TicketsSnapshotAsync());
    }

    private Task<string> TicketsSnapshotAsync() =>
        database.ScalarAsync<string>("SELECT coalesce(md5(string_agg(t::text, ',' ORDER BY id)), '') FROM tickets t");
}
