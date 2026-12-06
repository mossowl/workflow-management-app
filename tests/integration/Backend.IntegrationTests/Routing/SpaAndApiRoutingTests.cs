using System.Net;
using Microsoft.AspNetCore.Hosting;
using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Api.Endpoints;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;

namespace WorkflowApp.Backend.IntegrationTests.Routing;

public sealed class SpaAndApiRoutingTests(TestDatabase database) : IClassFixture<TestDatabase>, IDisposable
{
    private const string IndexHtml = "<!doctype html><title>spa shell</title>";
    private readonly string _webRoot = Directory.CreateTempSubdirectory("wwwroot-").FullName;

    private AppFactory CreateFactory()
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), IndexHtml);
        return new AppFactory(database.AppConnectionString, new Dictionary<string, string?>
        {
            [WebHostDefaults.WebRootKey] = _webRoot,
        });
    }

    [Fact]
    public async Task Unknown_api_route_returns_404_problem_not_the_spa()
    {
        await using var factory = CreateFactory();

        var response = await factory.CreateClient().GetAsync("/api/does-not-exist", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await Problems.ReadAsync(response);
        Assert.Equal("not_found", problem.GetProperty("code").GetString());
        Assert.Equal(response.Headers.GetValues(RequestIdMiddleware.HeaderName).Single(), problem.GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task Wrong_method_on_an_api_route_returns_405_problem_with_allow_header()
    {
        await using var factory = new AppFactory(database.AppConnectionString, new Dictionary<string, string?>
        {
            [WebHostDefaults.WebRootKey] = _webRoot,
            [TestResetEndpoint.EnabledKey] = "true",
        });

        var response = await factory.CreateClient().GetAsync("/api/test/reset", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["POST"], response.Content.Headers.Allow);
        var problem = await Problems.ReadAsync(response);
        Assert.Equal("method_not_allowed", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unknown_api_route_with_a_post_returns_404_problem()
    {
        await using var factory = CreateFactory();

        var response = await factory.CreateClient().PostAsync("/api/does-not-exist", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Api_root_returns_404_problem_not_the_spa()
    {
        await using var factory = CreateFactory();

        var response = await factory.CreateClient().GetAsync("/api", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Client_route_returns_the_spa_index()
    {
        await using var factory = CreateFactory();

        var response = await factory.CreateClient().GetAsync("/tickets/anything", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(IndexHtml, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);
}
