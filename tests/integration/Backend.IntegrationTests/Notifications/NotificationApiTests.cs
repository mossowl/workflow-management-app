using System.Net;
using System.Text.Json;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Notifications;

/// <summary>A user sees and marks only their own notifications in organizations they currently belong to (R23, R29).</summary>
public sealed class NotificationApiTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private AppFactory _factory = null!;
    private ApiSession _ada = null!;
    private ApiSession _ben = null!;
    private Guid _ticket;

    public async ValueTask InitializeAsync()
    {
        _factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        await _factory.ResetAsync();
        _ada = await ApiSession.SignedInAsync(_factory, "ada");
        _ben = await ApiSession.SignedInAsync(_factory, "ben");
        _ticket = (await _ada.CreateTicketAsync(Acme, "Printer jammed", assigneeId: Ben)).Id(); // notifies Ben
        await _ben.AddCommentAsync(Acme, _ticket, "On it.", TicketRequests.NewKey()); // notifies Ada
        await DeliverAsync();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_member_sees_only_their_own_notifications_with_actor_action_and_ticket()
    {
        var page = await ListAsync(_ben, Acme);

        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("assigned", item.GetProperty("kind").GetString());
        Assert.Equal("Ada", item.GetProperty("actor").GetProperty("displayName").GetString());
        Assert.Equal("Printer jammed", item.GetProperty("ticketTitle").GetString());
        Assert.Equal(_ticket, item.GetProperty("ticketId").GetGuid());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("readAt").ValueKind);
        Assert.Equal(1, await UnreadAsync(_ben, Acme));
    }

    [Fact]
    public async Task Notifications_stay_in_their_organization()
    {
        // Cy is in both organizations; an Acme notification never shows in Globex.
        var cy = await ApiSession.SignedInAsync(_factory, "cy");
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, assigneeId = Cy });
        await DeliverAsync();

        Assert.Single((await ListAsync(cy, Acme)).GetProperty("items").EnumerateArray());
        Assert.Empty((await ListAsync(cy, Globex)).GetProperty("items").EnumerateArray());
        Assert.Equal(0, await UnreadAsync(cy, Globex));
    }

    [Fact]
    public async Task A_member_of_both_organizations_cannot_mark_an_Acme_notification_through_the_Globex_routes()
    {
        // Same recipient, other organization: only the organization predicate stands between Cy and the row.
        var cy = await ApiSession.SignedInAsync(_factory, "cy");
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, assigneeId = Cy });
        await DeliverAsync();
        var acmeNotification = (await ListAsync(cy, Acme)).GetProperty("items")[0].Id();

        var read = await cy.SendAsync(HttpMethod.Post, $"/api/organizations/{Globex}/notifications/{acmeNotification}/read");
        var readAll = await cy.SendAsync(HttpMethod.Post, $"/api/organizations/{Globex}/notifications/read-all", new { upToId = acmeNotification });

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, readAll.StatusCode);
        Assert.Equal(1, await UnreadAsync(cy, Acme));
    }

    [Fact]
    public async Task Marking_someone_elses_or_another_organizations_notification_is_404()
    {
        var adas = (await ListAsync(_ada, Acme)).GetProperty("items")[0].Id();

        var asBen = await _ben.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/notifications/{adas}/read");
        var gus = await ApiSession.SignedInAsync(_factory, "gus");
        var viaGlobex = await gus.SendAsync(HttpMethod.Post, $"/api/organizations/{Globex}/notifications/{adas}/read");

        Assert.Equal(HttpStatusCode.NotFound, asBen.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, viaGlobex.StatusCode);
        Assert.Equal(1, await UnreadAsync(_ada, Acme));
    }

    [Fact]
    public async Task Marking_read_twice_keeps_the_first_read_time()
    {
        var id = (await ListAsync(_ben, Acme)).GetProperty("items")[0].Id();

        Assert.Equal(HttpStatusCode.NoContent, (await _ben.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/notifications/{id}/read")).StatusCode);
        var first = (await ListAsync(_ben, Acme)).GetProperty("items")[0].GetProperty("readAt").GetString();
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, (await _ben.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/notifications/{id}/read")).StatusCode);

        Assert.NotNull(first);
        Assert.Equal(first, (await ListAsync(_ben, Acme)).GetProperty("items")[0].GetProperty("readAt").GetString());
        Assert.Equal(0, await UnreadAsync(_ben, Acme));
    }

    [Fact]
    public async Task Read_all_up_to_the_newest_seen_leaves_a_later_notification_unread()
    {
        var seen = (await ListAsync(_ben, Acme)).GetProperty("items")[0].Id();
        await _ada.AddCommentAsync(Acme, _ticket, "Any update?", TicketRequests.NewKey()); // notifies Ben again, after he looked
        await DeliverAsync();

        var response = await _ben.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/notifications/read-all", new { upToId = seen });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, await UnreadAsync(_ben, Acme));
        var items = (await ListAsync(_ben, Acme)).GetProperty("items");
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("readAt").ValueKind); // the newer comment
        Assert.NotEqual(JsonValueKind.Null, items[1].GetProperty("readAt").ValueKind);
    }

    [Fact]
    public async Task Read_all_needs_an_upToId_of_the_callers_own()
    {
        var adas = (await ListAsync(_ada, Acme)).GetProperty("items")[0].Id();

        var missing = await _ben.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/notifications/read-all", new { });
        var someoneElses = await _ben.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/notifications/read-all", new { upToId = adas });

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("validation_failed", (await Problems.ReadAsync(missing)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, someoneElses.StatusCode);
        Assert.Equal(1, await UnreadAsync(_ben, Acme));
    }

    [Fact]
    public async Task The_list_pages_newest_first_with_a_cursor()
    {
        for (var i = 0; i < 27; i++)
        {
            await _ada.AddCommentAsync(Acme, _ticket, $"Ping {i}", TicketRequests.NewKey());
        }
        await DeliverAsync();

        var first = await ListAsync(_ben, Acme);
        var next = await (await _ben.GetAsync($"/api/organizations/{Acme}/notifications?cursor={first.GetProperty("nextCursor").GetString()}")).JsonAsync();

        Assert.Equal(25, first.GetProperty("items").GetArrayLength());
        Assert.Equal(3, next.GetProperty("items").GetArrayLength()); // 27 comments + 1 assignment
        Assert.Equal(JsonValueKind.Null, next.GetProperty("nextCursor").ValueKind);
        Assert.Equal("assigned", next.GetProperty("items")[2].GetProperty("kind").GetString());
        Assert.Equal(28, await UnreadAsync(_ben, Acme));
    }

    [Fact]
    public async Task After_removal_the_list_is_404()
    {
        await _ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}");

        Assert.Equal(HttpStatusCode.NotFound, (await _ben.GetAsync($"/api/organizations/{Acme}/notifications")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _ben.GetAsync($"/api/organizations/{Acme}/notifications/unread-count")).StatusCode);
    }

    private Task DeliverAsync() => WorkFixtures.DrainAsync(_factory);

    private static async Task<JsonElement> ListAsync(ApiSession session, Guid org)
    {
        var response = await session.GetAsync($"/api/organizations/{org}/notifications");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.JsonAsync();
    }

    private static async Task<int> UnreadAsync(ApiSession session, Guid org) =>
        (await (await session.GetAsync($"/api/organizations/{org}/notifications/unread-count")).JsonAsync()).GetProperty("count").GetInt32();
}
