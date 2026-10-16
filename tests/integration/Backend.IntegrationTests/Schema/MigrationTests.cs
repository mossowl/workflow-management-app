using Microsoft.EntityFrameworkCore;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;

namespace WorkflowApp.Backend.IntegrationTests.Schema;

public sealed class MigrationTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task An_empty_database_migrates_to_head_with_no_pending_model_changes()
    {
        // The fixture already migrated the empty database; nothing may remain to apply or to generate.
        await using var context = database.CreateMigratorContext();

        Assert.Empty(await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
        Assert.NotEmpty(await context.Database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken));
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task The_app_role_can_read_and_write_but_not_change_the_schema()
    {
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM tickets"));

        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => database.ExecuteAsync("ALTER TABLE tickets ADD COLUMN sneaky int"));
        Assert.Equal("42501", exception.SqlState); // insufficient_privilege
    }
}
