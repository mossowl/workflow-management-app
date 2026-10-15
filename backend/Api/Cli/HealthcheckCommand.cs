namespace WorkflowApp.Api.Cli;

/// <summary>
/// <c>healthcheck [--url URL]</c>: exits 0 when the running app reports ready, 1 otherwise.
/// The runtime image uses it as its Docker healthcheck, so the image needs no curl.
/// </summary>
public static class HealthcheckCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        var url = args is ["--url", var explicitUrl] ? explicitUrl : DefaultUrl();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        try
        {
            using var response = await client.GetAsync(url);
            Console.WriteLine($"{(int)response.StatusCode} {url}");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            Console.Error.WriteLine($"unreachable {url}: {exception.Message}");
            return 1;
        }
    }

    private static string DefaultUrl()
    {
        var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split([',', ';'])[0] ?? "8080";
        return $"http://127.0.0.1:{port}/health/ready";
    }
}
