import { useQueryClient } from "@tanstack/react-query";
import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { Link, useOutletContext, useParams, useSearchParams } from "react-router";
import { api } from "../../api/client";
import { conflictTicket, errorCodes, hasCode, isApiError } from "../../api/errors";
import { useMembers, useSessionUser, useTicketDetail } from "../../api/queries";
import { nextStatus, statusLabels, type Organization, type Page, type Ticket, type TicketStatus, type TimelineEntry } from "../../api/types";
import { RetryableError } from "../../components/RetryableError";
import { useAnnounce } from "../../components/StatusRegion";
import { CommentForm } from "../../forms/CommentForm";
import { ConflictPanel, reapply, type EditableFields } from "../../forms/ConflictPanel";
import { FieldError, describedBy } from "../../forms/FieldError";
import { fieldLimits, ticketFieldErrors } from "../../forms/limits";
import { describeSubmitError, type FieldErrors } from "../../forms/submitErrors";
import { AssigneeSelect } from "../../forms/AssigneeSelect";
import { showTicket, usePatchInFlight, usePatchTicket } from "./useTicketMutations";

/** One ticket: fields, forward-only status, assignee, edit with version check, timeline, comments (F2, F3). */
export function TicketDetail() {
  const org = useOutletContext<Organization>();
  const { ticketId = "" } = useParams();
  const [params] = useSearchParams();
  const detail = useTicketDetail(org.id, ticketId);
  const backTo = `/orgs/${org.id}${params.size ? `?${params}` : ""}`;

  return (
    <section className="ticket-detail-pane" aria-label="Ticket">
      <Link to={backTo}>Back to tickets</Link>
      {detail.isPending && <p className="loading">Loading the ticket…</p>}
      {detail.isError &&
        (isApiError(detail.error, 404) ? (
          <div>
            <h2>Ticket not found</h2>
            <p>It doesn't exist in {org.name}.</p>
          </div>
        ) : (
          <RetryableError error={detail.error} onRetry={() => detail.refetch()} what="the ticket" />
        ))}
      {detail.data && (
        // Keyed by ticket, so drafts never carry over from one ticket to another.
        <TicketView
          key={detail.data.ticket.id}
          org={org}
          ticket={detail.data.ticket}
          createdBy={detail.data.createdBy.displayName}
          timeline={detail.data.timeline}
          refreshedAt={detail.dataUpdatedAt}
        />
      )}
    </section>
  );
}

function TicketView({
  org,
  ticket,
  createdBy,
  timeline,
  refreshedAt,
}: {
  org: Organization;
  ticket: Ticket;
  createdBy: string;
  timeline: Page<TimelineEntry>;
  refreshedAt: number;
}) {
  const members = useMembers(org.id);
  const patch = usePatchTicket(org.id, ticket.id);
  const busy = usePatchInFlight(org.id, ticket.id);
  const queryClient = useQueryClient();
  const announce = useAnnounce();
  const next = nextStatus[ticket.status];

  async function quickChange(change: { status?: TicketStatus; assigneeId?: string | null }, done: string) {
    try {
      await patch.mutateAsync({ expectedVersion: ticket.version, ...change });
      announce(done);
    } catch (error) {
      if (hasCode(error, errorCodes.versionConflict)) {
        showTicket(queryClient, org.id, conflictTicket(error));
        announce("Someone else changed this ticket. Showing the latest version; try again.");
      } else if (!isApiError(error, 401)) {
        announce(describeSubmitError(error).message ?? "");
      }
    }
  }

  return (
    <article aria-labelledby="ticket-heading">
      <h2 id="ticket-heading">{ticket.title}</h2>
      <p className="ticket-meta">
        <span className={`status status-${ticket.status}`}>{statusLabels[ticket.status]}</span> · created by {createdBy} ·
        version {ticket.version}
      </p>
      <div className="ticket-actions">
        {next ? (
          <button type="button" disabled={busy} onClick={() => quickChange({ status: next.status }, `Moved to ${statusLabels[next.status]}.`)}>
            {next.action}
          </button>
        ) : (
          <p>This ticket is resolved.</p>
        )}
        <div className="field inline">
          <label htmlFor="detail-assignee">Assignee</label>
          <AssigneeSelect
            id="detail-assignee"
            members={members.data ?? []}
            value={ticket.assigneeId ?? ""}
            disabled={busy || !members.data}
            onChange={(assigneeId) => {
              const name = members.data?.find((m) => m.userId === assigneeId)?.displayName;
              void quickChange({ assigneeId: assigneeId || null }, name ? `Assigned to ${name}.` : "Unassigned.");
            }}
          />
        </div>
      </div>
      <EditTicket org={org} ticket={ticket} />
      <Timeline org={org} ticketId={ticket.id} firstPage={timeline} refreshedAt={refreshedAt} />
      <CommentForm orgId={org.id} ticketId={ticket.id} />
    </article>
  );
}

