using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WorkflowApp.Persistence;

namespace WorkflowApp.Backend.IntegrationTests.Infrastructure;

/// <summary>
/// Counts the membership share-lock statements the application's DbContext sends. Each ticket handler attempt sends
/// exactly one, so a deadlock that TransientRetry silently retried shows up as an extra statement. (A deadlock is
/// raised while rows are read, after the command itself succeeded, so command-failure interception would miss it.)
/// </summary>
public sealed class DatabaseCommandCounter : DbCommandInterceptor
{
    private int _shareLocks;

    public int ShareLockStatements => _shareLocks;

    /// <summary>Adds this counter to every AppDbContext the host creates.</summary>
    public void Attach(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services => services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(this)));

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("FROM memberships", StringComparison.Ordinal) && command.CommandText.Contains("FOR SHARE", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _shareLocks);
        }
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>A transaction on its own connection, standing in for another request that holds row locks.</summary>
public sealed class LockHolder : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private LockHolder(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    public static async Task<LockHolder> BeginAsync(TestDatabase database)
    {
        var connection = new NpgsqlConnection(database.MigratorConnectionString);
        await connection.OpenAsync();
        return new LockHolder(connection, await connection.BeginTransactionAsync());
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _connection, _transaction);
        await command.ExecuteNonQueryAsync();
    }

    public Task CommitAsync() => _transaction.CommitAsync();

    public Task RollbackAsync() => _transaction.RollbackAsync();

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
