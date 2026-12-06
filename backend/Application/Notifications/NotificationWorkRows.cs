using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Notifications;

/// <summary>
/// Pending work rows for an event, one per recipient, added to the mutation's own unit of work so they commit or roll
/// back with it (KTD12). The worker turns them into notifications.
/// </summary>
public static class NotificationWorkRows
{
    public static IEnumerable<NotificationWork> For(ActivityEvent activity, IEnumerable<Guid> recipients) =>
        recipients.Select(recipient => new NotificationWork
        {
            Id = Guid.CreateVersion7(activity.CreatedAt),
            OrgId = activity.OrgId,
            EventId = activity.Id,
            RecipientId = recipient,
            State = NotificationWorkState.Pending,
            Attempts = 0,
            NextAttemptAt = activity.CreatedAt,
            CreatedAt = activity.CreatedAt,
            UpdatedAt = activity.CreatedAt,
        });
}
