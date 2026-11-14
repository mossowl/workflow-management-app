using WorkflowApp.Application.Notifications;

namespace WorkflowApp.Api.Endpoints;

/// <summary>The caller's notifications in <c>/api/organizations/{org}</c> (R23, R29).</summary>
public static class NotificationEndpoints
{
    public sealed record ReadAllRequest(Guid? UpToId);

    public sealed record UnreadCount(int Count);

    public static void MapNotificationEndpoints(this RouteGroupBuilder scoped)
    {
        var notifications = scoped.MapGroup("/notifications");
        notifications.MapGet("", ListAsync);
        notifications.MapGet("/unread-count", UnreadCountAsync);
        notifications.MapPost("/{notification:guid}/read", MarkReadAsync);
        notifications.MapPost("/read-all", MarkAllReadAsync);
    }

    private static async Task<IResult> ListAsync(string? cursor, HttpContext http, NotificationQueries queries)
    {
        var scope = http.GetOrgScope();
        return (await queries.ListAsync(scope.OrgId, scope.UserId, cursor, http.RequestAborted)).ToHttp(http, Results.Ok);
    }

    private static async Task<UnreadCount> UnreadCountAsync(HttpContext http, NotificationQueries queries)
    {
        var scope = http.GetOrgScope();
        return new UnreadCount(await queries.UnreadCountAsync(scope.OrgId, scope.UserId, http.RequestAborted));
    }

    private static async Task<IResult> MarkReadAsync(Guid notification, HttpContext http, NotificationQueries queries)
    {
        var scope = http.GetOrgScope();
        return await queries.MarkReadAsync(scope.OrgId, scope.UserId, notification, http.RequestAborted)
            ? Results.NoContent()
            : Results.Problem(statusCode: StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> MarkAllReadAsync(ReadAllRequest? body, HttpContext http, NotificationQueries queries)
    {
        if (body?.UpToId is not { } upToId)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["upToId"] = ["Send the newest notification ID you have seen."] });
        }
        var scope = http.GetOrgScope();
        return await queries.MarkAllReadAsync(scope.OrgId, scope.UserId, upToId, http.RequestAborted)
            ? Results.NoContent()
            : Results.Problem(statusCode: StatusCodes.Status404NotFound);
    }
}
