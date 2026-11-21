---
title: Workflow Management App First Release - Plan
type: feat
date: 2026-10-11
topic: workflow-management-app
artifact_contract: ce-unified-plan/v1
product_contract_source: ce-brainstorm
execution: code
---

# Workflow Management App First Release - Plan

## Goal Capsule

- **Objective:** Members of a small team can sign in, pick one of their organizations, and take a reported issue from creation through assignment and discussion to resolved, without ever seeing or changing another organization's data, losing an edit to a concurrent editor, duplicating work on a retried request, or losing a notification to a worker crash.
- **Product authority:** `Docs/Requirements/JH/Projects/workflow-management-app.md` and the `workflow-management-app` section of `Docs/Requirements/JH/Github.md` (read-only). This contract binds to them and records only deltas and open choices. Changes to those documents go back to the user.
- **Execution environment:** Everything builds and runs in Docker on one host. The ASP.NET Core backend builds only in a pinned .NET SDK image, the React/TypeScript frontend in a pinned Node image, and PostgreSQL runs as a compose service. There are no cloud accounts, remotes, or registries.
- **Means:** One ASP.NET Core 10 application with a React SPA, EF Core on PostgreSQL 18, and an in-process worker, built and verified through Docker Compose (KTD1, KTD2).
- **Authority order:** the source documents above, then this Product Contract, then the Planning Contract's KTDs, then unit Approach notes. A unit never overrides an R or a KTD.
- **Execution profile:** milestones M1–M5 run in order. Each milestone ends with its exit checks saved under `docs/evidence/`, then simplify, review, and compound steps per the workspace `CLAUDE.md`.
- **Stop conditions:** stop a milestone and report evidence after two serious failed attempts at the same exit check, or when a check needs credentials, money, or a remote. Never mark an unexecuted check as passed.
- **Who finishes:** the JH team (implementer, reviewer, team lead). The user is unavailable until the track ends; product questions that come up get the team lead's recommended default, labeled "decided by team lead (autonomous)".
- **Open blockers:** None. The user approved all ten open product choices on 2026-10-11; they are recorded under Key Decisions.

---

## Product Contract

### Summary

Build the bounded first release the source documents define: one ASP.NET Core application that serves the React frontend, the HTTP API, and an in-process notification worker, all backed by PostgreSQL. It covers the full ticket journey, server-enforced organization isolation, optimistic concurrency, idempotent creates, and durable in-app notifications, and it is verified by browser, API, database, recovery, accessibility, and performance evidence produced entirely on the local host.

### Problem Frame

A small team needs to turn reported issues into assigned, resolved work without losing discussion or exposing another organization's data. The engineering interest is in the failure edges, not the CRUD: a lost response must be retryable without a duplicate, two editors must not silently overwrite each other, a revoked member must lose access mid-session, and a crashed worker must neither undo a ticket change nor create duplicate notifications.

### Actors

- A1. Member: views, creates, edits, assigns, comments on, and progresses tickets in organizations where they hold a current membership.
- A2. Administrator: a member who can also remove memberships in that organization.
- A3. Notification worker: an in-process background service that turns committed pending work into in-app notifications.
- A4. Operator: whoever runs the deployment, migrations, backup/restore, and the retry procedure for exhausted notification work.

### Key Decisions

These come from the source documents and are treated as settled. They carry no session-settled label because the user did not weigh them in this session.

- **One deployable application, no separate services.** The API, built frontend assets, and worker share one process and one image. Governs R1, R2.
- **The server is the only authorization boundary.** Client-supplied organization, membership, or assignee IDs confer no authority. Governs R6–R10.
- **Ticket mutation, activity event, and pending notification work commit in one transaction.** Worker failure never reverses an accepted mutation. Governs R16, R21.
- **Accounts and memberships come from a documented demo bootstrap.** There are no sign-up or invitation flows. Governs R3, R5.
- **Fixed workflow: open -> in progress -> resolved, forward only.** Governs R12. (session-settled: user-approved — chosen over adding resolved -> open reopen or any backward move: the doc requires reopen to be specified before adding it, and nothing needs it yet)
- **Notification recipients are the new assignee for assignment, and the assignee plus ticket creator for comments, never the actor.** Governs R21. (session-settled: user-approved — chosen over assignee-only or adding all prior commenters: covers the reporter without a participant model)
- **Notifications have a list, mark-as-read, and an unread count refreshed on navigation.** Governs R29. (session-settled: user-approved — chosen over a read-only list or periodic polling: the entity already has a read timestamp; the extra endpoint is approved)
- **Removing a member unassigns their tickets in the same transaction, with an activity event.** Governs R30. (session-settled: user-approved — chosen over keeping a former-member assignee or blocking removal: keeps the active-member assignee invariant true)
- **The last-administrator safeguard rejects any removal that leaves zero administrators, self-removal included.** Governs R9. (session-settled: user-approved — chosen over forbidding all self-removal: allows handover when another administrator exists)
- **Idempotency keys are kept 24 hours; after expiry a reused key is treated as new.** Governs R16. (session-settled: user-approved — chosen over 7 days or explicit purge: the doc forbids promising indefinite replay)
- **Sessions use a 30-minute sliding idle timeout with an 8-hour absolute cap, configurable for tests.** Governs R5. (session-settled: user-approved — chosen over a fixed 8-hour or browser-session cookie: makes expiry testable and bounded)
- **Exhausted notification work is replayed by an operator command run inside the app container.** Governs R24. (session-settled: user-approved — chosen over an organization-administrator endpoint or both: replay is an operator action, not a tenant one)
- **Tickets are identified by opaque IDs only.** Governs R11, R19. (session-settled: user-approved — chosen over a per-organization sequential number: avoids a counter on the create path)
- **CI is a containerized local pipeline script, plus a committed hosted-CI workflow that is not executed and is marked pending.** Governs R28. (session-settled: user-approved — chosen over a local script only or configuring a remote: no remotes are allowed in this workspace)

The following were decided during planning while the user was unreachable. Each is labeled "decided by team lead (autonomous)" and can be revisited at the track checkpoint.

- **Any member can list the organization's current members; former members are never offered as assignees.** The assignee picker, assignee filter, and removal screen all need it. Governs R31. (decided by team lead (autonomous))
- **Field limits: title 1–200 characters, description up to 10,000, comment 1–5,000, measured after trimming.** Governs R32. (decided by team lead (autonomous))
- **Title, description, and assignee stay editable in every status, comments are allowed on resolved tickets, and a save that changes nothing is a no-op.** Governs R33. (decided by team lead (autonomous))
- **Mark-all-read covers only notifications the user has seen, opening a notification's ticket marks it read, and the unread count is per organization.** Governs R29. (decided by team lead (autonomous))
- **A user who has lost access sees the same response as for a missing resource; the UI explains revocation after re-reading the user's organization list.** Keeps R7 non-disclosure intact while meeting R10. Governs R7, R10. (decided by team lead (autonomous))
- **Comments and activity by removed members keep the author's name with a "former member" label.** Governs R13. (decided by team lead (autonomous))
- **Expired sessions are purged hourly.** Sessions past the idle timeout or the absolute lifetime are deleted when next presented and, for abandoned ones, by an hourly in-process purge over indexed `last_seen_at` and `issued_at`, so `user_sessions` stays bounded. Added during the M2 simplify pass. Governs R5. (decided by team lead (autonomous))

### Requirements

**Platform and setup**

- R1. One application image serves the built frontend, the same-origin HTTP API, and the notification worker; a frontend dev server may proxy API calls during local editing only.
- R2. `docker compose` brings up the application and PostgreSQL from a clean checkout, with every toolchain pinned inside images and dependency versions locked.
- R3. A clean database migrates and seeds reproducibly with two organizations, distinct members, and an administrator in each.
- R4. Schema changes ship as versioned migrations that run as an explicit deployment step, and migrating from the prior supported schema preserves tickets and comments.

**Authentication and organization isolation**

- R5. Users sign in through framework-managed cookie sessions with logout, a 30-minute sliding idle timeout capped at 8 hours, and anti-forgery protection on state-changing requests; there is no custom password storage.
- R6. Every read and write checks the caller's current membership in the target organization on the server, including lookups, filters, assignee validation, comments, and notifications.
- R7. A request for a resource the caller cannot access gets the same non-disclosing response whether the resource exists in another organization or not at all.
- R8. The database itself rejects cross-organization relationships (assignee, comment, activity, notification) even if an application check is missed.
- R9. An administrator can remove a membership, and any removal that would leave the organization with zero administrators, self-removal included, is rejected.
- R10. After a membership is removed, the removed user's next request to that organization is denied, and the UI clears that organization's data and explains why.
- R30. Removing a membership unassigns the removed user's tickets in the same transaction and records an activity event for each.

**Ticket journey**

- R11. A member can create a ticket with a title and description, then edit it and assign it to a current member of the same organization.
- R12. Status moves only forward, open -> in progress -> resolved; the API and forms reject any other transition, including reopening.
- R13. Members can add comments, and a ticket's comments and activity are shown as one deterministic chronological timeline in which removed authors are labeled as former members.
- R14. The ticket list filters by status and assignee, pages with an opaque cursor and a bounded page size, keeps filters and cursor in the URL, and returns stable ordering for unchanged data.
- R15. A ticket edit carries the version the editor saw; a stale version gets a conflict response, issued only after authorization, so the user can reload and reapply without the server overwriting either edit.
- R16. Ticket and comment creation take an idempotency key scoped to actor, organization, and operation, kept for 24 hours: within that window a repeat with the same payload returns the original result and a different payload is rejected as a conflict; after it, the key is treated as new.
- R17. Required fields, length limits, and status/membership rules are enforced in both the forms and the API, with field-level errors, and user text renders as text.
- R31. Any member can list the organization's current members, and only current members can be chosen as assignees.
- R32. Titles are 1–200 characters, descriptions up to 10,000, and comments 1–5,000, counted after trimming; whitespace-only titles and comments are rejected.
- R33. Title, description, and assignee are editable in every status, comments are allowed on resolved tickets, and a save whose values equal the current ones changes nothing.

