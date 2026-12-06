using Microsoft.EntityFrameworkCore;
using WorkflowApp.Api.Auth;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Api.Endpoints;

/// <summary>The caller's current membership in the organization named by the route (R6).</summary>
public sealed record OrgScope(Guid OrgId, Guid UserId, MembershipRole Role);

public static class OrgScopeFilter
{
    /// <summary>
    /// Resolves the caller's membership in <c>{org}</c> on the server for every request. No membership, whether the
    /// organization exists elsewhere or not at all, is the same non-disclosing 404 (R7, KTD10).
    /// </summary>
    public static RouteGroupBuilder RequireOrgMembership(this RouteGroupBuilder group) =>
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var orgId = Guid.Parse((string)http.GetRouteValue("org")!);
            var userId = http.User.UserId();
            var role = await http.RequestServices.GetRequiredService<AppDbContext>().Memberships
                .Where(m => m.OrgId == orgId && m.UserId == userId)
                .Select(m => (MembershipRole?)m.Role)
                .SingleOrDefaultAsync(http.RequestAborted);
            if (role is null)
            {
                return Results.Problem(statusCode: StatusCodes.Status404NotFound);
            }
            http.Features.Set(new OrgScope(orgId, userId, role.Value));
            return await next(context);
        });

    public static OrgScope GetOrgScope(this HttpContext http) => http.Features.Get<OrgScope>() ?? throw new InvalidOperationException("The endpoint is not in an organization-scoped group.");
}
