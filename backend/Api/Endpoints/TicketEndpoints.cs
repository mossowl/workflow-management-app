using System.Text.Json;
using WorkflowApp.Api.Auth;
using WorkflowApp.Application;
using WorkflowApp.Application.Comments;
using WorkflowApp.Application.Tickets;

namespace WorkflowApp.Api.Endpoints;

/// <summary>Ticket routes under <c>/api/organizations/{org}</c> (R11–R17, R31–R33).</summary>
public static class TicketEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <param name="AssigneeId">Kept raw so an absent field (no change) differs from an explicit null (unassign).</param>
    public sealed record UpdateTicketRequest(int? ExpectedVersion, string? Title, string? Description, JsonElement AssigneeId, string? Status);

    public static void MapTicketEndpoints(this RouteGroupBuilder scoped)
    {
        var tickets = scoped.MapGroup("/tickets");
        tickets.MapGet("", ListAsync);
        tickets.MapPost("", CreateAsync);
        tickets.MapGet("/{ticket:guid}", DetailAsync);
        tickets.MapGet("/{ticket:guid}/timeline", TimelineAsync);
        tickets.MapPatch("/{ticket:guid}", UpdateAsync);
        tickets.MapPost("/{ticket:guid}/comments", AddCommentAsync);
    }

    public sealed record AddCommentRequest(string? Body);

    private static async Task<IResult> ListAsync(
        string? status, string? assignee, string? cursor, string? pageSize, HttpContext http, ListTickets listTickets)
    {
        int? size = null;
        if (pageSize is not null)
        {
            if (!int.TryParse(pageSize, out var parsed))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["pageSize"] = ["Use a whole number."] });
            }
            size = parsed;
        }
        var scope = http.GetOrgScope();
        var result = await listTickets.ExecuteAsync(scope.OrgId, scope.UserId, status, assignee, cursor, size, http.RequestAborted);
        return result.ToHttp(http, Results.Ok);
    }

    private static async Task<IResult> DetailAsync(Guid ticket, HttpContext http, GetTicketDetail getTicketDetail) =>
        (await getTicketDetail.ExecuteAsync(http.GetOrgScope().OrgId, ticket, http.RequestAborted)).ToHttp(http, Results.Ok);

    private static async Task<IResult> TimelineAsync(Guid ticket, string? cursor, HttpContext http, GetTicketDetail getTicketDetail) =>
        (await getTicketDetail.TimelinePageAsync(http.GetOrgScope().OrgId, ticket, cursor, http.RequestAborted)).ToHttp(http, Results.Ok);

    private static async Task<IResult> AddCommentAsync(Guid ticket, AddCommentRequest? body, HttpContext http, AddComment addComment)
    {
        var scope = http.GetOrgScope();
        var result = await addComment.ExecuteAsync(scope.OrgId, scope.UserId, ticket, body?.Body,
            http.Request.Headers[IdempotencyKeyHeader].FirstOrDefault(), http.RequestAborted);
        return result.ToHttp(http, comment => Results.Json(comment, statusCode: StatusCodes.Status201Created));
    }

    private static async Task<IResult> CreateAsync(CreateTicketInput? body, HttpContext http, CreateTicket createTicket)
    {
        var scope = http.GetOrgScope();
        var result = await createTicket.ExecuteAsync(scope.OrgId, scope.UserId, body ?? new CreateTicketInput(null, null, null),
            http.Request.Headers[IdempotencyKeyHeader].FirstOrDefault(), http.RequestAborted);
        return result.ToHttp(http, ticket => Results.Created($"/api/organizations/{scope.OrgId}/tickets/{ticket.Id}", ticket));
    }

    private static async Task<IResult> UpdateAsync(Guid ticket, UpdateTicketRequest? body, HttpContext http, UpdateTicket updateTicket)
    {
        var scope = http.GetOrgScope();
        body ??= new UpdateTicketRequest(null, null, null, default, null);
        AssigneeChange assignee;
        switch (body.AssigneeId.ValueKind)
        {
            case JsonValueKind.Undefined:
                assignee = AssigneeChange.None;
                break;
            case JsonValueKind.Null:
                assignee = new AssigneeChange(true, null);
                break;
            case JsonValueKind.String when body.AssigneeId.TryGetGuid(out var id):
                assignee = new AssigneeChange(true, id);
                break;
            default:
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["assigneeId"] = ["Use a user ID, or null to unassign."] });
        }
        var result = await updateTicket.ExecuteAsync(scope.OrgId, scope.UserId, ticket,
            new UpdateTicketInput(body.ExpectedVersion, body.Title, body.Description, assignee, body.Status), http.RequestAborted);
        return result.ToHttp(http, Results.Ok);
    }
}
