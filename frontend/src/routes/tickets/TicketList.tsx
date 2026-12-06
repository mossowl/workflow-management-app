import { useEffect } from "react";
import { Link, useOutlet, useOutletContext, useParams, useSearchParams } from "react-router";
import { errorCodes, hasCode } from "../../api/errors";
import { useMembers, useTickets } from "../../api/queries";
import { statusLabels, type Member, type Organization, type TicketStatus } from "../../api/types";
import { RetryableError } from "../../components/RetryableError";
import { useAnnounce } from "../../components/StatusRegion";

const LIST_PARAMS = ["status", "assignee", "cursor"] as const;

/** The list's own query string: filters and cursor, in a fixed order so the cache key is stable. */
export function listQuery(params: URLSearchParams): string {
  const query = new URLSearchParams();
  LIST_PARAMS.forEach((name) => {
    const value = params.get(name);
    if (value) query.set(name, value);
  });
  return query.toString();
}

/**
 * The organization's tickets (R14, R19). Filters and the cursor live in the URL, so a copied URL restores the page,
 * and ticket links carry them along, so the list beside a ticket (and "Back to tickets") stays on the same page.
 */
export function TicketList() {
  const org = useOutletContext<Organization>();
  const { ticketId } = useParams();
  const detail = useOutlet(org);
  const [params, setParams] = useSearchParams();
  const query = listQuery(params);
  const tickets = useTickets(org.id, query);
  const members = useMembers(org.id);
  const announce = useAnnounce();
  const status = params.get("status") ?? "";
  // The server refused the cursor (an older page, or other filters): handled by restarting, not shown as an error.
  const staleCursor = hasCode(tickets.error, errorCodes.invalidCursor);
  const assignee = params.get("assignee") ?? "";

  // A cursor from an older page or other filters is refused by the server: restart from page 1 (KTD11).
  useEffect(() => {
    if (staleCursor) {
      const next = new URLSearchParams(params);
      next.delete("cursor");
      setParams(next, { replace: true });
      announce("That page is no longer available. Showing the first page.");
    }
  }, [staleCursor, params, setParams, announce]);

  function setFilter(name: "status" | "assignee", value: string) {
    const next = new URLSearchParams(params);
    if (value) next.set(name, value);
    else next.delete(name);
    next.delete("cursor");
    setParams(next);
  }

  const pageLink = (cursor: string | null) => {
    const next = new URLSearchParams(query);
    if (cursor) next.set("cursor", cursor);
    else next.delete("cursor");
    const search = next.toString();
    return `/orgs/${org.id}${search ? `?${search}` : ""}`;
  };

  return (
    <div className={detail ? "tickets-split has-detail" : "tickets-split"}>
      <section className="ticket-list-pane" aria-labelledby="tickets-heading">
        <div className="list-header">
          <h1 id="tickets-heading">{org.name} tickets</h1>
          <Link className="button-link" to={`/orgs/${org.id}/tickets/new`}>
            New ticket
          </Link>
        </div>
        <form role="search" aria-label="Filter tickets" className="filters" onSubmit={(e) => e.preventDefault()}>
          <div className="field inline">
            <label htmlFor="filter-status">Status</label>
            <select id="filter-status" value={status} onChange={(e) => setFilter("status", e.target.value)}>
              <option value="">Any status</option>
              {(Object.keys(statusLabels) as TicketStatus[]).map((s) => (
                <option key={s} value={s}>
                  {statusLabels[s]}
                </option>
              ))}
            </select>
          </div>
          <div className="field inline">
            <label htmlFor="filter-assignee">Assignee</label>
            <select id="filter-assignee" value={assignee} onChange={(e) => setFilter("assignee", e.target.value)}>
              <option value="">Anyone</option>
              <option value="me">Assigned to me</option>
              <option value="unassigned">Unassigned</option>
              {members.data?.map((m) => (
                <option key={m.userId} value={m.userId}>
                  {m.displayName}
                </option>
              ))}
            </select>
          </div>
        </form>

        {tickets.isPending && <p className="loading">Loading tickets…</p>}
        {tickets.isError && !staleCursor && (
          <RetryableError error={tickets.error} onRetry={() => tickets.refetch()} what="the tickets" />
        )}
        {tickets.data && tickets.data.items.length === 0 && (
          <p className="empty">{status || assignee ? "No tickets match these filters." : "No tickets yet. Create the first one."}</p>
        )}
        {tickets.data && tickets.data.items.length > 0 && (
          <ul className="ticket-list">
            {tickets.data.items.map((ticket) => (
              <li key={ticket.id}>
                <Link to={`/orgs/${org.id}/tickets/${ticket.id}${query ? `?${query}` : ""}`} aria-current={ticket.id === ticketId ? "page" : undefined}>
                  {ticket.title}
                </Link>
                <span className={`status status-${ticket.status}`}>{statusLabels[ticket.status]}</span>
                <span className="assignee">{assigneeName(ticket.assigneeId, members.data)}</span>
              </li>
            ))}
          </ul>
        )}
        {(params.get("cursor") || tickets.data?.nextCursor) && (
          <nav aria-label="Ticket pages" className="pager">
            {params.get("cursor") && <Link to={pageLink(null)}>First page</Link>}
            {tickets.data?.nextCursor && <Link to={pageLink(tickets.data.nextCursor)}>Next page</Link>}
          </nav>
        )}
      </section>
      {detail}
    </div>
  );
}

export function assigneeName(assigneeId: string | null, members: Member[] | undefined): string {
  if (!assigneeId) return "Unassigned";
  return members?.find((m) => m.userId === assigneeId)?.displayName ?? "Assigned";
}
