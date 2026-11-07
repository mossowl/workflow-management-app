# Error contract

Every error response is RFC 9457 `application/problem+json` (KTD10). Besides the standard
`type`, `title`, `status`, and optional `detail`, each body carries:

- `code` — a stable machine-readable string from the table below. Clients branch on `code`, never on `title` or `detail`.
- `requestId` — the same value as the response's `X-Request-Id` header and the `RequestId` field of the server log lines for that request.
- `errors` — for validation failures only: an object mapping each field name to an array of messages.

Every response, success or error, carries `X-Request-Id`. Timestamps everywhere are ISO 8601 UTC with
a `Z` suffix and microsecond precision, for example `2026-10-11T21:49:00.123456Z`.

## Precedence

When more than one failure applies, the response reports the first in this order:
401 > 404 > 403 > 400 > 409 > 422. In particular, authorization is decided before validation,
and a version conflict is only ever reported to a caller who may see the resource.

Anti-forgery (`antiforgery`, 400) is a transport check, not request validation: it runs after authentication and
the organization-membership check (so 401 and 404 still win) but before the endpoint, so a non-administrator who
sends no token gets 400 rather than 403. It reveals nothing, because the caller is already a member.

Ticket-level 404s come after body validation. The organization check (404) runs first; then a malformed body
(400) is reported before the ticket is looked up, so a PATCH with invalid fields to a ticket ID that does not exist in
the caller's organization gets 400, not 404. This discloses nothing: the caller is a member of that organization, and
any ticket in it would be visible to them anyway.

## Codes

| Code | Status | Meaning | Introduced |
|---|---|---|---|
| `session_expired` | 401 | No valid session: never signed in, signed out, idle timeout, or absolute lifetime reached. | M2 |
| `invalid_credentials` | 400 | Sign-in failed. Wrong password, unknown user, and locked-out account all return this same body. | M2 |
| `antiforgery` | 400 | A state-changing request had a missing or invalid `X-XSRF-TOKEN`. Refetch the token once and retry. | M2 |
| `not_found` | 404 | The resource does not exist, belongs to another organization, or the caller is not a current member. These cases are indistinguishable by design (R7). Also returned for unknown `/api` routes. | M1 |
| `forbidden` | 403 | The caller is a current member of the organization but their role does not allow the action. | M2 |
| `validation_failed` | 400 | One or more fields are invalid; see `errors`. | M3 |
| `invalid_cursor` | 400 | The pagination cursor is malformed or was issued for different filters. Restart from page 1. | M3 |
| `invalid_idempotency_key` | 400 | The `Idempotency-Key` header is missing or is not 8–128 characters of `[A-Za-z0-9_-]`. | M3 |
| `version_conflict` | 409 | `expectedVersion` is stale. The body carries `currentVersion` and the current ticket. | M3 |
| `idempotency_mismatch` | 409 | The idempotency key was already used with a different payload. The body carries the original resource ID. | M3 |
| `request_in_progress` | 409 | An identical request with the same key is still running. Retry after the `Retry-After` interval. | M3 |
| `last_administrator` | 409 | The removal would leave the organization without an administrator. | M2 |
| `invalid_transition` | 422 | The requested status change is not the single allowed forward step. | M3 |
| `assignee_not_member` | 422 | The assignee is not a current member of the ticket's organization. | M3 |
| `method_not_allowed` | 405 | The route exists but not for this HTTP method. The `Allow` header lists the supported methods. | M1 |
| `payload_too_large` | 413 | The request body exceeds the server's limit. | M1 |
| `unsupported_media_type` | 415 | The request body's content type is not accepted (the API takes `application/json`). | M1 |
| `too_many_requests` | 429 | The request was rate limited. Retry after the `Retry-After` interval. | M1 |
| `bad_request` | other 4xx | A client error without a more specific code above. Not retryable without changing the request. | M1 |
| `retryable` | 503 | A transient failure: `/health/ready` could not reach the database, or a deadlock or serialization failure survived one server-side retry. Safe to retry. | M1 |
| `internal_error` | 500, other 5xx | An unexpected server error. The body never contains exception details; use `requestId` to find the log entry. | M1 |
