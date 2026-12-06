using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Application.Idempotency;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Application.Notifications;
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
            Guid[] people = input.AssigneeId is { } requested ? [actorId, requested] : [actorId];
            var members = await MembershipLocks.ShareMembershipsAsync(db, orgId, people, cancellationToken);
            if (!members.Contains(actorId))
            {
                return CommandResult<TicketView>.Fail(ProblemKind.NotFound);
            }

            var now = clock.UtcNowMicros();
            var ticketId = Guid.CreateVersion7(now);
            var reservation = await IdempotencyGate.ReserveAsync(
                db, orgId, actorId, Operation, idempotencyKey!, hash, StatusCodes.Status201Created, ticketId, now, cancellationToken);
            if (await IdempotencyGate.AnswerExistingAsync(reservation, async originalId =>
                    TicketView.From(await db.Tickets.AsNoTracking().SingleAsync(t => t.OrgId == orgId && t.Id == originalId, cancellationToken))) is { } existing)
            {
                return existing;
            }

            if (input.AssigneeId is { } assignee && !members.Contains(assignee))
            {
                return TicketErrors.AssigneeNotMember();
            }

            var ticket = new Ticket
            {
                Id = ticketId,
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
            var events = new TicketEvents(ticket, actorId, now);
            db.ActivityEvents.Add(events.Next(ActivityKinds.Created, new CreatedPayload(title)));
            if (ticket.AssigneeId is { } assigned)
            {
                var assignment = events.Next(ActivityKinds.Assigned, new AssignedPayload(assigned, null));
                db.ActivityEvents.Add(assignment);
                db.NotificationWork.AddRange(NotificationWorkRows.For(assignment, Recipients.ForAssignment(actorId, assigned)));
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CommandResult<TicketView>.Ok(TicketView.From(ticket));
        }, cancellationToken);
    }
}
