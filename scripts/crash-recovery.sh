#!/usr/bin/env bash
# Crash recovery check for the notification worker (U13, F5, R22). Run on the host from the repo root:
#   scripts/crash-recovery.sh [rows]
# It needs the Docker socket, which containers do not get, so it cannot run inside dev or e2e.
#
# Steps: stop every other worker on the shared database, seed N pending work rows, start the app, kill it
# (SIGKILL) mid-run while it holds claims, start it again, wait for the backlog to drain (killed claims expire after
# 60 s), then assert exactly one notification per (event, recipient), nothing failed, exactly the claims held at the
# kill taken over (attempts > 1 on those and no others), and the ticket rows unchanged. It leaves the marker tickets behind; reset the database afterwards.
#
# At the kill it also checks that one worker held at most one batch of claims (BATCH, the worker's BatchSize). On any
# failure it saves diagnostics to $CRASH_DIAG_DIR (default .diagnostics/crash-recovery-<UTC time>/, git-ignored):
# the work rows grouped by state, attempts and claim, the last rows the worker touched, the app's logs (all of them,
# and the warning and error lines), and the database's sessions.
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

ROWS="${1:-2000}"
BATCH=20 # NotificationOptions.BatchSize default
RUN_ID="$(date -u +%Y%m%dT%H%M%SZ)"
MARKER="crash-recovery $RUN_ID"
DIAG="${CRASH_DIAG_DIR:-.diagnostics/crash-recovery-$RUN_ID}"

log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*"; }
sql() { docker compose exec -T db psql -U postgres -d workflow -v ON_ERROR_STOP=1 -Atq -c "$1"; }

# One stack, one driver: a browser run resets the database under us (docs/solutions, one Playwright runner).
if e2e_runner_active; then
  log "another JH e2e run is active; aborting" >&2
  exit 1
fi
# Only the app under test may run a worker against this database.
docker compose --profile e2e stop app-e2e app-short-session >/dev/null 2>&1 || true

log "starting db and migrating"
docker compose up -d --wait db >/dev/null
docker compose run --rm -T migrate >/dev/null
docker compose stop app >/dev/null 2>&1 || true
docker compose run --rm -T app seed >/dev/null

log "seeding $ROWS pending work rows (marker: $MARKER)"
sql "
WITH t AS (
  INSERT INTO tickets (id, org_id, title, description, status, assignee_id, created_by_id, version, created_at, updated_at)
  SELECT gen_random_uuid(), '0199a000-0000-7000-8000-000000000001', '$MARKER #' || n, '', 'open', NULL,
         '0199a000-0000-7000-8000-000000000101', 1, now(), now()
  FROM generate_series(1, $ROWS) AS n RETURNING id
), e AS (
  INSERT INTO activity_events (id, org_id, ticket_id, actor_id, kind, payload, created_at)
  SELECT gen_random_uuid(), '0199a000-0000-7000-8000-000000000001', t.id, '0199a000-0000-7000-8000-000000000101', 'assigned',
         jsonb_build_object('assigneeId', '0199a000-0000-7000-8000-000000000102'), now()
  FROM t RETURNING id
)
INSERT INTO notification_work (id, org_id, event_id, recipient_id, state, attempts, next_attempt_at, created_at, updated_at)
SELECT gen_random_uuid(), '0199a000-0000-7000-8000-000000000001', e.id, '0199a000-0000-7000-8000-000000000102',
       'pending', 0, now(), now(), now()
FROM e;"

SCOPE="FROM notification_work w JOIN activity_events e ON e.id = w.event_id JOIN tickets t ON t.id = e.ticket_id WHERE t.title LIKE '$MARKER #%'"
TICKETS="SELECT md5(string_agg(t::text, ',' ORDER BY t.id)) FROM tickets t WHERE t.title LIKE '$MARKER #%'"
tickets_before="$(sql "$TICKETS")"
states() { sql "SELECT string_agg(state || '=' || n, ' ' ORDER BY state) FROM (SELECT w.state, count(*) n $SCOPE GROUP BY w.state) s"; }

