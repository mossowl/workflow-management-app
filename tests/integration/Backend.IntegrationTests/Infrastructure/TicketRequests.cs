using System.Net.Http.Json;
using System.Text.Json;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>Ticket and comment calls as the SPA makes them.</summary>
public static class TicketRequests
{
    public static string NewKey() => $"key-{Guid.NewGuid():N}";

    public static Task<HttpResponseMessage> CreateTicketAsync(this ApiSession session, Guid org, object body, string? key) =>
        session.SendAsync(HttpMethod.Post, $"/api/organizations/{org}/tickets", body,
            headers: key is null ? null : new Dictionary<string, string> { ["Idempotency-Key"] = key });

    /// <summary>Creates a ticket with a fresh key and returns its JSON, asserting 201.</summary>
    public static async Task<JsonElement> CreateTicketAsync(this ApiSession session, Guid org, string title, Guid? assigneeId = null)
    {
        var response = await session.CreateTicketAsync(org, new { title, description = "", assigneeId }, NewKey());
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        return await response.JsonAsync();
    }

    public static Task<HttpResponseMessage> PatchTicketAsync(this ApiSession session, Guid org, Guid ticket, object body) =>
        session.SendAsync(HttpMethod.Patch, $"/api/organizations/{org}/tickets/{ticket}", body);

    public static Task<HttpResponseMessage> AddCommentAsync(this ApiSession session, Guid org, Guid ticket, string body, string? key) =>
        session.SendAsync(HttpMethod.Post, $"/api/organizations/{org}/tickets/{ticket}/comments", new { body },
            headers: key is null ? null : new Dictionary<string, string> { ["Idempotency-Key"] = key });

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public static Guid Id(this JsonElement element) => element.GetProperty("id").GetGuid();
}
