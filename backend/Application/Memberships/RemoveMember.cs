using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Memberships;

public enum RemoveMemberOutcome
{
    Removed,
    NotFound,
    Forbidden,
    LastAdministrator,
}

/// <summary>
/// An administrator removes a membership (R9, R30). In one transaction: lock the administrators, recheck the actor,
/// refuse to leave zero administrators, lock the target, unassign the target's tickets with an activity event each,
/// then delete the membership.
/// </summary>
public sealed class RemoveMember(AppDbContext db, TimeProvider clock)
{
    public const string AssigneeRemovedKind = "assignee_removed";

    public Task<RemoveMemberOutcome> ExecuteAsync(Guid orgId, Guid actorId, Guid targetId, CancellationToken cancellationToken) =>
        TransientRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var administrators = await MembershipLocks.LockAdministratorsAsync(db, orgId, cancellationToken);
            if (!administrators.Contains(actorId))
            {
                // The actor was demoted or removed after the scope check, possibly by the removal we just waited for.
                var stillMember = await db.Memberships.AnyAsync(m => m.OrgId == orgId && m.UserId == actorId, cancellationToken);
                return stillMember ? RemoveMemberOutcome.Forbidden : RemoveMemberOutcome.NotFound;
            }

            if (administrators.Contains(targetId))
            {
                // The target's row is already locked with the administrators.
                if (administrators.Count == 1)
                {
                    return RemoveMemberOutcome.LastAdministrator;
                }
            }
            else if (await MembershipLocks.LockMembershipAsync(db, orgId, targetId, cancellationToken) is null)
            {
                return RemoveMemberOutcome.NotFound;
            }

            var now = clock.GetUtcNow();
            var unassigned = await db.Database.SqlQuery<Guid>($"""
                UPDATE tickets SET assignee_id = NULL, version = version + 1, updated_at = {now}
                WHERE org_id = {orgId} AND assignee_id = {targetId}
                RETURNING id AS "Value"
                """).ToListAsync(cancellationToken);
            var payload = JsonSerializer.Serialize(new { previousAssigneeId = targetId, reason = "membership_removed" });
            db.ActivityEvents.AddRange(unassigned.Order().Select(ticketId => new ActivityEvent
            {
                Id = Guid.CreateVersion7(now),
                OrgId = orgId,
                TicketId = ticketId,
                ActorId = actorId,
                Kind = AssigneeRemovedKind,
                Payload = payload,
                CreatedAt = now,
            }));
            await db.SaveChangesAsync(cancellationToken);
            await db.Memberships.Where(m => m.OrgId == orgId && m.UserId == targetId).ExecuteDeleteAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return RemoveMemberOutcome.Removed;
        }, cancellationToken);
}
