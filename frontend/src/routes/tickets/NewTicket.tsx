import { useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { Link, useOutletContext } from "react-router";
import { api } from "../../api/client";
import { errorCodes, isApiError } from "../../api/errors";
import { queryKeys, useMembers, useSessionUser } from "../../api/queries";
import type { Organization, Ticket } from "../../api/types";
import { useAnnounce } from "../../components/StatusRegion";
import { draftStore } from "../../drafts/draftStore";
import { TicketForm, type TicketFormValues } from "../../forms/TicketForm";

const empty: TicketFormValues = { title: "", description: "", assigneeId: "" };

/**
 * Creates a ticket. The draft and its idempotency key persist across failures, timeouts and re-sign-in, so a retry
 * can never create a second ticket (R16, AE1); a key reused with edited text means the original already exists.
 */
export function NewTicket() {
  const org = useOutletContext<Organization>();
  const userId = useSessionUser().data?.id ?? "";
  const scope = { userId, orgId: org.id, formId: "new-ticket" };
  const members = useMembers(org.id);
  const queryClient = useQueryClient();
  const announce = useAnnounce();
  const [values, setValues] = useState<TicketFormValues>(() => draftStore.load<TicketFormValues>(scope)?.values ?? empty);
  const [created, setCreated] = useState<Ticket | null>(null);
  const [originalId, setOriginalId] = useState<string | undefined>(() => draftStore.load(scope)?.originalResourceId);

  function change(next: TicketFormValues) {
    setValues(next);
    draftStore.save(scope, next);
  }

  async function submit(form: TicketFormValues) {
    try {
      const ticket = await api<Ticket>(`/api/organizations/${org.id}/tickets`, {
        method: "POST",
        body: { title: form.title, description: form.description, assigneeId: form.assigneeId || null },
        headers: { "Idempotency-Key": draftStore.keyForSubmit(scope) },
      });
      draftStore.completed(scope);
      setValues(empty);
      setOriginalId(undefined);
      setCreated(ticket);
      announce(`Ticket created: ${ticket.title}.`);
      void queryClient.invalidateQueries({ queryKey: queryKeys.ticketLists(org.id) });
    } catch (error) {
      if (isApiError(error) && error.code === errorCodes.idempotencyMismatch) {
        // The first attempt committed; the edited text becomes a new draft with a new key (KTD15).
        const original = String(error.body.originalResourceId);
        draftStore.recordMismatch(scope, original);
        setOriginalId(original);
        void queryClient.invalidateQueries({ queryKey: queryKeys.ticketLists(org.id) });
        return;
      }
      throw error;
    }
  }

  return (
    <section className="new-ticket" aria-labelledby="new-ticket-heading">
      <Link to={`/orgs/${org.id}`}>Back to tickets</Link>
      <h1 id="new-ticket-heading">New ticket</h1>
      {created && (
        <p className="notice">
          Ticket created. <Link to={`/orgs/${org.id}/tickets/${created.id}`}>View “{created.title}”</Link>
        </p>
      )}
      {originalId && (
        <div role="alert" className="notice">
          <p>
            This ticket was already created. <Link to={`/orgs/${org.id}/tickets/${originalId}`}>Open the original ticket</Link>.
          </p>
          <p>Your edited text is kept below as a new draft; submitting it creates another ticket.</p>
        </div>
      )}
      <TicketForm values={values} onChange={change} onSubmit={submit} members={members.data ?? []} submitLabel="Create ticket" />
      <button
        type="button"
        className="secondary"
        onClick={() => {
          draftStore.discard(scope);
          setValues(empty);
          setOriginalId(undefined);
        }}
      >
        Discard draft
      </button>
    </section>
  );
}
