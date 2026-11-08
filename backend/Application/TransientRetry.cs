using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Persistence;

namespace WorkflowApp.Application;

/// <summary>A deadlock, serialization failure, or lock/statement timeout that survived the one server-side retry (KTD6). Maps to 503.</summary>
public sealed class TransientDatabaseException(Exception inner)
    : Exception("A transient database failure persisted after one retry.", inner);

public static class TransientRetry
{
    private const string Deadlock = "40P01";
    private const string SerializationFailure = "40001";
    private const string LockNotAvailable = "55P03";
    private const string QueryCanceled = "57014";

    /// <summary>
    /// Runs <paramref name="work"/>, which owns its transaction, and retries it once on a deadlock, a serialization
    /// failure, or a lock or statement timeout (the bounds set in PersistenceSetup). A cancellation (the client went
    /// away, the host is stopping) is never retried, even though Postgres reports it with the same 57014 code as a
    /// statement timeout.
    /// </summary>
    public static async Task<T> RunAsync<T>(AppDbContext db, Func<Task<T>> work, CancellationToken cancellationToken = default)
    {
        try
        {
            return await work();
        }
        catch (Exception first) when (IsTransient(first, cancellationToken))
        {
            db.ChangeTracker.Clear();
            try
            {
                return await work();
            }
            catch (Exception second) when (IsTransient(second, cancellationToken))
            {
                throw new TransientDatabaseException(second);
            }
        }
    }

    private static bool IsTransient(Exception exception, CancellationToken cancellationToken) =>
        exception is not OperationCanceledException
        && !cancellationToken.IsCancellationRequested
        && (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState
            is Deadlock or SerializationFailure or LockNotAvailable or QueryCanceled;
}
