using WorkflowApp.Api.Cli;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Persistence;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Seed;

/// <summary><c>seed --perf n</c> (KTD19): a fixed-seed dataset across both organizations, safe to run again.</summary>
public sealed class PerfSeedTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private const string Fingerprint = """
        SELECT md5(string_agg(x, ',' ORDER BY x)) FROM (
            SELECT row_to_json(t)::text AS x FROM tickets t
            UNION ALL SELECT row_to_json(c)::text FROM comments c
            UNION ALL SELECT row_to_json(e)::text FROM activity_events e) rows
        """;

    [Fact]
    public async Task Perf_seed_builds_the_same_dataset_every_time_and_a_second_run_adds_nothing()
    {
        Assert.Equal(0, await RunAsync("seed", "--perf", "300"));

        Assert.Equal(300L, await database.ScalarAsync<long>("SELECT count(*) FROM tickets"));
        Assert.Equal(150L, await database.ScalarAsync<long>($"SELECT count(*) FROM tickets WHERE org_id = '{Acme}'"));
        Assert.Equal(150L, await database.ScalarAsync<long>($"SELECT count(*) FROM tickets WHERE org_id = '{Globex}'"));
        Assert.Equal(3L, await database.ScalarAsync<long>("SELECT count(DISTINCT status) FROM tickets"));
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM tickets WHERE assignee_id IS NULL") > 0);
        Assert.True(await database.ScalarAsync<long>("SELECT count(*) FROM comments") > 0);
        // Every ticket has its "created" event, and every comment its "commented" event, as the API would write.
        Assert.Equal(300L, await database.ScalarAsync<long>("SELECT count(*) FROM activity_events WHERE kind = 'created'"));
        Assert.Equal(
            await database.ScalarAsync<long>("SELECT count(*) FROM comments"),
            await database.ScalarAsync<long>("SELECT count(*) FROM activity_events WHERE kind = 'commented'"));
        // Assignees are current members of the ticket's organization (the composite foreign key would reject others).
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM tickets t WHERE t.assignee_id IS NOT NULL
            AND NOT EXISTS (SELECT 1 FROM memberships m WHERE m.org_id = t.org_id AND m.user_id = t.assignee_id)
            """));
        var first = await database.ScalarAsync<string>(Fingerprint);

        Assert.Equal(0, await RunAsync("seed", "--perf", "300"));
        Assert.Equal(300L, await database.ScalarAsync<long>("SELECT count(*) FROM tickets"));
        Assert.Equal(first, await database.ScalarAsync<string>(Fingerprint));

        await database.ExecuteAsync("DELETE FROM comments; DELETE FROM activity_events; DELETE FROM tickets;");
        Assert.Equal(0, await RunAsync("seed", "--perf", "300"));
        Assert.Equal(first, await database.ScalarAsync<string>(Fingerprint));
    }

    [Theory]
    [InlineData("--perf")]
    [InlineData("--perf", "0")]
    [InlineData("--perf", "many")]
    public async Task A_missing_or_invalid_count_is_a_usage_error(params string[] args)
    {
        Assert.Equal(2, await RunAsync(["seed", .. args]));
    }

    private Task<int> RunAsync(params string[] args) =>
        CliEntry.RunAsync([.. args, $"--ConnectionStrings:{PersistenceSetup.ConnectionStringName}={database.AppConnectionString}"]);
}

/// <summary>Without the demo memberships the perf seed's joins would insert nothing; it must say so, not succeed.</summary>
public sealed class PerfSeedGuardTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Perf_seed_on_a_database_without_the_demo_memberships_fails_instead_of_writing_nothing()
    {
        await using var db = database.CreateAppContext();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new WorkflowApp.Persistence.Seed.PerfSeed(db).RunAsync(10, TestContext.Current.CancellationToken));

        Assert.Contains("found 0 of 10 perf tickets", error.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM tickets"));
    }
}
