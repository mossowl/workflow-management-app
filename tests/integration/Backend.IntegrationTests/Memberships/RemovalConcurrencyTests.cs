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
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);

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
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);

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


    [Fact]
    public async Task Removing_a_member_while_they_edit_never_fails_or_deadlocks()
    {
        // KTD6: Ben's edit holds his membership FOR SHARE until it commits, so the removal either waits for it
        // or the edit finds the membership gone and gets 404.
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);

        for (var round = 0; round < Rounds; round++)
        {
            await factory.ResetAsync();
            var ada = await ApiSession.SignedInAsync(factory, "ada");
            var ben = await ApiSession.SignedInAsync(factory, "ben");
            var ticket = (await ben.CreateTicketAsync(Acme, "Ben's ticket", assigneeId: Ben)).Id();

            var responses = await Task.WhenAll(
                ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}"),
                ben.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, title = $"Edited in round {round}" }));

            Assert.Equal(HttpStatusCode.NoContent, responses[0].StatusCode);
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
            Assert.Equal(0L, await database.ScalarAsync<long>($"SELECT count(*) FROM tickets WHERE assignee_id = '{Ben}'"));
        }
    }

    [Fact]
    public async Task Assigning_a_member_while_they_are_removed_never_leaves_them_assigned()
    {
        await using var factory = AppFactory.WithResetEndpoint(database.AppConnectionString);

        for (var round = 0; round < Rounds; round++)
        {
            await factory.ResetAsync();
            var ada = await ApiSession.SignedInAsync(factory, "ada");
            var cy = await ApiSession.SignedInAsync(factory, "cy");
            var ticket = (await cy.CreateTicketAsync(Acme, "Needs an owner")).Id();

            var responses = await Task.WhenAll(
                ada.SendAsync(HttpMethod.Delete, $"/api/organizations/{Acme}/members/{Ben}"),
                cy.PatchTicketAsync(Acme, ticket, new { expectedVersion = 1, assigneeId = Ben }));

            Assert.Equal(HttpStatusCode.NoContent, responses[0].StatusCode);
            Assert.Contains(responses[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity });
            Assert.Equal(0L, await database.ScalarAsync<long>($"SELECT count(*) FROM tickets WHERE assignee_id = '{Ben}'"));
            if (responses[1].StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                Assert.Equal("assignee_not_member", (await Problems.ReadAsync(responses[1])).GetProperty("code").GetString());
            }
        }
    }

    private async Task ResetWithTwoAcmeAdministratorsAsync(AppFactory factory)
    {
        await factory.ResetAsync();
        await database.ExecuteAsync($"UPDATE memberships SET role = 'admin' WHERE org_id = '{Acme}' AND user_id = '{Ben}'");
    }
}
