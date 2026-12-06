using WorkflowApp.Application.Notifications;

namespace WorkflowApp.Backend.UnitTests.Notifications;

/// <summary>R21: assignment notifies the new assignee; a comment notifies the assignee and the creator; never the actor.</summary>
public sealed class RecipientsTests
{
    private static readonly Guid X = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Y = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Z = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    [Fact]
    public void Assignment_notifies_the_new_assignee()
    {
        Assert.Equal([Y], Recipients.ForAssignment(actorId: X, newAssigneeId: Y));
    }

    [Fact]
    public void Assigning_to_oneself_notifies_nobody()
    {
        Assert.Empty(Recipients.ForAssignment(actorId: X, newAssigneeId: X));
    }

    [Fact]
    public void A_comment_by_the_assignee_notifies_only_the_creator()
    {
        // Covers AE12.
        Assert.Equal([Y], Recipients.ForComment(actorId: X, assigneeId: X, creatorId: Y));
    }

    [Fact]
    public void A_comment_by_a_third_member_notifies_the_assignee_and_the_creator()
    {
        Assert.Equal([X, Y], Recipients.ForComment(actorId: Z, assigneeId: X, creatorId: Y).Order());
    }

    [Fact]
    public void A_comment_where_the_assignee_is_the_creator_notifies_them_once()
    {
        Assert.Equal([X], Recipients.ForComment(actorId: Z, assigneeId: X, creatorId: X));
    }

    [Fact]
    public void A_creator_commenting_on_their_own_unassigned_ticket_notifies_nobody()
    {
        Assert.Empty(Recipients.ForComment(actorId: Y, assigneeId: null, creatorId: Y));
    }
}
