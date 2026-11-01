using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowApp.Application.Validation;
using WorkflowApp.Persistence;

namespace WorkflowApp.Application.Tickets;

/// <param name="FormerMember">True when the person no longer belongs to the ticket's organization (R13).</param>
public sealed record PersonView(Guid UserId, string DisplayName, bool FormerMember);

public sealed record CommentView(Guid Id, string Body, Guid AuthorId, DateTimeOffset CreatedAt);

/// <param name="Subject">The person an assignment event is about: the new assignee, or the previous one.</param>
/// <param name="Comment">The comment body, for <c>commented</c> entries.</param>
public sealed record TimelineEntry(
    Guid Id, string Kind, PersonView Actor, PersonView? Subject, DateTimeOffset CreatedAt, JsonElement Payload, CommentView? Comment);

public sealed record TicketDetail(TicketView Ticket, PersonView CreatedBy, Page<TimelineEntry> Timeline);

/// <summary>
/// A ticket with its timeline (R13): activity events ascending on (created_at, id), each comment carried by its
/// <c>commented</c> event, 50 per page. A constant number of queries per page.
/// </summary>
public sealed class GetTicketDetail(AppDbContext db)
{
    public async Task<CommandResult<TicketDetail>> ExecuteAsync(Guid orgId, Guid ticketId, CancellationToken cancellationToken)
    {
        var ticket = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.OrgId == orgId && t.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return CommandResult<TicketDetail>.Fail(ProblemKind.NotFound);
        }
        var timeline = await ReadTimelineAsync(orgId, ticketId, after: null, cancellationToken);
        var creator = (await PeopleAsync(orgId, [ticket.CreatedById], cancellationToken))[ticket.CreatedById];
        return CommandResult<TicketDetail>.Ok(new TicketDetail(TicketView.From(ticket), creator, timeline));
    }

    public async Task<CommandResult<Page<TimelineEntry>>> TimelinePageAsync(Guid orgId, Guid ticketId, string? cursor, CancellationToken cancellationToken)
    {
        if (!await db.Tickets.AnyAsync(t => t.OrgId == orgId && t.Id == ticketId, cancellationToken))
        {
            return CommandResult<Page<TimelineEntry>>.Fail(ProblemKind.NotFound);
        }
        if (!Cursor.TryDecode(cursor, TimelineHash(ticketId), out var position))
        {
            return CommandResult<Page<TimelineEntry>>.Fail(ProblemKind.InvalidCursor);
        }
        return CommandResult<Page<TimelineEntry>>.Ok(await ReadTimelineAsync(orgId, ticketId, position, cancellationToken));
    }

    private static string TimelineHash(Guid ticketId) => Cursor.FilterHash("timeline", ticketId.ToString());

    private async Task<Page<TimelineEntry>> ReadTimelineAsync(Guid orgId, Guid ticketId, Cursor.Position? after, CancellationToken cancellationToken)
    {
        const int size = Limits.TimelinePageSizeDefault;
        var query = db.ActivityEvents.AsNoTracking().Where(e => e.OrgId == orgId && e.TicketId == ticketId);
        if (after is { } position)
        {
            query = query.Where(e => EF.Functions.GreaterThan(ValueTuple.Create(e.CreatedAt, e.Id), ValueTuple.Create(position.CreatedAt, position.Id)));
        }
        var events = await query.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).Take(size + 1).ToListAsync(cancellationToken);
        var page = events.Take(size).ToList();

        var payloads = page.ToDictionary(e => e.Id, e => JsonDocument.Parse(e.Payload).RootElement.Clone());
        var commentIds = payloads.Values.Select(p => GuidProperty(p, "commentId")).OfType<Guid>().ToList();
        var comments = await db.Comments.AsNoTracking()
            .Where(c => c.OrgId == orgId && commentIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => new CommentView(c.Id, c.Body, c.AuthorId, c.CreatedAt), cancellationToken);
        var subjects = payloads.ToDictionary(p => p.Key, p => GuidProperty(p.Value, "assigneeId") ?? GuidProperty(p.Value, "previousAssigneeId"));
        var people = await PeopleAsync(orgId, [.. page.Select(e => e.ActorId), .. subjects.Values.OfType<Guid>()], cancellationToken);

        var items = page.Select(e => new TimelineEntry(
            e.Id,
            e.Kind,
            people[e.ActorId],
            subjects[e.Id] is { } subject ? people[subject] : null,
            e.CreatedAt,
            payloads[e.Id],
            GuidProperty(payloads[e.Id], "commentId") is { } commentId ? comments[commentId] : null)).ToList();
        var next = events.Count > size ? Cursor.Encode(page[^1].CreatedAt, page[^1].Id, TimelineHash(ticketId)) : null;
        return new Page<TimelineEntry>(items, next);
    }

    private async Task<Dictionary<Guid, PersonView>> PeopleAsync(Guid orgId, IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        var members = await db.Memberships.Where(m => m.OrgId == orgId && ids.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(cancellationToken);
        return await db.Users.Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new PersonView(u.Id, u.DisplayName, !members.Contains(u.Id)), cancellationToken);
    }

    private static Guid? GuidProperty(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.TryGetGuid(out var id) ? id : null;
}
