using Microsoft.EntityFrameworkCore;
using Npgsql;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Application.Validation;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Tickets;

/// <summary>A requested assignee change: absent, explicitly unassigned (null), or a user ID.</summary>
public readonly record struct AssigneeChange(bool Present, Guid? AssigneeId)
{
    public static readonly AssigneeChange None = new(false, null);
}

/// <param name="Status">The requested status by its wire name, validated here.</param>
public sealed record UpdateTicketInput(int? ExpectedVersion, string? Title, string? Description, AssigneeChange Assignee, string? Status);

/// <summary>
/// Changes a ticket under version control (R11, R12, R15, R33). Lock order (KTD6): the actor's membership FOR SHARE,
/// the new assignee's membership FOR SHARE, then the ticket row FOR UPDATE. A stale version conflicts even when the
/// changed fields do not overlap; equal values are a no-op that keeps the version and writes no event.
/// </summary>
public sealed class UpdateTicket(AppDbContext db, TimeProvider clock)
{
    private static readonly Dictionary<string, TicketStatus> StatusNames =
        Enum.GetValues<TicketStatus>().ToDictionary(StoredEnum.Name);

    public async Task<CommandResult<TicketView>> ExecuteAsync(
        Guid orgId, Guid actorId, Guid ticketId, UpdateTicketInput input, CancellationToken cancellationToken)
    {
        var title = input.Title?.Trim();
        var description = input.Description?.Trim();
        TicketStatus? status = null;
        var errors = new FieldErrors();
        if (input.ExpectedVersion is null)
        {
            errors.Add("expectedVersion", "Send the version you edited.");
        }
        if (title is not null)
        {
            errors.Add("title", Limits.ValidateTitle(title));
        }
        if (description is not null)
        {
            errors.Add("description", Limits.ValidateDescription(description));
        }
        if (input.Status is not null)
        {
            if (StatusNames.TryGetValue(input.Status, out var parsed))
            {
                status = parsed;
            }
            else
            {
                errors.Add("status", "Use open, in_progress, or resolved.");
            }
        }
        if (errors.Any)
        {
            return CommandResult<TicketView>.Fail(ProblemKind.ValidationFailed, errors.All);
        }

        return await TransientRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await MembershipLocks.ShareMembershipAsync(db, orgId, actorId, cancellationToken))
            {
                return CommandResult<TicketView>.Fail(ProblemKind.NotFound);
            }
            var assigneeIsMember = input.Assignee.AssigneeId is not { } assignee
                || await MembershipLocks.ShareMembershipAsync(db, orgId, assignee, cancellationToken);

            var ticket = (await db.Tickets
                .FromSql($"SELECT * FROM tickets WHERE org_id = {orgId} AND id = {ticketId} FOR UPDATE")
                .ToListAsync(cancellationToken)).SingleOrDefault();
            if (ticket is null)
            {
                return CommandResult<TicketView>.Fail(ProblemKind.NotFound);
            }
            if (ticket.Version != input.ExpectedVersion)
            {
                // Safe to return: the caller is a current member of the ticket's organization (R15).
                return CommandResult<TicketView>.Fail(ProblemKind.VersionConflict, detail: TicketView.From(ticket));
            }
            if (status is { } next && next != ticket.Status && !StatusRules.IsAllowed(ticket.Status, next))
            {
                return CommandResult<TicketView>.Fail(ProblemKind.InvalidTransition, new Dictionary<string, string[]>
                {
                    ["status"] = [StatusRules.Next(ticket.Status) is { } allowed
                        ? $"A {StoredEnum.Name(ticket.Status)} ticket can only move to {StoredEnum.Name(allowed)}."
                        : "A resolved ticket cannot change status."],
                });
            }
            if (input.Assignee.Present && input.Assignee.AssigneeId != ticket.AssigneeId && !assigneeIsMember)
            {
                return TicketErrors.AssigneeNotMember();
            }

            var now = clock.UtcNowMicros();
            var changed = false;
            if (title is not null && title != ticket.Title)
            {
                db.ActivityEvents.Add(TicketEvents.New(ticket, actorId, ActivityKinds.TitleChanged, new { from = ticket.Title, to = title }, now));
                ticket.Title = title;
                changed = true;
            }
            if (description is not null && description != ticket.Description)
            {
                db.ActivityEvents.Add(TicketEvents.New(ticket, actorId, ActivityKinds.DescriptionChanged, new { }, now));
                ticket.Description = description;
                changed = true;
            }
            if (input.Assignee.Present && input.Assignee.AssigneeId != ticket.AssigneeId)
            {
                db.ActivityEvents.Add(input.Assignee.AssigneeId is { } newAssignee
                    ? TicketEvents.New(ticket, actorId, ActivityKinds.Assigned, new { assigneeId = newAssignee, previousAssigneeId = ticket.AssigneeId }, now)
                    : TicketEvents.New(ticket, actorId, ActivityKinds.Unassigned, new { previousAssigneeId = ticket.AssigneeId }, now));
                ticket.AssigneeId = input.Assignee.AssigneeId;
                changed = true;
            }
            if (status is { } newStatus && newStatus != ticket.Status)
            {
                db.ActivityEvents.Add(TicketEvents.New(ticket, actorId, ActivityKinds.StatusChanged,
                    new { from = StoredEnum.Name(ticket.Status), to = StoredEnum.Name(newStatus) }, now));
                ticket.Status = newStatus;
                changed = true;
            }
            if (!changed)
            {
                return CommandResult<TicketView>.Ok(TicketView.From(ticket));
            }

            ticket.Version++;
            ticket.UpdatedAt = now;
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                // The schema's backstop (R8) caught an assignee the locks did not.
                return TicketErrors.AssigneeNotMember();
            }
            await transaction.CommitAsync(cancellationToken);
            return CommandResult<TicketView>.Ok(TicketView.From(ticket));
        });
    }
}
