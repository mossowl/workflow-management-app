import { useState, type FormEvent } from "react";
import type { Member } from "../api/types";
import { FieldError, describedBy } from "./FieldError";
import { AssigneeSelect } from "./AssigneeSelect";
import { fieldLimits, ticketFieldErrors } from "./limits";
import { describeSubmitError, type FieldErrors } from "./submitErrors";

export interface TicketFormValues {
  title: string;
  description: string;
  /** Empty string for unassigned. */
  assigneeId: string;
}

/** Title, description and assignee for a new ticket. Validates with the shared limits first, then shows the server's field errors (R17). */
export function TicketForm({
  values,
  onChange,
  onSubmit,
  members,
  submitLabel,
}: {
  values: TicketFormValues;
  onChange: (values: TicketFormValues) => void;
  onSubmit: (values: TicketFormValues) => Promise<void>;
  members: Member[];
  submitLabel: string;
}) {
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [message, setMessage] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const local = ticketFieldErrors(values);
    if (local) {
      setFieldErrors(local);
      setMessage("Fix the highlighted fields and try again.");
      return;
    }
    setSubmitting(true);
    setFieldErrors({});
    setMessage(null);
    try {
      await onSubmit(values);
    } catch (error) {
      const described = describeSubmitError(error);
      setFieldErrors(described.fields);
      setMessage(described.message);
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <form onSubmit={submit} noValidate>
      {message && (
        <p role="alert" className="error">
          {message}
        </p>
      )}
      {/* Disabled while saving, so input typed meanwhile is never wiped by the save's success. */}
      <fieldset className="plain" disabled={submitting}>
        <div className="field">
          <label htmlFor="ticket-title">Title</label>
          <input
            id="ticket-title"
            value={values.title}
            maxLength={fieldLimits.titleMax}
            onChange={(e) => onChange({ ...values, title: e.target.value })}
            {...describedBy("ticket-title-error", fieldErrors.title)}
          />
          <FieldError id="ticket-title-error" messages={fieldErrors.title} />
        </div>
        <div className="field">
          <label htmlFor="ticket-description">Description</label>
          <textarea
            id="ticket-description"
            rows={5}
            value={values.description}
            maxLength={fieldLimits.descriptionMax}
            onChange={(e) => onChange({ ...values, description: e.target.value })}
            {...describedBy("ticket-description-error", fieldErrors.description)}
          />
          <FieldError id="ticket-description-error" messages={fieldErrors.description} />
        </div>
        <div className="field">
          <label htmlFor="ticket-assignee">Assignee</label>
          <AssigneeSelect
            id="ticket-assignee"
            members={members}
            value={values.assigneeId}
            onChange={(assigneeId) => onChange({ ...values, assigneeId })}
            errors={fieldErrors.assigneeId}
          />
          <FieldError id="ticket-assignee-error" messages={fieldErrors.assigneeId} />
        </div>
        <button type="submit">{submitting ? "Saving…" : submitLabel}</button>
      </fieldset>
    </form>
  );
}
