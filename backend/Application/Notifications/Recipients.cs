namespace WorkflowApp.Application.Notifications;

/// <summary>Who an event notifies (R21). Never the actor, never anyone twice.</summary>
public static class Recipients
{
    /// <summary>An assignment notifies the new assignee.</summary>
    public static IReadOnlyList<Guid> ForAssignment(Guid actorId, Guid newAssigneeId) =>
        newAssigneeId == actorId ? [] : [newAssigneeId];

    /// <summary>A comment notifies the ticket's assignee and its creator.</summary>
    public static IReadOnlyList<Guid> ForComment(Guid actorId, Guid? assigneeId, Guid creatorId) =>
        [.. new[] { assigneeId, creatorId }.OfType<Guid>().Distinct().Where(id => id != actorId)];
}
