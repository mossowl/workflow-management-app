using System.Net;
using System.Text.Json;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Tickets;

/// <summary>Filters and keyset pagination (R14, KTD11). The class shares one seeded dataset of 60 Acme tickets.</summary>
public sealed class ListTicketsTests(ListTicketsTests.Dataset data) : IClassFixture<ListTicketsTests.Dataset>
{
    public sealed class Dataset : IAsyncLifetime
    {
        public TestDatabase Database { get; } = new();
        public AppFactory Factory { get; private set; } = null!;
        public ApiSession BenSession { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            await Database.InitializeAsync();
            Factory = AppFactory.WithResetEndpoint(Database.AppConnectionString);
            await Factory.ResetAsync();
            BenSession = await ApiSession.SignedInAsync(Factory, "ben");
            // 60 tickets: every third assigned to Ben, every fourth in progress; some share a created_at.
            await Database.ExecuteAsync($"""
                INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
                SELECT gen_random_uuid(), '{Acme}', 'Ticket ' || n, '',
                       CASE WHEN n % 4 = 0 THEN 'in_progress' ELSE 'open' END,
                       CASE WHEN n % 3 = 0 THEN '{Ben}'::uuid END,
                       '{Ada}', 1,
                       timestamptz '2026-10-01 00:00:00Z' + (n / 2) * interval '1 second' + interval '0.000001 second',
                       now()
                FROM generate_series(1, 60) AS n;
                INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
                VALUES (gen_random_uuid(), '{Globex}', 'Globex secret', '', 'open', NULL, '{Gus}', 1, timestamptz '2026-10-01 00:00:10Z', now());
                """);
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            await Database.DisposeAsync();
        }
    }

    [Fact]
    public async Task Sixty_tickets_page_as_25_25_10_without_gaps_or_duplicates_in_a_stable_order()
    {
        var first = await AllPagesAsync("");
        var second = await AllPagesAsync("");

        Assert.Equal([25, 25, 10], first.Select(p => p.Count));
        var ids = first.SelectMany(p => p).ToList();
        Assert.Equal(60, ids.Distinct().Count());
        Assert.Equal(ids, second.SelectMany(p => p));
    }

