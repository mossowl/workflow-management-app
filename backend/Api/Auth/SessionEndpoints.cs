using Microsoft.AspNetCore.Identity;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Api.Auth;

/// <summary><c>/api/session</c>: sign in, current user, sign out, and the anti-forgery token (R5).</summary>
public static class SessionEndpoints
{
    public sealed record SignInRequest(string? UserName, string? Password);

    public sealed record SessionUser(Guid Id, string UserName, string DisplayName);

    public static void MapSessionEndpoints(this RouteGroupBuilder api)
    {
        var session = api.MapGroup("/session").RequireAntiforgeryHeader();
        session.MapGet("/antiforgery", AntiforgeryFilter.IssueToken).AllowAnonymous();
        session.MapPost("", SignInAsync).AllowAnonymous();
        session.MapGet("", CurrentUserAsync).RequireAuthorization();
        session.MapDelete("", SignOutAsync).RequireAuthorization();
    }

    private static async Task<IResult> SignInAsync(SignInRequest? request, SignInManager<AppUser> signIn)
    {
        if (request is { UserName: { Length: > 0 } userName, Password: { Length: > 0 } password })
        {
            var result = await signIn.PasswordSignInAsync(userName, password, isPersistent: false, lockoutOnFailure: true);
            if (result.Succeeded)
            {
                var user = await signIn.UserManager.FindByNameAsync(userName);
                return Results.Ok(ToSessionUser(user!));
            }
        }
        // Wrong password, unknown user, locked out, and a malformed request are indistinguishable.
        return Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "The user name or password is incorrect.",
            extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" });
    }

    private static async Task<IResult> CurrentUserAsync(HttpContext http, UserManager<AppUser> users) =>
        await users.GetUserAsync(http.User) is { } user ? Results.Ok(ToSessionUser(user)) : Results.Unauthorized();

    private static async Task<IResult> SignOutAsync(SignInManager<AppUser> signIn)
    {
        await signIn.SignOutAsync();
        return Results.NoContent();
    }

    private static SessionUser ToSessionUser(AppUser user) => new(user.Id, user.UserName!, user.DisplayName);
}
