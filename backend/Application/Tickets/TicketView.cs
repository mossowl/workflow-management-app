using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Tickets;

public sealed record TicketView(
    Guid Id,
    string Title,
    string Description,
    TicketStatus Status,
    Guid? AssigneeId,
    Guid CreatedById,
    int Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static TicketView From(Ticket t) =>
        new(t.Id, t.Title, t.Description, t.Status, t.AssigneeId, t.CreatedById, t.Version, t.CreatedAt, t.UpdatedAt);
}

/// <summary>Activity event kinds and their payloads (stored as jsonb).</summary>
public static class ActivityKinds
{
    public const string Created = "created";
    public const string TitleChanged = "title_changed";
    public const string DescriptionChanged = "description_changed";
    public const string Assigned = "assigned";
    public const string Unassigned = "unassigned";
    public const string StatusChanged = "status_changed";
    public const string Commented = "commented";
}
