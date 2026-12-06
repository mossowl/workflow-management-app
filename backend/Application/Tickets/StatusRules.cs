using WorkflowApp.Persistence;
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

    public const string UnknownStatusMessage = "Use open, in_progress, or resolved.";

    /// <summary>Parses a status by its wire name (<c>open</c>, <c>in_progress</c>, <c>resolved</c>).</summary>
    public static bool TryParse(string? name, out TicketStatus status) => StoredEnum.TryParse(name, out status);
}
