using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Api.Endpoints;

namespace WorkflowApp.Api;

/// <summary>Builds the single application: same-origin API and built SPA in one process (R1).</summary>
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
        app.UseRouting();
        // Unknown /api routes are API 404s, never the SPA shell. This runs after routing rather than as a
        // fallback endpoint, so a known route called with the wrong method keeps the router's 405.
        app.Use((context, next) => context.GetEndpoint() is null && context.Request.Path.StartsWithSegments("/api")
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound).ExecuteAsync(context)
            : next(context));
        app.UseEndpoints(_ => { });
        // Anything else no endpoint handled: client routes (GET/HEAD, no file extension) get the SPA shell,
        // so deep links work. This is middleware, not a fallback endpoint, for the same 405 reason.
        app.Use((context, next) =>
        {
            if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && !Path.HasExtension(context.Request.Path.Value))
            {
                context.Request.Path = "/index.html";
            }
            return next(context);
        });
        app.UseStaticFiles();

        app.MapWorkflowHealthChecks();

        var api = app.MapGroup("/api");
        api.MapTestResetEndpoint(app.Configuration, app.Environment);
        return app;
    }
}
