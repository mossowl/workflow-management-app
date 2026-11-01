using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using WorkflowApp.Api.Auth;
using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// A browser-like API client: keeps cookies, and sends the anti-forgery token the way the SPA does (KTD5):
/// read from the readable <c>XSRF-TOKEN</c> cookie and echoed in <c>X-XSRF-TOKEN</c> on unsafe methods.
/// </summary>
public sealed class ApiSession
{
    private readonly CookieContainerHandler _cookies;

    private ApiSession(HttpClient client, CookieContainerHandler cookies)
    {
        Client = client;
        _cookies = cookies;
    }

    public HttpClient Client { get; }

    public CookieContainer Cookies => _cookies.Container;

    public static ApiSession Create(WebApplicationFactory<Program> factory, CookieContainer? cookies = null, Uri? baseAddress = null)
    {
        var handler = cookies is null ? new CookieContainerHandler() : new CookieContainerHandler(cookies);
        return new ApiSession(factory.CreateDefaultClient(baseAddress ?? new Uri("http://localhost"), handler), handler);
    }

    public string? Cookie(string name) => Cookies.GetCookies(Client.BaseAddress!)[name]?.Value;

    public async Task FetchAntiforgeryAsync()
    {
        var response = await Client.GetAsync("/api/session/antiforgery");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>Fetches a token, signs in, then refetches the token, which is bound to the signed-in identity.</summary>
    public async Task<HttpResponseMessage> SignInAsync(string userName, string password = DemoSeed.DemoPassword)
    {
        await FetchAntiforgeryAsync();
        var response = await SendAsync(HttpMethod.Post, "/api/session", new { userName, password });
        if (response.IsSuccessStatusCode)
        {
            await FetchAntiforgeryAsync();
        }
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path) => Client.GetAsync(path);

    /// <summary>Sends with the current <c>XSRF-TOKEN</c> cookie value, or <paramref name="token"/> when given.</summary>
    public Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, string? token = null, IReadOnlyDictionary<string, string>? headers = null)
    {
        var request = new HttpRequestMessage(method, path);
        foreach (var (name, headerValue) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.Add(name, headerValue);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        if ((token ?? Cookie(AntiforgeryFilter.TokenCookieName)) is { } value)
        {
            request.Headers.Add(AntiforgeryFilter.HeaderName, value);
        }
        return Client.SendAsync(request);
    }

    public static async Task<ApiSession> SignedInAsync(WebApplicationFactory<Program> factory, string userName)
    {
        var session = Create(factory);
        var response = await session.SignInAsync(userName);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return session;
    }
}
