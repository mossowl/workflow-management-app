using System.Net;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Memberships;

/// <summary>
/// Ticket handlers against a concurrent membership removal (KTD6), with deterministic interleavings: a test
/// connection holds the locks a removal would hold, the request is shown to block, then the "removal" commits or
/// rolls back and the request's outcome is checked. No outcome may come from a deadlock retry.
/// </summary>
public sealed class TicketLockOrderTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private static readonly TimeSpan Blocked = TimeSpan.FromMilliseconds(700);
    private readonly DatabaseCommandCounter _counter = new();
    private AppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        _factory = new AppFactory(database.AppConnectionString,
            new Dictionary<string, string?> { ["Testing:ResetEndpoint"] = "true" }, _counter.Attach);
        await _factory.ResetAsync();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData(true, HttpStatusCode.NotFound)]
    [InlineData(false, HttpStatusCode.OK)]
    public async Task An_edit_waits_for_a_removal_of_its_actor_and_then_follows_its_outcome(bool removalCommits, HttpStatusCode expected)
    {
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        var ticket = (await ben.CreateTicketAsync(Acme, "Ben's ticket", assigneeId: Ben)).Id();
        await using var removal = await LockHolder.BeginAsync(database);
        await removal.ExecuteAsync(LockMembership(Ben));

        var edit = ben.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, title = "Edited" });
        await Task.Delay(Blocked, TestContext.Current.CancellationToken);
        Assert.False(edit.IsCompleted, "the edit must wait for the membership lock");
        if (removalCommits)
        {
            await removal.ExecuteAsync(RemoveMembership(Ben));
            await removal.CommitAsync();
        }
        else
        {
            await removal.RollbackAsync();
        }

        Assert.Equal(expected, (await edit).StatusCode);
        Assert.Equal(removalCommits ? 0L : 1L, await database.ScalarAsync<long>($"SELECT count(*) FROM tickets WHERE assignee_id = '{Ben}'"));
        AssertNoRetry(handlerRequests: 2); // create + edit
    }

    [Fact]
    public async Task Assigning_a_member_who_is_being_removed_waits_and_is_then_rejected()
    {
        var cy = await ApiSession.SignedInAsync(_factory, "cy");
        var ticket = (await cy.CreateTicketAsync(Acme, "Needs an owner")).Id();
        await using var removal = await LockHolder.BeginAsync(database);
        await removal.ExecuteAsync(LockMembership(Ben));

        var assign = cy.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, assigneeId = Ben });
        await Task.Delay(Blocked, TestContext.Current.CancellationToken);
        Assert.False(assign.IsCompleted, "the assignment must wait for the assignee's membership lock");
        await removal.ExecuteAsync(RemoveMembership(Ben));
        await removal.CommitAsync();

        var response = await assign;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("assignee_not_member", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        Assert.Equal(0L, await database.ScalarAsync<long>($"SELECT count(*) FROM tickets WHERE assignee_id = '{Ben}'"));
        AssertNoRetry(handlerRequests: 2);
    }

    [Fact]
    public async Task Assigning_an_administrator_locks_in_removal_order_so_removing_the_actor_cannot_deadlock()
    {
        // Ben assigns a ticket to Ada while Ada removes Ben. A removal locks the administrators (Ada) first, then the
        // target (Ben). Holding Ada's lock here, Ben's request must queue on Ada without holding Ben, so the
        // "removal" can still lock Ben. Locking the actor first (Ben, then Ada) would close a cycle: a deadlock.
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        var ticket = (await ben.CreateTicketAsync(Acme, "For Ada")).Id();
        await using var removal = await LockHolder.BeginAsync(database);
        await removal.ExecuteAsync(LockMembership(Ada));

        var assign = ben.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, assigneeId = Ada });
        await Task.Delay(Blocked, TestContext.Current.CancellationToken);
        Assert.False(assign.IsCompleted, "the assignment must wait for the administrator's lock");
        await removal.ExecuteAsync("SET LOCAL lock_timeout = '2s'");
        await removal.ExecuteAsync(LockMembership(Ben)); // throws 55P03 if the request already holds Ben
        await removal.ExecuteAsync(RemoveMembership(Ben));
        await removal.CommitAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await assign).StatusCode);
        AssertNoRetry(handlerRequests: 2);
    }

    [Fact]
    public async Task Racing_removal_against_an_assignment_to_an_administrator_never_deadlocks()
    {
        for (var round = 0; round < 10; round++)
        {
            await _factory.ResetAsync();
            var ada = await ApiSession.SignedInAsync(_factory, "ada");
            var ben = await ApiSession.SignedInAsync(_factory, "ben");
            var ticket = (await ben.CreateTicketAsync(Acme, $"Round {round}")).Id();

            var responses = await Task.WhenAll(
                ben.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, assigneeId = Ada }),
                ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}"));

            Assert.Contains(responses[0].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
            Assert.Equal(HttpStatusCode.NoContent, responses[1].StatusCode);
        }
        AssertNoRetry(handlerRequests: 20); // a create and an assignment per round
    }

    /// <summary>One share-lock statement per handler request: none was retried after a deadlock.</summary>
    private void AssertNoRetry(int handlerRequests) => Assert.Equal(handlerRequests, _counter.ShareLockStatements);

    private static string LockMembership(Guid user) =>
        $"SELECT 1 FROM memberships WHERE org_id = '{Acme}' AND user_id = '{user}' FOR UPDATE";

    /// <summary>What RemoveMember does after its locks: unassign, then delete.</summary>
    private static string RemoveMembership(Guid user) => $"""
        UPDATE tickets SET assignee_id = NULL, version = version + 1 WHERE org_id = '{Acme}' AND assignee_id = '{user}';
        DELETE FROM memberships WHERE org_id = '{Acme}' AND user_id = '{user}';
        """;
}
