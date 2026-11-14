using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Api.Endpoints;

/// <summary>
/// <c>POST /api/test/reset</c> for browser tests (KTD17): deletes all application data and re-runs the demo seed.
/// Mapped only when <c>Testing:ResetEndpoint</c> is true and the environment is not Production; only test
/// configurations set the key.
/// </summary>
public static class TestResetEndpoint
{
    public const string EnabledKey = "Testing:ResetEndpoint";

    /// <summary>
    /// Every application table, children before parents. Data Protection keys (and the migrations history,
    /// which is not in the model) are kept. A unit test fails when the model gains a table missing here.
    /// </summary>
    public static readonly IReadOnlyList<string> DeletedTables =
    [
        "notifications", "notification_work", "comments", "activity_events", "idempotency_records", "tickets",
        "memberships", "organizations", "user_sessions", "user_tokens", "user_logins", "user_claims", "users",
    ];

    // Serializes concurrent resets, e.g. from the app and app-short-session instances sharing one database.
    // The key is an arbitrary constant reserved for this lock.
    private const string TakeResetLock = "SELECT pg_advisory_xact_lock(7234813960547132261)";

    // Memberships first, as every transaction locks them (KTD6): a notification delivery in flight holds a share lock
    // on them and then writes rows the reset deletes, so deleting first would deadlock with it. EXCLUSIVE waits for
    // deliveries in flight to finish and holds new ones back until the reset commits.
    private const string HoldBackDeliveries = "LOCK TABLE memberships IN EXCLUSIVE MODE";

    private static readonly string DeleteAll = string.Concat(DeletedTables.Select(table => $"DELETE FROM {table};"));

    public static void MapTestResetEndpoint(this IEndpointRouteBuilder api, IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>(EnabledKey) || environment.IsProduction())
        {
            return;
        }

        api.MapPost("/test/reset", async (AppDbContext db, DemoSeed seed, CancellationToken cancellationToken) =>
        {
            // Delete and re-seed in one transaction, so a failed seed leaves the previous data rather than none.
            // The seed's UserManager shares this scoped DbContext, so its writes join the transaction.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(TakeResetLock, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(HoldBackDeliveries, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(DeleteAll, cancellationToken);
            await seed.RunAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        });
    }
}
