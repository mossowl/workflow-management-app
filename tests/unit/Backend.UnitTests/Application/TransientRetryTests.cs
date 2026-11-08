using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Application;
using WorkflowApp.Persistence;

namespace WorkflowApp.Backend.UnitTests.Application;

public sealed class TransientRetryTests : IDisposable
{
    // Retrying only clears the change tracker, which needs no database connection.
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").Options);

    [Theory]
    [InlineData("40P01")] // deadlock_detected
    [InlineData("40001")] // serialization_failure
    [InlineData("55P03")] // lock_not_available (lock_timeout)
    [InlineData("57014")] // query_canceled (statement_timeout)
    public async Task A_transient_failure_is_retried_once_and_the_retry_result_returned(string sqlState)
    {
        var calls = 0;

        var result = await TransientRetry.RunAsync(_db, () => ++calls == 1 ? throw Postgres(sqlState) : Task.FromResult("done"), TestContext.Current.CancellationToken);

        Assert.Equal("done", result);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task A_transient_failure_wrapped_by_ef_is_recognized()
    {
        var calls = 0;

        await TransientRetry.RunAsync(_db, () => ++calls == 1 ? throw new DbUpdateException("save failed", Postgres("40P01")) : Task.FromResult(0), TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Two_transient_failures_throw_TransientDatabaseException()
    {
        var calls = 0;

        var exception = await Assert.ThrowsAsync<TransientDatabaseException>(
            () => TransientRetry.RunAsync<int>(_db, () => { calls++; throw Postgres("40P01"); }, TestContext.Current.CancellationToken));

        Assert.Equal(2, calls);
        Assert.IsType<PostgresException>(exception.InnerException);
    }

    [Fact]
    public async Task A_non_transient_failure_is_not_retried()
    {
        var calls = 0;

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => TransientRetry.RunAsync<int>(_db, () => { calls++; throw Postgres("23505"); }, TestContext.Current.CancellationToken));

        Assert.Equal(1, calls);
        Assert.Equal("23505", exception.SqlState);
    }

    [Fact]
    public async Task A_cancelled_request_is_not_retried_even_though_postgres_reports_57014()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var calls = 0;

        await Assert.ThrowsAsync<PostgresException>(
            () => TransientRetry.RunAsync<int>(_db, () => { calls++; throw Postgres("57014"); }, cancelled.Token));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task An_OperationCanceledException_wrapping_57014_is_not_retried()
    {
        var calls = 0;

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => TransientRetry.RunAsync<int>(_db, () => { calls++; throw new OperationCanceledException("cancelled", Postgres("57014")); }, TestContext.Current.CancellationToken));

        Assert.Equal(1, calls);
    }

    public void Dispose() => _db.Dispose();

    private static PostgresException Postgres(string sqlState) => new("simulated", "ERROR", "ERROR", sqlState);
}
