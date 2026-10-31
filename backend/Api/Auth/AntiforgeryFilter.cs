using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Options;
using WorkflowApp.Api.Diagnostics;
using WorkflowApp.Persistence.Sessions;

namespace WorkflowApp.Api.Auth;

/// <summary>
/// The SPA cookie-plus-header pattern (KTD5): <c>GET /api/session/antiforgery</c> issues the request token as a
/// readable <c>XSRF-TOKEN</c> cookie, and every POST, PATCH and DELETE under the filtered group, sign-in included,
/// must echo it in <c>X-XSRF-TOKEN</c>. Tokens are bound to the signed-in identity.
/// </summary>
public static class AntiforgeryFilter
{
    public const string HeaderName = "X-XSRF-TOKEN";
    public const string TokenCookieName = "XSRF-TOKEN";

    /// <summary>Endpoint metadata marking the filter, so a test can prove every unsafe endpoint carries it.</summary>
    public sealed class RequiresHeader;

    public static TBuilder RequireAntiforgeryHeader<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new RequiresHeader()).AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method))
            {
                return await next(context);
            }
            try
            {
                await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                return ErrorCodes.Problem(StatusCodes.Status400BadRequest, ErrorCodes.Antiforgery, "The anti-forgery token is missing or invalid.");
            }
            return await next(context);
        });

    /// <summary>Issues a fresh token for the current identity as the readable <c>XSRF-TOKEN</c> cookie.</summary>
    public static IResult IssueToken(HttpContext http, IAntiforgery antiforgery, IOptions<SessionSettings> session)
    {
        var tokens = antiforgery.GetAndStoreTokens(http);
        var cookie = new CookieBuilder
        {
            HttpOnly = false,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            SecurePolicy = session.Value.CookieSecurePolicy,
        };
        http.Response.Cookies.Append(TokenCookieName, tokens.RequestToken!, cookie.Build(http));
        return Results.NoContent();
    }
}
