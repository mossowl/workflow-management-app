using System.Net;
using WorkflowApp.Api.Auth;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Backend.IntegrationTests.Auth;

public sealed class AntiforgeryTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await database.SeedAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_token_endpoint_sets_a_readable_xsrf_cookie()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var session = ApiSession.Create(factory);

        var response = await session.GetAsync("/api/session/antiforgery");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith($"{AntiforgeryFilter.TokenCookieName}=", StringComparison.Ordinal));
        Assert.DoesNotContain("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sign_in_without_the_header_is_rejected()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var session = ApiSession.Create(factory);
        await session.FetchAntiforgeryAsync();

        var response = await session.SendAsync(HttpMethod.Post, "/api/session", new { userName = "ada", password = DemoSeed.DemoPassword }, token: "");

        await AssertAntiforgeryRejectedAsync(response);
    }

    [Fact]
    public async Task A_token_from_another_users_session_is_rejected()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var ada = await ApiSession.SignedInAsync(factory, "ada");
        var ben = await ApiSession.SignedInAsync(factory, "ben");

        var response = await ben.SendAsync(HttpMethod.Delete, "/api/session", token: ada.Cookie(AntiforgeryFilter.TokenCookieName));

        await AssertAntiforgeryRejectedAsync(response);
    }

    [Fact]
    public async Task A_token_fetched_before_sign_in_fails_after_it_and_a_refetched_one_succeeds()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var session = ApiSession.Create(factory);
        await session.FetchAntiforgeryAsync();
        var anonymousToken = session.Cookie(AntiforgeryFilter.TokenCookieName);
        Assert.Equal(HttpStatusCode.OK, (await session.SendAsync(HttpMethod.Post, "/api/session", new { userName = "cy", password = DemoSeed.DemoPassword })).StatusCode);

        await AssertAntiforgeryRejectedAsync(await session.SendAsync(HttpMethod.Delete, "/api/session", token: anonymousToken));

        await session.FetchAntiforgeryAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await session.SendAsync(HttpMethod.Delete, "/api/session")).StatusCode);
    }

    private static async Task AssertAntiforgeryRejectedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("antiforgery", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
    }
}
