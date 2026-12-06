# Runbook: notification work

In-app notifications are produced in two steps (KTD12):

1. A ticket assignment or a comment commits, in its own transaction, one `notification_work` row per recipient
   (R21: the new assignee; for comments, the assignee and the ticket's creator; never the actor).
2. The worker inside the app process claims due rows with `SKIP LOCKED`, rechecks that the recipient is still a
   member (R23), inserts the notification at most once per (event, recipient) (R22), and marks the row done.

Row states: `pending`, `claimed` (a worker holds it until `claimed_until`), `done`, `skipped` (the recipient left the
organization), and `failed` (5 attempts used; waits for an operator).

Behavior worth knowing:

- **Retries.** A failed attempt goes back to `pending` with backoff `min(2^attempts s, 5 min)`, ±20% jitter. After the
  5th attempt it becomes `failed`, keeping `last_error`.
- **Crashes.** If the process dies mid-item, the claim expires after 60 s and another pass reclaims the row. The
  notification insert is idempotent, so a crash after the insert but before completion still yields exactly one
  notification (`scripts/crash-recovery.sh` checks this).
- **Crash loops.** A row whose claim expired with all 5 attempts used becomes `failed` ("claim expired after max
  attempts") instead of being reclaimed forever.
- **Shutdown.** A graceful shutdown leaves its claims to expire. Nothing is lost.
- **Retention.** Finished rows (`done`, `skipped`) are not purged in this release. `failed` rows stay until they are
  replayed.

## Inspect

Run inside the app container. The commands use the app's configuration, and the image ships no `psql`:

```sh
docker compose exec app dotnet WorkflowApp.Api.dll notifications list --state failed
docker compose exec app dotnet WorkflowApp.Api.dll notifications list --state pending --org <org-id>
```

The output is tab-separated: id, state, attempts, next attempt, created, org, event, recipient, last error. The last
line gives the row count and the age of the oldest pending row (the backlog age).

What to look at:

- **Backlog age** growing while the app is healthy: the worker is not draining. Check the app logs for
  `Notification worker pass failed`.
- **Many `pending` rows with attempts > 1:** a recurring failure. `last_error` shows the latest one.
- **`failed` rows:** each needs a decision. Fix the cause first (the error is in `last_error` and in the app log
  line `Notification work {id} attempt {n} failed`), then replay.

## Replay

Replay is an operator action, not a tenant one (R24). It moves `failed` rows back to `pending` with attempts reset to
0 and `last_error` kept, and the next worker pass delivers them:

```sh
docker compose exec app dotnet WorkflowApp.Api.dll notifications replay --id <work-id>
docker compose exec app dotnet WorkflowApp.Api.dll notifications replay --all-failed --org <org-id>
docker compose exec app dotnet WorkflowApp.Api.dll notifications replay --all-failed
```

It prints `Replayed N`. Replaying a specific row that is not `failed` changes nothing and exits 1; a malformed `--id` or
`--org`, an unknown or repeated option, a value on `--all-failed`, or a stray argument changes nothing and exits 2 with the usage text. Options take
`--name value` or `--name=value`; only `--Section:Key=value` (a colon in the name) is a configuration override. Commands run in one
transaction with a 10-minute statement timeout, not the app's 30-second request bound, so `--all-failed` on a large
backlog can finish.

Replaying a row whose recipient has since left the organization is safe: the recheck marks it `skipped`.

## Crash-recovery check

`scripts/crash-recovery.sh [rows]` runs on the host, because it needs the Docker socket. It refuses to start while a
JH browser-test run is active, stops the other app instances that would also run workers, seeds `rows` pending items
(default 2000, so the kill lands mid-run), kills the app with SIGKILL, restarts it, waits for the backlog to drain,
and asserts exactly one notification per (event, recipient), no failed rows, and unchanged ticket rows.
