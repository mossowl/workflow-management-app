using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Api.Endpoints;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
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
    public async Task Reset_deletes_application_data_and_restores_the_demo_seed()
    {
        await database.SeedAsync();
        var extraOrg = Guid.CreateVersion7();
        await database.ExecuteAsync($"""
            INSERT INTO organizations (id, name, created_at) VALUES ('{extraOrg}', 'Leftover', now());
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', 'Leftover ticket', '', 'open', NULL, '{Ada}', 1, now(), now());
            DELETE FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}';
            """);
        await using var factory = new AppFactory(database.AppConnectionString, ResetEnabled);

        var response = await factory.CreateClient().PostAsync("/api/test/reset", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM tickets"));
        Assert.Equal(0L, await database.ScalarAsync<long>($"SELECT count(*) FROM organizations WHERE id = '{extraOrg}'"));
        Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(*) FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ben}'"));
        Assert.Equal(6L, await database.ScalarAsync<long>("SELECT count(*) FROM memberships"));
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
