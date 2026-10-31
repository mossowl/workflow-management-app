using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Options;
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

    public static TBuilder RequireAntiforgeryHeader<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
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
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "The anti-forgery token is missing or invalid.",
                    extensions: new Dictionary<string, object?> { ["code"] = "antiforgery" });
            }
            return await next(context);
        });

    /// <summary>Issues a fresh token for the current identity as the readable <c>XSRF-TOKEN</c> cookie.</summary>
    public static IResult IssueToken(HttpContext http, IAntiforgery antiforgery, IOptions<SessionSettings> session)
    {
        var tokens = antiforgery.GetAndStoreTokens(http);
        http.Response.Cookies.Append(TokenCookieName, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Secure = session.Value.CookieSecurePolicy == CookieSecurePolicy.Always
                || (session.Value.CookieSecurePolicy == CookieSecurePolicy.SameAsRequest && http.Request.IsHttps),
        });
        return Results.NoContent();
    }
}
