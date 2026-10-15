namespace WorkflowApp.Api.Diagnostics;

/// <summary>The default problem <c>code</c> per status; see contracts/errors.md.</summary>
public static class ErrorCodes
{
    public static readonly IReadOnlyDictionary<int, string> ByStatus = new Dictionary<int, string>
    {
        [StatusCodes.Status400BadRequest] = "validation_failed",
        [StatusCodes.Status401Unauthorized] = "session_expired",
        [StatusCodes.Status403Forbidden] = "forbidden",
        [StatusCodes.Status404NotFound] = "not_found",
        [StatusCodes.Status405MethodNotAllowed] = "method_not_allowed",
        [StatusCodes.Status500InternalServerError] = "internal_error",
        [StatusCodes.Status503ServiceUnavailable] = "retryable",
    };

    public static string ForStatus(int status) =>
        ByStatus.TryGetValue(status, out var code) ? code : ByStatus[StatusCodes.Status500InternalServerError];
}
