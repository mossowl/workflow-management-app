using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using WorkflowApp.Api;
using WorkflowApp.Api.Auth;
using WorkflowApp.Persistence.Sessions;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;

namespace WorkflowApp.Backend.IntegrationTests.Auth;

public sealed class SessionTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    public async ValueTask InitializeAsync() => await database.SeedAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private AppFactory CreateFactory(string idle = "00:30:00", string absolute = "08:00:00") =>
        new(database.AppConnectionString,
            new Dictionary<string, string?> { ["Session:IdleTimeout"] = idle, ["Session:AbsoluteLifetime"] = absolute },
            builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_clock)));

    [Fact]
    public async Task Valid_credentials_return_the_user_and_an_http_only_lax_session_cookie()
    {
        await using var factory = CreateFactory();
        var session = ApiSession.Create(factory);

        var response = await session.SignInAsync("ada");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("ada", user.GetProperty("userName").GetString());
        Assert.Equal("Ada", user.GetProperty("displayName").GetString());
        var setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("wma_session=", StringComparison.Ordinal));
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_return_the_same_body()
    {
        await using var factory = CreateFactory();

        var wrongPassword = await ApiSession.Create(factory).SignInAsync("ben", "Wrong-pass-1");
        var unknownUser = await ApiSession.Create(factory).SignInAsync("nobody", "Wrong-pass-1");

        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownUser.StatusCode);
        var expected = await Problems.WithoutRequestIdAsync(wrongPassword);
        Assert.Equal(expected, await Problems.WithoutRequestIdAsync(unknownUser));
        Assert.Contains("\"code\":\"invalid_credentials\"", expected, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_five_failures_the_correct_password_gets_the_same_generic_400()
    {
        await using var factory = CreateFactory();
        var session = ApiSession.Create(factory);
        HttpResponseMessage failure = null!;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            failure = await session.SignInAsync("hana", "Wrong-pass-1");
        }

        var locked = await session.SignInAsync("hana");

        Assert.Equal(HttpStatusCode.BadRequest, locked.StatusCode);
        Assert.Equal(await Problems.WithoutRequestIdAsync(failure), await Problems.WithoutRequestIdAsync(locked));
    }

    [Fact]
    public async Task Unauthenticated_api_requests_get_401_problem_never_a_redirect()
    {
        await using var factory = CreateFactory();
        var session = ApiSession.Create(factory);

        foreach (var path in new[] { "/api/session", "/api/organizations" })
        {
            var response = await session.GetAsync(path);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("session_expired", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Sign_out_deletes_the_server_side_session_so_a_copied_cookie_stops_working()
    {
        await using var factory = CreateFactory();
        var session = await ApiSession.SignedInAsync(factory, "ben");
        var copied = CopyCookies(session, factory);
        var countSessions = $"SELECT count(*) FROM user_sessions WHERE user_id = '{SeedIds.Ben}'";
        var before = await database.ScalarAsync<long>(countSessions);

        var signOut = await session.SendAsync(HttpMethod.Delete, "/api/session");

        Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await copied.GetAsync("/api/session")).StatusCode);
        Assert.Equal(before - 1, await database.ScalarAsync<long>(countSessions));
    }

    [Fact]
    public async Task An_idle_session_expires_after_the_idle_timeout_and_its_row_is_deleted()
    {
        await using var factory = CreateFactory(idle: "00:00:02", absolute: "00:00:05");
        var countSessions = $"SELECT count(*) FROM user_sessions WHERE user_id = '{SeedIds.Ben}'";
        var before = await database.ScalarAsync<long>(countSessions);
        var session = await ApiSession.SignedInAsync(factory, "ben");
        Assert.Equal(before + 1, await database.ScalarAsync<long>(countSessions));

        _clock.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/session")).StatusCode);
        Assert.Equal(before, await database.ScalarAsync<long>(countSessions));
    }

    [Fact]
    public async Task With_the_deployed_cookie_policy_the_session_and_token_cookies_are_secure()
    {
        await using var factory = new AppFactory(database.AppConnectionString,
            new Dictionary<string, string?> { ["Session:CookieSecurePolicy"] = "Always" });
        var session = ApiSession.Create(factory, baseAddress: new Uri("https://localhost"));

        var signIn = await session.SignInAsync("gus");

        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Contains("secure", SetCookie(signIn, CookieSetup.SessionCookieName), StringComparison.OrdinalIgnoreCase);
        var token = await session.GetAsync("/api/session/antiforgery");
        Assert.Contains("secure", SetCookie(token, AntiforgeryFilter.TokenCookieName), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(true, "172.30.10.5", HttpStatusCode.NoContent)]
    [InlineData(true, "203.0.113.9", HttpStatusCode.InternalServerError)]
    [InlineData(false, "172.30.10.5", HttpStatusCode.InternalServerError)]
    public async Task Behind_a_TLS_proxy_the_forwarded_scheme_counts_only_from_the_trusted_network(bool trusted, string remote, HttpStatusCode expected)
    {
        // The deployment terminates TLS in a proxy and talks plain HTTP to the app (decision 0003). With the deployed
        // cookie policy, issuing a token needs the request to count as HTTPS, which the forwarded scheme achieves only
        // when forwarding is trusted and the request comes from the configured network.
        await using var factory = new AppFactory(database.AppConnectionString, new Dictionary<string, string?>
        {
            ["Session:CookieSecurePolicy"] = "Always",
            [WebApp.TrustForwardedHeadersKey] = trusted ? "true" : "false",
            [WebApp.TrustedNetworksKey] = "172.30.10.0/24",
        });

        var context = await factory.Server.SendAsync(http =>
        {
            http.Request.Method = "GET";
            http.Request.Path = "/api/session/antiforgery";
            http.Request.Headers["X-Forwarded-Proto"] = "https";
            http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(remote);
        }, TestContext.Current.CancellationToken);

        Assert.Equal((int)expected, context.Response.StatusCode);
        if (expected == HttpStatusCode.NoContent)
        {
            var cookie = Assert.Single(context.Response.Headers.SetCookie, c => c!.StartsWith($"{AntiforgeryFilter.TokenCookieName}=", StringComparison.Ordinal));
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Trusting_forwarded_headers_without_a_trusted_network_is_refused_at_startup()
    {
        using var factory = new AppFactory(database.AppConnectionString, new Dictionary<string, string?> { [WebApp.TrustForwardedHeadersKey] = "true" });

        var error = Assert.Throws<InvalidOperationException>(() => factory.Server);
        Assert.Contains(WebApp.TrustedNetworksKey, error.Message, StringComparison.Ordinal);
    }

    private static string SetCookie(HttpResponseMessage response, string name) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith($"{name}=", StringComparison.Ordinal));

    [Fact]
    public async Task Activity_keeps_a_session_alive_only_until_the_absolute_lifetime()
    {
        await using var factory = CreateFactory(idle: "00:00:02", absolute: "00:00:05");
        var session = await ApiSession.SignedInAsync(factory, "ben");

        for (var second = 1; second <= 4; second++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/session")).StatusCode);
        }
        _clock.Advance(TimeSpan.FromSeconds(1.5));

        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task A_request_refreshes_last_seen_so_idle_time_counts_from_the_last_request()
    {
        await using var factory = CreateFactory(idle: "00:00:02", absolute: "00:00:10");
        var session = await ApiSession.SignedInAsync(factory, "ben");

        _clock.Advance(TimeSpan.FromSeconds(0.8)); // 40% of the idle window
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/session")).StatusCode);
        _clock.Advance(TimeSpan.FromSeconds(1.8)); // 90% idle since that request, 130% since sign-in

        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task A_session_survives_an_application_restart()
    {
        // Covers R26: a second host on the same database stands in for the restarted container.
        await using var first = CreateFactory();
        var session = await ApiSession.SignedInAsync(first, "gus");

        await using var restarted = CreateFactory();
        var afterRestart = CopyCookies(session, restarted);

        Assert.Equal(HttpStatusCode.OK, (await afterRestart.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task The_purge_deletes_only_sessions_past_a_limit()
    {
        await using var factory = CreateFactory(idle: "00:30:00", absolute: "08:00:00");
        var now = _clock.GetUtcNow();
        async Task<Guid> InsertAsync(TimeSpan issuedAgo, TimeSpan seenAgo)
        {
            var id = Guid.CreateVersion7();
            await database.ExecuteAsync($"""
                INSERT INTO user_sessions (id, user_id, ticket, issued_at, last_seen_at)
                VALUES ('{id}', '{SeedIds.Hana}', '\x00', '{now - issuedAgo:O}', '{now - seenAgo:O}')
                """);
            return id;
        }
        var live = await InsertAsync(TimeSpan.FromHours(7), TimeSpan.FromMinutes(29));
        var idle = await InsertAsync(TimeSpan.FromHours(1), TimeSpan.FromMinutes(31));
        var old = await InsertAsync(TimeSpan.FromHours(9), TimeSpan.FromMinutes(1));

        var purged = await factory.Services.GetRequiredService<PostgresTicketStore>().PurgeExpiredAsync(TestContext.Current.CancellationToken);

        Assert.True(purged >= 2);
        var remaining = await database.RowsAsync($"SELECT id FROM user_sessions WHERE id IN ('{live}', '{idle}', '{old}')", r => r.GetGuid(0));
        Assert.Equal([live], remaining);
    }

    private static ApiSession CopyCookies(ApiSession from, AppFactory factory)
    {
        var cookies = new CookieContainer();
        cookies.Add(from.Cookies.GetAllCookies());
        return ApiSession.Create(factory, cookies);
    }
}
