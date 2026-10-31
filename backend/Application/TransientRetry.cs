using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Persistence;

namespace WorkflowApp.Application;

/// <summary>A deadlock or serialization failure that survived the one server-side retry (KTD6). Maps to 503.</summary>
public sealed class TransientDatabaseException(Exception inner)
    : Exception("A deadlock or serialization failure persisted after one retry.", inner);

public static class TransientRetry
{
    private const string Deadlock = "40P01";
    private const string SerializationFailure = "40001";

    /// <summary>Runs <paramref name="work"/>, which owns its transaction, and retries it once on a deadlock or serialization failure.</summary>
    public static async Task<T> RunAsync<T>(AppDbContext db, Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (Exception first) when (IsTransient(first))
        {
            db.ChangeTracker.Clear();
            try
            {
                return await work();
            }
            catch (Exception second) when (IsTransient(second))
            {
                throw new TransientDatabaseException(second);
            }
        }
    }

    private static bool IsTransient(Exception exception) =>
        (exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState is Deadlock or SerializationFailure;
}
