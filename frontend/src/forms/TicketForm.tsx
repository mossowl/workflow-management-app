import { useState, type FormEvent } from "react";
import type { Member } from "../api/types";
import { FieldError, describedBy } from "./FieldError";
import { descriptionErrors, fieldLimits, titleErrors } from "./limits";
import { describeSubmitError, type FieldErrors } from "./submitErrors";

export interface TicketFormValues {
  title: string;
  description: string;
  /** Empty string for unassigned. */
  assigneeId: string;
}

/** The create-ticket form. Validates with the shared limits first, then shows the server's field errors (R17). */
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
    const local = { title: titleErrors(values.title), description: descriptionErrors(values.description) };
    if (local.title.length || local.description.length) {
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
        <AssigneeOptions id="ticket-assignee" members={members} value={values.assigneeId} onChange={(assigneeId) => onChange({ ...values, assigneeId })} errors={fieldErrors.assigneeId} />
        <FieldError id="ticket-assignee-error" messages={fieldErrors.assigneeId} />
      </div>
      <button type="submit" disabled={submitting}>
        {submitting ? "Saving…" : submitLabel}
      </button>
    </form>
  );
}

/** "Unassigned" plus the organization's current members, the only valid assignees (R31). */
export function AssigneeOptions({
  id,
  members,
  value,
  onChange,
  errors,
  disabled,
}: {
  id: string;
  members: Member[];
  value: string;
  onChange: (assigneeId: string) => void;
  errors?: string[];
  disabled?: boolean;
}) {
  return (
    <select id={id} value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)} {...describedBy(`${id}-error`, errors)}>
      <option value="">Unassigned</option>
      {members.map((member) => (
        <option key={member.userId} value={member.userId}>
          {member.displayName}
        </option>
      ))}
    </select>
  );
}