**UI states and accessibility**

- R18. Each journey screen has loading, empty, forbidden, not-found, session-expired, and retryable-error states, and preserves the user's draft after a recoverable failure.
- R19. Ticket links work directly, and returning from a ticket restores the originating filtered list.
- R20. Screens are usable at 375px and 1280px with visible labels, keyboard operation, visible focus, and announced errors and status changes.

**Notifications**

- R21. Assignment events notify the new assignee and comment events notify the assignee and ticket creator, never the actor, through durable pending work that the worker claims with bounded retries and claim expiry.
- R22. Each event produces at most one notification per recipient, even when work is repeated or the worker crashes mid-job.
- R23. Before creating a notification from delayed work, the worker rechecks that the recipient is still a member; a user only ever sees their own notifications in organizations they currently belong to.
- R24. Work that exhausts its retries stays inspectable, does not block other work, and can be replayed only through an operator command run inside the app container.
- R29. A user can list their notifications in the current organization, mark one read, mark all they have seen read, and see the organization's unread count refresh on navigation; opening a notification's ticket marks it read.

**Operations and evidence**

- R25. Configuration lives outside the image, example config contains no secrets, and error responses carry a request ID.
- R26. Authentication key material persists across application restarts, so a restart does not sign everyone out.
- R27. Documented, locally executed procedures cover deployment with health checks, migration, backup and restore into a separate clean environment, and a sign-in-through-resolution smoke test.
- R28. A containerized local pipeline script builds the frontend and backend, runs all test layers, and produces one locally tagged versioned image; a hosted-CI workflow file is committed, not executed, and marked pending.

### Key Flows

- F1. Sign in and choose an organization
  - **Trigger:** A seeded user opens the app without a session.
  - **Actors:** A1
  - **Steps:** Sign in; see only organizations with a current membership; pick one; land on its ticket list.
  - **Covered by:** R5, R6, R10
- F2. Find or create, assign, discuss, resolve
  - **Trigger:** A member has an issue to track.
  - **Actors:** A1, A3
  - **Steps:** Filter the list or create a ticket and get a confirmation link to it; assign a member; comment; move to in progress, then resolved. The assignment and comment produce notifications for their recipients.
  - **Covered by:** R11–R14, R16, R21, R29, R31
- F3. Concurrent edit
  - **Trigger:** Two members save the same ticket from the same version.
  - **Actors:** A1 (two)
  - **Steps:** The first save wins; the second gets a conflict explanation, keeps their draft, and chooses reload or reapply.
  - **Covered by:** R15, R18
- F4. Membership revoked mid-session
  - **Trigger:** An administrator removes a member who is currently using the app.
  - **Actors:** A2, A1
  - **Steps:** The removal commits; the member's next request is denied; the UI clears that organization's data and explains the change.
  - **Covered by:** R9, R10, R30
- F5. Worker crash and replay
  - **Trigger:** The worker crashes after committing a notification but before marking its work complete.
  - **Actors:** A3, A4
  - **Steps:** Claim expiry returns the work; a reclaim finds the existing notification and completes it; exhausted work remains inspectable until the operator replays it.
  - **Covered by:** R21, R22, R24

### Acceptance Examples

- AE1. **Covers R16.** Given a member's ticket-create request committed but its response was lost, when the client retries with the same key and payload, then it receives the original ticket and no second ticket, activity event, or notification work exists.
- AE2. **Covers R16.** Given a committed create with key K, when the same actor sends key K with a different title, then the request is rejected as a conflict and nothing is created.
- AE3. **Covers R16.** Given two simultaneous identical creates with the same key, then exactly one mutation commits and both responses identify the same ticket.
- AE4. **Covers R15.** Given members X and Y both loaded version 3, when X saves and then Y saves, then X's change persists, Y gets a conflict, and Y's draft is still on screen.
- AE5. **Covers R7, R15.** Given a ticket in organization B, when a member of only organization A sends a stale-version edit to it, then the response is the non-disclosing denial, not a conflict that reveals B's current ticket.
- AE6. **Covers R8, R11.** Given a member of organization A, when they assign an A ticket to a user who belongs only to organization B, then the API rejects it, and a direct database insert of that relationship is also rejected.
- AE7. **Covers R10, R23.** Given a member removed from organization A while notification work for them is pending, then their next A request is denied and the worker creates no notification for them.
- AE8. **Covers R12.** Given an open ticket, when a member tries to set it straight to resolved, then the transition is rejected with a field-level error.
- AE9. **Covers R9.** Given an organization with exactly one administrator, when that administrator tries to remove themselves, then the removal is rejected and the membership is unchanged.
- AE10. **Covers R30.** Given member M is assigned two open tickets, when an administrator removes M, then both tickets are unassigned with activity events in the same transaction, and no notification is created for M.
- AE11. **Covers R16.** Given a create committed with key K more than 24 hours ago, when the same actor reuses K, then the request is processed as new.
- AE12. **Covers R21.** Given member X assigned to a ticket created by member Y, when X comments, then only Y is notified.

### Success Criteria

- Every row of the source document's test matrix has saved, executed evidence under `docs/evidence/`; checks that could not run are marked pending with the reason, never passed.
- A measurement run on the proposed 10,000-ticket dataset with 20 concurrent sessions records list and detail p50/p95 API latency, query counts, failures, UI time to usable content, and notification queue age, together with hardware, container CPU/memory caps, seed, request mix, warm-up, cache state, build mode, duration, repetitions, and raw samples. The 300ms p95 target is reported as met or not met, never assumed.
- A recorded demo and smoke-test output show sign-in through resolution on a fresh deployment.

### Scope Boundaries

- Excluded by the source documents: payments, uploads, invitations and sign-up, external email or any external notification delivery, live collaboration, workflow customization, separate services, a general event platform, richer search, and shared packages.
- Not in this release: reopening resolved tickets, notifications for status changes, comment editing or deletion, ticket deletion, membership creation or role changes from the UI, real-time or polled notification push, per-organization ticket numbers, and an administrator endpoint for notification replay.
- Considered and not built:
  - Cancelling a removed member's pending notification work in the removal transaction. The worker's membership recheck (R23) already skips it. Add it only if skipped work distorts backlog evidence.
  - Purging finished notification work rows. The table grows slowly and a purge is cheap to add later; the idempotency-record purge stays.
  - Detecting that a version conflict is really a lost-response retry of the user's own save. Reapply already turns that into a no-op (R33). Add it only if users report spurious conflicts.
- Deployment means a local container deployment. Pushing images to a registry, a hosted CI runner, and any cloud target are out of scope and recorded as pending where the release checklist mentions them.

### Dependencies / Assumptions

- Docker can pull pinned base images (.NET SDK and ASP.NET runtime, Node, PostgreSQL, a Playwright browser image) and package dependencies from public registries.
- The track's resource budget (about 3 CPUs and 5 GB across all JH containers) also bounds the performance run. Results are reported against those caps, and the 300ms target may be missed for that reason alone.
- Any member may edit a ticket's title and description, reassign or unassign it, and progress it. This is read from the source permission matrix, which grants these actions to members without distinction.
- The two seeded organizations include at least one user who belongs to both. The isolation and organization-selection journeys need such a user to be testable.

### Sources / Research

- `Docs/Requirements/JH/Projects/workflow-management-app.md` — entities, HTTP contracts, invariants, milestones M1–M5, test matrix, measurement plan, release checklist.
- `Docs/Requirements/JH/Github.md` (section 1) — bounded first release, UI journeys and failure behavior, acceptance evidence.
- `Docs/Requirements/JH/Projects/README.md` — this is project 1 of the JH track and runs independently of the other projects.
- `CLAUDE.md` at the workspace root — the Docker-only toolchain, resource caps, and local-substitute rules for cloud, credentials, and CI.

---

## Planning Contract

Product Contract preservation: changed: R13 and R29 extended and R31–R33 added by autonomous team-lead decisions (labeled under Key Decisions); Q1–Q10 resolved into Key Decisions and R5, R9, R12, R16, R21, R24, R28–R30; the former Deferred to Planning list is resolved by KTD9–KTD13. No other scope change.

### Key Technical Decisions

**Toolchain and containers**

- KTD1. **Pin .NET 10 LTS, Node 24 LTS, PostgreSQL 18, and Playwright 1.64.** Images: `mcr.microsoft.com/dotnet/sdk:10.0.401-noble`, `mcr.microsoft.com/dotnet/aspnet:10.0.12-noble`, `node:24.21.0-bookworm-slim`, `postgres:18.6-bookworm`, `mcr.microsoft.com/playwright:v1.64.0-noble`, `grafana/k6` at a patch tag chosen in U17. U1 resolves each tag to a `@sha256` digest and records it in `docs/decisions/0001-toolchain-pins.md`. Packages: EF Core and ASP.NET packages 10.0.12, Npgsql EF provider 10.0.x, xunit.v3, React 19.3, React Router 8, Vite 8, Vitest 5, `@playwright/test` exactly 1.64.0, `@axe-core/playwright` 4.13. TypeScript is pinned to `~6.0.3` because 7.x tooling compatibility is unverified. Lockfiles (`package-lock.json`, `packages.lock.json`) are committed. .NET 10 is the only supported LTS that outlives November 2026; Node 26 becomes LTS on 2026-10-28 and is a later bump, not a launch blocker.
- KTD2. **One multi-stage `Dockerfile` and one `compose.yaml`.**
  - Stages: `dev` (SDK image plus the Node binary copied from the pinned Node image, so one `dev` service builds both halves), `frontend-build` (Node image, `npm ci` and `vite build`), `backend-build` (SDK image, `dotnet publish`), `migrator` (a self-contained EF migrations bundle on a slim base), and `runtime` (ASP.NET image with the SPA copied into `wwwroot`).
  - Compose: project name `jh-workflow-management-app`. Every service, volume, and network carries the `jobs.team: jh` and `jobs.repo: workflow-management-app` labels. Containers run as `${UID:-1000}:${GID:-1000}`, NuGet and npm caches live in named volumes, and only the repo directory is bind-mounted. Nothing is privileged, nothing uses host networking, and nothing mounts the Docker socket.
  - Services: `dev`, `db` (data volume mounted at `/var/lib/postgresql`, the PG18 layout), `migrate` (one-shot, starts after `db` is healthy), `app` (starts after `migrate` completes successfully), and `e2e` and `k6` under the `e2e` and `perf` profiles.
  - Caps: `dev` 2 CPUs/3 GB, `db` 0.5 CPU/768 MB, `app` 1 CPU/1 GB, `app-short-session` 0.5 CPU/512 MB, `e2e` 1 CPU/2 GB, `k6` 0.5 CPU/512 MB. `dev` is not running during e2e or perf runs, so concurrently running services stay within about 3 CPUs and 5 GB.

