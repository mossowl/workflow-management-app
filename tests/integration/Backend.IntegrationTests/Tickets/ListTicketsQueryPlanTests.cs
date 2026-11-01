using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using WorkflowApp.Application.Tickets;
using WorkflowApp.Backend.IntegrationTests.Infrastructure;
using WorkflowApp.Persistence;
using static WorkflowApp.Backend.IntegrationTests.Infrastructure.SeedIds;

namespace WorkflowApp.Backend.IntegrationTests.Tickets;

/// <summary>
/// The list query uses the KTD11 indexes. Captures the exact SQL and parameters EF sends and EXPLAINs them on the same
/// connection, with sequential scans disabled so the small test table does not tempt the planner away from them.
/// </summary>
public sealed class ListTicketsQueryPlanTests(TestDatabase database) : IClassFixture<TestDatabase>, IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await database.EnsureSeededAsync();
        if (await database.ScalarAsync<long>("SELECT count(*) FROM tickets") > 0)
        {
            return;
        }
        // 2,000 tickets, 5% open: a status filter is selective enough for its own index to win, as in real use.
        await database.ExecuteAsync($"""
            INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
            SELECT gen_random_uuid(), '{Acme}', 'Ticket ' || n, '', CASE WHEN n % 20 = 0 THEN 'open' ELSE 'resolved' END, NULL, '{Ada}', 1,
                   now() - n * interval '1 minute', now()
            FROM generate_series(1, 2000) AS n;
            """);
        // Statistics need the table owner; the app role's ANALYZE would be skipped.
        await using var migrator = database.CreateMigratorContext();
        await migrator.Database.ExecuteSqlRawAsync("ANALYZE tickets");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_unfiltered_list_scans_the_org_created_at_id_index_without_sorting()
    {
        var plan = await PlanAsync(status: null);

        Assert.True(plan.Contains("\"IX_tickets_org_id_created_at_id\"", StringComparison.Ordinal), plan);
        Assert.DoesNotContain("\"Sort\"", plan);
    }

    [Fact]
    public async Task A_status_filter_scans_the_org_status_created_at_id_index()
    {
        var plan = await PlanAsync(status: "open");

        Assert.True(plan.Contains("\"IX_tickets_org_id_status_created_at_id\"", StringComparison.Ordinal), plan);
        Assert.DoesNotContain("\"Sort\"", plan);
    }

    private async Task<string> PlanAsync(string? status)
    {
        var explain = new ExplainInterceptor();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(database.AppConnectionString)
            .AddInterceptors(explain)
            .Options);
        var result = await new ListTickets(db).ExecuteAsync(Acme, Ada, status, assignee: null, cursor: null, pageSize: null, TestContext.Current.CancellationToken);
        Assert.Null(result.Problem);
        return explain.Plan ?? throw new InvalidOperationException("No query was captured.");
    }

    private sealed class ExplainInterceptor : DbCommandInterceptor
    {
        public string? Plan { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM tickets", StringComparison.Ordinal))
            {
                await using var setting = command.Connection!.CreateCommand();
                setting.CommandText = "SET enable_seqscan = off";
                await setting.ExecuteNonQueryAsync(cancellationToken);

                await using var explain = command.Connection.CreateCommand();
                explain.CommandText = "EXPLAIN (FORMAT JSON) " + command.CommandText;
                foreach (DbParameter parameter in command.Parameters)
                {
                    var copy = explain.CreateParameter();
                    copy.ParameterName = parameter.ParameterName;
                    copy.Value = parameter.Value;
                    copy.DbType = parameter.DbType;
                    explain.Parameters.Add(copy);
                }
                Plan = JsonSerializer.Serialize(JsonDocument.Parse((string)(await explain.ExecuteScalarAsync(cancellationToken))!));
            }
            return result;
        }
    }
}
