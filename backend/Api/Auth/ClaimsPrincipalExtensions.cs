using System.Security.Claims;

namespace WorkflowApp.Api.Auth;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The authenticated user's ID. Only call on endpoints that require authorization.</summary>
    public static Guid UserId(this ClaimsPrincipal principal) => Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
