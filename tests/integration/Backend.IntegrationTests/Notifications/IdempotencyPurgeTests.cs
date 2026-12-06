using Microsoft.Extensions.DependencyInjection;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Notifications;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

public sealed class IdempotencyPurgeTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Records_older_than_24_hours_are_purged_and_newer_ones_stay()
    {
        await database.EnsureSeededAsync();
        await database.ExecuteAsync($"""
            INSERT INTO idempotency_records (id, org_id, actor_id, operation, key, request_hash, status_code, resource_id, created_at) VALUES
              (gen_random_uuid(), '{Acme}', '{Ada}', 'create_ticket', 'old-key-0001', '\x00', 201, gen_random_uuid(), now() - interval '25 hours'),
              (gen_random_uuid(), '{Acme}', '{Ada}', 'create_ticket', 'new-key-0001', '\x00', 201, gen_random_uuid(), now() - interval '23 hours');
            """);
        await using var factory = new AppFactory(database.AppConnectionString);

        var purged = await factory.Services.GetRequiredService<IdempotencyPurge>().PurgeExpiredAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, purged);
        Assert.Equal(["new-key-0001"], await database.RowsAsync("SELECT key FROM idempotency_records", r => r.GetString(0)));
    }
}
