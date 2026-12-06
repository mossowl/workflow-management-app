using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Tickets;

/// <summary>Idempotent ticket creation (R11, R16, R17, R32; KTD9). Each test starts from a fresh demo seed.</summary>
public sealed class CreateTicketTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private AppFactory _factory = null!;
    private ApiSession _ada = null!;

    public async ValueTask InitializeAsync()
    {
        _factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        await _factory.ResetAsync();
        _ada = await ApiSession.SignedInAsync(_factory, "ada");
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_valid_create_returns_201_and_writes_one_ticket_one_event_and_one_key_record()
    {
        var response = await _ada.CreateTicketAsync(Acme, new { title = "  Printer jammed  ", description = "Tray 2" }, TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.JsonAsync();
        Assert.Equal("Printer jammed", ticket.GetProperty("title").GetString());
        Assert.Equal("open", ticket.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("assigneeId").ValueKind);
        Assert.Equal(Ada, ticket.GetProperty("createdById").GetGuid());
        Assert.Equal(1, ticket.GetProperty("version").GetInt32());
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{6}Z$", ticket.GetProperty("createdAt").GetString());
        Assert.Equal($"/api/organizations/{Acme}/tickets/{ticket.Id()}", response.Headers.Location?.ToString());
        Assert.False(response.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal((1L, 1L, 1L), await CountsAsync());
        Assert.Equal("created", await database.ScalarAsync<string>("SELECT kind FROM activity_events"));
    }

    [Fact]
    public async Task Creating_with_an_assignee_also_records_the_assignment()
    {
        var response = await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed", assigneeId = Ben }, TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(Ben, (await response.JsonAsync()).GetProperty("assigneeId").GetGuid());
        Assert.Equal(["assigned", "created"], await database.RowsAsync("SELECT kind FROM activity_events ORDER BY kind", r => r.GetString(0)));
    }

    [Fact]
    public async Task A_repeat_with_the_same_key_and_payload_replays_the_original_without_writing()
    {
        // Covers AE1: the response to the first request was lost, so the client retries.
        var key = TicketRequests.NewKey();
        var body = new { title = "Printer jammed", description = "" };
        var first = await (await _ada.CreateTicketAsync(Acme, body, key)).JsonAsync();

        var retry = await _ada.CreateTicketAsync(Acme, body, key);

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(first.Id(), (await retry.JsonAsync()).Id());
        Assert.Equal((1L, 1L, 1L), await CountsAsync());
    }

    [Fact]
    public async Task The_same_key_with_a_different_payload_is_a_conflict_naming_the_original()
    {
        // Covers AE2.
        var key = TicketRequests.NewKey();
        var original = await (await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key)).JsonAsync();

        var response = await _ada.CreateTicketAsync(Acme, new { title = "Printer on fire" }, key);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await Problems.ReadAsync(response);
        Assert.Equal("idempotency_mismatch", problem.GetProperty("code").GetString());
        Assert.Equal(original.Id(), problem.GetProperty("originalResourceId").GetGuid());
        Assert.Equal((1L, 1L, 1L), await CountsAsync());
    }

    [Fact]
    public async Task Ten_simultaneous_identical_creates_commit_one_ticket_and_all_name_it()
    {
        // Covers AE3.
        var key = TicketRequests.NewKey();
        var body = new { title = "Printer jammed", description = "" };

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _ada.CreateTicketAsync(Acme, body, key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.JsonAsync()).Id()));
        Assert.Single(ids.Distinct());
        Assert.Equal(9, responses.Count(r => r.Headers.Contains("Idempotent-Replayed")));
        Assert.Equal((1L, 1L, 1L), await CountsAsync());
    }

    [Fact]
    public async Task A_transaction_that_aborts_after_reserving_leaves_no_reservation_and_a_retry_succeeds()
    {
        // The first activity insert fails, rolling back the reservation made earlier in the same transaction.
        await using (var migrator = database.CreateMigratorContext())
        {
            await migrator.Database.ExecuteSqlRawAsync("""
                CREATE SEQUENCE activity_attempts;
                GRANT USAGE ON SEQUENCE activity_attempts TO wma_app;
                CREATE FUNCTION fail_first_activity() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF nextval('activity_attempts') = 1 THEN
                        RAISE EXCEPTION 'simulated failure after reservation';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE TRIGGER activity_fail_first BEFORE INSERT ON activity_events
                    FOR EACH ROW EXECUTE FUNCTION fail_first_activity();
                """, TestContext.Current.CancellationToken);
        }
        try
        {
            var key = TicketRequests.NewKey();
            var body = new { title = "Printer jammed" };

            var failed = await _ada.CreateTicketAsync(Acme, body, key);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal((0L, 0L, 0L), await CountsAsync());

            var retry = await _ada.CreateTicketAsync(Acme, body, key);
            Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
            Assert.False(retry.Headers.Contains("Idempotent-Replayed"));
            Assert.Equal((1L, 1L, 1L), await CountsAsync());
        }
        finally
        {
            await using var migrator = database.CreateMigratorContext();
            await migrator.Database.ExecuteSqlRawAsync("""
                DROP TRIGGER activity_fail_first ON activity_events;
                DROP FUNCTION fail_first_activity();
                DROP SEQUENCE activity_attempts;
                """, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_key_older_than_24_hours_is_treated_as_new()
    {
        // Covers AE11.
        var key = TicketRequests.NewKey();
        var first = await (await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key)).JsonAsync();
        await database.ExecuteAsync("UPDATE idempotency_records SET created_at = now() - interval '25 hours'");

        var again = await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key);

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        var second = await again.JsonAsync();
        Assert.NotEqual(first.Id(), second.Id());
        Assert.False(again.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal((2L, 2L, 1L), await CountsAsync());
        Assert.Equal(second.Id(), await database.ScalarAsync<Guid>("SELECT resource_id FROM idempotency_records"));
    }

    [Fact]
    public async Task A_duplicate_still_waiting_after_5_seconds_gets_409_request_in_progress_with_retry_after()
    {
        // Another transaction holds the same key's uncommitted reservation for longer than the gate waits.
        var key = TicketRequests.NewKey();
        await using var first = await LockHolder.BeginAsync(database);
        await first.ExecuteAsync($"""
            INSERT INTO idempotency_records (id, org_id, actor_id, operation, key, request_hash, status_code, resource_id, created_at)
            VALUES ('{Guid.CreateVersion7()}', '{Acme}', '{Ada}', 'create_ticket', '{key}', '\x00', 201, '{Guid.CreateVersion7()}', now())
            """);

        var waited = await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key);

        Assert.Equal(HttpStatusCode.Conflict, waited.StatusCode);
        Assert.Equal("request_in_progress", (await Problems.ReadAsync(waited)).GetProperty("code").GetString());
        Assert.Equal("1", waited.Headers.GetValues("Retry-After").Single());
        await first.RollbackAsync();

        var retry = await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal((1L, 1L, 1L), await CountsAsync());
    }

    [Fact]
    public async Task Keys_are_scoped_to_the_actor()
    {
        var key = TicketRequests.NewKey();
        var cy = await ApiSession.SignedInAsync(_factory, "cy");

        await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key);
        var cys = await cy.CreateTicketAsync(Acme, new { title = "Something else" }, key);

        Assert.Equal(HttpStatusCode.Created, cys.StatusCode);
        Assert.Equal((2L, 2L, 2L), await CountsAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("short")]
    [InlineData("has spaces in it")]
    public async Task A_missing_or_malformed_idempotency_key_is_rejected(string? key)
    {
        var response = await _ada.CreateTicketAsync(Acme, new { title = "Printer jammed" }, key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_idempotency_key", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        Assert.Equal((0L, 0L, 0L), await CountsAsync());
    }

    [Fact]
    public async Task Invalid_fields_get_field_errors_and_reserve_no_key()
    {
        var key = TicketRequests.NewKey();

        var response = await _ada.CreateTicketAsync(Acme, new { title = "   ", description = new string('d', 10_001) }, key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await Problems.ReadAsync(response);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.Equal("Enter a title.", problem.GetProperty("errors").GetProperty("title")[0].GetString());
        Assert.Equal("Use at most 10000 characters.", problem.GetProperty("errors").GetProperty("description")[0].GetString());
        Assert.Equal((0L, 0L, 0L), await CountsAsync());

        var valid = await _ada.CreateTicketAsync(Acme, new { title = "Now valid" }, key);
        Assert.Equal(HttpStatusCode.Created, valid.StatusCode);
    }

    [Fact]
    public async Task A_201_character_title_is_rejected()
    {
        var response = await _ada.CreateTicketAsync(Acme, new { title = new string('t', 201) }, TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Use at most 200 characters.", (await Problems.ReadAsync(response)).GetProperty("errors").GetProperty("title")[0].GetString());
    }

    [Fact]
    public async Task Assigning_at_creation_to_a_non_member_is_rejected_with_422()
    {
        var response = await _ada.CreateTicketAsync(Acme, new { title = "Cross-org", assigneeId = Gus }, TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("assignee_not_member", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        Assert.Equal((0L, 0L, 0L), await CountsAsync());
    }

    private async Task<(long Tickets, long Events, long Keys)> CountsAsync() =>
        (await database.ScalarAsync<long>("SELECT count(*) FROM tickets"),
         await database.ScalarAsync<long>("SELECT count(*) FROM activity_events"),
         await database.ScalarAsync<long>("SELECT count(*) FROM idempotency_records"));
}
