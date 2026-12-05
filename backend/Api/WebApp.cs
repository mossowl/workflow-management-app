using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.HttpOverrides;
using WorkflowApp.Api.Auth;
using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Api.Endpoints;
using WorkflowApp.Application;
using WorkflowApp.Notifications;

namespace WorkflowApp.Api;

/// <summary>Builds the single application: same-origin API and built SPA in one process (R1).</summary>
public static class WebApp
{
    /// <summary>Set only where a TLS proxy is the app's sole client (deploy/compose.deploy.yaml; decision 0003).</summary>
    public const string TrustForwardedHeadersKey = "Proxy:TrustForwardedHeaders";

    /// <summary>The networks (comma-separated CIDRs) whose forwarded headers count; required with the key above.</summary>
    public const string TrustedNetworksKey = "Proxy:TrustedNetworks";

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddWorkflowCore(builder.Configuration);
        builder.Services.AddWorkflowAuth(builder.Configuration);
        builder.Services.AddWorkflowApplication();
        builder.Services.AddWorkflowNotifications(builder.Configuration);
        builder.Services.ConfigureHttpJsonOptions(json =>
        {
            // Enums travel as their snake_case names, the same values the database stores ("in_progress", "admin").
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
            json.SerializerOptions.Converters.Add(new UtcTimestampConverter());
        });
        builder.Services.AddWorkflowProblemDetails();
        builder.Services.AddWorkflowHealthChecks();
        builder.Services.AddQueryCounting(builder.Configuration);

        var app = builder.Build();

        if (app.Configuration.GetValue<bool>(TrustForwardedHeadersKey))
        {
            // Deployment terminates TLS in a proxy that alone can reach the app (deploy/compose.deploy.yaml); the
            // scheme it forwards counts only from the deployment's own network, so Secure cookies and anti-forgery
            // see HTTPS for the proxy's requests and nothing else.
            var networks = (app.Configuration[TrustedNetworksKey] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (networks.Length == 0)
            {
                throw new InvalidOperationException($"{TrustForwardedHeadersKey} needs {TrustedNetworksKey} (the proxy's network, as CIDRs).");
            }
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            foreach (var network in networks)
            {
                forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
            app.UseForwardedHeaders(forwarded);
        }
        app.UseRequestId();
        app.UseQueryCounting();
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = exception => exception is TransientDatabaseException
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status500InternalServerError,
        });
        app.UseStatusCodePages();
        app.UseStaticFiles();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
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
        api.MapSessionEndpoints();
        var scoped = api.MapOrganizationEndpoints();
        scoped.MapTicketEndpoints();
        scoped.MapNotificationEndpoints();
        // Test-only, and without anti-forgery: the browser-test runner resets data without a session.
        api.MapTestResetEndpoint(app.Configuration, app.Environment);
        return app;
    }
}
