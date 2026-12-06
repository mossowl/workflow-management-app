# HTTP API contract

Same-origin JSON API under `/api`, served by the application that also serves the SPA (R1).
Errors follow [`errors.md`](errors.md); limits follow [`limits.json`](limits.json); authorization follows
[`permissions.md`](permissions.md). The **Since** column says which milestone implements each route; anything
later than M1 is the agreed contract, not yet an implemented endpoint.

## Conventions

- **Request ID.** Every response carries `X-Request-Id`; error bodies repeat it as `requestId`.
- **Timestamps.** ISO 8601 UTC, `Z` suffix, microsecond precision.
- **IDs.** Opaque strings (UUIDv7 in practice). Clients must not parse them.
- **Sessions.** An HttpOnly, `SameSite=Lax` cookie named `wma_session` that carries only a server-side session key. `/api` never redirects: it returns 401 or 403.
- **Anti-forgery.** `GET /api/session/antiforgery` sets a readable `XSRF-TOKEN` cookie. Every POST, PATCH and
  DELETE, sign-in included, sends it back as `X-XSRF-TOKEN`. Refetch after sign-in, after sign-out, and once
  after a 400 `antiforgery`.
- **Idempotency.** Creates require `Idempotency-Key` (8–128 of `[A-Za-z0-9_-]`), scoped to actor, organization and
  operation, kept 24 hours. Same key and payload replays the original status code with the resource's *current* representation (not a
  stored copy of the first response) and `Idempotent-Replayed: true`;
  a different payload is 409 `idempotency_mismatch`; an in-flight duplicate may get 409 `request_in_progress`
  with `Retry-After`. After 24 hours the key is treated as new.
- **Versions.** Tickets carry an integer `version`. PATCH sends `expectedVersion`; a stale one is 409
  `version_conflict` with `currentVersion` and the current ticket, sent only after authorization.
- **Pagination.** Keyset cursors, opaque base64url. `pageSize` 1–100. No total counts. A cursor is only valid with
  the filters it was issued for (otherwise 400 `invalid_cursor`). Live edits may move records into or out of later
  pages; unchanged data pages deterministically.

## Routes

| Method and path | Contract | Success | Since |
|---|---|---|---|
| `GET /health/live` | Process is up. Never touches the database. | 200 | M1 |
| `GET /health/ready` | Process is up and the database answers. Otherwise 503 problem `retryable`. | 200 | M1 |
| `GET /api/*` (unknown) | Problem 404 `not_found`, never the SPA shell. | — | M1 |
| `GET`/`HEAD /*` (non-API, no file extension) | The SPA's `index.html`, so client routes deep-link. | 200 | M1 |
| any `/api` route, wrong method | Problem 405 `method_not_allowed` with an `Allow` header. | — | M1 |
| `POST /api/test/reset` | Test-only. Mapped only when `Testing:ResetEndpoint` is true and the environment is not Production; otherwise 404. Deletes all application data and re-runs the demo seed in one transaction. Exempt from anti-forgery (no session is involved). | 204 | M1 |
| `GET /api/session/antiforgery` | Issues the readable `XSRF-TOKEN` cookie (plus the framework's HttpOnly `wma_antiforgery` cookie). | 204 | M2 |
| `POST /api/session` | `{ userName, password }`. Wrong password, unknown user and lockout all return the same 400 `invalid_credentials`. | 200 user | M2 |
| `GET /api/session` | Current user, or 401. | 200 user | M2 |
| `DELETE /api/session` | Deletes the server-side session row; the old cookie stops working. | 204 | M2 |
| `GET /api/organizations` | Organizations where the caller has a current membership, with their role. | 200 | M2 |
| `GET /api/organizations/{org}/members` | Current members: user ID, display name, role. | 200 | M2 |
| `DELETE /api/organizations/{org}/members/{user}` | Administrator only. Rejects a removal that leaves zero administrators (409 `last_administrator`). Unassigns the member's tickets with an activity event each, in the same transaction. | 204 | M2 |
| `GET /api/organizations/{org}/tickets` | Filters `status`, `assignee` (user ID, `me`, `unassigned`); `cursor`; `pageSize` (default 25). Ordered `created_at DESC, id DESC`. | 200 page | M3 |
| `POST /api/organizations/{org}/tickets` | `{ title, description?, assigneeId? }` plus `Idempotency-Key`. | 201 ticket | M3 |
| `GET /api/organizations/{org}/tickets/{id}` | `{ ticket, createdBy, timeline }`: the ticket with its version, the creator (`userId`, `displayName`, `formerMember`), and the first timeline page. Timeline entries are activity events ascending on (created_at, id), 50 per page: `{ id, kind, actor, subject, createdAt, payload, comment }`, where `comment` carries the body for `commented` entries and `subject` is the person an assignment is about. | 200 | M3 |
| `GET /api/organizations/{org}/tickets/{id}/timeline` | Later timeline pages by cursor. | 200 page | M3 |
| `PATCH /api/organizations/{org}/tickets/{id}` | Changed fields only (`title`, `description`, `assigneeId`, `status`) plus `expectedVersion`. Status moves only open → in_progress → resolved (422 `invalid_transition`). Assignee must be a current member (422 `assignee_not_member`). Equal values are a no-op: 200, version unchanged, no event. | 200 ticket | M3 |
| `POST /api/organizations/{org}/tickets/{id}/comments` | `{ body }` plus `Idempotency-Key`. Allowed in every status. | 201 comment | M3 |
| `GET /api/organizations/{org}/notifications` | The caller's own notifications in this organization, ordered `created_at DESC, id DESC`, 25 per page by `cursor`. Items: `{ id, ticketId, ticketTitle, kind, actor, createdAt, readAt }`, where `kind` is `assigned` or `commented`, `actor` is `{ userId, displayName, formerMember }`, and `readAt` is null while unread. | 200 page | M4 |
| `GET /api/organizations/{org}/notifications/unread-count` | `{ count }` for this organization. | 200 | M4 |
| `POST /api/organizations/{org}/notifications/{id}/read` | Idempotent; keeps the first `readAt`. Another user's notification, or one from another organization, is 404 `not_found`. | 204 | M4 |
| `POST /api/organizations/{org}/notifications/read-all` | `{ upToId }`, the newest notification the user has seen: marks read that one and every older one, so later arrivals stay unread. Missing `upToId` is 400 `validation_failed`; one that is not the caller's in this organization is 404 `not_found`. | 204 | M4 |

## Operator commands (not HTTP)

Subcommands of the app binary, run inside the app container (KTD13):

| Command | Purpose | Since |
|---|---|---|
| `healthcheck [--url URL]` | Exit 0 if `/health/ready` answers 2xx. Used as the image's Docker healthcheck. | M1 |
| `seed` | Idempotent demo bootstrap (two organizations, five users). | M1 |
| `seed --perf <n>` | Fixed-seed performance dataset. | M5 |
| `notifications list [--state S] [--org O]` | Inspect notification work. | M4 |
| `notifications replay --id ID \| --all-failed [--org O]` | Move failed work back to pending with attempts reset. | M4 |
