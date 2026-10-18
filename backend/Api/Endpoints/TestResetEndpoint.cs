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

    // Children before parents. Data Protection keys and the migrations history are kept.
    private const string DeleteAll = """
        DELETE FROM notifications;
        DELETE FROM notification_work;
        DELETE FROM comments;
        DELETE FROM activity_events;
        DELETE FROM idempotency_records;
        DELETE FROM tickets;
        DELETE FROM memberships;
        DELETE FROM organizations;
        DELETE FROM user_sessions;
        DELETE FROM user_tokens;
        DELETE FROM user_logins;
        DELETE FROM user_claims;
        DELETE FROM users;
        """;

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
