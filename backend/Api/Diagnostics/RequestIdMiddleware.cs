namespace WorkflowApp.Api.Diagnostics;

/// <summary>
/// Echoes the request ID on every response. The ID is ASP.NET Core's <see cref="HttpContext.TraceIdentifier"/>,
/// which the hosting layer already puts in every log line's <c>RequestId</c> scope, so header, problem body,
/// and logs agree without a second identifier.
/// </summary>
public static class RequestIdMiddleware
{
    public const string HeaderName = "X-Request-Id";

    public static IApplicationBuilder UseRequestId(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            // OnStarting survives the exception handler clearing the response headers.
            context.Response.OnStarting(static state =>
            {
                var httpContext = (HttpContext)state;
                httpContext.Response.Headers[HeaderName] = httpContext.TraceIdentifier;
                return Task.CompletedTask;
            }, context);
            return next(context);
        });
}
