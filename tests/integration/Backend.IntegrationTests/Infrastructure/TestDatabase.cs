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

    public async ValueTask InitializeAsync()
    {
        await ExecuteAdminAsync($"CREATE DATABASE \"{Name}\"");
        await using var context = CreateMigratorContext();
        await context.Database.MigrateAsync();
    }

    public AppDbContext CreateMigratorContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(MigratorConnectionString).Options);

    /// <summary>Runs the real <c>seed</c> CLI command against this database as the app role.</summary>
    public async Task SeedAsync()
    {
        var exitCode = await CliEntry.RunAsync(["seed", $"--ConnectionStrings:Workflow={AppConnectionString}"]);
        Assert.Equal(0, exitCode);
    }

    /// <summary>Executes SQL as the DML-only app role, the same access a missed application check would have.</summary>
    public async Task<int> ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync();
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)");
    }

    private static async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(AdminConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