**Application shape**

- KTD3. **Four backend projects matching the source layout, using minimal APIs.** `backend/Api` hosts endpoints, auth, static files, and the CLI. `backend/Application` holds commands, queries, validation, and domain rules. `backend/Persistence` holds the EF `DbContext`, configurations, and migrations. `backend/Notifications` holds the worker. Endpoints are grouped under `/api` and `/api/organizations/{org}`. No mediator library: handlers are plain classes injected per request.
- KTD4. **Identity with a server-side cookie session store.** ASP.NET Core Identity uses EF stores and seeded users. Sign-in is a custom `POST /api/session` built on `SignInManager`; `MapIdentityApi` is not used because it adds registration. The cookie is HttpOnly, `SameSite=Lax`, and `Secure` set from configuration (`Always` in deployment, `SameAsRequest` on the plain-HTTP compose network). `/api` returns 401 and 403, never redirects (`DisableCookieRedirect`). Authentication tickets live in a Postgres `user_sessions` table through `ITicketStore`, so `DELETE /api/session` really invalidates the session. Cookie `SlidingExpiration` is off. Each `user_sessions` row stores `issued_at` and `last_seen_at`. `OnValidatePrincipal` rejects a session idle longer than `Session:IdleTimeout` (30 min) or older than `Session:AbsoluteLifetime` (8 h) (R5), and refreshes `last_seen_at` at most once per tenth of the idle window. Data Protection keys persist to the database with a fixed application name (R26). The session store is built because cookie-only logout cannot invalidate a copied cookie, and adding it after release would change stored-session semantics (security).
- KTD5. **Antiforgery uses the SPA cookie-plus-header pattern.** `GET /api/session/antiforgery` issues the request token as a readable `XSRF-TOKEN` cookie. The client sends it as `X-XSRF-TOKEN` on every unsafe method. An endpoint filter on the `/api` group validates every POST, PATCH, and DELETE, sign-in included. Tokens are bound to identity, so the client refetches the token after sign-in, after sign-out, and once after any antiforgery 400.
- KTD6. **Every org-scoped request resolves membership on the server, with a fixed lock order.** An endpoint filter on `/api/organizations/{org}` loads the caller's membership. A missing membership returns the non-disclosing 404 (KTD10). Every mutating handler opens its transaction by re-reading the actor's membership `FOR SHARE`, takes `FOR SHARE` on a target assignee's membership when it sets one, and only then touches ticket rows. Removal skips the generic actor `FOR SHARE` step. Its first lock is `FOR UPDATE` on all of the organization's administrator memberships, ordered by user ID, which also proves the actor is still an administrator. It then counts them (R9) and locks the target membership `FOR UPDATE`. Without this, two concurrent removals deadlock upgrading their share locks. A request whose share lock was taken before the removal commits succeeds; every later request is denied. A deadlock (`40P01`) or serialization failure (`40001`) is retried once server-side and otherwise returns 503 `retryable`. Queries never rely on EF global filters: every repository method takes the organization ID explicitly, and the integration suite guesses IDs across organizations.

**Data**

- KTD7. **Organization-qualified composite keys enforce isolation in the schema (R8).**
  - Tickets, comments, activity events, and notifications carry `org_id` and a unique `(org_id, id)`. Children reference parents through `(org_id, parent_id)`.
  - `tickets(org_id, assignee_id)` references `memberships(org_id, user_id)` with `ON DELETE RESTRICT`, so a non-member assignee cannot exist. A violation maps to 422 `assignee_not_member`.
  - Comment authors, activity actors, and notification recipients reference `users` and `organizations` but not `memberships`, so history survives removal and reads filter by current membership.
  - IDs are UUIDv7 generated by the application. They are opaque in the API but time-ordered, which helps index locality. Timestamps are `timestamptz` with microsecond precision.
- KTD8. **Tickets carry an explicit integer `version` column, not `xmin`.** The application increments it on every ticket write, including removal-driven unassignment, and EF treats it as the concurrency token. A stale `expectedVersion` returns 409 `version_conflict` with `currentVersion` and the current ticket. That body is safe to return because it is sent only after authorization (R15). `xmin` was rejected because `pg_dump` and restore reset it, which breaks the backup/restore check (R27), and because raw-SQL writes would bypass it unnoticed.
- KTD9. **Idempotency is reserved inside the mutation's transaction (R16).**
  - Order: authentication, then membership (KTD6), then validation. Invalid requests never reserve a key.
  - Reservation: the first write in the transaction inserts into `idempotency_records` (unique on organization, actor, operation, and key) with conflict handling. A conflict with a row older than 24 hours is overwritten as a fresh reservation. A conflict with a live row reads that row and compares hashes.
  - Concurrent duplicates: Postgres makes the second inserter wait on the first transaction's uncommitted unique entry. The wait is bounded by `SET LOCAL lock_timeout = '5s'`. A timeout returns 409 `request_in_progress` with `Retry-After: 1`. If the first transaction aborts, the waiter's insert proceeds.
  - Request hash: SHA-256 of canonical JSON of the validated payload plus route IDs. A key reused on a different ticket therefore conflicts.
  - Responses: a same-hash repeat returns the original status and the current representation of the recorded resource, with `Idempotent-Replayed: true`. A different hash returns 409 `idempotency_mismatch` carrying the original resource ID. Exposing that ID is safe because the caller is the same actor.
  - Key format: the `Idempotency-Key` header is required, 8–128 characters of `[A-Za-z0-9_-]`; otherwise 400.
  - Cleanup: the worker host deletes expired records hourly.

**Contracts**

- KTD10. **Errors use RFC 9457 problem+json with a `code` and a `requestId`.**
  - Status codes: 401 `session_expired`; 404 `not_found` for "not a member", "not in this organization", and "does not exist" alike (R7); 403 `forbidden` only for a role failure inside an organization the caller belongs to; 400 for validation, with field errors in `errors`; 409 for `version_conflict`, `idempotency_mismatch`, `request_in_progress`, and `last_administrator`; 422 for `invalid_transition` and `assignee_not_member`; 503 `retryable`.
  - Precedence: 401 > 404 > 403 > 400 > 409 > 422.
  - Request IDs: every response carries `X-Request-Id`, matching `requestId` in error bodies and in the logs.
  - Timestamps: ISO 8601 UTC with `Z` and microseconds.
  - Field limits and error codes live once in `contracts/limits.json` and `contracts/errors.md`. The frontend imports the limits, and a backend test asserts its validators match the file.
- KTD11. **Lists use keyset pagination on `(created_at DESC, id DESC)` (R14).** Edits move a ticket only by changing whether it matches a filter, never its position. The cursor is base64url JSON `{v:1, t:<created_at in integer microseconds>, id, f:<filter hash>}`; it never round-trips through .NET `DateTime` ticks. A malformed cursor, or one whose filter hash does not match the current filters, returns 400 `invalid_cursor`, and the UI resets to page 1. Page size defaults to 25 and is limited to 1–100. There is no total count. The assignee filter accepts a user ID, `me`, or `unassigned`. Indexes: `(org_id, created_at DESC, id DESC)` for the unfiltered list, `(org_id, status, created_at DESC, id DESC)`, and `(org_id, assignee_id, created_at DESC, id DESC)`. The ticket timeline (activity and comments merged) and notifications use the same cursor scheme, ascending for the timeline (page size 50) and descending for notifications.

**Notifications**

- KTD12. **The notification work queue is a Postgres table claimed with `SKIP LOCKED` and fenced by a claim token.**
  - Rows: one per (event, recipient), unique on that pair, written in the mutation's transaction. Recipients follow R21 and are deduplicated.
  - States: `pending`, `claimed`, `done`, `skipped`, `failed`.
  - Claiming: a single UPDATE claims up to 20 rows that are due, or claimed with an expired claim. It increments `attempts`, sets a fresh `claim_token`, and sets `claimed_until = now() + 60s`, all on database time.
  - Processing, one transaction per item: re-read the recipient's membership `FOR SHARE` (missing → `skipped`, R23), insert the notification with `ON CONFLICT (event_id, recipient_id) DO NOTHING` (R22), and mark the row `done` only where the claim token still matches. If that match fails, roll back.
  - Failures: back off `min(2^attempts s, 5 min)` with ±20% jitter. After 5 attempts the row becomes `failed` with `last_error` kept (R24). A row whose claim expired with 5 attempts used moves to `failed` at the next claim, with `last_error` set to "claim expired after max attempts", so a crash-looping item cannot be reclaimed forever. The worker polls every 2 s when idle.
  - Testing and retention: a test-only fault hook (off unless `Notifications:FaultInjection` is set in test configuration) commits the notification in a separate transaction and throws before completion, so the duplicate path is exercised on purpose. `failed` rows stay until replayed.
