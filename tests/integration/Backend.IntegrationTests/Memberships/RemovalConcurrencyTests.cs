using System.Net;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Memberships;

/// <summary>
/// Concurrent removals over real parallel connections (KTD6, KTD16). Locking every administrator row FOR UPDATE in
/// user-ID order first serializes them without deadlock, so the loser sees the winner's committed result.
/// </summary>
public sealed class RemovalConcurrencyTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    private const int Rounds = 10;

    [Fact]
    public async Task Two_administrators_removing_each_other_give_one_success_and_one_404()
    {
        await using var factory = CreateFactory();

        for (var round = 0; round < Rounds; round++)
        {
            await ResetWithTwoAcmeAdministratorsAsync(factory);
            var ada = await ApiSession.SignedInAsync(factory, "ada");
            var ben = await ApiSession.SignedInAsync(factory, "ben");

            var statuses = await Task.WhenAll(
                ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}"),
                ben.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ada}"));

            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], statuses.Select(s => s.StatusCode).Order());
            Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(*) FROM memberships WHERE org_id = '{Acme}' AND role = 'admin'"));
        }
    }

    [Fact]
    public async Task Two_administrators_removing_themselves_give_one_success_and_one_last_administrator_409()
    {
        await using var factory = CreateFactory();

        for (var round = 0; round < Rounds; round++)
        {
            await ResetWithTwoAcmeAdministratorsAsync(factory);
            var ada = await ApiSession.SignedInAsync(factory, "ada");
            var ben = await ApiSession.SignedInAsync(factory, "ben");

            var responses = await Task.WhenAll(
                ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ada}"),
                ben.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}"));

            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.Conflict], responses.Select(s => s.StatusCode).Order());
            var conflict = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("last_administrator", (await Problems.ReadAsync(conflict)).GetProperty("code").GetString());
            Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(*) FROM memberships WHERE org_id = '{Acme}' AND role = 'admin'"));
        }
    }

    private AppFactory CreateFactory() =>
        new(database.AppConnectionString, new Dictionary<string, string?> { ["Testing:ResetEndpoint"] = "true" });

    private async Task ResetWithTwoAcmeAdministratorsAsync(AppFactory factory)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await factory.CreateClient().PostAsync("/api/test/reset", null)).StatusCode);
        await database.ExecuteAsync($"UPDATE memberships SET role = 'admin' WHERE org_id = '{Acme}' AND user_id = '{Ben}'");
    }
}