# Saves what is needed to explain a failure without rerunning it.
diagnose() {
  mkdir -p "$DIAG"
  sql "SELECT w.state, w.attempts,
              CASE WHEN w.claimed_until IS NULL THEN 'no claim' WHEN w.claimed_until < now() THEN 'claim expired' ELSE 'claim live' END,
              count(*), min(w.updated_at), max(w.updated_at)
       $SCOPE GROUP BY 1, 2, 3 ORDER BY 1, 2, 3" > "$DIAG/work-by-state.txt" 2>&1 || true
  sql "SELECT w.updated_at, w.state, w.attempts, w.claimed_until, w.claim_token, w.last_error
       $SCOPE ORDER BY w.updated_at DESC LIMIT 60" > "$DIAG/work-last-touched.txt" 2>&1 || true
  sql "SELECT now(), pid, usename, state, wait_event_type, wait_event, now() - xact_start, left(query, 200)
       FROM pg_stat_activity WHERE datname = 'workflow' ORDER BY xact_start" > "$DIAG/db-sessions.txt" 2>&1 || true
  docker compose logs --no-color --timestamps app > "$DIAG/app.log" 2>&1 || true
  grep -E '"LogLevel":"(Warning|Error|Critical)"' "$DIAG/app.log" > "$DIAG/app-warnings.log" || true
  log "diagnostics saved in $DIAG ($(wc -l < "$DIAG/app-warnings.log") warning/error log lines)"
}
fail() { log "FAIL: $*" >&2; diagnose; exit 1; }

# Kill only while the app holds claims, so the restart must take expired claims over. A kill can land between
# batches; then start again and retry, up to five times.
for try in 1 2 3 4 5; do
  log "starting the app (try $try); it begins draining at once"
  docker compose up -d app >/dev/null
  target=$(( $(sql "SELECT count(*) $SCOPE AND w.state = 'done'") + ROWS / 10 ))
  deadline=$((SECONDS + 120))
  until [ "$(sql "SELECT count(*) $SCOPE AND w.state = 'done'")" -ge "$target" ] \
    && [ "$(sql "SELECT count(*) $SCOPE AND w.state = 'claimed'")" -gt 0 ]; do
    [ $SECONDS -lt $deadline ] || fail "worker made no progress: $(states)"
    sleep 0.2
  done
  docker compose kill app >/dev/null
  log "killed the app mid-run: $(states)"
  claimed="$(sql "SELECT count(*) $SCOPE AND w.state = 'claimed'")"
  pending="$(sql "SELECT count(*) $SCOPE AND w.state = 'pending'")"
  # One worker claims one batch, completes or releases each item, then claims the next: more claims than a batch
  # means items were claimed and left unfinished.
  [ "$claimed" -le "$BATCH" ] || fail "claimed but not done: one worker held $claimed claims at the kill, more than one batch ($BATCH); $(states)"
  [ "$pending" -gt 0 ] || fail "nothing was pending at the kill, so the kill did not land mid-backlog ($(states)); rerun with more rows"
  kill_claimed=$claimed
  [ "$claimed" -gt 0 ] && break
  [ "$try" -lt 5 ] || fail "no kill landed while claims were held"
done

log "restarting the app"
docker compose up -d --wait app >/dev/null
deadline=$((SECONDS + 240))
until [ "$(sql "SELECT count(*) $SCOPE AND w.state IN ('pending', 'claimed')")" -eq 0 ]; do
  [ $SECONDS -lt $deadline ] || fail "backlog did not drain: $(states)"
  sleep 2
done
log "drained: $(states)"

notifications="$(sql "SELECT count(*) FROM notifications n JOIN tickets t ON t.id = n.ticket_id WHERE t.title LIKE '$MARKER #%'")"
distinct="$(sql "SELECT count(DISTINCT (n.event_id, n.recipient_id)) FROM notifications n JOIN tickets t ON t.id = n.ticket_id WHERE t.title LIKE '$MARKER #%'")"
failed="$(sql "SELECT count(*) $SCOPE AND w.state = 'failed'")"
reclaimed="$(sql "SELECT count(*) $SCOPE AND w.attempts > 1")"
tickets_after="$(sql "$TICKETS")"

log "rows=$ROWS notifications=$notifications distinct(event,recipient)=$distinct failed=$failed reclaimed(attempts>1)=$reclaimed"
log "tickets md5 before=$tickets_before after=$tickets_after"
# Exact, not a lower bound: the items claimed at the kill, and only those, needed a second attempt.
log "claims held at the kill=$kill_claimed, taken over after the restart=$reclaimed"
[ "$notifications" -eq "$ROWS" ] && [ "$distinct" -eq "$ROWS" ] && [ "$failed" -eq 0 ] && [ "$reclaimed" -eq "$kill_claimed" ] \
  && [ "$tickets_before" = "$tickets_after" ] || fail "delivery or ticket checks failed (see the two lines above)"
log "PASS: exactly one notification per (event, recipient); killed claims were taken over; tickets unchanged"