    [Fact]
    public async Task The_list_is_newest_first_with_ties_broken_by_id()
    {
        var page = await GetAsync("?pageSize=100");

        var rows = page.GetProperty("items").EnumerateArray()
            .Select(t => (CreatedAt: t.GetProperty("createdAt").GetString()!, Id: t.Id())).ToList();
        Assert.Equal(rows.OrderByDescending(r => r.CreatedAt, StringComparer.Ordinal).ThenByDescending(r => r.Id.ToString(), StringComparer.Ordinal).ToList(), rows);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task Status_and_assignee_filters_combine()
    {
        var mine = await AllItemsAsync("?status=open&assignee=me");
        var unassigned = await AllItemsAsync("?assignee=unassigned");
        var byId = await AllItemsAsync($"?assignee={Ben}&status=in_progress");

        Assert.NotEmpty(mine);
        Assert.All(mine, t => Assert.Equal(("open", Ben), (t.GetProperty("status").GetString(), t.GetProperty("assigneeId").GetGuid())));
        Assert.Equal(40, unassigned.Count);
        Assert.All(unassigned, t => Assert.Equal(JsonValueKind.Null, t.GetProperty("assigneeId").ValueKind));
        Assert.All(byId, t => Assert.Equal("in_progress", t.GetProperty("status").GetString()));
        Assert.Equal(5, byId.Count); // multiples of 12 up to 60
    }

    [Fact]
    public async Task A_non_member_assignee_filter_returns_an_empty_page()
    {
        Assert.Empty(await AllItemsAsync($"?assignee={Gus}"));
    }

    [Fact]
    public async Task Members_never_receive_another_organizations_tickets_even_with_a_crafted_cursor()
    {
        var all = await AllItemsAsync("?pageSize=100");
        Assert.DoesNotContain(all, t => t.GetProperty("title").GetString() == "Globex secret");

        // A cursor positioned just after the Globex ticket's timestamp still yields only Acme rows.
        var crafted = await data.BenSession.GetAsync($"/api/organizations/{Acme}/tickets?pageSize=100&cursor={Cursor("2026-10-01T00:00:10.000001Z", Guid.Empty)}");
        Assert.Equal(HttpStatusCode.OK, crafted.StatusCode);
        Assert.DoesNotContain((await crafted.JsonAsync()).GetProperty("items").EnumerateArray(), t => t.GetProperty("title").GetString() == "Globex secret");
    }

    [Theory]
    [InlineData("?pageSize=0", "pageSize")]
    [InlineData("?pageSize=101", "pageSize")]
    [InlineData("?status=reopened", "status")]
    [InlineData("?assignee=someone", "assignee")]
    public async Task Invalid_filters_and_page_sizes_get_field_errors(string query, string field)
    {
        var response = await data.BenSession.GetAsync($"/api/organizations/{Acme}/tickets{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Problems.ReadAsync(response)).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task The_default_page_size_is_25()
    {
        Assert.Equal(25, (await GetAsync("")).GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("eyJ2IjoxfQ")]
    public async Task A_malformed_cursor_is_400_invalid_cursor(string cursor)
    {
        var response = await data.BenSession.GetAsync($"/api/organizations/{Acme}/tickets?cursor={cursor}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_cursor", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_cursor_used_with_different_filters_is_400_invalid_cursor()
    {
        var next = (await GetAsync("?status=open")).GetProperty("nextCursor").GetString();

        var response = await data.BenSession.GetAsync($"/api/organizations/{Acme}/tickets?status=in_progress&cursor={next}");

        Assert.Equal("invalid_cursor", (await Problems.ReadAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Resolving_a_ticket_between_pages_drops_it_from_later_open_pages_without_duplicating_others()
    {
        // The documented behavior: edits move a ticket only by changing whether it matches the filter.
        var firstPage = await GetAsync("?status=open");
        var firstIds = firstPage.GetProperty("items").EnumerateArray().Select(t => t.Id()).ToList();
        var remaining = await AllItemsAsync("?status=open", firstPage.GetProperty("nextCursor").GetString());
        var victim = remaining[0].Id();
        await data.Database.ExecuteAsync($"UPDATE tickets SET status = 'resolved' WHERE id = '{victim}'");
        try
        {
            var after = await AllItemsAsync("?status=open", firstPage.GetProperty("nextCursor").GetString());

            Assert.DoesNotContain(after, t => t.Id() == victim);
            Assert.Equal(remaining.Count - 1, after.Count);
            Assert.Empty(after.Select(t => t.Id()).Intersect(firstIds));
        }
        finally
        {
            await data.Database.ExecuteAsync($"UPDATE tickets SET status = 'open' WHERE id = '{victim}'");
        }
    }

    private static string Cursor(string createdAt, Guid id)
    {
        var micros = (DateTimeOffset.Parse(createdAt).UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;
        var json = JsonSerializer.Serialize(new { v = 1, t = micros, id, f = WorkflowApp.Application.Tickets.Cursor.FilterHash(null, null) });
        return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private async Task<JsonElement> GetAsync(string query)
    {
        var response = await data.BenSession.GetAsync($"/api/organizations/{Acme}/tickets{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.JsonAsync();
    }

    private async Task<List<List<Guid>>> AllPagesAsync(string query)
    {
        var pages = new List<List<Guid>>();
        string? cursor = null;
        do
        {
            var separator = query.Contains('?') ? "&" : "?";
            var page = await GetAsync(cursor is null ? query : $"{query}{separator}cursor={cursor}");
            pages.Add([.. page.GetProperty("items").EnumerateArray().Select(t => t.Id())]);
            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null);
        return pages;
    }

    private async Task<List<JsonElement>> AllItemsAsync(string query, string? cursor = null)
    {
        var items = new List<JsonElement>();
        do
        {
            var separator = query.Contains('?') ? "&" : "?";
            var page = await GetAsync(cursor is null ? query : $"{query}{separator}cursor={cursor}");
            items.AddRange(page.GetProperty("items").EnumerateArray().Select(e => e.Clone()));
            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null);
        return items;
    }
}