- KTD13. **Operator actions run as subcommands of the app binary.** The app entry point takes `seed`, `seed --perf <n>`, `healthcheck`, `notifications list [--state] [--org]`, and `notifications replay --id <id> | --all-failed [--org]`. They run with `docker compose exec app` or `run`. Replay resets `attempts` to 0 and moves `failed` rows to `pending` with `last_error` kept (R24). `healthcheck` lets the runtime image avoid shipping curl.

**Delivery**

- KTD14. **Migrations ship as an EF migrations bundle run by a one-shot `migrate` service (R4).** The bundle uses a migrator database role that owns the schema. The app connects with a DML-only role. A CI check fails on pending model changes. The prior-schema test migrates to the `M2Baseline` migration, inserts tickets and comments, migrates to head, and compares the records. Every migration file states whether it can be reversed, and non-reversible ones are listed in `docs/runbooks/migrations.md`.
- KTD15. **The frontend uses React Router data routes, TanStack Query keyed by organization, and controlled forms.**
  - Query keys start with `["org", orgId]`. On revocation the client clears that prefix and the organization's drafts, then explains the change (R10).
  - Drafts and their idempotency keys persist in `sessionStorage` under `userId:orgId:formId`. A key is minted on first submit, reused on every retry including after re-login, and rotated only after a 2xx response or an explicit discard.
  - A 401 keeps the form mounted, shows a sign-in-again panel, and returns to a local-only `returnUrl` after sign-in. Drafts are restored only for the same user.
  - On a 409 `idempotency_mismatch` the client treats the original request as committed: it rotates the key, links to the original resource by the returned ID, and keeps the edited text as a new draft.
  - On a 409 `version_conflict` the client offers reload, or reapply, which rebases the changed fields onto the new version.
- KTD16. **Integration tests run against the compose `db` service with one database per test class.** Testcontainers needs the Docker socket, which is not allowed in containers. Each xunit.v3 collection creates `test_<guid>`, migrates it, and drops it afterwards. `WebApplicationFactory` hosts the API with the worker disabled unless a test enables it. Concurrency tests open real parallel connections; they never simulate races with mocks.
- KTD17. **Browser tests run Playwright inside its pinned image against the compose `app` service, resetting data through a test-only endpoint.** `POST /api/test/reset` truncates all organization data and re-runs the demo seed. It is mapped only when `Testing:ResetEndpoint` is set, which only the e2e profile's `app` and `app-short-session` do; the Playwright container has no Docker socket and cannot run CLI commands. Tests hit the built app on its own origin, so cookies and antiforgery behave as in deployment. The `e2e` profile also starts an `app-short-session` instance with a 20-second idle timeout for the session-expiry specs. Accessibility runs axe with WCAG 2.1 AA tags on every journey state at 375px and 1280px, plus a scripted keyboard-only journey and a written manual keyboard check.
- KTD18. **`scripts/ci.sh` is the pipeline (R28).**
  - Steps, in order: build images, restore, lint and typecheck, unit tests (backend and Vitest), integration tests, the migration checks, build the runtime image tagged `workflow-management-app:<VERSION>-<short sha>`, e2e and accessibility, the host-run crash-recovery script (U13), then a smoke test against a fresh deployment.
  - Output: logs go under `docs/evidence/<milestone>/`.
  - Hosted CI: `.github/workflows/ci.yml` calls the same steps. It is committed, never executed, and recorded as pending.
- KTD19. **Performance uses k6 against a seeded 10,000-ticket dataset with 20 virtual users.** An EF command interceptor counts SQL commands per request and exposes the count as `X-Query-Count` only when `Diagnostics:QueryCount` is on, which happens in perf runs only. Playwright measures time to usable content as navigation until the list's first row and filters are interactive. Every run records the fields in Success Criteria, and failed or timed-out requests are counted in the latency figures.

### High-Level Technical Design

Request path and process layout:

```mermaid
flowchart LR
  B[Browser SPA] -->|same origin, cookie + X-XSRF-TOKEN| API
  subgraph app [app container: one process]
    API[/api endpoints/] --> AUTH[session + antiforgery + membership filter]
    AUTH --> H[Application handlers]
    W[Notification worker]
    CLI[operator subcommands]
  end
  H -->|one tx: mutation + activity + work + idempotency| DB[(PostgreSQL)]
  W -->|claim SKIP LOCKED / insert notification| DB
  CLI --> DB
  M[migrate one-shot: EF bundle] --> DB
```

Entities and the organization-qualified references that enforce R8 (KTD7):

```mermaid
erDiagram
  ORGANIZATION ||--o{ MEMBERSHIP : has
  USER ||--o{ MEMBERSHIP : holds
  ORGANIZATION ||--o{ TICKET : owns
  MEMBERSHIP |o--o{ TICKET : "assignee via (org_id, assignee_id)"
  TICKET ||--o{ COMMENT : "(org_id, ticket_id)"
  TICKET ||--o{ ACTIVITY_EVENT : "(org_id, ticket_id)"
  ACTIVITY_EVENT ||--o{ NOTIFICATION_WORK : "one per recipient"
  ACTIVITY_EVENT ||--o{ NOTIFICATION : "unique (event, recipient)"
  USER ||--o{ IDEMPOTENCY_RECORD : "unique (org, actor, op, key)"
  USER ||--o{ USER_SESSION : "ticket store"
```

Notification work lifecycle (KTD12):

```mermaid
stateDiagram-v2
  [*] --> pending: committed with the mutation
  pending --> claimed: claim (attempts+1, new claim_token, claimed_until)
  claimed --> claimed: claim expired, reclaimed
  claimed --> done: notification inserted or already present
  claimed --> skipped: recipient no longer a member
  claimed --> pending: failure, attempts < 5 (backoff)
  claimed --> failed: failure, attempts = 5
  failed --> pending: operator replay
```

Create with idempotency and the lock order (KTD6, KTD9):

```mermaid
sequenceDiagram
  participant C as Client
  participant A as API
  participant D as Postgres
  C->>A: POST tickets (Idempotency-Key K)
  A->>A: session, antiforgery, validate
  A->>D: BEGIN; membership FOR SHARE (404 if gone)
  A->>D: reserve K (waits on in-flight duplicate, 5s bound)
  alt live record, same hash
    A-->>C: 201 replay of recorded ticket
  else live record, different hash
    A-->>C: 409 idempotency_mismatch
  else reserved
    A->>D: insert ticket, activity, work rows, record result
    A->>D: COMMIT
    A-->>C: 201 ticket
  end
```

### Output Structure

```text
workflow-management-app/
  Dockerfile  compose.yaml  .env.example  .dockerignore  VERSION
  WorkflowApp.sln
  backend/
    Api/            Program.cs, Endpoints/, Auth/, Cli/, Diagnostics/
    Application/    Tickets/, Comments/, Memberships/, Notifications/, Idempotency/, Validation/
    Persistence/    AppDbContext.cs, Configurations/, Migrations/, Sessions/
    Notifications/  NotificationWorker.cs, WorkClaimer.cs, Recipients.cs
  frontend/
    package.json  vite.config.ts  src/{routes,components,api,forms,drafts}/
  contracts/        limits.json, errors.md, http-api.md, permissions.md
  seed/             README.md (demo accounts)
  tests/
    unit/Backend.UnitTests/
    integration/Backend.IntegrationTests/
    e2e/            playwright.config.ts, specs/
    accessibility/  specs/
  performance/      k6/, README.md
  deploy/           compose.deploy.yaml, backup.sh, restore.sh, smoke.sh
  scripts/          ci.sh
  .github/workflows/ci.yml   (committed, not executed)
  docs/{architecture,decisions,runbooks,results,evidence,plans,solutions}/
```

EF migrations live in `backend/Persistence/Migrations/` beside the `DbContext`, rather than in the source layout's top-level `migrations/`, because EF tooling expects them there. Frontend unit tests sit beside their components as `*.test.ts(x)`.

### Assumptions

These are planning bets made without user confirmation.

- The `dev` image can copy the Node binary from the pinned Node image (Debian bookworm) into the SDK image (Ubuntu noble). Noble's newer glibc should run it. If not, `dev` splits into `dev` (SDK) and `web` (Node) services and nothing else changes.
- Public registries (MCR, Docker Hub, NuGet, npm) are reachable from the host's Docker daemon.
- Demo account passwords are documented demo values in `seed/README.md` and are not secrets. Database passwords come from `.env`, which is git-ignored. `.env.example` holds placeholders only.
- The 300ms p95 target is measured under the KTD2 container caps on this host and may be missed for that reason alone (Success Criteria).

### Risks

| Risk | Mitigation |
|---|---|
| Lock-order mistakes deadlock under concurrent removal and edit | KTD6 fixes one order. U5 and U7 include concurrent removal-vs-edit and removal-vs-assign tests. 40P01 gets one retry, then a 503. |
| Antiforgery tokens go stale across sign-in and sign-out, breaking e2e | KTD5 refetch rule. U6 covers sign-in, sign-out, and sign-in-as-another-user flows in the browser. |
| The idempotency wait holds connections under bursty duplicates | The 5 s `lock_timeout` bounds it. The pool size is documented. The AE3 test runs 10 parallel duplicates. |
| Version drift between `@playwright/test` and the image | Exact pin (KTD1). `scripts/ci.sh` fails fast if they differ. |
| Track resource caps distort performance numbers | Report the caps with the results. Never extrapolate. |

---

## Implementation Units

