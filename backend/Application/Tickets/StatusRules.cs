using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Tickets;

/// <summary>The fixed workflow, forward only: open → in progress → resolved (R12). No reopening.</summary>
public static class StatusRules
{
    public static TicketStatus? Next(TicketStatus current) => current switch
    {
        TicketStatus.Open => TicketStatus.InProgress,
        TicketStatus.InProgress => TicketStatus.Resolved,
        _ => null,
    };

    public static bool IsAllowed(TicketStatus from, TicketStatus to) => Next(from) == to;
}
