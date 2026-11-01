using Microsoft.EntityFrameworkCore;
using WorkflowApp.Application.Validation;
using WorkflowApp.Persistence;
using WorkflowApp.Persistence.Entities;

namespace WorkflowApp.Application.Tickets;

public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);

/// <summary>
/// The ticket list (R14, KTD11): newest first on (created_at DESC, id DESC), optional status and assignee filters
/// (a user ID, <c>me</c>, or <c>unassigned</c>), keyset pages of 1–100 (default 25), no total count.
/// </summary>
public sealed class ListTickets(AppDbContext db)
{
    private static readonly Dictionary<string, TicketStatus> StatusNames = Enum.GetValues<TicketStatus>().ToDictionary(StoredEnum.Name);

    public async Task<CommandResult<Page<TicketView>>> ExecuteAsync(
        Guid orgId, Guid actorId, string? status, string? assignee, string? cursor, int? pageSize, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        TicketStatus? statusFilter = null;
        if (!string.IsNullOrEmpty(status))
        {
            if (StatusNames.TryGetValue(status, out var parsed))
            {
                statusFilter = parsed;
            }
            else
            {
                errors.Add("status", "Use open, in_progress, or resolved.");
            }
        }
        var assigneeFilter = AssigneeFilter.Parse(assignee, actorId);
        if (assigneeFilter is null)
        {
            errors.Add("assignee", "Use a user ID, me, or unassigned.");
        }
        var size = pageSize ?? Limits.TicketPageSizeDefault;
        if (size is < 1 or > Limits.PageSizeMax)
        {
            errors.Add("pageSize", $"Use 1 to {Limits.PageSizeMax}.");
        }
        if (errors.Any)
        {
            return CommandResult<Page<TicketView>>.Fail(ProblemKind.ValidationFailed, errors.All);
        }

        var filterHash = Cursor.FilterHash(status, assignee);
        Cursor.Position? after = null;
        if (!string.IsNullOrEmpty(cursor))
        {
            if (!Cursor.TryDecode(cursor, filterHash, out var position))
            {
                return CommandResult<Page<TicketView>>.Fail(ProblemKind.InvalidCursor);
            }
            after = position;
        }

        var query = db.Tickets.AsNoTracking().Where(t => t.OrgId == orgId);
        if (statusFilter is { } wanted)
        {
            query = query.Where(t => t.Status == wanted);
        }
        query = assigneeFilter!.Value switch
        {
            { Unassigned: true } => query.Where(t => t.AssigneeId == null),
            { UserId: { } userId } => query.Where(t => t.AssigneeId == userId),
            _ => query,
        };
        if (after is { } position2)
        {
            query = query.Where(t => EF.Functions.LessThan(ValueTuple.Create(t.CreatedAt, t.Id), ValueTuple.Create(position2.CreatedAt, position2.Id)));
        }
        var rows = await query
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
            .Take(size + 1)
            .ToListAsync(cancellationToken);

        var items = rows.Take(size).Select(TicketView.From).ToList();
        var next = rows.Count > size ? Cursor.Encode(items[^1].CreatedAt, items[^1].Id, filterHash) : null;
        return CommandResult<Page<TicketView>>.Ok(new Page<TicketView>(items, next));
    }

    private readonly record struct AssigneeFilter(bool Unassigned, Guid? UserId)
    {
        public static AssigneeFilter? Parse(string? value, Guid actorId) => value switch
        {
            null or "" => new AssigneeFilter(false, null),
            "me" => new AssigneeFilter(false, actorId),
            "unassigned" => new AssigneeFilter(true, null),
            _ when Guid.TryParse(value, out var id) => new AssigneeFilter(false, id),
            _ => null,
        };
    }
}