| U-ID | Title | Key files | Depends on |
|---|---|---|---|
| U1 | Container toolchain and compose stack | `Dockerfile`, `compose.yaml`, `.env.example` | — |
| U2 | Application skeleton, health, same-origin SPA | `backend/Api/Program.cs`, `frontend/src/main.tsx`, `contracts/` | U1 |
| U3 | Schema, migrations, and demo seed | `backend/Persistence/`, `backend/Api/Cli/` | U2 |
| U4 | Sessions, expiry, and antiforgery | `backend/Api/Auth/`, `backend/Persistence/Sessions/` | U3 |
| U5 | Organization scope and membership removal | `backend/Api/Endpoints/Organizations*.cs`, `backend/Application/Memberships/` | U4 |
| U6 | Frontend shell: sign-in, org picker, access loss | `frontend/src/routes/`, `frontend/src/api/` | U4, U5 |
| U7 | Ticket create, edit, assign, progress | `backend/Application/Tickets/`, `backend/Application/Idempotency/` | U5 |
| U8 | Comments and ticket timeline | `backend/Application/Comments/` | U7 |
| U9 | Ticket list filters and cursor pagination | `backend/Application/Tickets/ListTickets*.cs` | U7 |
| U10 | Frontend ticket journey | `frontend/src/routes/tickets/`, `frontend/src/drafts/` | U6, U7, U8, U9 |
| U11 | Browser journey and accessibility suites | `tests/e2e/`, `tests/accessibility/` | U10 |
| U12 | Notification work production | `backend/Notifications/Recipients.cs` | U8 |
| U13 | Notification worker and operator commands | `backend/Notifications/`, `backend/Api/Cli/` | U12 |
| U14 | Notifications API and UI | `backend/Api/Endpoints/Notifications*.cs`, `frontend/src/routes/notifications/` | U13, U10 |
| U15 | Local CI pipeline and versioned image | `scripts/ci.sh`, `.github/workflows/ci.yml`, `VERSION` | U14 |
| U16 | Deployment, migration, backup/restore, smoke | `deploy/`, `docs/runbooks/` | U15 |
| U17 | Performance measurement and demo | `performance/`, `docs/results/` | U16 |

### Milestone M1 — Application skeleton and contract

Exit (source M1): a clean database migrates and seeds reproducibly, the built frontend reaches a health-checked API, and contracts and non-goals are documented.

### U1. Container toolchain and compose stack

**Goal:** Everything after this unit runs through `docker compose`, with pinned images and the workspace conventions.

**Requirements:** R2; KTD1, KTD2.

**Dependencies:** none.

**Files:** `Dockerfile`, `compose.yaml`, `.env.example`, `.dockerignore`, `.gitignore` (includes `.env` and `backups/`), `VERSION`, `docs/decisions/0001-toolchain-pins.md`, `README.md`.

**Approach:**
1. Write the stages and services in KTD2, with digest-pinned bases recorded in the decision file.
2. Set `HOME`, `DOTNET_CLI_HOME`, `NUGET_PACKAGES`, and `npm_config_cache` to paths writable by the host UID, backed by named volumes.
3. Give `db` a `pg_isready` healthcheck. Have it create the migrator and app roles from an init script that reads passwords from `.env`.
4. Document `docker compose run --rm dev <cmd>`, the profiles, and per-repo cleanup (`docker compose down -v`) in `README.md`.

**Execution note:** This is environment setup. Prove it with smoke runs, not unit tests.

**Test expectation:** none -- configuration only. U2's health check is the first behavioral proof.

**Verification:** `docker compose run --rm dev dotnet --version` and `node --version` print the pinned versions. `docker compose config` shows the labels, caps, and user on every service. `db` turns healthy.

### U2. Application skeleton, health, same-origin SPA

**Goal:** One built image serves the SPA and a health-checked API, and the error and request-ID contract exists before any feature work.

**Requirements:** R1, R25; KTD3, KTD10, KTD13.

**Dependencies:** U1.

**Files:** `WorkflowApp.sln`, `backend/Api/Program.cs`, `backend/Api/Diagnostics/RequestIdMiddleware.cs`, `backend/Api/Cli/CliEntry.cs`, `backend/Application/Application.csproj`, `backend/Persistence/Persistence.csproj`, `backend/Notifications/Notifications.csproj`, `frontend/package.json`, `frontend/vite.config.ts`, `frontend/src/main.tsx`, `contracts/http-api.md`, `contracts/errors.md`, `contracts/limits.json`, `contracts/permissions.md`, `docs/architecture/overview.md`, `tests/unit/Backend.UnitTests/`, `tests/integration/Backend.IntegrationTests/Health/HealthTests.cs`.

**Approach:**
1. Set up `AddProblemDetails`, the exception handler, and status-code pages, with `code` and `requestId` extensions.
2. Wire the `/api` group with a ProblemDetails 404, so the SPA fallback never swallows `/api/*`.
3. Map `/health/live` and `/health/ready` (the latter checks the database).
4. In development, the Vite dev server proxies `/api` so cookies stay same-origin. Development and deployed cookie and origin settings live in separate configuration files.
5. Write the HTTP contract table, permission matrix, error taxonomy, and non-goals into `contracts/` and `docs/architecture/overview.md`.

**Test scenarios:**
- `GET /health/ready` with the database up returns 200. With the database stopped it returns 503 problem+json carrying a `requestId`.
- `GET /api/does-not-exist` returns 404 problem+json, not `index.html`.
- `GET /tickets/anything` (a client route) returns `index.html`.
- `POST /api/test/reset` returns 404 unless `Testing:ResetEndpoint` is set.
- A thrown exception returns 500 problem+json with the same `requestId` as the `X-Request-Id` header and the log line.
- `healthcheck` exits 0 when the app is healthy and non-zero when it is not.

**Verification:** The `runtime` image starts under compose and its healthcheck passes. A browser at the app origin renders the SPA shell, which calls `/health/ready`.

### U3. Schema, migrations, and demo seed

**Goal:** A clean database migrates and seeds two organizations reproducibly, with isolation constraints present in the schema from the first migration.

**Requirements:** R3, R4, R8; KTD7, KTD8, KTD14.

**Dependencies:** U2.

**Files:** `backend/Persistence/AppDbContext.cs`, `backend/Persistence/Configurations/*.cs`, `backend/Persistence/Migrations/`, `backend/Persistence/DesignTimeDbContextFactory.cs`, `backend/Api/Cli/SeedCommand.cs`, `seed/README.md`, `tests/integration/Backend.IntegrationTests/Schema/ConstraintTests.cs`, `tests/integration/Backend.IntegrationTests/Seed/SeedTests.cs`.

**Approach:**
1. Model every source-document entity, plus Identity tables, `user_sessions`, and Data Protection keys, with the composite keys from KTD7 and the version column from KTD8.
2. Add the design-time factory so `dotnet ef` reads its connection from the environment and never starts the host or the worker.
3. Build the bundle in the `migrator` stage.
4. Seed: org "Acme" (admin Ada, members Ben and Cy) and org "Globex" (admin Gus, member Hana), with Cy belonging to both (Product Contract assumption). Use fixed IDs and running the seed twice changes nothing.

**Execution note:** Write the constraint tests first. They are the R8 backstop.

**Test scenarios:**
- Covers AE6. A direct SQL insert of a ticket whose assignee is a Globex-only user into an Acme ticket fails with a foreign-key violation.
- A direct insert of a comment referencing an Acme ticket with `org_id` = Globex fails.
- A direct insert of a duplicate membership `(org, user)` fails.
- A second notification row with the same `(event_id, recipient_id)` fails.
- A second idempotency record with the same `(org, actor, operation, key)` fails.
- Migrating an empty database to head succeeds, and `has-pending-model-changes` reports none.
- Running the seed twice yields the same row counts and IDs.

**Verification:** `docker compose up migrate` exits 0 against a fresh volume, followed by `seed`. Counts match `seed/README.md`.

### Milestone M2 — Authentication and organization isolation

Exit (source M2): direct API tests cannot cross organization boundaries, including with guessed IDs and revoked memberships, and session expiry and logout have tested UI behavior.

### U4. Sessions, expiry, and antiforgery

**Goal:** Users sign in and out through framework sessions that expire on schedule, survive app restarts, and reject forged state changes.

**Requirements:** R5, R26; KTD4, KTD5.

**Dependencies:** U3.

**Files:** `backend/Api/Auth/SessionEndpoints.cs`, `backend/Api/Auth/CookieSetup.cs`, `backend/Api/Auth/AntiforgeryFilter.cs`, `backend/Persistence/Sessions/PostgresTicketStore.cs`, `tests/integration/Backend.IntegrationTests/Auth/SessionTests.cs`, `tests/integration/Backend.IntegrationTests/Auth/AntiforgeryTests.cs`.

**Approach:**
1. Make the idle window and absolute cap configuration values (`Session:IdleTimeout`, `Session:AbsoluteLifetime`).
2. Sign-in calls `PasswordSignInAsync` with `lockoutOnFailure: true` and Identity's default lockout (5 failures, 5 minutes). Wrong password, unknown user, and locked-out all return the same generic 400 `invalid_credentials`.
3. `GET /api/session` returns the current user, or 401.

**Execution note:** Test-first against the real HTTP pipeline.

**Test scenarios:**
- Valid credentials return 200 with an HttpOnly, `SameSite=Lax` session cookie. Wrong password and unknown user return the same 400 body.
- After 5 wrong passwords, the correct password is rejected with that same 400 body.
- An unauthenticated `GET /api/organizations` returns 401 problem+json, never a 302.
- After `DELETE /api/session`, replaying the old cookie returns 401, because the session row is gone.
- With the idle timeout set to 2 s, a request after 3 s idle returns 401. Requests every 1 s keep the session alive until the absolute cap (set to 5 s) expires it.
- A request at 40% of the idle window followed by 90% idle still authenticates, which proves `last_seen_at` refreshes.
- A POST without `X-XSRF-TOKEN`, or with a token from another user's session, returns 400 `antiforgery`.
- A token fetched before sign-in fails after sign-in. A token refetched after sign-in succeeds.
- Covers R26. Sign in, restart the app container, and the same cookie still authenticates.

**Verification:** The integration suite passes. A manual restart check is recorded in `docs/evidence/m2/`.

### U5. Organization scope and membership removal

**Goal:** Every org-scoped endpoint resolves the caller's membership on the server, and administrators can remove members without breaking any invariant.

**Requirements:** R6, R7, R9, R10, R30, R31; KTD6, KTD10. AE9, AE10.

**Dependencies:** U4.

