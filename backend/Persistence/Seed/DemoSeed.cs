using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Persistence.Seed;

/// <summary>
/// The documented demo bootstrap (R3): organizations Acme and Globex, five users, Cy in both.
/// Fixed IDs; running it again adds only what is missing and changes nothing that exists.
/// The accounts and the shared demo password are documented in seed/README.md; they are not secrets.
/// </summary>
public sealed class DemoSeed(AppDbContext db, UserManager<AppUser> users, TimeProvider clock)
{
    public const string DemoPassword = "Demo-pass-1";

    /// <summary>Acme and Globex, in this order; the performance seed spreads its tickets over them.</summary>
    internal static readonly Guid[] OrganizationIds = [Guid.Parse("0199a000-0000-7000-8000-000000000001"), Guid.Parse("0199a000-0000-7000-8000-000000000002")];

    private static readonly Organization[] Organizations =
    [
        new() { Id = OrganizationIds[0], Name = "Acme" },
        new() { Id = OrganizationIds[1], Name = "Globex" },
    ];

    private static readonly (Guid Id, string UserName, string DisplayName)[] Users =
    [
        (Guid.Parse("0199a000-0000-7000-8000-000000000101"), "ada", "Ada"),
        (Guid.Parse("0199a000-0000-7000-8000-000000000102"), "ben", "Ben"),
        (Guid.Parse("0199a000-0000-7000-8000-000000000103"), "cy", "Cy"),
        (Guid.Parse("0199a000-0000-7000-8000-000000000104"), "gus", "Gus"),
        (Guid.Parse("0199a000-0000-7000-8000-000000000105"), "hana", "Hana"),
    ];

    private static readonly (string Org, string User, MembershipRole Role)[] Memberships =
    [
        ("Acme", "ada", MembershipRole.Admin),
        ("Acme", "ben", MembershipRole.Member),
        ("Acme", "cy", MembershipRole.Member),
        ("Globex", "gus", MembershipRole.Admin),
        ("Globex", "hana", MembershipRole.Member),
        ("Globex", "cy", MembershipRole.Member),
    ];

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();

        var userIds = Users.Select(u => u.Id).ToList();
        var existingUsers = await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => u.Id).ToListAsync(cancellationToken);
        foreach (var (id, userName, displayName) in Users.Where(u => !existingUsers.Contains(u.Id)))
        {
            var user = new AppUser { Id = id, UserName = userName, DisplayName = displayName, Email = $"{userName}@example.test" };
            ThrowIfFailed(await users.CreateAsync(user, DemoPassword), userName);
        }

        var existingOrgs = await db.Organizations.Select(o => o.Id).ToListAsync(cancellationToken);
        foreach (var organization in Organizations.Where(o => !existingOrgs.Contains(o.Id)))
        {
            db.Organizations.Add(new Organization { Id = organization.Id, Name = organization.Name, CreatedAt = now });
        }

        var existingMemberships = await db.Memberships.Select(m => new { m.OrgId, m.UserId }).ToListAsync(cancellationToken);
        foreach (var (org, user, role) in Memberships)
        {
            var orgId = Organizations.Single(o => o.Name == org).Id;
            var userId = Users.Single(u => u.UserName == user).Id;
            if (!existingMemberships.Contains(new { OrgId = orgId, UserId = userId }))
            {
                db.Memberships.Add(new Membership { OrgId = orgId, UserId = userId, Role = role, CreatedAt = now });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static void ThrowIfFailed(IdentityResult result, string userName)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Seeding user '{userName}' failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }
}
