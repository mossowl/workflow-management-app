using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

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
            WHERE org_id = {orgId} AND role = {StoredEnum.Name(MembershipRole.Admin)}
            ORDER BY user_id
            FOR UPDATE
            """).ToListAsync(cancellationToken);

    /// <summary>
    /// Locks the given memberships FOR SHARE in one statement and returns the user IDs that are current members.
    /// Every ticket handler takes this for the actor (and a new assignee) before touching ticket rows, so a concurrent
    /// removal, which needs FOR UPDATE on the same rows, either waits for the handler to commit or makes the handler
    /// see the membership gone. Rows are locked in removal's order, administrators first by user ID and then the
    /// rest by user ID, so a handler and a removal never wait on each other in a cycle (KTD6).
    /// </summary>
    public static async Task<HashSet<Guid>> ShareMembershipsAsync(
        AppDbContext db, Guid orgId, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        [.. await db.Database.SqlQuery<Guid>($"""
            SELECT user_id AS "Value" FROM memberships
            WHERE org_id = {orgId} AND user_id = ANY({userIds.Distinct().ToArray()})
            ORDER BY (role <> {StoredEnum.Name(MembershipRole.Admin)}), user_id
            FOR SHARE
            """).ToListAsync(cancellationToken)];

    /// <summary>Locks one membership FOR UPDATE and returns its role, or null when it does not exist.</summary>
    public static async Task<MembershipRole?> LockMembershipAsync(AppDbContext db, Guid orgId, Guid userId, CancellationToken cancellationToken) =>
        (await db.Memberships.FromSql($"""
            SELECT * FROM memberships
            WHERE org_id = {orgId} AND user_id = {userId}
            FOR UPDATE
            """).AsNoTracking().ToListAsync(cancellationToken)).SingleOrDefault()?.Role;
}
