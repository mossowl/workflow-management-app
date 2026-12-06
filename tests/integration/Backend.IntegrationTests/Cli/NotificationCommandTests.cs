using WorkflowApp.Api.Cli;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Backend.IntegrationTests.Notifications;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Cli;

/// <summary>Operator commands for exhausted work (R24, KTD13): inspect, then replay; nothing else replays.</summary>
public sealed class NotificationCommandTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private static readonly SemaphoreSlim ConsoleLock = new(1, 1);

    public async ValueTask InitializeAsync()
    {
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        await factory.ResetAsync();
        await WorkFixtures.InsertPendingWorkAsync(database, 2, Ben);
        await database.ExecuteAsync("""
            UPDATE notification_work SET state = 'failed', attempts = 5, last_error = 'simulated delivery failure'
            WHERE id = (SELECT min(id::text)::uuid FROM notification_work)
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task List_shows_failed_work_with_its_error()
    {
        var failedId = await database.ScalarAsync<Guid>("SELECT id FROM notification_work WHERE state = 'failed'");

        var (exit, output) = await RunAsync("notifications", "list", "--state", "failed");

        Assert.Equal(0, exit);
        Assert.Contains(failedId.ToString(), output, StringComparison.Ordinal);
        Assert.Contains("simulated delivery failure", output, StringComparison.Ordinal);
        Assert.Equal(["failed"], States(output));
    }

    [Fact]
    public async Task List_accepts_the_name_equals_value_form()
    {
        var (exit, output) = await RunAsync("notifications", "list", "--state=pending");

        Assert.Equal(0, exit);
        Assert.Equal(["pending"], States(output));
    }

    [Fact]
    public async Task Replay_with_org_equals_value_touches_only_that_organization()
    {
        await database.ExecuteAsync("UPDATE notification_work SET state = 'failed', attempts = 5");

        var (exit, output) = await RunAsync("notifications", "replay", "--all-failed", $"--org={Globex}");

        Assert.Equal(0, exit);
        Assert.Contains("Replayed 0", output, StringComparison.Ordinal);
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM notification_work WHERE state = 'failed'"));

        (exit, output) = await RunAsync("notifications", "replay", "--all-failed", $"--org={Acme}");

        Assert.Equal(0, exit);
        Assert.Contains("Replayed 2", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Replay_by_id_moves_failed_work_back_to_pending_and_the_next_pass_delivers_it()
    {
        var failedId = await database.ScalarAsync<Guid>("SELECT id FROM notification_work WHERE state = 'failed'");

        var (exit, output) = await RunAsync("notifications", "replay", "--id", failedId.ToString());

        Assert.Equal(0, exit);
        Assert.Contains("Replayed 1", output, StringComparison.Ordinal);
        Assert.Equal(("pending", 0, "simulated delivery failure"), (await database.RowsAsync(
            $"SELECT state, attempts, last_error FROM notification_work WHERE id = '{failedId}'",
            r => (r.GetString(0), r.GetInt32(1), r.GetString(2))))[0]);

        await using var factory = new AppFactory(database.AppConnectionString);
        await WorkFixtures.DrainAsync(factory);
        Assert.Equal("done", await database.ScalarAsync<string>($"SELECT state FROM notification_work WHERE id = '{failedId}'"));
    }

    [Fact]
    public async Task Replay_all_failed_in_an_organization_touches_only_failed_rows_there()
    {
        await database.ExecuteAsync("UPDATE notification_work SET state = 'failed', attempts = 5");

        var (exit, output) = await RunAsync("notifications", "replay", "--all-failed", "--org", Globex.ToString());
        Assert.Equal(0, exit);
        Assert.Contains("Replayed 0", output, StringComparison.Ordinal);

        (exit, output) = await RunAsync("notifications", "replay", "--all-failed", "--org", Acme.ToString());
        Assert.Equal(0, exit);
        Assert.Contains("Replayed 2", output, StringComparison.Ordinal);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notification_work WHERE state = 'failed'"));
    }

    [Fact]
    public async Task Replaying_work_that_is_not_failed_changes_nothing_and_exits_non_zero()
    {
        var pendingId = await database.ScalarAsync<Guid>("SELECT id FROM notification_work WHERE state = 'pending'");

        var (exit, _) = await RunAsync("notifications", "replay", "--id", pendingId.ToString());

        Assert.NotEqual(0, exit);
        Assert.Equal("pending", await database.ScalarAsync<string>($"SELECT state FROM notification_work WHERE id = '{pendingId}'"));
    }

    [Theory]
    [InlineData("--all-failed", "--org", "acme")]
    [InlineData("--all-failed", "--org=acme")]
    [InlineData("--id", "not-an-id", "--all-failed")]
    [InlineData("--all-failed", "--orgs", "0199a000-0000-7000-8000-000000000002")]
    [InlineData("--all-failed", "0199a000-0000-7000-8000-000000000002")]
    [InlineData("--all-failed", "--org", "0199a000-0000-7000-8000-000000000001", "--org", "0199a000-0000-7000-8000-000000000002")]
    [InlineData("--all-failed=false")]
    public async Task A_mistyped_or_unknown_option_replays_nothing(params string[] filter)
    {
        await database.ExecuteAsync("UPDATE notification_work SET state = 'failed', attempts = 5");

        var (exit, _) = await RunAsync(["notifications", "replay", .. filter]);

        Assert.Equal(2, exit);
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM notification_work WHERE state = 'failed'"));
    }

    /// <summary>The distinct states in a <c>list</c> output: every line between the header and the summary.</summary>
    private static string[] States(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return [.. lines[1..^1].Select(line => line.Split('\t')[1]).Distinct()];
    }

    private async Task<(int Exit, string Output)> RunAsync(params string[] args)
    {
        await ConsoleLock.WaitAsync();
        var original = Console.Out;
        var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            var exit = await CliEntry.RunAsync([.. args, $"--ConnectionStrings:Workflow={database.AppConnectionString}"]);
            return (exit, output.ToString());
        }
        finally
        {
            Console.SetOut(original);
            ConsoleLock.Release();
        }
    }
}
