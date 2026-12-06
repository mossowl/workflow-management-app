using WorkflowApp.Application.Tickets;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Backend.UnitTests.Tickets;

public sealed class StatusRulesTests
{
    [Theory]
    [InlineData(TicketStatus.Open, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Resolved)]
    public void The_single_forward_step_is_allowed(TicketStatus from, TicketStatus to)
    {
        Assert.True(StatusRules.IsAllowed(from, to));
    }

    [Theory]
    [InlineData(TicketStatus.Open, TicketStatus.Resolved)] // Covers AE8: no skipping
    [InlineData(TicketStatus.Resolved, TicketStatus.Open)] // no reopening
    [InlineData(TicketStatus.Resolved, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Open)]
    public void Every_other_move_is_rejected(TicketStatus from, TicketStatus to)
    {
        Assert.False(StatusRules.IsAllowed(from, to));
    }

    [Theory]
    [InlineData(TicketStatus.Open, TicketStatus.InProgress)]
    [InlineData(TicketStatus.InProgress, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Resolved, null)]
    public void Next_names_the_only_transition_the_ui_offers(TicketStatus from, TicketStatus? next)
    {
        Assert.Equal(next, StatusRules.Next(from));
    }
}
