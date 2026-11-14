using Microsoft.EntityFrameworkCore;
using WorkflowApp.Application.Tickets;
using WorkflowApp.Persistence;

namespace WorkflowApp.Application.Notifications;

/// <param name="Kind">The event that caused it: <c>assigned</c> or <c>commented</c>.</param>
public sealed record NotificationView(
    Guid Id, Guid TicketId, string TicketTitle, string Kind, PersonView Actor, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

/// <summary>
/// A user's notifications in one organization (R29). Every query filters on recipient = caller; the route's
/// organization filter has already checked the caller is a current member (R23).
/// </summary>
public sealed class NotificationQueries(AppDbContext db, TimeProvider clock)
{
    private const int PageSize = 25;

    public async Task<CommandResult<Page<NotificationView>>> ListAsync(Guid orgId, Guid userId, string? cursor, CancellationToken cancellationToken)
    {
        var filterHash = Cursor.FilterHash("notifications", userId.ToString());
        var query = db.Notifications.AsNoTracking().Where(n => n.OrgId == orgId && n.RecipientId == userId);
        if (!string.IsNullOrEmpty(cursor))
        {
            if (!Cursor.TryDecode(cursor, filterHash, out var after))
            {
                return CommandResult<Page<NotificationView>>.Fail(ProblemKind.InvalidCursor);
            }
            query = query.Where(n => EF.Functions.LessThan(ValueTuple.Create(n.CreatedAt, n.Id), ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        var rows = await (
            from n in query
            join e in db.ActivityEvents on new { n.OrgId, Id = n.EventId } equals new { e.OrgId, e.Id }
            join t in db.Tickets on new { n.OrgId, Id = n.TicketId } equals new { t.OrgId, t.Id }
            join u in db.Users on e.ActorId equals u.Id
            orderby n.CreatedAt descending, n.Id descending
            select new
            {
                n.Id,
                n.TicketId,
                t.Title,
                e.Kind,
                Actor = new PersonView(u.Id, u.DisplayName, !db.Memberships.Any(m => m.OrgId == orgId && m.UserId == u.Id)),
                n.CreatedAt,
                n.ReadAt,
            }).Take(PageSize + 1).ToListAsync(cancellationToken);

        var items = rows.Take(PageSize).Select(r => new NotificationView(r.Id, r.TicketId, r.Title, r.Kind, r.Actor, r.CreatedAt, r.ReadAt)).ToList();
        var next = rows.Count > PageSize ? Cursor.Encode(items[^1].CreatedAt, items[^1].Id, filterHash) : null;
        return CommandResult<Page<NotificationView>>.Ok(new Page<NotificationView>(items, next));
    }

    public Task<int> UnreadCountAsync(Guid orgId, Guid userId, CancellationToken cancellationToken) =>
        db.Notifications.CountAsync(n => n.OrgId == orgId && n.RecipientId == userId && n.ReadAt == null, cancellationToken);

    /// <summary>Marks one notification read, keeping the first read time. False when it is not the caller's.</summary>
    public async Task<bool> MarkReadAsync(Guid orgId, Guid userId, Guid notificationId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNowMicros();
        return await db.Notifications
            .Where(n => n.OrgId == orgId && n.RecipientId == userId && n.Id == notificationId)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now), cancellationToken) == 1;
    }

    /// <summary>
    /// Marks read every unread notification up to and including <paramref name="upToId"/>, the newest one the user has
    /// seen, so a notification that arrived after they looked stays unread. False when it is not the caller's.
    /// </summary>
    public async Task<bool> MarkAllReadAsync(Guid orgId, Guid userId, Guid upToId, CancellationToken cancellationToken)
    {
        var upTo = await db.Notifications.AsNoTracking()
            .Where(n => n.OrgId == orgId && n.RecipientId == userId && n.Id == upToId)
            .Select(n => new { n.CreatedAt, n.Id })
            .SingleOrDefaultAsync(cancellationToken);
        if (upTo is null)
        {
            return false;
        }
        var now = clock.UtcNowMicros();
        await db.Notifications
            .Where(n => n.OrgId == orgId && n.RecipientId == userId && n.ReadAt == null
                && EF.Functions.LessThanOrEqual(ValueTuple.Create(n.CreatedAt, n.Id), ValueTuple.Create(upTo.CreatedAt, upTo.Id)))
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, now), cancellationToken);
        return true;
    }
}
