using System.Net;
using System.Text.Json;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Tickets;

/// <summary>Versioned ticket edits (R11, R12, R15, R31, R33; KTD8). Each test starts from a fresh demo seed.</summary>
public sealed class UpdateTicketTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private AppFactory _factory = null!;
    private ApiSession _ada = null!;
    private Guid _ticket;

    public async ValueTask InitializeAsync()
    {
        _factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        await _factory.ResetAsync();
        _ada = await ApiSession.SignedInAsync(_factory, "ada");
        _ticket = (await _ada.CreateTicketAsync(Acme, "Printer jammed")).Id();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_multi_field_change_bumps_the_version_once_and_writes_one_event_per_attribute()
    {
        var response = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, title = "Printer jammed again", assigneeId = Ben, status = "in_progress" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ticket = await response.JsonAsync();
        Assert.Equal(2, ticket.GetProperty("version").GetInt32());
        Assert.Equal("Printer jammed again", ticket.GetProperty("title").GetString());
        Assert.Equal(Ben, ticket.GetProperty("assigneeId").GetGuid());
        Assert.Equal("in_progress", ticket.GetProperty("status").GetString());
        Assert.Equal(["assigned", "created", "status_changed", "title_changed"], await KindsAsync());
    }

    [Fact]
    public async Task Two_editors_from_the_same_version_get_one_success_and_one_conflict_with_the_current_ticket()
    {
        // Covers AE4.
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, description = "v2" });
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 2, description = "v3" });

        var first = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 3, title = "Ada's title" });
        var second = await ben.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 3, description = "Ben's description" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(4, (await first.JsonAsync()).GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = await Problems.ReadAsync(second);
        Assert.Equal("version_conflict", problem.GetProperty("code").GetString());
        Assert.Equal(4, problem.GetProperty("currentVersion").GetInt32());
        Assert.Equal("Ada's title", problem.GetProperty("ticket").GetProperty("title").GetString());
        Assert.Equal("v3", await database.ScalarAsync<string>($"SELECT description FROM tickets WHERE id = '{_ticket}'"));
    }

    [Fact]
    public async Task A_stale_edit_from_another_organization_is_404_not_a_revealing_conflict()
    {
        // Covers AE5.
        var gus = await ApiSession.SignedInAsync(_factory, "gus");
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, title = "v2" });

        var acmeRoute = await gus.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, title = "stale" });
        var globexRoute = await gus.PatchTicketAsync(Globex, _ticket, new { expectedVersion = 1, title = "stale" });

        Assert.Equal(HttpStatusCode.NotFound, acmeRoute.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, globexRoute.StatusCode);
        Assert.Equal(await Problems.WithoutRequestIdAsync(acmeRoute), await Problems.WithoutRequestIdAsync(globexRoute));
    }

    [Fact]
    public async Task Assigning_a_user_from_another_organization_is_422()
    {
        // Covers AE6 at the API.
        var response = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, assigneeId = Gus });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("assignee_not_member", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        Assert.Equal(1, await database.ScalarAsync<int>($"SELECT version FROM tickets WHERE id = '{_ticket}'"));
    }

    [Fact]
    public async Task An_open_ticket_cannot_jump_to_resolved()
    {
        // Covers AE8.
        var response = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, status = "resolved" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await Problems.ReadAsync(response);
        Assert.Equal("invalid_transition", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("status", out _));
    }

    [Fact]
    public async Task An_in_progress_ticket_cannot_move_back_to_open()
    {
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, status = "in_progress" });

        var response = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 2, status = "open" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("invalid_transition", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Resolved_tickets_cannot_be_reopened_but_stay_editable()
    {
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, status = "in_progress" });
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 2, status = "resolved" });

        var reopen = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 3, status = "in_progress" });
        var edit = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 3, title = "Fixed by replacing roller", assigneeId = Cy });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, reopen.StatusCode);
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Equal(4, (await edit.JsonAsync()).GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Saving_the_current_values_changes_nothing()
    {
        // R33: a no-op keeps the version and writes no event.
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, assigneeId = Ben });

        var response = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 2, title = "  Printer jammed ", status = "open", assigneeId = Ben });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await response.JsonAsync()).GetProperty("version").GetInt32());
        Assert.Equal(["assigned", "created"], await KindsAsync());
    }

    [Fact]
    public async Task Unassigning_with_an_explicit_null_writes_an_unassigned_event()
    {
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, assigneeId = Ben });

        var response = await _ada.SendAsync(HttpMethod.Patch, $"/api/organizations/{Acme}/tickets/{_ticket}",
            JsonDocument.Parse("""{ "expectedVersion": 2, "assigneeId": null }""").RootElement);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await response.JsonAsync()).GetProperty("assigneeId").ValueKind);
        Assert.Equal(["assigned", "created", "unassigned"], await KindsAsync());
    }

    [Fact]
    public async Task An_edit_without_expected_version_or_with_an_invalid_title_gets_field_errors()
    {
        var response = await _ada.PatchTicketAsync(Acme, _ticket, new { title = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Problems.ReadAsync(response)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("expectedVersion", out _));
        Assert.True(errors.TryGetProperty("title", out _));
    }

    [Fact]
    public async Task A_missing_ticket_is_404()
    {
        var response = await _ada.PatchTicketAsync(Acme, Guid.CreateVersion7(), new { expectedVersion = 1, title = "x" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private Task<List<string>> KindsAsync() =>
        database.RowsAsync($"SELECT kind FROM activity_events WHERE ticket_id = '{_ticket}' ORDER BY kind", r => r.GetString(0));
}
