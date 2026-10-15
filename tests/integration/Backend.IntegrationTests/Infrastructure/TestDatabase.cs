using Npgsql;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// A throwaway database on the compose <c>db</c> service, created per test class and dropped afterwards (KTD16).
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