**Files:** `backend/Api/Endpoints/OrganizationEndpoints.cs`, `backend/Api/Endpoints/MemberEndpoints.cs`, `backend/Api/Endpoints/OrgScopeFilter.cs`, `backend/Application/Memberships/RemoveMember.cs`, `backend/Application/Memberships/MembershipLocks.cs`, `tests/integration/Backend.IntegrationTests/Isolation/CrossOrgTests.cs`, `tests/integration/Backend.IntegrationTests/Memberships/RemoveMemberTests.cs`, `tests/integration/Backend.IntegrationTests/Memberships/RemovalConcurrencyTests.cs`.

**Approach:**
1. `GET /api/organizations` returns only current memberships and their roles. `GET /api/organizations/{org}/members` returns user ID, display name, and role for current members (R31).
2. `DELETE /api/organizations/{org}/members/{user}` follows the KTD6 lock order, then:
   1. Count administrators (R9).
   2. Unassign the member's tickets, bump their versions, and write one `assignee_removed` activity event each (R30).
   3. Delete the membership.
3. Build the cross-org test helper here and reuse it through M3 and M4.

**Execution note:** Test-first. Write the cross-organization matrix before the handlers.

**Test scenarios:**
- Cy's `GET /api/organizations` lists Acme and Globex. Ben's lists only Acme.
- Ben requesting any Globex route with a real Globex ID and with a random UUID gets byte-identical 404 bodies, apart from `requestId`.
- Covers AE9. Ada, the only Acme admin, removing herself gets 409 `last_administrator`, and the membership remains.
- Two admins removing each other at the same time: exactly one succeeds. The other gets 404 because its actor is no longer a member. Neither gets a 500, and no deadlock occurs.
- Two admins each removing themselves at the same time: exactly one succeeds and the other gets 409 `last_administrator`.
- A non-admin member attempting removal gets 403.
- Covers AE10. Removing Ben while he is assigned two tickets unassigns both, bumps both versions, and writes two activity events in one transaction.
- Removal concurrent with an edit by Ben: either the edit commits first and the removal follows, or the edit gets 404. Neither returns a 500, and no deadlock survives the single retry.
- Removal concurrent with assigning a ticket to Ben: the result never leaves Ben as assignee after the removal commits. The losing request gets 404 or 422 `assignee_not_member`.
- Covers R10. After removal, Ben's next request to Acme returns 404.
- The members list excludes a removed member.

**Verification:** The isolation and membership integration suites pass. The cross-org matrix result is saved to `docs/evidence/m2/`.

### U6. Frontend shell: sign-in, org picker, access loss

**Goal:** The SPA covers sign-in, organization selection and switching, member removal, session expiry, and revocation, with accessible states.

**Requirements:** R5, R9, R10, R18, R20, R30, R31; KTD5, KTD15. F1, F4; AE9.

**Dependencies:** U4, U5.

**Files:** `frontend/src/api/client.ts`, `frontend/src/api/errors.ts`, `frontend/src/routes/SignIn.tsx`, `frontend/src/routes/OrgPicker.tsx`, `frontend/src/routes/AppLayout.tsx`, `frontend/src/components/OrgSwitcher.tsx`, `frontend/src/routes/Members.tsx`, `frontend/src/components/StatusRegion.tsx`, `frontend/src/api/client.test.ts`, `tests/e2e/specs/session.spec.ts`, `tests/e2e/specs/members.spec.ts`.

**Approach:**
1. Build the API client: it attaches the XSRF header on unsafe methods, refetches the token per KTD5, maps problem+json to typed errors, and on any org-scoped 404 re-reads the organization list to tell revocation apart from a missing resource (KTD15).
2. Org picker: zero organizations shows an empty state, one organization auto-selects, and two or more show the picker.
3. The layout always shows the current organization. Users with two or more get a keyboard-operable switcher. After a revoked notice the app routes to the picker: it auto-selects if one organization remains and shows the empty state if none do.
4. A members screen, reachable from the layout, lists current members (R31) and shows Remove to administrators only. The confirmation states the effect ("their assigned tickets will be unassigned"). A 409 `last_administrator` shows an inline, announced error. The list refreshes on success or on 404.
5. A polite ARIA live region announces status changes.

**Test scenarios:**
- The client sends `X-XSRF-TOKEN` on POST, PATCH, and DELETE, but not on GET.
- After an antiforgery 400 the client refetches the token and retries once.
- Browser: Cy signs in, sees both organizations, picks Globex, and lands on the Globex ticket list.
- Browser, against `app-short-session`: a session expires on the list page, the next navigation shows the sign-in-again panel, and signing in returns to the same URL.
- Browser: Cy switches from Acme to Globex with the keyboard-operable switcher, and only Globex data shows.
- Browser: Ada removes Ben from the members screen while Ben has Acme open. Ben's next action clears the Acme data, shows "You no longer have access to Acme", and lands on the picker's empty state.
- Covers AE9. Browser: Ada, the only Acme admin, tries to remove herself and sees an announced inline last-administrator error.
- Members screen: a non-admin sees no Remove control.
- Browser: sign out, then sign in as another user. No data from the previous user appears.

**Verification:** Vitest and the session e2e spec pass. M2 exit evidence is saved.

### Milestone M3 — Complete ticket journey

Exit (source M3): a browser test completes the issue journey and the concurrent-edit and retry cases, and server validation and database constraints reject invalid relationships.

### U7. Ticket create, edit, assign, progress

**Goal:** Tickets can be created idempotently and changed under version control, with every mutation writing its activity event in the same transaction.

**Requirements:** R11, R12, R15, R16, R17, R31, R32, R33; KTD6, KTD8, KTD9. AE1–AE6, AE8, AE11.

**Dependencies:** U5.

**Files:** `backend/Application/Tickets/CreateTicket.cs`, `backend/Application/Tickets/UpdateTicket.cs`, `backend/Application/Tickets/StatusRules.cs`, `backend/Application/Idempotency/IdempotencyGate.cs`, `backend/Application/Validation/Limits.cs`, `backend/Api/Endpoints/TicketEndpoints.cs`, `tests/unit/Backend.UnitTests/Tickets/StatusRulesTests.cs`, `tests/unit/Backend.UnitTests/Validation/LimitsContractTests.cs`, `tests/integration/Backend.IntegrationTests/Tickets/CreateTicketTests.cs`, `tests/integration/Backend.IntegrationTests/Tickets/UpdateTicketTests.cs`, `tests/integration/Backend.IntegrationTests/Tickets/IdempotencyConcurrencyTests.cs`.

**Approach:**
1. PATCH carries only the changed fields plus `expectedVersion`.
2. A stale version conflicts even when the changed fields don't overlap.
3. A multi-field change bumps the version once and writes one activity event per changed attribute.
4. Values equal to the current ones return 200 with the version unchanged and no event (R33).
5. Self-assignment and unassignment write activity events; whether they notify is settled in U12 per R21.

**Execution note:** Write the unit tests for the status rules and limits first. Write the AE concurrency tests before the idempotency gate.

**Carried from M2 (review):** every ticket handler opens its transaction by taking the actor's membership `FOR SHARE` (and the target assignee's, when it sets one) through `MembershipLocks` before touching ticket rows (KTD6). The two U5 scenarios deferred from M2 land here: removal concurrent with an edit by the member being removed, and removal concurrent with assigning a ticket to them. New migrations come after `M2Baseline`.

**Test scenarios:**
- Covers AE8. The status rules accept open→in_progress and in_progress→resolved. They reject open→resolved, resolved→open, and in_progress→open with 422 `invalid_transition`.
- The limits test asserts that the backend validators equal `contracts/limits.json`. A 201-character title, a whitespace-only title, and a 5,001-character comment are rejected with field errors.
- Create with a valid payload and key returns 201 and writes one ticket, one activity event, and one idempotency record.
- Covers AE1. Simulate a lost response by issuing the same request twice in sequence. The second returns 201 with `Idempotent-Replayed: true` and the same ID, and the counts are unchanged.
- Covers AE2. The same key with a different title returns 409 `idempotency_mismatch` with the original ID, and nothing new is written.
- Covers AE3. Ten parallel identical creates produce one ticket and one activity event, and all ten responses carry the same ID.
- A transaction aborted after reservation (a test hook throws after the insert) leaves no reservation, and a later retry with the key succeeds.
- Covers AE11. A record backdated 25 hours is treated as new: a second ticket is created and the record is overwritten.
- Covers AE4. Two PATCHes with version 3: one returns 200 (version 4), the other 409 with `currentVersion` 4 and the current ticket.
- Covers AE5. A Globex user's stale PATCH to an Acme ticket returns 404, not 409.
- Covers AE6. Assigning a Globex-only user to an Acme ticket returns 422 `assignee_not_member`.
- A PATCH that sets the same status returns 200 with no version bump and no activity.

**Verification:** Unit and integration suites pass.

### U8. Comments and ticket timeline

**Goal:** Members can comment idempotently and read one ordered timeline per ticket.

**Requirements:** R13, R16, R17, R32, R33; KTD9, KTD11. F2.

**Dependencies:** U7.

**Files:** `backend/Application/Comments/AddComment.cs`, `backend/Application/Tickets/GetTicketDetail.cs`, `backend/Api/Endpoints/CommentEndpoints.cs`, `tests/integration/Backend.IntegrationTests/Comments/AddCommentTests.cs`, `tests/integration/Backend.IntegrationTests/Tickets/TimelineTests.cs`.

**Approach:**
1. A comment writes the comment and a `commented` activity event that embeds the comment ID.
2. The detail endpoint returns the ticket, its version, and the first timeline page (activity merged with comment bodies, ascending, 50 per page).
3. Authors with no current membership are flagged `formerMember: true`.

