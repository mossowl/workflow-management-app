using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Application.Idempotency;
using WorkflowApp.Application.Memberships;
using WorkflowApp.Application.Tickets;
using WorkflowApp.Application.Validation;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Comments;

/// <summary>
/// Adds a comment idempotently (R13, R16), allowed in every status (R33). The comment and its <c>commented</c>
/// activity event commit together with the key's recorded result.
/// </summary>
public sealed class AddComment(AppDbContext db, TimeProvider clock)
{
    public const string Operation = "add_comment";

    public async Task<CommandResult<CommentView>> ExecuteAsync(
        Guid orgId, Guid actorId, Guid ticketId, string? body, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var text = body?.Trim() ?? "";
        var errors = new FieldErrors().Add("body", Limits.ValidateComment(text));
        if (errors.Any)
        {
            return CommandResult<CommentView>.Fail(ProblemKind.ValidationFailed, errors.All);
        }
        if (!Limits.IsValidIdempotencyKey(idempotencyKey))
        {
            return CommandResult<CommentView>.Fail(ProblemKind.InvalidIdempotencyKey);
        }
        var hash = IdempotencyGate.HashOf(new { orgId, operation = Operation, ticketId, body = text });

        return await TransientRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!(await MembershipLocks.ShareMembershipsAsync(db, orgId, [actorId], cancellationToken)).Contains(actorId)
                || !await db.Tickets.AnyAsync(t => t.OrgId == orgId && t.Id == ticketId, cancellationToken))
            {
                return CommandResult<CommentView>.Fail(ProblemKind.NotFound);
            }

            var now = clock.UtcNowMicros();
            var commentId = Guid.CreateVersion7(now);
            var reservation = await IdempotencyGate.ReserveAsync(
                db, orgId, actorId, Operation, idempotencyKey!, hash, StatusCodes.Status201Created, commentId, now, cancellationToken);
            if (await IdempotencyGate.AnswerExistingAsync(reservation, async originalId =>
                    View(await db.Comments.AsNoTracking().SingleAsync(c => c.OrgId == orgId && c.Id == originalId, cancellationToken))) is { } existing)
            {
                return existing;
            }

            var comment = new Comment { Id = commentId, OrgId = orgId, TicketId = ticketId, AuthorId = actorId, Body = text, CreatedAt = now };
            db.Comments.Add(comment);
            db.ActivityEvents.Add(new TicketEvents(orgId, ticketId, actorId, now).Next(ActivityKinds.Commented, new CommentedPayload(commentId)));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return CommandResult<CommentView>.Ok(View(comment));
        }, cancellationToken);
    }

    private static CommentView View(Comment comment) => new(comment.Id, comment.Body, comment.AuthorId, comment.CreatedAt);
}
