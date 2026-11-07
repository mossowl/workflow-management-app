import { useQueryClient } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "../api/client";
import { errorCodes, hasCode, originalResourceId } from "../api/errors";
import { queryKeys, useSessionUser } from "../api/queries";
import type { Comment } from "../api/types";
import { useAnnounce } from "../components/StatusRegion";
import { draftStore } from "../drafts/draftStore";
import { useDraft } from "../drafts/useDraft";
import { FieldError, describedBy } from "./FieldError";
import { commentErrors, fieldLimits } from "./limits";
import { describeSubmitError, type FieldErrors } from "./submitErrors";

/** Adds a comment idempotently: the draft and its key survive failures until a 201 (R16, R18). */
export function CommentForm({ orgId, ticketId }: { orgId: string; ticketId: string }) {
  const userId = useSessionUser().data?.id ?? "";
  const scope = { userId, orgId, formId: `comment:${ticketId}` };
  const queryClient = useQueryClient();
  const announce = useAnnounce();
  const draft = useDraft(scope, { body: "" });
  const body = draft.values.body;
  const [errors, setErrors] = useState<FieldErrors>({});
  const [message, setMessage] = useState<string | null>(null);
  const [posting, setPosting] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    const local = commentErrors(body);
    if (local.length) {
      setErrors({ body: local });
      setMessage(null);
      return;
    }
    draft.flush();
    setPosting(true);
    setErrors({});
    setMessage(null);
    try {
      await api<Comment>(`/api/organizations/${orgId}/tickets/${encodeURIComponent(ticketId)}/comments`, {
        method: "POST",
        body: { body },
        headers: { "Idempotency-Key": draftStore.keyForSubmit(scope) },
      });
      draftStore.completed(scope);
      draft.reset({ body: "" });
      announce("Comment added.");
      void queryClient.invalidateQueries({ queryKey: queryKeys.ticket(orgId, ticketId) });
    } catch (error) {
      if (hasCode(error, errorCodes.idempotencyMismatch)) {
        draftStore.recordMismatch(scope, originalResourceId(error));
        setMessage("An earlier version of this comment was already posted. Your edited text is kept as a new draft.");
        void queryClient.invalidateQueries({ queryKey: queryKeys.ticket(orgId, ticketId) });
      } else {
        const described = describeSubmitError(error);
        setErrors(described.fields);
        setMessage(described.message);
      }
    } finally {
      setPosting(false);
    }
  }

  return (
    <form onSubmit={submit} noValidate className="comment-form">
      {message && (
        <p role="alert" className="error">
          {message}
        </p>
      )}
      {/* Disabled while posting, so text typed meanwhile is never wiped by the post's success. */}
      <fieldset className="plain" disabled={posting}>
        <div className="field">
          <label htmlFor={`comment-${ticketId}`}>Add a comment</label>
          <textarea
            id={`comment-${ticketId}`}
            rows={3}
            value={body}
            maxLength={fieldLimits.commentMax}
            onChange={(e) => draft.change({ body: e.target.value })}
            {...describedBy(`comment-${ticketId}-error`, errors.body)}
          />
          <FieldError id={`comment-${ticketId}-error`} messages={errors.body} />
        </div>
        <button type="submit">{posting ? "Posting…" : "Post comment"}</button>
      </fieldset>
    </form>
  );
}
