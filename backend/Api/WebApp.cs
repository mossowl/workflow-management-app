using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Api.Endpoints;

namespace WorkflowApp.Api;

/// <summary>Builds the single application: same-origin API, built SPA, and (later) the worker (R1).</summary>
public static class WebApp
{
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddWorkflowCore(builder.Configuration);
        builder.Services.AddWorkflowProblemDetails();
        builder.Services.AddWorkflowHealthChecks();

        var app = builder.Build();

        app.UseRequestId();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseStaticFiles();

        app.MapWorkflowHealthChecks();

        var api = app.MapGroup("/api");
        api.MapTestResetEndpoint(app.Configuration);
        // Unknown /api routes are API 404s, never the SPA shell.
        api.MapFallback("{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound));

        app.MapFallbackToFile("index.html");
        return app;
    }
}
