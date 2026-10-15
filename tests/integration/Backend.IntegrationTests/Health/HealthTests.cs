using System.Net;
using System.Text.Json;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;

namespace WorkflowApp.Backend.IntegrationTests.Health;

public sealed class HealthTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Ready_returns_200_when_the_database_is_reachable()
    {
        await using var factory = new AppFactory(database.AppConnectionString);

        var response = await factory.CreateClient().GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Request-Id"));
    }

    [Fact]
    public async Task Ready_returns_503_problem_with_request_id_when_the_database_is_unreachable()
    {
        var unreachable = database.AppConnectionString.Replace(database.Name, "does_not_exist");
        await using var factory = new AppFactory(unreachable);

        var response = await factory.CreateClient().GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await Problems.ReadAsync(response);
        Assert.Equal("retryable", problem.GetProperty("code").GetString());
        Assert.Equal(response.Headers.GetValues("X-Request-Id").Single(), problem.GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task Live_returns_200_without_touching_the_database()
    {
        var unreachable = database.AppConnectionString.Replace(database.Name, "does_not_exist");
        await using var factory = new AppFactory(unreachable);

        var response = await factory.CreateClient().GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
