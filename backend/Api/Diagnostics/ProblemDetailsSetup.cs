using Microsoft.AspNetCore.Http.Features;

namespace WorkflowApp.Api.Diagnostics;

public static class ProblemDetailsSetup
{
    /// <summary>
    /// Every problem body carries <c>requestId</c> and a <c>code</c> (KTD10). Handlers that need a more specific
    /// code set it in <see cref="Microsoft.AspNetCore.Mvc.ProblemDetails.Extensions"/> themselves.
    /// </summary>
    public static IServiceCollection AddWorkflowProblemDetails(this IServiceCollection services) =>
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            var status = problem.Status ?? context.HttpContext.Response.StatusCode;
            problem.Extensions.TryAdd("code", ErrorCodes.ForStatus(status));
            problem.Extensions["requestId"] = context.HttpContext.TraceIdentifier;
            // The framework adds W3C trace IDs; the request ID is the single correlation value we document.
            problem.Extensions.Remove("traceId");
        });
}
