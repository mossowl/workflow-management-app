#!/usr/bin/env bash
# Backs up a local deployment's database (U16, R27): pg_dump -Fc into the git-ignored backups/ directory.
#   deploy/backup.sh [compose project, default jh-wma-deploy]
# The dump holds password hashes, sessions and Data Protection keys: it is written owner-only and must never be
# committed or attached to evidence. Evidence records only the path, size and checksum this prints.
# Also writes <dump>.counts (row counts, no data) for deploy/restore.sh to compare against.
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

PROJECT="${1:-$DEPLOY_PROJECT}"
DB="$(docker ps -q --filter label=jobs.team=jh --filter "label=com.docker.compose.project=$PROJECT" --filter label=com.docker.compose.service=db)"
[ -n "$DB" ] || { echo "no running db for project $PROJECT" >&2; exit 1; }

umask 077
mkdir -p backups
DUMP="backups/$PROJECT-$(date -u +%Y%m%dT%H%M%SZ).dump"
docker exec "$DB" pg_dump -U postgres -Fc workflow > "$DUMP"
docker exec -i "$DB" psql -U postgres -d workflow -Atq < deploy/counts.sql > "$DUMP.counts"

echo "dump:     $DUMP"
echo "size:     $(stat -c %s "$DUMP") bytes"
echo "sha256:   $(sha256sum "$DUMP" | cut -d' ' -f1)"
echo "counts:   $(cat "$DUMP.counts")"
