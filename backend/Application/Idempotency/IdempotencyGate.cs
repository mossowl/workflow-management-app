using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Persistence;

namespace WorkflowApp.Application.Idempotency;

/// <summary>
/// Reserves an idempotency key inside the mutation's transaction (R16, KTD9). Call after authorization and
/// validation, so invalid requests never reserve a key, and before any other write. The reservation records the
/// result (status and the resource's pre-generated ID) up front; it commits or rolls back with the mutation.
/// </summary>
public static class IdempotencyGate
{
    /// <summary>Keys are kept 24 hours; after that a reused key is treated as new.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private const string LockNotAvailable = "55P03";

    public abstract record Reservation
    {
        /// <summary>This request owns the key and must now perform the mutation.</summary>
        public sealed record Reserved : Reservation;

        /// <summary>The same request already committed: answer with its result.</summary>
        public sealed record Replay(int StatusCode, Guid ResourceId) : Reservation;

        /// <summary>The key was used for a different request.</summary>
        public sealed record Mismatch(Guid OriginalResourceId) : Reservation;

        /// <summary>An identical request is still running past the wait bound.</summary>
        public sealed record InProgress : Reservation;
    }

    /// <summary>SHA-256 of the canonical JSON of the validated payload, including the route IDs.</summary>
    public static byte[] HashOf(object canonicalPayload) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonicalPayload));

    public static async Task<Reservation> ReserveAsync(
        AppDbContext db, Guid orgId, Guid actorId, string operation, string key, byte[] requestHash,
        int statusCode, Guid resourceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // A concurrent duplicate waits on the first transaction's uncommitted unique entry; bound that wait.
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", cancellationToken);
        List<Guid> reserved;
        try
        {
            // Inserts a fresh reservation, or takes over an expired one. A live record makes the WHERE false and
            // returns nothing.
            reserved = await db.Database.SqlQuery<Guid>($"""
                INSERT INTO idempotency_records (id, org_id, actor_id, operation, key, request_hash, status_code, resource_id, created_at)
                VALUES ({Guid.CreateVersion7(now)}, {orgId}, {actorId}, {operation}, {key}, {requestHash}, {statusCode}, {resourceId}, {now})
                ON CONFLICT (org_id, actor_id, operation, key) DO UPDATE
                    SET id = EXCLUDED.id, request_hash = EXCLUDED.request_hash, status_code = EXCLUDED.status_code,
                        resource_id = EXCLUDED.resource_id, created_at = EXCLUDED.created_at
                    WHERE idempotency_records.created_at < {now - Retention}
                RETURNING id AS "Value"
                """).ToListAsync(cancellationToken);
        }
        catch (Exception exception) when ((exception as PostgresException ?? exception.InnerException as PostgresException)?.SqlState == LockNotAvailable)
        {
            return new Reservation.InProgress();
        }
        // Back to the connection's default bound (PersistenceSetup.DefaultLockTimeout).
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = DEFAULT", cancellationToken);

        if (reserved.Count == 1)
        {
            return new Reservation.Reserved();
        }
        var existing = await db.IdempotencyRecords.AsNoTracking()
            .SingleAsync(r => r.OrgId == orgId && r.ActorId == actorId && r.Operation == operation && r.Key == key, cancellationToken);
        return existing.RequestHash.AsSpan().SequenceEqual(requestHash)
            ? new Reservation.Replay(existing.StatusCode, existing.ResourceId!.Value)
            : new Reservation.Mismatch(existing.ResourceId!.Value);
    }

    /// <summary>
    /// The answer when the key already exists: the original result (replayed), a mismatch naming the original, or
    /// "in progress". Null when this request reserved the key and should go on to mutate.
    /// </summary>
    public static async Task<CommandResult<T>?> AnswerExistingAsync<T>(Reservation reservation, Func<Guid, Task<T>> loadOriginal) =>
        reservation switch
        {
            Reservation.Replay replay => CommandResult<T>.Ok(await loadOriginal(replay.ResourceId), replayed: true),
            Reservation.Mismatch mismatch => CommandResult<T>.Fail(ProblemKind.IdempotencyMismatch, detail: mismatch.OriginalResourceId),
            Reservation.InProgress => CommandResult<T>.Fail(ProblemKind.RequestInProgress),
            _ => null,
        };
}
