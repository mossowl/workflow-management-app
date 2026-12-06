using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Api.Cli;
using WorkflowApp.Persistence;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// A throwaway database on the compose <c>db</c> service, created per test class, migrated to head as the
/// migrator role, and dropped afterwards (KTD16).
/// </summary>
public sealed class TestDatabase : IAsyncLifetime
{
    private static readonly string AdminConnection = Environment.GetEnvironmentVariable("TEST_DB_ADMIN_CONNECTION")
        ?? throw new InvalidOperationException("TEST_DB_ADMIN_CONNECTION is not set; run tests with `docker compose run --rm dev`.");

    private static readonly string AppPassword = Environment.GetEnvironmentVariable("TEST_DB_APP_PASSWORD")
        ?? throw new InvalidOperationException("TEST_DB_APP_PASSWORD is not set; run tests with `docker compose run --rm dev`.");

    public string Name { get; } = $"test_{Guid.NewGuid():N}";

    /// <summary>Connects as the schema-owning migrator role.</summary>
    public string MigratorConnectionString => new NpgsqlConnectionStringBuilder(AdminConnection) { Database = Name }.ConnectionString;

    /// <summary>Connects as the DML-only role the application uses.</summary>
    public string AppConnectionString => new NpgsqlConnectionStringBuilder(AdminConnection)
    {
        Database = Name,
        Username = "wma_app",
        Password = AppPassword,
    }.ConnectionString;

    /// <summary>The app role's connection string pointed at a database that does not exist.</summary>
    public string UnreachableConnectionString => AppConnectionString.Replace(Name, "does_not_exist");

    public async ValueTask InitializeAsync()
    {
        await ExecuteAdminAsync($"CREATE DATABASE \"{Name}\"");
        await using var context = CreateMigratorContext();
        await context.Database.MigrateAsync();
    }

    public AppDbContext CreateMigratorContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(MigratorConnectionString).Options);

    public AppDbContext CreateAppContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(AppConnectionString).Options);

    private Task? _seeded;

    /// <summary>Seeds once per fixture, for test classes that only need the demo data to exist.</summary>
    public Task EnsureSeededAsync() => _seeded ??= SeedAsync();

    /// <summary>Runs the real <c>seed</c> CLI command against this database as the app role.</summary>
    public async Task SeedAsync()
    {
        var exitCode = await CliEntry.RunAsync(["seed", $"--ConnectionStrings:{PersistenceSetup.ConnectionStringName}={AppConnectionString}"]);
        Assert.Equal(0, exitCode);
    }

    /// <summary>Executes SQL as the DML-only app role, the same access a missed application check would have.</summary>
    public Task<int> ExecuteAsync(string sql) => RunAsync(AppConnectionString, sql, command => command.ExecuteNonQueryAsync());

    public async Task<T> ScalarAsync<T>(string sql) =>
        (T)(await RunAsync(AppConnectionString, sql, command => command.ExecuteScalarAsync()))!;

    /// <summary>Reads every row of <paramref name="sql"/>, run as the app role.</summary>
    public Task<List<T>> RowsAsync<T>(string sql, Func<NpgsqlDataReader, T> read) =>
        RunAsync(AppConnectionString, sql, async command =>
        {
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<T>();
            while (await reader.ReadAsync())
            {
                rows.Add(read(reader));
            }
            return rows;
        });

    /// <summary>
    /// Drops the database. A connection can still be arriving while FORCE terminates the others (seen once as an
    /// unexplained class-cleanup failure), so the drop is retried, and a final failure names the database error.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)");
                return;
            }
            catch (PostgresException exception) when (attempt < 3)
            {
                Console.Error.WriteLine($"Dropping {Name} failed ({exception.SqlState} {exception.MessageText}); retrying.");
                await Task.Delay(500);
            }
            catch (PostgresException exception)
            {
                throw new InvalidOperationException($"Dropping {Name} failed: {exception.SqlState} {exception.MessageText}", exception);
            }
        }
    }

    private static Task<int> ExecuteAdminAsync(string sql) => RunAsync(AdminConnection, sql, command => command.ExecuteNonQueryAsync());

    private static async Task<T> RunAsync<T>(string connectionString, string sql, Func<NpgsqlCommand, Task<T>> run)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await run(command);
    }
}
