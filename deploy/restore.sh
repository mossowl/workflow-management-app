#!/usr/bin/env bash
# Restores a backup into a separate, clean environment and proves it works (U16, R27): a fresh compose project
# (default jh-wma-restore, its own network and volume), pg_restore, migrate (nothing pending), start, compare the
# record counts with the backup's, then run the smoke test against it.
#   WMA_TAG=<version>-<sha> deploy/restore.sh backups/<dump> [project, default jh-wma-restore] [port, default 8444]
# The project is recreated from nothing: its containers and volume are removed first. It is left running for
# inspection; remove it with: docker compose -p <project> -f deploy/compose.deploy.yaml --env-file deploy/.env down -v
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

DUMP="${1:?usage: deploy/restore.sh <dump> [project] [port]}"
PROJECT="${2:-$RESTORE_PROJECT}"
PORT="${3:-$RESTORE_PORT}"
: "${WMA_TAG:?set WMA_TAG to the versioned image tag}"
[ -f "$DUMP" ] && [ -f "$DUMP.counts" ] || { echo "missing $DUMP or $DUMP.counts" >&2; exit 1; }
[ "$PROJECT" != "$DEPLOY_PROJECT" ] || { echo "refusing to restore over the deployment itself" >&2; exit 1; }

log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*"; }
compose() { WMA_PORT="$PORT" WMA_SUBNET="$RESTORE_SUBNET" docker compose -p "$PROJECT" -f deploy/compose.deploy.yaml --env-file deploy/.env "$@"; }

log "recreating $PROJECT from nothing"
compose down -v >/dev/null 2>&1 || true
compose up -d --wait db >/dev/null 2>&1 || { compose logs db; exit 1; }
DB="$(compose ps -q db)"

log "restoring $DUMP ($(stat -c %s "$DUMP") bytes, sha256 $(sha256sum "$DUMP" | cut -d' ' -f1))"
docker exec -i "$DB" pg_restore -U postgres -d workflow --exit-on-error < "$DUMP"

# Database privileges are not in the dump, and the migration that revokes TEMPORARY has already run in the source;
# re-apply it and check it (decision 0005).
docker exec "$DB" psql -U postgres -d workflow -v ON_ERROR_STOP=1 -Atq -c "REVOKE TEMPORARY ON DATABASE workflow FROM PUBLIC"
[ "$(docker exec "$DB" psql -U postgres -d workflow -Atq -c "SELECT has_database_privilege('wma_app', 'workflow', 'TEMP')")" = f ] \
  || { log "FAIL: wma_app can still create temporary objects in the restored database"; exit 1; }
log "restored database: TEMPORARY revoked from PUBLIC (wma_app has no TEMP)"

# Counts before anything starts: once the app runs, its worker may deliver pending notifications.
restored="$(docker exec -i "$DB" psql -U postgres -d workflow -Atq < deploy/counts.sql)"
log "backup counts:   $(cat "$DUMP.counts")"
log "restored counts: $restored"
[ "$restored" = "$(cat "$DUMP.counts")" ] || { log "FAIL: counts differ"; exit 1; }

log "migrating and starting the app"
compose up -d --wait >/dev/null 2>&1 || { compose logs; exit 1; }

log "smoke test against the restored environment"
deploy/smoke.sh "https://127.0.0.1:$PORT"
log "RESTORE PASS: counts match and the smoke test passed on $PROJECT"
