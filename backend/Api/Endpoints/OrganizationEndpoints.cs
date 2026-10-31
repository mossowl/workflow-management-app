using Microsoft.EntityFrameworkCore;
using WorkflowApp.Api.Auth;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Api.Endpoints;

/// <summary><c>/api/organizations</c> and the organization-scoped member routes (R6, R9, R10, R30, R31).</summary>
public static class OrganizationEndpoints
{
    public sealed record OrganizationView(Guid Id, string Name, MembershipRole Role);

    public sealed record MemberView(Guid UserId, string DisplayName, MembershipRole Role);

    /// <summary>Maps the routes and returns the organization-scoped group for later units to extend.</summary>
    public static RouteGroupBuilder MapOrganizationEndpoints(this RouteGroupBuilder api)
    {
        var organizations = api.MapGroup("/organizations").RequireAuthorization();
        organizations.MapGet("", ListOrganizationsAsync);

        // Membership resolution runs before anti-forgery, so a non-member gets 404 ahead of 400 (KTD10 precedence).
        var scoped = organizations.MapGroup("/{org:guid}").RequireOrgMembership().RequireAntiforgeryHeader();
        scoped.MapGet("/members", ListMembersAsync);
        scoped.MapDelete("/members/{user:guid}", RemoveMemberAsync);
        return scoped;
    }

    private static Task<List<OrganizationView>> ListOrganizationsAsync(HttpContext http, AppDbContext db)
    {
        var userId = http.User.UserId();
        return (
            from m in db.Memberships
            join o in db.Organizations on m.OrgId equals o.Id
            where m.UserId == userId
            orderby o.Name, o.Id
            select new OrganizationView(o.Id, o.Name, m.Role)).ToListAsync(http.RequestAborted);
    }

    private static Task<List<MemberView>> ListMembersAsync(HttpContext http, AppDbContext db)
    {
        var orgId = http.OrgScope().OrgId;
        return (
            from m in db.Memberships
            join u in db.Users on m.UserId equals u.Id
            where m.OrgId == orgId
            orderby u.DisplayName, u.Id
            select new MemberView(u.Id, u.DisplayName, m.Role)).ToListAsync(http.RequestAborted);
    }

    private static async Task<IResult> RemoveMemberAsync(Guid user, HttpContext http, RemoveMember removeMember)
    {
        var scope = http.OrgScope();
        if (scope.Role != MembershipRole.Admin)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        return await removeMember.ExecuteAsync(scope.OrgId, scope.UserId, user, http.RequestAborted) switch
        {
            RemoveMemberOutcome.Removed => Results.NoContent(),
            RemoveMemberOutcome.Forbidden => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
            RemoveMemberOutcome.LastAdministrator => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "An organization must keep at least one administrator.",
                extensions: new Dictionary<string, object?> { ["code"] = "last_administrator" }),
            _ => Results.Problem(statusCode: StatusCodes.Status404NotFound),
        };
    }
}
