using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Seed;

public sealed class SeedTests(TestDatabase database) : IClassFixture<TestDatabase>
{
    [Fact]
    public async Task Seed_creates_the_documented_demo_organizations_users_and_memberships()
    {
        await database.SeedAsync();

        Assert.Equal(
            [
                (Acme, Ada, "admin"), (Acme, Ben, "member"), (Acme, Cy, "member"),
                (Globex, Cy, "member"), (Globex, Gus, "admin"), (Globex, Hana, "member"),
            ],
            await MembershipsAsync());
        Assert.Equal(
            [(Acme, "Acme"), (Globex, "Globex")],
            await database.RowsAsync("SELECT id, name FROM organizations ORDER BY id", r => (r.GetGuid(0), r.GetString(1))));
        Assert.Equal(
            [(Ada, "ada", "Ada"), (Ben, "ben", "Ben"), (Cy, "cy", "Cy"), (Gus, "gus", "Gus"), (Hana, "hana", "Hana")],
            await database.RowsAsync("SELECT id, user_name, display_name FROM users ORDER BY id", r => (r.GetGuid(0), r.GetString(1), r.GetString(2))));
    }

    [Fact]
    public async Task Running_the_seed_twice_changes_nothing()
    {
        Task<List<(Guid, string, string)>> UsersAsync() =>
            database.RowsAsync("SELECT id, password_hash, security_stamp FROM users ORDER BY id",
                r => (r.GetGuid(0), r.GetString(1), r.GetString(2)));
        await database.SeedAsync();
        var users = await UsersAsync();
        var memberships = await MembershipsAsync();

        await database.SeedAsync();

        Assert.Equal(users, await UsersAsync());
        Assert.Equal(memberships, await MembershipsAsync());
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM organizations"));
    }

    [Fact]
    public async Task Seeded_passwords_are_hashed_by_identity_not_stored()
    {
        await database.SeedAsync();

        var hashes = await database.RowsAsync("SELECT password_hash FROM users", r => r.GetString(0));

        Assert.All(hashes, hash => Assert.DoesNotContain("Demo", hash, StringComparison.Ordinal));
        Assert.All(hashes, hash => Assert.StartsWith("AQAAAA", hash, StringComparison.Ordinal));
    }

    private Task<List<(Guid, Guid, string)>> MembershipsAsync() =>
        database.RowsAsync("SELECT org_id, user_id, role FROM memberships ORDER BY org_id, user_id",
            r => (r.GetGuid(0), r.GetGuid(1), r.GetString(2)));
}
