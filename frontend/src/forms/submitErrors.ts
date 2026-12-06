import { isApiError } from "../api/errors";

export type FieldErrors = Record<string, string[]>;

/** What a failed submission means for a form: field errors to show, or a form-level message. Drafts are never cleared. */
export function describeSubmitError(error: unknown): { fields: FieldErrors; message: string | null } {
  if (isApiError(error) && (error.status === 400 || error.status === 422) && Object.keys(error.errors).length > 0) {
    return { fields: error.errors, message: "Fix the highlighted fields and try again." };
  }
  if (isApiError(error, 401)) {
    // The sign-in-again panel takes over; the form keeps its input underneath.
    return { fields: {}, message: null };
  }
  const requestId = isApiError(error) && error.requestId ? ` (request ${error.requestId})` : "";
  return { fields: {}, message: `Couldn't save. Your input is kept; try again${requestId}.` };
}
