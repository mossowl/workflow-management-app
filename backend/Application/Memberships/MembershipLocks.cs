using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence;

namespace WorkflowApp.Application.Memberships;

/// <summary>
/// Row locks on memberships, taken in the fixed order of KTD6. Call inside an open transaction.
/// </summary>
public static class MembershipLocks
{
    /// <summary>
    /// Locks every administrator membership of the organization FOR UPDATE in user-ID order and returns their user IDs.
    /// Removal takes this lock first, so concurrent removals queue here instead of deadlocking, and a waiter re-reads
    /// the rows after the winner commits.
    /// </summary>
    public static Task<List<Guid>> LockAdministratorsAsync(AppDbContext db, Guid orgId, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT user_id AS "Value" FROM memberships
            WHERE org_id = {orgId} AND role = 'admin'
            ORDER BY user_id
            FOR UPDATE
            """).ToListAsync(cancellationToken);

    /// <summary>Locks one membership FOR UPDATE and returns its role, or null when it does not exist.</summary>
    public static async Task<string?> LockMembershipAsync(AppDbContext db, Guid orgId, Guid userId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<string>($"""
            SELECT role AS "Value" FROM memberships
            WHERE org_id = {orgId} AND user_id = {userId}
            FOR UPDATE
            """).ToListAsync(cancellationToken)).SingleOrDefault();
}
