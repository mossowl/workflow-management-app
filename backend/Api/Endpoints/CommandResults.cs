using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Application;
using WorkflowApp.Application.Tickets;

namespace WorkflowApp.Api.Endpoints;

/// <summary>Maps command outcomes to HTTP, following the status and code table in contracts/errors.md.</summary>
public static class CommandResults
{
    public const string ReplayedHeader = "Idempotent-Replayed";

    public static IResult ToHttp<T>(this CommandResult<T> result, HttpContext http, Func<T, IResult> success)
    {
        if (result.Problem is not { } problem)
        {
            if (result.Replayed)
            {
                http.Response.Headers[ReplayedHeader] = "true";
            }
            return success(result.Value!);
        }

        return problem.Kind switch
        {
            ProblemKind.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound),
            ProblemKind.ValidationFailed => Results.ValidationProblem(problem.Errors!),
            ProblemKind.InvalidIdempotencyKey => ErrorCodes.Problem(StatusCodes.Status400BadRequest, ErrorCodes.InvalidIdempotencyKey,
                "Send an Idempotency-Key header of 8 to 128 letters, digits, hyphens or underscores."),
            ProblemKind.VersionConflict => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Someone else changed this ticket.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = ErrorCodes.VersionConflict,
                    ["currentVersion"] = ((TicketView)problem.Detail!).Version,
                    ["ticket"] = problem.Detail,
                }),
            ProblemKind.IdempotencyMismatch => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "This idempotency key was already used for a different request.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = ErrorCodes.IdempotencyMismatch,
                    ["originalResourceId"] = problem.Detail,
                }),
            ProblemKind.RequestInProgress => RetryAfter(http, ErrorCodes.Problem(
                StatusCodes.Status409Conflict, ErrorCodes.RequestInProgress, "An identical request is still in progress.")),
            ProblemKind.InvalidTransition => Results.ValidationProblem(problem.Errors!,
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "That status change is not allowed.",
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.InvalidTransition }),
            ProblemKind.AssigneeNotMember => Results.ValidationProblem(problem.Errors!,
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "The assignee is not a member of this organization.",
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.AssigneeNotMember }),
            ProblemKind.InvalidCursor => ErrorCodes.Problem(StatusCodes.Status400BadRequest, ErrorCodes.InvalidCursor,
                "The cursor is invalid or was issued for different filters. Start again from the first page."),
            _ => throw new ArgumentOutOfRangeException(nameof(result), problem.Kind, "Unmapped problem kind."),
        };
    }

    private static IResult RetryAfter(HttpContext http, IResult result)
    {
        http.Response.Headers.RetryAfter = "1";
        return result;
    }
}
