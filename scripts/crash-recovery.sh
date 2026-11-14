#!/usr/bin/env bash
# Crash recovery check for the notification worker (U13, F5, R22). Run on the host from the repo root:
#   scripts/crash-recovery.sh [rows]
# It needs the Docker socket, which containers do not get, so it cannot run inside dev or e2e.
#
# Steps: stop every other worker on the shared database, seed N pending work rows, start the app, kill it
# (SIGKILL) mid-run while it holds claims, start it again, wait for the backlog to drain (killed claims expire after
# 60 s), then assert exactly one notification per (event, recipient), nothing failed, at least one killed claim taken
# over, and the ticket rows unchanged. It leaves the marker tickets behind; reset the database afterwards.
set -euo pipefail
cd "$(dirname "$0")/.."

ROWS="${1:-2000}"
MARKER="crash-recovery $(date -u +%Y%m%dT%H%M%SZ)"

log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*"; }
sql() { docker compose exec -T db psql -U postgres -d workflow -v ON_ERROR_STOP=1 -Atq -c "$1"; }

# One stack, one driver: a browser run resets the database under us (docs/solutions, one Playwright runner).
if docker ps -q --filter label=jobs.team=jh --filter label=com.docker.compose.service=e2e | grep -q .; then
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

# Kill only while the app holds claims, so the restart must take expired claims over. A kill can land between
# batches; then start again and retry, up to five times.
for try in 1 2 3 4 5; do
  log "starting the app (try $try); it begins draining at once"
  docker compose up -d app >/dev/null
  target=$(( $(sql "SELECT count(*) $SCOPE AND w.state = 'done'") + ROWS / 10 ))
  deadline=$((SECONDS + 120))
  until [ "$(sql "SELECT count(*) $SCOPE AND w.state = 'done'")" -ge "$target" ] \
    && [ "$(sql "SELECT count(*) $SCOPE AND w.state = 'claimed'")" -gt 0 ]; do
    [ $SECONDS -lt $deadline ] || { log "worker made no progress"; exit 1; }
    sleep 0.2
  done
  docker compose kill app >/dev/null
  log "killed the app mid-run: $(states)"
  if [ "$(sql "SELECT count(*) $SCOPE AND w.state = 'pending'")" -eq 0 ]; then
    log "the backlog finished before the kill; rerun with more rows" >&2
    exit 1
  fi
  [ "$(sql "SELECT count(*) $SCOPE AND w.state = 'claimed'")" -gt 0 ] && break
  [ "$try" -lt 5 ] || { log "no kill landed while claims were held" >&2; exit 1; }
done

log "restarting the app"
docker compose up -d --wait app >/dev/null
deadline=$((SECONDS + 240))
until [ "$(sql "SELECT count(*) $SCOPE AND w.state IN ('pending', 'claimed')")" -eq 0 ]; do
  [ $SECONDS -lt $deadline ] || { log "backlog did not drain: $(states)"; exit 1; }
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
[ "$notifications" -eq "$ROWS" ] && [ "$distinct" -eq "$ROWS" ] && [ "$failed" -eq 0 ] && [ "$reclaimed" -gt 0 ] \
  && [ "$tickets_before" = "$tickets_after" ] || {
  log "FAIL"
  exit 1
}
log "PASS: exactly one notification per (event, recipient); killed claims were taken over; tickets unchanged"