/** Title and description, saved explicitly with the version check. A save that changes nothing says so (R33). */
function EditTicket({ org, ticket }: { org: Organization; ticket: Ticket }) {
  const patch = usePatchTicket(org.id, ticket.id);
  const busy = usePatchInFlight(org.id, ticket.id);
  const announce = useAnnounce();
  const fromTicket = (t: Ticket): EditableFields => ({ title: t.title, description: t.description });
  // `base` is the version the user started editing; it moves only on reload, reapply, or a successful save.
  const [base, setBase] = useState<{ version: number; fields: EditableFields }>({ version: ticket.version, fields: fromTicket(ticket) });
  const [values, setValues] = useState<EditableFields>(fromTicket(ticket));
  const [conflict, setConflict] = useState<Ticket | null>(null);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [message, setMessage] = useState<string | null>(null);
  const dirty = values.title !== base.fields.title || values.description !== base.fields.description;

  // Another change (status, assignee) moved the version while this form is untouched: follow it. Adjusting
  // state during render is React's pattern for state derived from changing props; it re-renders before painting.
  if (!dirty && !conflict && base.version !== ticket.version) {
    setBase({ version: ticket.version, fields: fromTicket(ticket) });
    setValues(fromTicket(ticket));
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    const local = ticketFieldErrors(values);
    if (local) {
      setErrors(local);
      setMessage("Fix the highlighted fields and try again.");
      return;
    }
    setErrors({});
    setMessage(null);
    try {
      const saved = await patch.mutateAsync({
        expectedVersion: base.version,
        ...(values.title !== base.fields.title && { title: values.title }),
        ...(values.description !== base.fields.description && { description: values.description }),
      });
      announce(saved.version === base.version ? "No changes." : "Saved.");
      setBase({ version: saved.version, fields: fromTicket(saved) });
      setValues(fromTicket(saved));
    } catch (error) {
      if (hasCode(error, errorCodes.versionConflict)) {
        setConflict(conflictTicket(error));
        return;
      }
      const described = describeSubmitError(error);
      setErrors(described.fields);
      setMessage(described.message);
    }
  }

  const changedFields = (["title", "description"] as const).filter((f) => values[f] !== base.fields[f]);
  return (
    <form onSubmit={save} noValidate className="edit-ticket" aria-labelledby="edit-heading">
      <h3 id="edit-heading">Edit</h3>
      {conflict && (
        <ConflictPanel
          theirVersion={conflict.version}
          changedFields={changedFields}
          onReapply={() => {
            setValues(reapply(base.fields, values, fromTicket(conflict)));
            setBase({ version: conflict.version, fields: fromTicket(conflict) });
            setConflict(null);
            announce("Your changes are applied to the latest version. Review them and save.");
          }}
          onReload={() => {
            setBase({ version: conflict.version, fields: fromTicket(conflict) });
            setValues(fromTicket(conflict));
            setConflict(null);
            announce("Loaded the latest version.");
          }}
        />
      )}
      {message && (
        <p role="alert" className="error">
          {message}
        </p>
      )}
      {/* Disabled while any change to this ticket is saving, so typing is never overwritten by its result. */}
      <fieldset className="plain" disabled={busy}>
        <div className="field">
          <label htmlFor="edit-title">Title</label>
          <input
            id="edit-title"
            value={values.title}
            maxLength={fieldLimits.titleMax}
            onChange={(e) => setValues({ ...values, title: e.target.value })}
            {...describedBy("edit-title-error", errors.title)}
          />
          <FieldError id="edit-title-error" messages={errors.title} />
        </div>
        <div className="field">
          <label htmlFor="edit-description">Description</label>
          <textarea
            id="edit-description"
            rows={4}
            value={values.description}
            maxLength={fieldLimits.descriptionMax}
            onChange={(e) => setValues({ ...values, description: e.target.value })}
            {...describedBy("edit-description-error", errors.description)}
          />
          <FieldError id="edit-description-error" messages={errors.description} />
        </div>
        <button type="submit" disabled={conflict !== null}>
          {patch.isPending ? "Saving…" : "Save changes"}
        </button>
      </fieldset>
    </form>
  );
}

