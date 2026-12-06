using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Backend.IntegrationTests.Notifications;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Diagnostics;

/// <summary>KTD19: <c>X-Query-Count</c> reports the SQL commands a request ran, only when perf diagnostics are on.</summary>
public sealed class QueryCountTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    private const string Header = "X-Query-Count";

    public async ValueTask InitializeAsync()
    {
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);
        await factory.ResetAsync();
        await WorkFixtures.InsertPendingWorkAsync(database, 60, Ben); // 60 Acme tickets, each with an event
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_header_is_absent_unless_query_counting_is_on()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var ada = await ApiSession.SignedInAsync(factory, "ada");

        var response = await ada.GetAsync($"/api/organizations/{Acme}/tickets");

        Assert.True(response.IsSuccessStatusCode);
        Assert.False(response.Headers.Contains(Header));
    }

    [Fact]
    public async Task The_list_runs_the_same_number_of_queries_whatever_the_page_size()
    {
        await using var factory = new AppFactory(database.AppConnectionString, new Dictionary<string, string?> { ["Diagnostics:QueryCount"] = "true" });
        var ada = await ApiSession.SignedInAsync(factory, "ada");

        var small = await CountAsync(ada, $"/api/organizations/{Acme}/tickets?pageSize=5");
        var large = await CountAsync(ada, $"/api/organizations/{Acme}/tickets?pageSize=50");
        var filtered = await CountAsync(ada, $"/api/organizations/{Acme}/tickets?pageSize=50&status=open");

        Assert.InRange(small, 1, 10);
        Assert.Equal(small, large);
        Assert.Equal(small, filtered);
    }

    [Fact]
    public async Task The_detail_runs_the_same_number_of_queries_however_long_the_timeline()
    {
        await using var factory = new AppFactory(database.AppConnectionString, new Dictionary<string, string?> { ["Diagnostics:QueryCount"] = "true" });
        var ada = await ApiSession.SignedInAsync(factory, "ada");
        // Both have an assignee and a comment, so the same lookups run; only the timeline's length differs.
        var quiet = (await ada.CreateTicketAsync(Acme, "Quiet", assigneeId: Ben)).Id();
        await ada.AddCommentAsync(Acme, quiet, "Only one", TicketRequests.NewKey());
        var busy = (await ada.CreateTicketAsync(Acme, "Busy", assigneeId: Ben)).Id();
        for (var i = 0; i < 20; i++)
        {
            await ada.AddCommentAsync(Acme, busy, $"Comment {i}", TicketRequests.NewKey());
        }

        Assert.Equal(
            await CountAsync(ada, $"/api/organizations/{Acme}/tickets/{quiet}"),
            await CountAsync(ada, $"/api/organizations/{Acme}/tickets/{busy}"));
    }

    private static async Task<int> CountAsync(ApiSession session, string path)
    {
        var response = await session.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, path);
        return int.Parse(Assert.Single(response.Headers.GetValues(Header)), System.Globalization.CultureInfo.InvariantCulture);
    }
}
