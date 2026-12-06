using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Api.Endpoints;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Backend.IntegrationTests.Notifications;
using WorkflowApp.Notifications;
using WorkflowApp.Persistence;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Diagnostics;

public sealed class TestResetEndpointTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private static readonly Dictionary<string, string?> ResetEnabled = new() { [TestResetEndpoint.EnabledKey] = "true" };

    [Fact]
    public async Task Reset_is_not_mapped_unless_enabled_in_configuration()
    {
        await using var factory = new AppFactory(database.AppConnectionString);

        var response = await factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Reset_is_not_mapped_in_production_even_when_enabled()
    {
        await using var factory = new AppFactory(database.AppConnectionString, ResetEnabled,
            builder => builder.UseEnvironment("Production"));

        var response = await factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Reset_waits_for_a_notification_delivery_in_flight_instead_of_deadlocking_with_it()
    {
        await using var factory = new AppFactory(database.AppConnectionString, ResetEnabled);
        await factory.ResetAsync();
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        // A delivery, as WorkProcessor runs it: renew the claim on its own, then share-lock the recipient's membership
        // and insert the notification.
        await database.ExecuteAsync("UPDATE notification_work SET claimed_until = now() + interval '1 minute'");
        await using var delivery = await LockHolder.BeginAsync(database);
        await delivery.ExecuteAsync($"SELECT 1 FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}' FOR SHARE");

        var reset = factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        await delivery.ExecuteAsync("""
            INSERT INTO notifications (id, org_id, recipient_id, event_id, ticket_id, created_at)
            SELECT gen_random_uuid(), w.org_id, w.recipient_id, w.event_id, e.ticket_id, now()
            FROM notification_work w JOIN activity_events e ON e.id = w.event_id
            """);
        await delivery.CommitAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await reset).StatusCode);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    [Fact]
    public async Task Reset_racing_the_real_worker_between_its_claim_renewal_and_its_membership_lock_does_not_deadlock()
    {
        // The reset takes the memberships lock in the gap after the worker renewed its claim, then deletes the work row.
        var gate = new MembershipShareGate();
        var logs = new CapturingLoggerProvider();
        await using var factory = new AppFactory(database.AppConnectionString, ResetEnabled, builder =>
        {
            builder.ConfigureTestServices(services => services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(gate)));
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });
        await factory.ResetAsync();
        await WorkFixtures.InsertPendingWorkAsync(database, 1, Ben);
        await using var scope = factory.Services.CreateAsyncScope();
        var work = Assert.Single(await scope.ServiceProvider.GetRequiredService<WorkClaimer>().ClaimAsync(TestContext.Current.CancellationToken));

        gate.Close();
        var delivery = scope.ServiceProvider.GetRequiredService<WorkProcessor>().ProcessAsync(work, TestContext.Current.CancellationToken);
        await gate.Reached.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var reset = factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        gate.Open();
        var resetStatus = (await reset).StatusCode;
        var outcome = await Record.ExceptionAsync(() => delivery);

        var deadlocks = logs.Entries.Where(entry => entry.Exception?.ToString().Contains("40P01", StringComparison.Ordinal) == true).ToList();
        Assert.True(deadlocks.Count == 0, $"deadlock: {deadlocks.FirstOrDefault()?.Exception?.Message}");
        Assert.Equal(HttpStatusCode.NoContent, resetStatus);
        Assert.Null(outcome);
        Assert.Equal(ProcessOutcome.LostClaim, await delivery); // the reset deleted its row
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notifications"));
    }

    /// <summary>Holds the worker's membership share-lock statement until opened.</summary>
    private sealed class MembershipShareGate : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _closed;

        public Task Reached => _reached.Task;

        public void Close() => _closed = true;

        public void Open() => _open.TrySetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_closed && command.CommandText.Contains("FROM memberships", StringComparison.Ordinal)
                && command.CommandText.Contains("FOR SHARE", StringComparison.Ordinal))
            {
                _reached.TrySetResult();
                await _open.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    [Fact]
    public async Task Reset_deletes_application_data_and_restores_the_demo_seed()
    {
        await database.SeedAsync();
        var extraOrg = Guid.CreateVersion7();
        var ticket = Guid.CreateVersion7();
        var activity = Guid.CreateVersion7();
        // One row in every table the reset deletes, so a missed child table fails the delete or the counts.
        await database.ExecuteAsync($"""
            INSERT INTO organizations (id, name, created_at) VALUES ('{extraOrg}', 'Leftover', now());
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
            VALUES ('{ticket}', '{Acme}', 'Leftover ticket', '', 'open', '{Ben}', '{Ada}', 1, now(), now());
            INSERT INTO comments (id, org_id, ticket_id, author_id, body, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{ticket}', '{Ben}', 'hi', now());
            INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
            VALUES ('{activity}', '{Acme}', '{ticket}', '{Ada}', 'assigned', jsonb_build_object(), now());
            INSERT INTO notification_work (id, org_id, event_id, recipient_id, state, attempts, next_attempt_at, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{activity}', '{Ben}', 'pending', 0, now(), now(), now());
            INSERT INTO notifications (id, org_id, recipient_id, event_id, ticket_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{Ben}', '{activity}', '{ticket}', now());
            INSERT INTO idempotency_records (id, org_id, actor_id, operation, key, request_hash, status_code, resource_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{Ada}', 'create_ticket', 'key-12345678', '\x00', 201, '{ticket}', now());
            INSERT INTO user_sessions (id, user_id, ticket, issued_at, last_seen_at)
            VALUES ('{Guid.CreateVersion7()}', '{Ben}', '\x00', now(), now());
            INSERT INTO user_claims (user_id, claim_type, claim_value) VALUES ('{Ben}', 'k', 'v');
            INSERT INTO user_logins (login_provider, provider_key, provider_display_name, user_id) VALUES ('p', 'k', 'p', '{Ben}');
            INSERT INTO user_tokens (user_id, login_provider, name, value) VALUES ('{Ben}', 'p', 'n', 'v');
            DELETE FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Cy}';
            """);
        await using var factory = new AppFactory(database.AppConnectionString, ResetEnabled);

        var response = await factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        foreach (var table in new[]
        {
            "tickets", "comments", "activity_events", "notification_work", "notifications", "idempotency_records",
            "user_sessions", "user_claims", "user_logins", "user_tokens",
        })
        {
            Assert.Equal(0L, await database.ScalarAsync<long>($"SELECT count(*) FROM {table}"));
        }
        Assert.Equal(0L, await database.ScalarAsync<long>($"SELECT count(*) FROM organizations WHERE id = '{extraOrg}'"));
        Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(*) FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Cy}'"));
        Assert.Equal(6L, await database.ScalarAsync<long>("SELECT count(*) FROM memberships"));
        Assert.Equal(5L, await database.ScalarAsync<long>("SELECT count(*) FROM users"));
    }

    [Fact]
    public async Task An_unhandled_exception_returns_500_problem_whose_request_id_matches_the_header_and_the_log()
    {
        // The reset endpoint against a database that does not exist throws from deep inside Npgsql.
        var logs = new CapturingLoggerProvider();
        await using var factory = new AppFactory(database.UnreachableConnectionString, ResetEnabled,
            builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));

        var response = await factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var problem = await Problems.ReadAsync(response);
        var requestId = response.Headers.GetValues(RequestIdMiddleware.HeaderName).Single();
        Assert.Equal("internal_error", problem.GetProperty("code").GetString());
        Assert.Equal(requestId, problem.GetProperty("requestId").GetString());
        Assert.False(problem.TryGetProperty("detail", out _), "the body must not leak exception details");
        Assert.Contains(logs.Entries, entry =>
            entry.Level == LogLevel.Error && entry.Exception is not null && Equals(entry.Scope.GetValueOrDefault("RequestId"), requestId));
    }
}
