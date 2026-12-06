import type { Ticket } from "./types";

/** Problem codes the client branches on (contracts/errors.md). */
export const errorCodes = {
  antiforgery: "antiforgery",
  invalidCredentials: "invalid_credentials",
  lastAdministrator: "last_administrator",
  versionConflict: "version_conflict",
  idempotencyMismatch: "idempotency_mismatch",
  invalidCursor: "invalid_cursor",
} as const;

/** An RFC 9457 problem from the API (contracts/errors.md). Code on `code`, never on `title`. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    readonly requestId: string | undefined,
    readonly errors: Record<string, string[]> = {},
    /** The whole problem body, for code-specific fields such as `currentVersion` or `originalResourceId`. */
    readonly body: Record<string, unknown> = {},
  ) {
    super(`${status} ${code}`);
    this.name = "ApiError";
  }
}

export function isApiError(error: unknown, status?: number): error is ApiError {
  return error instanceof ApiError && (status === undefined || error.status === status);
}

export function hasCode(error: unknown, code: string): error is ApiError {
  return isApiError(error) && error.code === code;
}

/** For a 409 version_conflict: the ticket as it is now. */
export function conflictTicket(error: ApiError): Ticket {
  return error.body.ticket as Ticket;
}

/** For a 409 idempotency_mismatch: what the key already created. */
export function originalResourceId(error: ApiError): string {
  return String(error.body.originalResourceId);
}

export async function toApiError(response: Response): Promise<ApiError> {
  const body = (await response.json().catch(() => ({}))) as Record<string, unknown> & {
    code?: string;
    requestId?: string;
    errors?: Record<string, string[]>;
  };
  return new ApiError(response.status, body.code ?? "unknown", body.requestId ?? undefined, body.errors, body);
}
