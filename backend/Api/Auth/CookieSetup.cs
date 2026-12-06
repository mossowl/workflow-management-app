using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;
using WorkflowApp.Persistence.Sessions;

namespace WorkflowApp.Api.Auth;

/// <summary>Framework-managed cookie sessions backed by the server-side session store (R5, R26, KTD4, KTD5).</summary>
public static class CookieSetup
{
    public const string SessionCookieName = "wma_session";
    public const string ApplicationName = "workflow-management-app";

    public static IServiceCollection AddWorkflowAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SessionSettings>(configuration.GetSection(SessionSettings.SectionName));
        services.AddSingleton<PostgresTicketStore>();
        services.AddHostedService<SessionPurgeService>();

        // Keys live in the database, so a restarted container can still read existing session cookies (R26).
        services.AddDataProtection().SetApplicationName(ApplicationName).PersistKeysToDbContext<AppDbContext>();

        services.AddIdentityCore<AppUser>(identity =>
        {
            // Equal to Identity's defaults, and explicit on purpose: the plan pins 5 failures and a 5-minute lockout (R5).
            identity.Lockout.MaxFailedAccessAttempts = 5;
            identity.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        }).AddSignInManager();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ApplicationScheme);
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IOptions<SessionSettings>, PostgresTicketStore>((cookie, session, store) =>
            {
                cookie.Cookie.Name = SessionCookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = session.Value.CookieSecurePolicy;
                // Expiry is enforced by the session store against issued_at and last_seen_at.
                cookie.SlidingExpiration = false;
                cookie.ExpireTimeSpan = session.Value.AbsoluteLifetime;
                cookie.SessionStore = store;
                // The API answers 401/403; it never redirects to a login page.
                cookie.Events.OnRedirectToLogin = context => SetStatus(context.Response, StatusCodes.Status401Unauthorized);
                cookie.Events.OnRedirectToAccessDenied = context => SetStatus(context.Response, StatusCodes.Status403Forbidden);
            });
        services.AddAuthorization();

        services.AddAntiforgery(antiforgery => antiforgery.HeaderName = AntiforgeryFilter.HeaderName);
        services.AddOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>()
            .Configure<IOptions<SessionSettings>>((antiforgery, session) =>
            {
                antiforgery.Cookie.Name = "wma_antiforgery";
                antiforgery.Cookie.SameSite = SameSiteMode.Strict;
                antiforgery.Cookie.SecurePolicy = session.Value.CookieSecurePolicy;
            });
        return services;
    }

    private static Task SetStatus(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }
}
