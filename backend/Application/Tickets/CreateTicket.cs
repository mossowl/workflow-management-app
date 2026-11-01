using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Application.Idempotency;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Application.Validation;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Tickets;

public sealed record CreateTicketInput(string? Title, string? Description, Guid? AssigneeId);

/// <summary>
/// Creates a ticket idempotently (R11, R16). One transaction: the actor's membership FOR SHARE, the key reservation,
/// the assignee's membership FOR SHARE, then the ticket, its activity, and the recorded result.
/// </summary>
public sealed class CreateTicket(AppDbContext db, TimeProvider clock)
{
    public const string Operation = "create_ticket";

    public async Task<CommandResult<TicketView>> ExecuteAsync(
        Guid orgId, Guid actorId, CreateTicketInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var title = input.Title?.Trim() ?? "";
        var description = input.Description?.Trim() ?? "";
        var errors = new FieldErrors()
            .Add("title", Limits.ValidateTitle(title))
            .Add("description", Limits.ValidateDescription(description));
        if (errors.Any)
        {
            return CommandResult<TicketView>.Fail(ProblemKind.ValidationFailed, errors.All);
        }
        if (!Limits.IsValidIdempotencyKey(idempotencyKey))
        {
            return CommandResult<TicketView>.Fail(ProblemKind.InvalidIdempotencyKey);
        }
        var hash = IdempotencyGate.HashOf(new { orgId, operation = Operation, title, description, input.AssigneeId });

        return await TransientRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await MembershipLocks.ShareMembershipAsync(db, orgId, actorId, cancellationToken))
            {
                return CommandResult<TicketView>.Fail(ProblemKind.NotFound);
            }

            var now = clock.UtcNowMicros();
            var reservation = await IdempotencyGate.ReserveAsync(db, orgId, actorId, Operation, idempotencyKey!, hash, now, cancellationToken);
            switch (reservation)
            {
                case IdempotencyGate.Reservation.Replay replay:
                    var original = await db.Tickets.AsNoTracking().SingleAsync(t => t.OrgId == orgId && t.Id == replay.ResourceId, cancellationToken);
                    return CommandResult<TicketView>.Ok(TicketView.From(original), replayed: true);
                case IdempotencyGate.Reservation.Mismatch mismatch:
                    return CommandResult<TicketView>.Fail(ProblemKind.IdempotencyMismatch, detail: mismatch.OriginalResourceId);
                case IdempotencyGate.Reservation.InProgress:
                    return CommandResult<TicketView>.Fail(ProblemKind.RequestInProgress);
            }

            if (input.AssigneeId is { } assignee && !await MembershipLocks.ShareMembershipAsync(db, orgId, assignee, cancellationToken))
            {
                return TicketErrors.AssigneeNotMember();
            }

            var ticket = new Ticket
            {
                Id = Guid.CreateVersion7(now),
                OrgId = orgId,
                Title = title,
                Description = description,
                Status = TicketStatus.Open,
                AssigneeId = input.AssigneeId,
                CreatedById = actorId,
                Version = 1,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Tickets.Add(ticket);
            db.ActivityEvents.Add(TicketEvents.New(ticket, actorId, ActivityKinds.Created, new { title }, now));
            if (ticket.AssigneeId is { } assigned)
            {
                db.ActivityEvents.Add(TicketEvents.New(ticket, actorId, ActivityKinds.Assigned, new { assigneeId = assigned, previousAssigneeId = (Guid?)null }, now));
            }
            await db.SaveChangesAsync(cancellationToken);
            await IdempotencyGate.CompleteAsync(db, ((IdempotencyGate.Reservation.Reserved)reservation).RecordId, StatusCodes.Status201Created, ticket.Id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CommandResult<TicketView>.Ok(TicketView.From(ticket));
        });
    }
}

internal static class TicketEvents
{
    public static ActivityEvent New(Ticket ticket, Guid actorId, string kind, object payload, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        OrgId = ticket.OrgId,
        TicketId = ticket.Id,
        ActorId = actorId,
        Kind = kind,
        Payload = JsonSerializer.Serialize(payload),
        CreatedAt = now,
    };
}

internal static class TicketErrors
{
    public static CommandResult<TicketView> AssigneeNotMember() => CommandResult<TicketView>.Fail(
        ProblemKind.AssigneeNotMember,
        new Dictionary<string, string[]> { ["assigneeId"] = ["Choose a current member of this organization."] });
}
