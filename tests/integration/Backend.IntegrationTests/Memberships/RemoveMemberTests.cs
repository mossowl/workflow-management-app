using System.Net;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Memberships;

/// <summary>Administrator removal of memberships (R9, R10, R30). Each test starts from a fresh demo seed.</summary>
public sealed class RemoveMemberTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private AppFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        _factory = new AppFactory(database.AppConnectionString, new Dictionary<string, string?> { ["Testing:ResetEndpoint"] = "true" });
        Assert.Equal(HttpStatusCode.NoContent, (await _factory.CreateClient().PostAsync("/api/test/reset", null)).StatusCode);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_only_administrator_cannot_remove_themselves()
    {
        // Covers AE9.
        var ada = await ApiSession.SignedInAsync(_factory, "ada");

        var response = await ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ada}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("last_administrator", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(*) FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Ada}'"));
    }

    [Fact]
    public async Task An_administrator_can_remove_themselves_when_another_administrator_remains()
    {
        await database.ExecuteAsync($"UPDATE memberships SET role = 'admin' WHERE org_id = '{Acme}' AND user_id = '{Ben}'");
        var ada = await ApiSession.SignedInAsync(_factory, "ada");

        var response = await ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ada}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ada.GetAsync($"/api/organizations/{Acme}/members")).StatusCode);
    }

    [Fact]
    public async Task A_member_who_is_not_an_administrator_gets_403()
    {
        var ben = await ApiSession.SignedInAsync(_factory, "ben");

        var response = await ben.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Cy}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("forbidden", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
        Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(*) FROM memberships WHERE org_id = '{Acme}' AND user_id = '{Cy}'"));
    }

    [Fact]
    public async Task Removing_someone_who_is_not_a_member_returns_404()
    {
        var ada = await ApiSession.SignedInAsync(_factory, "ada");

        Assert.Equal(HttpStatusCode.NotFound, (await ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Gus}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Guid.CreateVersion7()}")).StatusCode);
    }

    [Fact]
    public async Task Removal_unassigns_the_members_tickets_with_an_activity_event_each()
    {
        // Covers AE10.
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        await database.ExecuteAsync($"""
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at) VALUES
              ('{first}', '{Acme}', 'One', '', 'open', '{Ben}', '{Ada}', 3, now(), now()),
              ('{second}', '{Acme}', 'Two', '', 'in_progress', '{Ben}', '{Ada}', 1, now(), now()),
              ('{other}', '{Acme}', 'Cy''s', '', 'open', '{Cy}', '{Ada}', 1, now(), now());
            """);
        var ada = await ApiSession.SignedInAsync(_factory, "ada");

        var response = await ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var tickets = await database.RowsAsync(
            $"SELECT id, assignee_id, version FROM tickets WHERE org_id = '{Acme}' ORDER BY title",
            r => (r.GetGuid(0), r.IsDBNull(1) ? (Guid?)null : r.GetGuid(1), r.GetInt32(2)));
        Assert.Equal([(other, Cy, 1), (first, null, 4), (second, null, 2)], tickets);
        var events = await database.RowsAsync(
            "SELECT e.ticket_id, e.actor_id, e.kind, e.payload->>'previousAssigneeId' FROM activity_events e JOIN tickets t ON t.id = e.ticket_id ORDER BY t.title",
            r => (r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3)));
        Assert.Equal([(first, Ada, "assignee_removed", Ben.ToString()), (second, Ada, "assignee_removed", Ben.ToString())], events);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM notification_work"));
    }

    [Fact]
    public async Task A_removed_member_is_denied_on_their_next_request_and_left_off_the_members_list()
    {
        // Covers R10: Ben's session stays valid, but his next Acme request is the non-disclosing 404.
        var ada = await ApiSession.SignedInAsync(_factory, "ada");
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        Assert.Equal(HttpStatusCode.OK, (await ben.GetAsync($"/api/organizations/{Acme}/members")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await ben.GetAsync($"/api/organizations/{Acme}/members")).StatusCode);
        Assert.Equal("[]", await (await ben.GetAsync("/api/organizations")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var members = await (await ada.GetAsync($"/api/organizations/{Acme}/members")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(Ben.ToString(), members, StringComparison.Ordinal);
    }
}
