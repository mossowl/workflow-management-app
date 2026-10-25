namespace WorkflowApp.Api.Diagnostics;

/// <summary>The default problem <c>code</c> per status; see contracts/errors.md.</summary>
public static class ErrorCodes
{
    public const string GenericClientError = "bad_request";
    public const string GenericServerError = "internal_error";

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
