using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Persistence.Sessions;

/// <summary>
/// Keeps authentication tickets in <c>user_sessions</c>, so the cookie carries only a session key and sign-out
/// really invalidates a copied cookie (KTD4). Retrieval enforces the idle timeout against <c>last_seen_at</c> and
/// the absolute lifetime against <c>issued_at</c>, refreshing <c>last_seen_at</c> at most once per tenth of the
/// idle window to keep writes off most requests.
/// </summary>
public sealed class PostgresTicketStore(IServiceScopeFactory scopes, TimeProvider clock, IOptionsMonitor<SessionSettings> options)
    : ITicketStore
{
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var now = clock.GetUtcNow();
        var session = new UserSession
        {
            Id = Guid.CreateVersion7(now),
            UserId = Guid.Parse(ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier)!),
            Ticket = TicketSerializer.Default.Serialize(ticket),
            IssuedAt = now,
            LastSeenAt = now,
        };
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.UserSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id.ToString();
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        if (ParseKey(key) is not { } id)
        {
            return;
        }
        var serialized = TicketSerializer.Default.Serialize(ticket);
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions
            .Where(s => s.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.Ticket, serialized));
    }

    /// <summary>Runs on every authenticated request: one read, plus a write only when expiring or touching.</summary>
    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        if (ParseKey(key) is not { } id)
        {
            return null;
        }
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await db.UserSessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
        if (session is null)
        {
            return null;
        }

        var now = clock.GetUtcNow();
        var limits = options.CurrentValue;
        if (now - session.IssuedAt > limits.AbsoluteLifetime || now - session.LastSeenAt > limits.IdleTimeout)
        {
            await db.UserSessions.Where(s => s.Id == id).ExecuteDeleteAsync();
            return null;
        }
        var touchBefore = now - limits.IdleTimeout / 10;
        if (session.LastSeenAt <= touchBefore)
        {
            // Atomic and guarded, so concurrent requests on one session do not move last_seen_at backwards.
            await db.UserSessions
                .Where(s => s.Id == id && s.LastSeenAt <= touchBefore)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastSeenAt, now));
        }
        return TicketSerializer.Default.Deserialize(session.Ticket);
    }

    public async Task RemoveAsync(string key)
    {
        if (ParseKey(key) is not { } id)
        {
            return;
        }
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions
            .Where(s => s.Id == id)
            .ExecuteDeleteAsync();
    }

    /// <summary>
    /// Deletes sessions past either limit. Expired sessions are also deleted when next presented, but abandoned
    /// ones never are, so a periodic purge keeps <c>user_sessions</c> bounded.
    /// </summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var limits = options.CurrentValue;
        var idleBefore = now - limits.IdleTimeout;
        var issuedBefore = now - limits.AbsoluteLifetime;
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().UserSessions
            .Where(s => s.LastSeenAt < idleBefore || s.IssuedAt < issuedBefore)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static Guid? ParseKey(string key) => Guid.TryParse(key, out var id) ? id : null;
}