**Test scenarios:**
- A comment returns 201 and appears last in the timeline.
- Two comments with identical `created_at` order by ID consistently across reads.
- A duplicate comment request with the same key replays and does not duplicate. A different body with the same key returns 409.
- A comment on a resolved ticket succeeds (R33).
- A comment body containing `<script>` is stored verbatim and returned as JSON text. Escaping is asserted in U11's browser test.
- A Globex user commenting on an Acme ticket gets 404.
- A comment by a member who was later removed shows `formerMember: true`.

**Verification:** Integration suite passes.

### U9. Ticket list filters and cursor pagination

**Goal:** The ticket list filters and pages deterministically within the caller's organization.

**Requirements:** R14; KTD11.

**Dependencies:** U7.

**Files:** `backend/Application/Tickets/ListTickets.cs`, `backend/Application/Tickets/Cursor.cs`, `backend/Persistence/Migrations/<timestamp>_TicketListIndexes.cs`, `tests/unit/Backend.UnitTests/Tickets/CursorTests.cs`, `tests/integration/Backend.IntegrationTests/Tickets/ListTicketsTests.cs`.

**Approach:**
1. Filter values are validated, and a non-member assignee ID returns an empty page.
2. The integration test checks the query plan with `EXPLAIN` to confirm the index is used.
3. KTD14's `M2Baseline` is the last migration of M2. This unit's index migration comes after it, so the prior-schema test in U16 exercises a real schema change.

**Test scenarios:**
- A cursor round-trips with microsecond precision. A tampered cursor and a cursor whose filter hash doesn't match each return 400 `invalid_cursor`.
- 60 tickets paged at 25 come back as 25/25/10, with no duplicates and no gaps, and two runs give identical order.
- `status=open&assignee=me` returns only the caller's open tickets. `assignee=unassigned` works.
- Moving a ticket from open to resolved between page fetches with `status=open` drops it from later pages and does not duplicate any other row (the documented behavior).
- Page size 0 and 101 return 400. The default is 25.
- An Acme member never receives Globex tickets, even with a cursor built from a Globex ticket's timestamp and ID.
- `EXPLAIN` shows an index scan on the `(org_id, status, created_at, id)` index for a status filter, and on `(org_id, created_at, id)` with no Sort node for the unfiltered list.

**Verification:** Integration suite passes.

### U10. Frontend ticket journey

**Goal:** The SPA covers find or create, assign, comment, progress, and conflict handling, in every UI state the source documents require.

**Requirements:** R11–R15, R17–R20, R31–R33; KTD15. F2, F3.

**Dependencies:** U6, U7, U8, U9.

**Files:** `frontend/src/routes/tickets/TicketList.tsx`, `frontend/src/routes/tickets/TicketDetail.tsx`, `frontend/src/routes/tickets/NewTicket.tsx`, `frontend/src/forms/TicketForm.tsx`, `frontend/src/forms/CommentForm.tsx`, `frontend/src/forms/ConflictPanel.tsx`, `frontend/src/drafts/draftStore.ts`, `frontend/src/drafts/draftStore.test.ts`, `frontend/src/forms/ConflictPanel.test.tsx`, `frontend/src/forms/TicketForm.test.tsx`.

**Approach:**
1. Filters and the cursor live in URL search parameters. The ticket link carries the list URL in navigation state, and a direct link with no state goes back to the unfiltered list.
2. Create confirms with a link to the new ticket.
3. A comment shows a pending state until 201, then clears its draft.
4. The status control offers only the next transition, as a button, and none on resolved tickets (R12). The assignee picker lists current members plus "Unassigned" in every status (R31, R33). Title and description save explicitly with the version check, and a no-op save shows "No changes" without bumping the version.
5. Every route renders the loading, empty, forbidden or revoked, not-found, session-expired, and retryable-error states (R18).
6. Layout is single-column at 375px and list beside detail at 1280px.

**Test scenarios:**
- The draft store persists form values and the idempotency key per `user:org:form`, reuses the key after a simulated 401 and re-login, rotates it after a 2xx, and clears the organization's drafts on revocation.
- On a 409 `idempotency_mismatch` the draft store rotates the key, records the original resource ID for the link, and keeps the edited text as a new draft.
- The conflict panel, when fields differ: reload replaces the form, and reapply keeps the user's changed fields on the new version.
- The ticket form shows field errors from a 400 problem+json next to the matching fields and announces them.
- The ticket form keeps the input after a 503.

**Verification:** Vitest passes. A manual pass at both widths is noted in `docs/evidence/m3/`.

### U11. Browser journey and accessibility suites

**Goal:** Browser tests prove the full journey and its failure cases at both widths, with accessibility checks.

**Requirements:** R18–R20; KTD17. F2, F3; AE1, AE4.

**Dependencies:** U10.

**Files:** `tests/e2e/playwright.config.ts`, `tests/e2e/specs/journey.spec.ts`, `tests/e2e/specs/filters.spec.ts`, `tests/e2e/specs/conflict.spec.ts`, `tests/e2e/specs/retry.spec.ts`, `tests/accessibility/specs/axe.spec.ts`, `tests/accessibility/specs/keyboard.spec.ts`, `docs/results/accessibility-manual.md`.

**Approach:**
1. A `beforeEach` hook calls `POST /api/test/reset` (KTD17), so specs never depend on each other's data. Playwright runs with `workers: 1` and `fullyParallel: false` because the database is shared.
2. Playwright projects run at 375×812 and 1280×800.
3. The lost-response case uses Playwright route interception to abort the first response after the server has received the request.

**Test scenarios:**
- Journey: Ada signs in, creates "Printer jammed", assigns Ben, and comments. Ben moves it to in progress, then resolved. Reloading shows the persisted state and the full timeline.
- Filters: the list filtered by status and assignee, paged forward, a ticket opened, and back returns to the same filtered page. Copying the URL into a new tab restores it.
- Covers AE4. Two browser contexts edit the same ticket. The second sees the conflict panel with its draft intact, chooses reapply, and saves.
- Covers AE1. The create response is aborted after the server commits. The UI retries and exactly one ticket exists.
- A comment containing `<img src=x onerror=alert(1)>` renders as literal text and no dialog fires.
- Session expiry mid-create (`app-short-session`): sign in again, resubmit, and exactly one ticket exists.
- A create times out after the server commits and the user edits the title before retrying. The UI shows "already created" with a link to the original ticket, keeps the edited text as a new draft, and exactly one ticket exists.
- axe reports zero WCAG 2.1 AA violations on sign-in, the picker, the members screen with its removal confirmation and error, the list (empty and filled), detail, the create form with errors, the conflict panel, and the revoked notice, at both widths.
- A keyboard-only run completes the journey with visible focus at each step.

**Verification:** Suites pass in the `e2e` profile. Reports and browser versions are saved to `docs/evidence/m3/`. M3 exit evidence is complete.

### Milestone M4 — Durable notifications and recovery

Exit (source M4): crash and duplicate-delivery tests preserve ticket state and create one logical notification, and failed work stays inspectable without blocking other work.

### U12. Notification work production

**Goal:** Assignment and comment mutations write per-recipient work rows atomically.

**Requirements:** R21; KTD12. AE12.

**Dependencies:** U8.

**Files:** `backend/Notifications/Recipients.cs`, `backend/Application/Tickets/UpdateTicket.cs`, `backend/Application/Comments/AddComment.cs`, `tests/unit/Backend.UnitTests/Notifications/RecipientsTests.cs`, `tests/integration/Backend.IntegrationTests/Notifications/WorkProductionTests.cs`.

**Approach:**
1. Recipient rule (R21): assignment notifies the new assignee; a comment notifies the assignee and the creator. Duplicates are removed and the actor is excluded.
2. Unassignment and status changes produce no work.
3. A recipient computed now still receives the notification after a later reassignment, as long as they remain a member, because notifications are per event.

**Test scenarios:**
- Covers AE12. X, the assignee, comments on Y's ticket, and only Y gets a work row.
- Y comments on her own unassigned ticket: no work rows.
- Assigning to oneself creates no work row.
- A comment where the assignee is also the creator creates one row, not two.
- Rolling back the mutation (a test hook throws before commit) leaves no work rows and no activity event.

**Verification:** Unit and integration suites pass.

### U13. Notification worker and operator commands

**Goal:** The worker turns committed work into exactly one notification per recipient, survives crashes, and leaves exhausted work inspectable for the operator.

**Requirements:** R22, R23, R24; KTD12, KTD13. F5; AE7.

**Dependencies:** U12.

**Files:** `backend/Notifications/NotificationWorker.cs`, `backend/Notifications/WorkClaimer.cs`, `backend/Notifications/IdempotencyPurge.cs`, `scripts/crash-recovery.sh`, `backend/Api/Cli/NotificationCommands.cs`, `tests/integration/Backend.IntegrationTests/Notifications/WorkerTests.cs`, `tests/integration/Backend.IntegrationTests/Notifications/WorkerCrashTests.cs`, `tests/integration/Backend.IntegrationTests/Cli/NotificationCommandTests.cs`, `docs/runbooks/notifications.md`.

**Approach:**
1. The worker is a `BackgroundService` that creates a DI scope per batch, catches and logs per-item exceptions, and stops on the host's stopping token. Graceful shutdown leaves claims to expire.
2. The hourly idempotency-record purge (KTD9) runs in the same host.
3. The runbook covers inspecting backlog age, retries, and failures, and says to fix the cause before replaying.

**Execution note:** Write the crash and duplicate tests before the claim loop.

**Test scenarios:**
- Pending work for a current member becomes one notification and the row moves to `done`.
- Covers F5. With the fault hook on, the notification commits and completion is skipped. After the claim expires another pass reclaims the row, the insert hits the existing notification, the row becomes `done`, and the notification count is 1.
- A late original worker whose claim was taken over fails the claim-token match and rolls back without touching the row.
- Two worker instances run against 200 rows: each row is processed once and 200 notifications exist.
- Covers AE7. A recipient removed after the work was created is `skipped` and gets no notification.
- A row whose claim expired with `attempts` = 5 becomes `failed` with "claim expired after max attempts" and is not reclaimed.
- An item that always throws is retried with growing `next_attempt_at`, becomes `failed` after 5 attempts with `last_error` set, and other items keep flowing meanwhile.
- `notifications list --state failed` shows the row. `replay --id` moves it to `pending` with attempts 0, and the next pass delivers it.
- `scripts/crash-recovery.sh`, run on the host because containers have no Docker socket, seeds 500 work rows and runs `docker compose kill app` mid-batch. It then restarts the app, waits for health, and asserts exactly one notification per (event, recipient) and unchanged ticket rows.
- Idempotency records older than 24 h are purged, and newer ones remain.

