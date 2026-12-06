namespace WorkflowApp.Application.Tickets;

internal static class TicketErrors
{
    public static CommandResult<TicketView> AssigneeNotMember() => CommandResult<TicketView>.Fail(
        ProblemKind.AssigneeNotMember,
        new Dictionary<string, string[]> { ["assigneeId"] = ["Choose a current member of this organization."] });
}
