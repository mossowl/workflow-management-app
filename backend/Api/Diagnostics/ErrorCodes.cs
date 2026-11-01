namespace WorkflowApp.Api.Diagnostics;

/// <summary>The default problem <c>code</c> per status; see contracts/errors.md.</summary>
public static class ErrorCodes
{
    public const string GenericClientError = "bad_request";
    public const string GenericServerError = "internal_error";
    public const string InvalidCredentials = "invalid_credentials";
    public const string Antiforgery = "antiforgery";
    public const string LastAdministrator = "last_administrator";
    public const string InvalidIdempotencyKey = "invalid_idempotency_key";
    public const string VersionConflict = "version_conflict";
    public const string IdempotencyMismatch = "idempotency_mismatch";
    public const string RequestInProgress = "request_in_progress";
    public const string InvalidTransition = "invalid_transition";
    public const string AssigneeNotMember = "assignee_not_member";
    public const string InvalidCursor = "invalid_cursor";

    /// <summary>A problem with an explicit code, for failures whose status alone does not name them.</summary>
    public static IResult Problem(int status, string code, string title) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static readonly IReadOnlyDictionary<int, string> ByStatus = new Dictionary<int, string>
    {
        [StatusCodes.Status400BadRequest] = "validation_failed",
        [StatusCodes.Status401Unauthorized] = "session_expired",
        [StatusCodes.Status403Forbidden] = "forbidden",
        [StatusCodes.Status404NotFound] = "not_found",
        [StatusCodes.Status405MethodNotAllowed] = "method_not_allowed",
        [StatusCodes.Status413PayloadTooLarge] = "payload_too_large",
        [StatusCodes.Status415UnsupportedMediaType] = "unsupported_media_type",
        [StatusCodes.Status429TooManyRequests] = "too_many_requests",
        [StatusCodes.Status500InternalServerError] = GenericServerError,
        [StatusCodes.Status503ServiceUnavailable] = "retryable",
    };

    /// <summary>Unmapped statuses fall back by class, so a client error is never reported as a server error.</summary>
    public static string ForStatus(int status) =>
        ByStatus.TryGetValue(status, out var code) ? code
        : status >= StatusCodes.Status500InternalServerError ? GenericServerError
        : GenericClientError;
}
