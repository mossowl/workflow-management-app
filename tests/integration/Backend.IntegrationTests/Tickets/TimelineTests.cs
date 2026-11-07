using System.Net;
using System.Text.Json;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Tickets;

/// <summary>Ticket detail and the merged, deterministic timeline (R13, KTD11).</summary>
public sealed class TimelineTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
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
    public async Task Detail_returns_the_ticket_its_creator_and_the_first_timeline_page()
    {
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, assigneeId = Ben });

        var detail = await DetailAsync();

        Assert.Equal(2, detail.GetProperty("ticket").GetProperty("version").GetInt32());
        Assert.Equal("Ada", detail.GetProperty("createdBy").GetProperty("displayName").GetString());
        var items = detail.GetProperty("timeline").GetProperty("items");
        Assert.Equal(["created", "assigned"], items.EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
        Assert.Equal("Ada", items[1].GetProperty("actor").GetProperty("displayName").GetString());
        Assert.Equal("Ben", items[1].GetProperty("subject").GetProperty("displayName").GetString());
        Assert.False(items[1].GetProperty("actor").GetProperty("formerMember").GetBoolean());
    }

    [Fact]
    public async Task Entries_with_identical_timestamps_order_by_id_the_same_way_on_every_read()
    {
        for (var i = 0; i < 5; i++)
        {
            await _ada.AddCommentAsync(Acme, _ticket, $"Comment {i}", TicketRequests.NewKey());
        }
        await database.ExecuteAsync($"UPDATE activity_events SET created_at = timestamptz '2026-10-12 10:00:00Z' WHERE ticket_id = '{_ticket}'");

        var first = Ids(await DetailAsync());
        var second = Ids(await DetailAsync());

        Assert.Equal(first, second);
        Assert.Equal(first.OrderBy(id => id.ToString("N"), StringComparer.Ordinal), first);
    }

    [Fact]
    public async Task The_timeline_pages_at_50_ascending_with_a_cursor()
    {
        for (var i = 0; i < 55; i++)
        {
            await _ada.AddCommentAsync(Acme, _ticket, $"Comment {i}", TicketRequests.NewKey());
        }

        var detail = await DetailAsync();
        var firstPage = detail.GetProperty("timeline");
        var next = await (await _ada.GetAsync(
            $"/api/organizations/{Acme}/tickets/{_ticket}/timeline?cursor={firstPage.GetProperty("nextCursor").GetString()}")).JsonAsync();

        Assert.Equal(50, firstPage.GetProperty("items").GetArrayLength());
        Assert.Equal(6, next.GetProperty("items").GetArrayLength()); // created + 55 comments = 56
        Assert.Equal(JsonValueKind.Null, next.GetProperty("nextCursor").ValueKind);
        Assert.Equal("Comment 54", next.GetProperty("items")[5].GetProperty("comment").GetProperty("body").GetString());
    }

    [Fact]
    public async Task Events_written_in_one_request_keep_their_order()
    {
        // created then assigned share a transaction; their created_at differ by a microsecond, so the order holds
        // every time instead of falling to random UUIDv7 bits.
        for (var i = 0; i < 10; i++)
        {
            var ticket = (await _ada.CreateTicketAsync(Acme, $"Assigned at birth {i}", assigneeId: Ben)).Id();
            var kinds = (await (await _ada.GetAsync($"/api/organizations/{Acme}/tickets/{ticket}")).JsonAsync())
                .GetProperty("timeline").GetProperty("items").EnumerateArray().Select(e => e.GetProperty("kind").GetString());
            Assert.Equal(["created", "assigned"], kinds);
        }
        var multi = await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, title = "Renamed", assigneeId = Cy, status = "in_progress" });
        Assert.Equal(HttpStatusCode.OK, multi.StatusCode);
        var detail = await DetailAsync();
        Assert.Equal(["created", "title_changed", "assigned", "status_changed"],
            detail.GetProperty("timeline").GetProperty("items").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task The_timeline_endpoint_without_a_cursor_returns_the_first_page()
    {
        await _ada.AddCommentAsync(Acme, _ticket, "First comment", TicketRequests.NewKey());

        var response = await _ada.GetAsync($"/api/organizations/{Acme}/tickets/{_ticket}/timeline");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.JsonAsync();
        Assert.Equal(["created", "commented"], page.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task A_comment_by_a_member_later_removed_is_labeled_former_member()
    {
        var ben = await ApiSession.SignedInAsync(_factory, "ben");
        await ben.AddCommentAsync(Acme, _ticket, "I'll look at it.", TicketRequests.NewKey());
        await _ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}");

        var entry = (await DetailAsync()).GetProperty("timeline").GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("kind").GetString() == "commented");

        Assert.Equal("Ben", entry.GetProperty("actor").GetProperty("displayName").GetString());
        Assert.True(entry.GetProperty("actor").GetProperty("formerMember").GetBoolean());
    }

    [Fact]
    public async Task Another_organizations_ticket_is_404_through_either_organization()
    {
        var gus = await ApiSession.SignedInAsync(_factory, "gus");

        Assert.Equal(HttpStatusCode.NotFound, (await gus.GetAsync($"/api/organizations/{Acme}/tickets/{_ticket}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await gus.GetAsync($"/api/organizations/{Globex}/tickets/{_ticket}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await gus.GetAsync($"/api/organizations/{Globex}/tickets/{_ticket}/timeline")).StatusCode);
    }

    private async Task<JsonElement> DetailAsync()
    {
        var response = await _ada.GetAsync($"/api/organizations/{Acme}/tickets/{_ticket}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.JsonAsync();
    }

    private static List<Guid> Ids(JsonElement detail) =>
        [.. detail.GetProperty("timeline").GetProperty("items").EnumerateArray().Select(e => e.Id())];
}
