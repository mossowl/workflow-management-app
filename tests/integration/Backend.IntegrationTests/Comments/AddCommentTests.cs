using System.Net;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Comments;

/// <summary>Idempotent comments (R13, R16, R17, R33). Each test starts from a fresh demo seed.</summary>
public sealed class AddCommentTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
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
    public async Task A_comment_returns_201_and_appears_last_in_the_timeline()
    {
        var response = await _ada.AddCommentAsync(Acme, _ticket, "  Tried turning it off and on.  ", TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var comment = await response.JsonAsync();
        Assert.Equal("Tried turning it off and on.", comment.GetProperty("body").GetString());
        var timeline = (await (await _ada.GetAsync($"/api/organizations/{Acme}/tickets/{_ticket}")).JsonAsync()).GetProperty("timeline").GetProperty("items");
        var last = timeline[timeline.GetArrayLength() - 1];
        Assert.Equal("commented", last.GetProperty("kind").GetString());
        Assert.Equal(comment.Id(), last.GetProperty("comment").GetProperty("id").GetGuid());
        Assert.Equal("Tried turning it off and on.", last.GetProperty("comment").GetProperty("body").GetString());
    }

    [Fact]
    public async Task A_repeated_comment_with_the_same_key_replays_and_a_different_body_conflicts()
    {
        var key = TicketRequests.NewKey();
        var first = await (await _ada.AddCommentAsync(Acme, _ticket, "Ordered a new roller.", key)).JsonAsync();

        var replay = await _ada.AddCommentAsync(Acme, _ticket, "Ordered a new roller.", key);
        var mismatch = await _ada.AddCommentAsync(Acme, _ticket, "Ordered two rollers.", key);

        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(first.Id(), (await replay.JsonAsync()).Id());
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Equal("idempotency_mismatch", (await Problems.ReadAsync(mismatch)).GetProperty("code").GetString());
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM comments"));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM activity_events WHERE kind = 'commented'"));
    }

    [Fact]
    public async Task The_same_key_on_another_ticket_conflicts()
    {
        var key = TicketRequests.NewKey();
        var other = (await _ada.CreateTicketAsync(Acme, "Another")).Id();
        await _ada.AddCommentAsync(Acme, _ticket, "Same words.", key);

        var response = await _ada.AddCommentAsync(Acme, other, "Same words.", key);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Resolved_tickets_still_take_comments()
    {
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 1, status = "in_progress" });
        await _ada.PatchTicketAsync(Acme, _ticket, new { expectedVersion = 2, status = "resolved" });

        var response = await _ada.AddCommentAsync(Acme, _ticket, "Confirmed fixed.", TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Markup_is_stored_verbatim_and_returned_as_json_text()
    {
        const string body = "<script>alert(1)</script> & <img src=x onerror=alert(1)>";

        var response = await _ada.AddCommentAsync(Acme, _ticket, body, TicketRequests.NewKey());

        Assert.Equal(body, (await response.JsonAsync()).GetProperty("body").GetString());
        Assert.Equal(body, await database.ScalarAsync<string>("SELECT body FROM comments"));
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("   ", "Enter a comment.")]
    [InlineData(null, "Enter a comment.")]
    public async Task Blank_comments_are_rejected(string? body, string message)
    {
        var response = await _ada.SendAsync(HttpMethod.Post, $"/api/organizations/{Acme}/tickets/{_ticket}/comments", new { body },
            headers: new Dictionary<string, string> { ["Idempotency-Key"] = TicketRequests.NewKey() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, (await Problems.ReadAsync(response)).GetProperty("errors").GetProperty("body")[0].GetString());
    }

    [Fact]
    public async Task A_5001_character_comment_is_rejected()
    {
        var response = await _ada.AddCommentAsync(Acme, _ticket, new string('c', 5_001), TicketRequests.NewKey());

        Assert.Equal("Use at most 5000 characters.", (await Problems.ReadAsync(response)).GetProperty("errors").GetProperty("body")[0].GetString());
    }

    [Fact]
    public async Task A_globex_user_cannot_comment_on_an_acme_ticket()
    {
        var gus = await ApiSession.SignedInAsync(_factory, "gus");

        var viaAcme = await gus.AddCommentAsync(Acme, _ticket, "Sneaky.", TicketRequests.NewKey());
        var viaGlobex = await gus.AddCommentAsync(Globex, _ticket, "Sneaky.", TicketRequests.NewKey());

        Assert.Equal(HttpStatusCode.NotFound, viaAcme.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, viaGlobex.StatusCode);
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM comments"));
    }
}