**Verification:** Integration suites pass, and the `scripts/crash-recovery.sh` output is saved to `docs/evidence/m4/`.

### U14. Notifications API and UI

**Goal:** Users see, open, and mark their notifications within the current organization only.

**Requirements:** R23, R29; KTD10, KTD11. F2.

**Dependencies:** U13, U10.

**Files:** `backend/Api/Endpoints/NotificationEndpoints.cs`, `backend/Application/Notifications/NotificationQueries.cs`, `frontend/src/routes/notifications/NotificationList.tsx`, `frontend/src/components/UnreadBadge.tsx`, `tests/integration/Backend.IntegrationTests/Notifications/NotificationApiTests.cs`, `tests/e2e/specs/notifications.spec.ts`.

**Approach:**
1. Endpoints: `GET .../notifications` (cursor, descending), `GET .../notifications/unread-count`, `POST .../notifications/{id}/read` (idempotent; keeps the first `read_at`), and `POST .../notifications/read-all` with `upToId`.
2. Every query filters on recipient = caller and on the caller's current membership.
3. The badge sits in the layout header at both widths and refetches the count on route change, showing "99+" above 99.
4. Each row shows the actor's name, the action ("assigned you" or "commented on"), the ticket title, and a relative time. Unread rows carry a text or icon marker with an accessible name, never color alone.
5. The list has loading, empty ("No notifications"), forbidden or revoked, session-expired, and retryable-error states, plus load-more paging. It is full-width at 375px and a panel beside the list at 1280px.
6. Mark-all-read and count changes are announced through the polite live region.
7. Opening a notification marks it read, then navigates to its ticket.

**Test scenarios:**
- Ben sees only his own Acme notifications. Cy in Globex does not see her Acme notifications.
- Marking Ada's notification read as Ben returns 404, as does an ID from another organization.
- `read-all` with `upToId` leaves a notification created afterwards unread.
- Marking read twice keeps the original `read_at`.
- After Ben's removal, his Acme notification list returns 404.
- Browser: Ada assigns Ben, Ben's badge shows 1 after navigation, opening the notification lands on the ticket, and the badge shows 0.
- axe reports zero violations on the notification list in its filled, empty, and error states at both widths.

**Verification:** Integration and e2e suites pass. M4 exit evidence is complete.

### Milestone M5 — Measurement and repeatable deployment

Exit (source M5): the release checklist passes, and measurements include raw outputs and limits.

### U15. Local CI pipeline and versioned image

**Goal:** One command reproduces the full build-and-test pipeline and produces the versioned image.

**Requirements:** R28; KTD18.

**Dependencies:** U14.

**Files:** `scripts/ci.sh`, `.github/workflows/ci.yml`, `VERSION`, `docs/runbooks/ci.md`.

**Approach:**
1. Run the steps in KTD18 under `set -euo pipefail` and tee each step's log under `docs/evidence/m5/ci/`.
2. The hosted workflow invokes `scripts/ci.sh` on an ubuntu runner and carries a header comment saying it has not been executed.

**Test expectation:** none -- pipeline wiring. Its proof is a green end-to-end run.

**Verification:** `scripts/ci.sh` exits 0 from a clean clone with fresh volumes. `docker image ls` shows the version tag. Hosted CI is recorded as pending in `docs/evidence/m5/` and `JH/BLOCKERS.md`.

### U16. Deployment, migration, backup/restore, smoke

**Goal:** An operator can deploy, migrate, back up, and restore the app locally, following documented procedures with recorded runs.

**Requirements:** R4, R25, R27; KTD13, KTD14.

**Dependencies:** U15.

**Files:** `deploy/compose.deploy.yaml`, `deploy/backup.sh`, `deploy/restore.sh`, `deploy/smoke.sh`, `docs/runbooks/deploy.md`, `docs/runbooks/migrations.md`, `docs/runbooks/backup-restore.md`, `tests/integration/Backend.IntegrationTests/Migrations/PriorSchemaTests.cs`.

**Approach:**
0. Carried from M2 (review): the deploy compose must not copy `Session__CookieSecurePolicy: SameAsRequest` from the dev `compose.yaml`; deployment keeps the default `Always`.
1. The deploy compose runs the versioned image with external configuration, `Secure` cookies, and a persistent database volume, and runs migration as its own step before the app starts. ~~It serves plain HTTP on 127.0.0.1 only, which browsers treat as a secure context, so `Secure` cookies still work.~~ **Superseded (M5): anti-forgery refuses non-HTTPS requests under `Always`, so the deployment terminates TLS in a Caddy proxy on 127.0.0.1 and the app trusts its `X-Forwarded-Proto`. See `docs/decisions/0003-tls-proxy-for-local-deployment.md`.** `docs/runbooks/deploy.md` says that any non-localhost deployment needs TLS in front, and `smoke.sh` refuses non-localhost URLs.
2. Backup uses `pg_dump -Fc` from `db` and writes to a git-ignored `backups/` directory, because the dump holds password hashes, sessions, and Data Protection keys. Evidence records only the dump's path, size, and checksum. Restore loads the dump into a separate compose project (`jh-wma-restore`), then runs the smoke test and compares record counts.
3. The smoke script drives the API: sign in, create, assign, comment, progress, resolve, read the notification, and sign out.
4. Supported application/schema combinations and destructive-migration limits go in the migrations runbook.

**Test scenarios:**
- Prior schema: migrate to `M2Baseline`, insert tickets and comments, migrate to head, and every row is preserved field for field.
- `smoke.sh` against a fresh deployment exits 0 and prints each step with its request ID.
- After restore, smoke passes and the ticket, comment, and notification counts equal the source's.

**Verification:** Deployment, migration, and restore runs are captured in `docs/evidence/m5/`.

### U17. Performance measurement and demo

**Goal:** Measured latency, query counts, time to usable content, and queue age are recorded honestly against the 300ms p95 target, along with a recorded demo.

**Requirements:** Success Criteria; KTD19.

**Dependencies:** U16.

**Files:** `performance/k6/list-detail.js`, `performance/README.md`, `backend/Api/Diagnostics/QueryCountInterceptor.cs`, `tests/e2e/specs/time-to-usable.spec.ts`, `docs/results/performance-<date>.md`, `docs/results/demo.md`.

**Approach:**
1. `seed --perf 10000` builds a fixed-seed dataset across both organizations.
2. k6 runs 20 virtual users against the list (with filters and paging) and detail endpoints, with a 1-minute warm-up, a 5-minute measurement, and 3 repetitions.
3. The run records the hardware, container caps, seed, request mix, cache state, build mode, duration, repetitions, dependency revisions, and raw sample files.
4. Queue age is sampled from the oldest pending work row during a run that mixes in comments.
5. If one query or render is diagnosed and improved, re-measure on the same workload and record before and after.
6. The demo is a Playwright video of the journey, linked from `docs/results/demo.md`.

**Test scenarios:**
- The query-count header is absent unless `Diagnostics:QueryCount` is on.
- The list endpoint's query count stays constant as page size changes (no N+1), asserted in an integration test.

**Verification:** The results file reports p50 and p95 for each endpoint, error and timeout counts, query counts, time to usable content, and queue age. It states plainly whether the target was met.

---

## Verification Contract

| Gate | Command (from repo root) | Proves |
|---|---|---|
| Toolchain | `docker compose run --rm dev dotnet --info` and `... dev node --version` | KTD1 pins |
| Backend unit | `docker compose run --rm dev dotnet test tests/unit/Backend.UnitTests` | Status, limits, cursor, recipient rules |
| Backend integration | `docker compose up -d db && docker compose run --rm dev dotnet test tests/integration/Backend.IntegrationTests` | Isolation, idempotency, concurrency, worker, migrations |
| Frontend unit | `docker compose run --rm dev npm --prefix frontend run test -- --run` | Client, drafts, conflict, forms |
| Typecheck and lint | `docker compose run --rm dev npm --prefix frontend run lint` and `... run typecheck` | Frontend hygiene |
| Pending model changes | `docker compose run --rm dev dotnet ef migrations has-pending-model-changes --project backend/Persistence` | Schema and model agree |
| Browser and accessibility | `docker compose --profile e2e up -d app app-short-session && docker compose --profile e2e run --rm e2e npx playwright test` | F1–F4 journeys, AE1, AE4, a11y |
| Full pipeline | `scripts/ci.sh` | R28 end to end |
| Smoke | `deploy/smoke.sh <base-url>` | R27 deployment |
| Performance | `docker compose --profile perf run --rm k6 run performance/k6/list-detail.js` | Success Criteria |

Every milestone saves its gate output under `docs/evidence/m<N>/`, with the date, image digests, and pass, fail, or pending status. A check that did not run is recorded as pending with the reason.

## Definition of Done

- Each milestone's exit statement above is met, with saved evidence, before the next milestone starts.
- Every row of the source test matrix maps to a passing test or a recorded pending item. Every release checklist item is ticked with an evidence link or marked pending with its reason (hosted CI and registry push are pending by design).
- `docs/` lists implemented capabilities and deferred decisions separately, including the autonomous team-lead decisions above.
- Configuration examples contain no secrets, and every failure path returns a request ID.
- No dead or experimental code from abandoned approaches is left in the diff. Test-only hooks are off unless enabled in test configuration.
- `scripts/sync-docs.sh JH workflow-management-app` has been run and `JH/STATUS.md` updated after each milestone.
