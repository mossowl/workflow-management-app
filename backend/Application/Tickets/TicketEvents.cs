using System.Text.Json;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Tickets;

// Activity payloads, stored as camelCase jsonb and returned as-is in the timeline.
internal sealed record CreatedPayload(string Title);
internal sealed record TitleChangedPayload(string From, string To);
internal sealed record DescriptionChangedPayload;
internal sealed record AssignedPayload(Guid AssigneeId, Guid? PreviousAssigneeId);
internal sealed record UnassignedPayload(Guid? PreviousAssigneeId);
internal sealed record StatusChangedPayload(string From, string To);
internal sealed record CommentedPayload(Guid CommentId);

/// <summary>
/// Builds the activity events one transaction writes for a ticket. Each event is one microsecond after the previous
/// one, so events from the same transaction keep their written order on the timeline's (created_at, id) sort; ties on
/// created_at would otherwise fall to random UUIDv7 bits.
/// </summary>
internal sealed class TicketEvents(Guid orgId, Guid ticketId, Guid actorId, DateTimeOffset now)
{
    private int _sequence;

    public TicketEvents(Ticket ticket, Guid actorId, DateTimeOffset now) : this(ticket.OrgId, ticket.Id, actorId, now)
    {
    }

    public ActivityEvent Next(string kind, object payload)
    {
        var createdAt = now.AddTicks(_sequence++ * TimeSpan.TicksPerMicrosecond);
        return new ActivityEvent
        {
            Id = Guid.CreateVersion7(createdAt),
            OrgId = orgId,
            TicketId = ticketId,
            ActorId = actorId,
            Kind = kind,
            Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            CreatedAt = createdAt,
        };
    }
}
