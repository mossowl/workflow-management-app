using System.Net;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

/// <summary>Assignment and comment mutations write per-recipient work rows in their own transaction (R21, KTD12).</summary>
public sealed class WorkProductionTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private AppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        _factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        await _factory.ResetAsync();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_assignee_commenting_on_someone_elses_ticket_notifies_only_the_creator()
    {
        // Covers AE12: X = Ben (assignee), Y = Ada (creator).
        var ada = await ApiSession.SignedInAsync(_factory, "ada");
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        var ticket = (await ada.CreateTicketAsync(Acme, "Printer jammed", assigneeId: Ben)).Id();
        await ClearWorkAsync();

        await ben.AddCommentAsync(Acme, ticket, "Looking now.", TicketRequests.NewKey());

        Assert.Equal([(Ada, "commented", "pending")], await WorkAsync());
    }

    [Fact]
    public async Task Assignment_at_creation_and_by_edit_notifies_the_new_assignee()
    {
        var ada = await ApiSession.SignedInAsync(_factory, "ada");

        var ticket = (await ada.CreateTicketAsync(Acme, "Printer jammed", assigneeId: Ben)).Id();
        await ada.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, assigneeId = Cy });

        Assert.Equal([(Ben, "assigned", "pending"), (Cy, "assigned", "pending")], await WorkAsync());
    }

    [Fact]
    public async Task A_creator_commenting_on_their_own_unassigned_ticket_writes_no_work()
    {
        var ada = await ApiSession.SignedInAsync(_factory, "ada");
        var ticket = (await ada.CreateTicketAsync(Acme, "Printer jammed")).Id();

        await ada.AddCommentAsync(Acme, ticket, "Note to self.", TicketRequests.NewKey());

        Assert.Empty(await WorkAsync());
    }

    [Fact]
    public async Task Self_assignment_unassignment_and_status_changes_write_no_work()
    {
        var ada = await ApiSession.SignedInAsync(_factory, "ada");
        var ticket = (await ada.CreateTicketAsync(Acme, "Printer jammed", assigneeId: Ada)).Id();

        await ada.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, status = "in_progress" });
        await ada.SendAsync(HttpMethod.Patch, $"/api/organizations/{Acme}/tickets/{ticket}",
            System.Text.Json.JsonDocument.Parse("""{ "expectedVersion": 2, "assigneeId": null }""").RootElement);

        Assert.Empty(await WorkAsync());
    }

    [Fact]
    public async Task A_comment_where_the_assignee_is_also_the_creator_writes_one_row()
    {
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        var cy = await ApiSession.SignedInAsync(_factory, "cy");
        var ticket = (await ben.CreateTicketAsync(Acme, "Mine", assigneeId: Ben)).Id();

        await cy.AddCommentAsync(Acme, ticket, "Need help?", TicketRequests.NewKey());

        Assert.Equal([(Ben, "commented", "pending")], await WorkAsync());
    }

    [Fact]
    public async Task A_mutation_that_rolls_back_leaves_no_work_and_no_activity()
    {
        // A trigger fails the work-row insert, which is the last write of the comment's transaction.
        var ada = await ApiSession.SignedInAsync(_factory, "ada");
        var ticket = (await ada.CreateTicketAsync(Acme, "Printer jammed", assigneeId: Ben)).Id();
        await ClearWorkAsync();
        var eventsBefore = await database.ScalarAsync<long>("SELECT count(*) FROM activity_events");
        await using (var migrator = database.CreateMigratorContext())
        {
            await migrator.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION fail_work() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'simulated failure writing notification work'; END $$;
                CREATE TRIGGER work_fail BEFORE INSERT ON notification_work FOR EACH ROW EXECUTE FUNCTION fail_work();
                """, TestContext.Current.CancellationToken);
        }
        try
        {
            var response = await ada.AddCommentAsync(Acme, ticket, "This will not stick.", TicketRequests.NewKey());

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Empty(await WorkAsync());
            Assert.Equal(eventsBefore, await database.ScalarAsync<long>("SELECT count(*) FROM activity_events"));
            Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM comments"));
        }
        finally
        {
            await using var migrator = database.CreateMigratorContext();
            await migrator.Database.ExecuteSqlRawAsync("DROP TRIGGER work_fail ON notification_work; DROP FUNCTION fail_work();",
                TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_recipient_reassigned_later_keeps_their_work_because_work_is_per_event()
    {
        var ada = await ApiSession.SignedInAsync(_factory, "ada");
        var ticket = (await ada.CreateTicketAsync(Acme, "Printer jammed", assigneeId: Ben)).Id();

        await ada.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, assigneeId = Cy });

        Assert.Contains((Ben, "assigned", "pending"), await WorkAsync());
    }

    private Task<int> ClearWorkAsync() => database.ExecuteAsync("DELETE FROM notification_work");

    private Task<List<(Guid Recipient, string Kind, string State)>> WorkAsync() =>
        database.RowsAsync("""
            SELECT w.recipient_id, e.kind, w.state FROM notification_work w
            JOIN activity_events e ON e.id = w.event_id ORDER BY e.created_at, w.recipient_id
            """, r => (r.GetGuid(0), r.GetString(1), r.GetString(2)));
}
