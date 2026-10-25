using Microsoft.EntityFrameworkCore;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Seed;

namespace WorkflowApp.Api.Endpoints;

/// <summary>
/// <c>POST /api/test/reset</c> for browser tests (KTD17): deletes all application data and re-runs the demo seed.
/// Mapped only when <c>Testing:ResetEndpoint</c> is true, which only test configurations set.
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

    private static readonly string DeleteAll = string.Concat(DeletedTables.Select(table => $"DELETE FROM {table};"));

    public static void MapTestResetEndpoint(this IEndpointRouteBuilder api, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>(EnabledKey))
        {
            return;
        }

        api.MapPost("/test/reset", async (AppDbContext db, DemoSeed seed, CancellationToken cancellationToken) =>
        {
            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                await db.Database.ExecuteSqlRawAsync(DeleteAll, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            await seed.RunAsync(cancellationToken);
            return Results.NoContent();
        });
    }
}
