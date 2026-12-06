#!/usr/bin/env bash
# Backs up a local deployment's database (U16, R27): pg_dump -Fc into the git-ignored backups/ directory.
#   deploy/backup.sh [compose project, default jh-wma-deploy]
# The dump holds password hashes, sessions and Data Protection keys: it is written owner-only and must never be
# committed or attached to evidence. Evidence records only the path, size and checksum this prints.
# Also writes <dump>.counts (row counts, no data, taken in the same snapshot as the dump) for deploy/restore.sh to
# compare against.
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

PROJECT="${1:-$DEPLOY_PROJECT}"
DB="$(docker ps -q --filter label=jobs.team=jh --filter "label=com.docker.compose.project=$PROJECT" --filter label=com.docker.compose.service=db)"
[ -n "$DB" ] || { echo "no running db for project $PROJECT" >&2; exit 1; }

umask 077
mkdir -p backups
DUMP="backups/$PROJECT-$(date -u +%Y%m%dT%H%M%SZ).dump"
# The counts and the dump must describe the same moment: hold a REPEATABLE READ transaction open, take the counts in
# it, export its snapshot, and dump from that snapshot.
coproc SNAPSHOT_TX { docker exec -i "$DB" psql -U postgres -d workflow -Atq -v ON_ERROR_STOP=1; }
echo "BEGIN ISOLATION LEVEL REPEATABLE READ; SELECT pg_export_snapshot();" >&"${SNAPSHOT_TX[1]}"
read -r -t 30 SNAPSHOT <&"${SNAPSHOT_TX[0]}" || { echo "could not export a snapshot" >&2; exit 1; }
cat deploy/counts.sql >&"${SNAPSHOT_TX[1]}"
read -r -t 30 COUNTS <&"${SNAPSHOT_TX[0]}" || { echo "could not count in the snapshot" >&2; exit 1; }
docker exec "$DB" pg_dump -U postgres -Fc --snapshot="$SNAPSHOT" workflow > "$DUMP"
echo "COMMIT;" >&"${SNAPSHOT_TX[1]}"
eval "exec ${SNAPSHOT_TX[1]}>&-"
wait "$SNAPSHOT_TX_PID"
echo "$COUNTS" > "$DUMP.counts"

echo "dump:     $DUMP"
echo "size:     $(stat -c %s "$DUMP") bytes"
echo "sha256:   $(sha256sum "$DUMP" | cut -d' ' -f1)"
echo "counts:   $(cat "$DUMP.counts")"
