using System.Net.Http.Json;
using System.Text.Json;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

public static class Problems
{
    /// <summary>Asserts the response is RFC 9457 problem+json and returns its body.</summary>
    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
