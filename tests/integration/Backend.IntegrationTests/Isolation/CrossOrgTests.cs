using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Isolation;

/// <summary>
/// The cross-organization matrix (R6, R7): a caller sees and touches only organizations where they hold a current
/// membership, and every other organization ID, real or guessed, gets the same non-disclosing 404.
/// Later units add their org-scoped routes to <see cref="OrgScopedRoutes"/>.
/// </summary>
public sealed class CrossOrgTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    public static TheoryData<string, string> OrgScopedRoutes => new()
    {
        { "GET", "/api/organizations/{org}/members" },
        { "DELETE", $"/api/organizations/{{org}}/members/{Gus}" },
        { "GET", "/api/organizations/{org}/tickets" },
        { "POST", "/api/organizations/{org}/tickets" },
        { "GET", $"/api/organizations/{{org}}/tickets/{Guid.Empty}" },
        { "PATCH", $"/api/organizations/{{org}}/tickets/{Guid.Empty}" },
        { "GET", $"/api/organizations/{{org}}/tickets/{Guid.Empty}/timeline" },
        { "POST", $"/api/organizations/{{org}}/tickets/{Guid.Empty}/comments" },
        { "GET", "/api/organizations/{org}/notifications" },
        { "GET", "/api/organizations/{org}/notifications/unread-count" },
        { "POST", $"/api/organizations/{{org}}/notifications/{Guid.Empty}/read" },
        { "POST", "/api/organizations/{org}/notifications/read-all" },
    };

    public async ValueTask InitializeAsync() => await database.EnsureSeededAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_user_lists_only_organizations_with_a_current_membership()
    {
        await using var factory = new AppFactory(database.AppConnectionString);

        Assert.Equal([(Acme, "Acme", "member"), (Globex, "Globex", "member")], await OrganizationsAsync(factory, "cy"));
        Assert.Equal([(Acme, "Acme", "member")], await OrganizationsAsync(factory, "ben"));
        Assert.Equal([(Globex, "Globex", "admin")], await OrganizationsAsync(factory, "gus"));
    }

    [Theory]
    [MemberData(nameof(OrgScopedRoutes))]
    public async Task Another_organizations_real_id_and_a_guessed_id_get_identical_404s(string method, string route)
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var ben = await ApiSession.SignedInAsync(factory, "ben");

        var real = await ben.SendAsync(new HttpMethod(method), route.Replace("{org}", Globex.ToString()));
        var guessed = await ben.SendAsync(new HttpMethod(method), route.Replace("{org}", Guid.CreateVersion7().ToString()));

        Assert.Equal(HttpStatusCode.NotFound, real.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, guessed.StatusCode);
        Assert.Equal(await Problems.WithoutRequestIdAsync(real), await Problems.WithoutRequestIdAsync(guessed));
    }

    [Theory]
    [MemberData(nameof(OrgScopedRoutes))]
    public async Task Org_scoped_routes_require_a_session(string method, string route)
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var anonymous = ApiSession.Create(factory);
        await anonymous.FetchAntiforgeryAsync();

        var response = await anonymous.SendAsync(new HttpMethod(method), route.Replace("{org}", Acme.ToString()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Members_of_an_organization_see_its_current_members()
    {
        await using var factory = new AppFactory(database.AppConnectionString);
        var cy = await ApiSession.SignedInAsync(factory, "cy");

        var members = await (await cy.GetAsync($"/api/organizations/{Globex}/members")).Content
            .ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        Assert.Equal(
            [(Cy, "Cy", "member"), (Gus, "Gus", "admin"), (Hana, "Hana", "member")],
            members.EnumerateArray().Select(m => (m.GetProperty("userId").GetGuid(), m.GetProperty("displayName").GetString(), m.GetProperty("role").GetString())));
    }

    private static async Task<List<(Guid, string?, string?)>> OrganizationsAsync(AppFactory factory, string userName)
    {
        var session = await ApiSession.SignedInAsync(factory, userName);
        var body = await (await session.GetAsync("/api/organizations")).Content.ReadFromJsonAsync<JsonElement>();
        return [.. body.EnumerateArray().Select(o => (o.GetProperty("id").GetGuid(), o.GetProperty("name").GetString(), o.GetProperty("role").GetString()))];
    }
}