interface LoadedPage {
  /** The cursor this page was requested with, so it can be read again. */
  cursor: string;
  page: Page<TimelineEntry>;
}

/**
 * Activity and comments as one chronological list (R13), with later pages on demand. The list is ascending, so new
 * entries land after the last loaded page: whenever the ticket refreshes, the last loaded page is read again.
 */
function Timeline({
  org,
  ticketId,
  firstPage,
  refreshedAt,
}: {
  org: Organization;
  ticketId: string;
  firstPage: Page<TimelineEntry>;
  refreshedAt: number;
}) {
  const [later, setLater] = useState<LoadedPage[]>([]);
  const laterRef = useRef(later);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const me = useSessionUser().data;
  const last = later.at(-1);
  const nextCursor = last ? last.page.nextCursor : firstPage.nextCursor;
  const entries = useMemo(() => {
    const seen = new Set<string>();
    return [firstPage, ...later.map((loaded) => loaded.page)]
      .flatMap((page) => page.items)
      .filter((entry) => !seen.has(entry.id) && seen.add(entry.id));
  }, [firstPage, later]);

  useEffect(() => {
    laterRef.current = later;
  }, [later]);

  const timelineUrl = useCallback(
    (cursor: string) => `/api/organizations/${org.id}/tickets/${encodeURIComponent(ticketId)}/timeline?cursor=${encodeURIComponent(cursor)}`,
    [org.id, ticketId],
  );

  useEffect(() => {
    const tail = laterRef.current.at(-1);
    if (!tail) return;
    let active = true;
    api<Page<TimelineEntry>>(timelineUrl(tail.cursor)).then(
      (page) => {
        if (!active) return;
        setLater((previous) =>
          previous.at(-1)?.cursor === tail.cursor ? [...previous.slice(0, -1), { cursor: tail.cursor, page }] : previous,
        );
      },
      () => {
        // Leave the loaded pages as they are; the next refresh tries again.
      },
    );
    return () => {
      active = false;
    };
  }, [refreshedAt, timelineUrl]);

  async function loadMore() {
    if (!nextCursor) return;
    setLoading(true);
    setError(null);
    try {
      const page = await api<Page<TimelineEntry>>(timelineUrl(nextCursor));
      setLater((previous) => [...previous, { cursor: nextCursor, page }]);
    } catch (caught) {
      setError(caught);
    } finally {
      setLoading(false);
    }
  }

  return (
    <section aria-labelledby="timeline-heading">
      <h3 id="timeline-heading">Activity</h3>
      <ol className="timeline">
        {entries.map((entry) => (
          <li key={entry.id}>
            <p>
              <strong>{personName(entry.actor, me?.id)}</strong> {describe(entry)}{" "}
              <time dateTime={entry.createdAt}>{new Date(entry.createdAt).toLocaleString()}</time>
            </p>
            {entry.comment && <p className="comment-body">{entry.comment.body}</p>}
          </li>
        ))}
      </ol>
      {error !== null && <RetryableError error={error} onRetry={loadMore} what="more activity" />}
      {nextCursor && (
        <button type="button" onClick={loadMore} disabled={loading}>
          {loading ? "Loading…" : "Show more activity"}
        </button>
      )}
    </section>
  );
}

function personName(person: { displayName: string; formerMember: boolean; userId: string }, meId?: string) {
  const name = person.userId === meId ? `${person.displayName} (you)` : person.displayName;
  return person.formerMember ? `${name} (former member)` : name;
}

function describe(entry: TimelineEntry): string {
  const subject = entry.subject ? personName(entry.subject) : "someone";
  const payload = entry.payload as Record<string, string | undefined>;
  switch (entry.kind) {
    case "created":
      return "created the ticket";
    case "title_changed":
      return `renamed it to “${payload.to ?? ""}”`;
    case "description_changed":
      return "edited the description";
    case "assigned":
      return `assigned it to ${subject}`;
    case "unassigned":
      return `unassigned ${subject}`;
    case "assignee_removed":
      return `removed ${subject} from the organization, which unassigned them`;
    case "status_changed":
      return `moved it from ${label(payload.from)} to ${label(payload.to)}`;
    case "commented":
      return "commented";
    default:
      return entry.kind;
  }
}

function label(status: string | undefined) {
  return status && status in statusLabels ? statusLabels[status as keyof typeof statusLabels] : (status ?? "");
}
