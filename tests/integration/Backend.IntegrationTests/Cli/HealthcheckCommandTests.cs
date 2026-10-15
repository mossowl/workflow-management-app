using WorkflowApp.Api.Cli;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;

namespace WorkflowApp.Backend.IntegrationTests.Cli;

public sealed class HealthcheckCommandTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Exits_0_when_the_app_is_healthy()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        factory.UseKestrel(0);
        factory.StartServer();

        var exitCode = await CliEntry.RunAsync(["healthcheck", "--url", ReadyUrl(factory)]);

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task Exits_non_zero_when_the_app_is_unhealthy()
    {
        var unreachable = database.AppConnectionString.Replace(database.Name, "does_not_exist");
        await using var factory = new AppFactory(unreachable);
        factory.UseKestrel(0);
        factory.StartServer();

        var exitCode = await CliEntry.RunAsync(["healthcheck", "--url", ReadyUrl(factory)]);

        Assert.NotEqual(0, exitCode);
    }

    [Fact]
    public async Task Exits_non_zero_when_nothing_is_listening()
    {
        var exitCode = await CliEntry.RunAsync(["healthcheck", "--url", "http://127.0.0.1:1/health/ready"]);

        Assert.NotEqual(0, exitCode);
    }

    private static string ReadyUrl(AppFactory factory) => new Uri(factory.ClientOptions.BaseAddress, "/health/ready").ToString();
}
