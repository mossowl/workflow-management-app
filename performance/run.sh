#!/usr/bin/env bash
# Performance measurement (U17, KTD19). Run on the host from the repo root, with the development and other JH stacks
# stopped so the caps below are the only load on the machine's JH share:
#   WMA_TAG=<version>-<sha> performance/run.sh [repetitions, default 3]
# Deploys the versioned image as its own project (jh-wma-perf) with query counting on, seeds 10,000 tickets with
# seed --perf, then runs k6 (1 minute warm-up, 5 minutes measured, 20 sessions) once per repetition, sampling the
# notification queue age every 2 s. Raw outputs and the environment go to performance/results/<UTC run id>/.
# The project is removed at the end (PERF_KEEP=1 keeps it).
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

: "${WMA_TAG:?set WMA_TAG to the versioned image tag}"
REPS="${1:-3}"
TICKETS="${PERF_TICKETS:-10000}"
PROJECT=$PERF_PROJECT
PORT=$PERF_PORT
# The measurement phases; list-detail.js takes them from here.
WARMUP="${WARMUP:-1m}"
DURATION="${DURATION:-5m}"
RUN="$(date -u +%Y%m%dT%H%M%SZ)"
OUT="performance/results/$RUN"
mkdir -p "$OUT"

seconds() { local v=$1; case "$v" in *m) echo $(( ${v%m} * 60 ));; *s) echo "${v%s}";; *) echo "$v";; esac; }
log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*" | tee -a "$OUT/run.log"; }
perf() { WMA_PORT="$PORT" WMA_SUBNET="$PERF_SUBNET" WMA_QUERY_COUNT=true docker compose -p "$PROJECT" -f deploy/compose.deploy.yaml --env-file deploy/.env "$@"; }
cleanup() { [ "${PERF_KEEP:-0}" = 1 ] || perf --profile perf down -v >/dev/null 2>&1 || true; }
trap cleanup EXIT

if docker ps -q --filter label=jobs.team=jh --filter "label=com.docker.compose.project=$PROJECT" | grep -q .; then
  log "another performance run ($PROJECT) is active; aborting"; exit 1
fi

log "deploying workflow-management-app:$WMA_TAG as $PROJECT (fresh volume, query counting on)"
perf --profile perf down -v >/dev/null 2>&1 || true
perf up -d --wait >/dev/null 2>&1 || { perf logs; exit 1; }
DB="$(perf ps -q db)"
sql() { docker exec "$DB" psql -U postgres -d workflow -Atq -c "$1"; }

started=$SECONDS
perf run --rm -T app seed --perf "$TICKETS" | tee -a "$OUT/run.log"
log "seed --perf $TICKETS took $((SECONDS - started)) s"
docker exec "$DB" psql -U postgres -d workflow -Atq -c "ANALYZE" >/dev/null

{
  echo "run: $RUN"
  echo "image: workflow-management-app:$WMA_TAG $(docker image inspect "workflow-management-app:$WMA_TAG" --format '{{.Id}}')"
  echo "git commit: $(git rev-parse HEAD) (working tree $( [ -z "$(git status --porcelain)" ] && echo clean || echo dirty))"
  echo "build mode: Release (runtime image), frontend production build"
  echo "host: $(uname -sr); $(nproc) CPUs; $(grep -m1 'model name' /proc/cpuinfo | cut -d: -f2 | sed 's/^ //'); $(awk '/MemTotal/ {printf "%.1f GiB RAM", $2/1048576}' /proc/meminfo)"
  echo "docker: $(docker --version); $(docker compose version)"
  echo "k6: $(perf --profile perf run --rm -T k6 version 2>/dev/null | head -1)"
  echo "caps as Docker applied them (NanoCpus, Memory and MemorySwap in bytes; MemorySwap = Memory means no swap):"
  docker inspect $(perf ps -q) --format '  {{.Name}} cpus={{.HostConfig.NanoCpus}} mem={{.HostConfig.Memory}} memswap={{.HostConfig.MemorySwap}}'
  # k6 runs only during each repetition, so its caps come from the rendered compose file (and the footprint
  # snapshots below see the running container).
  echo "  $(perf --profile perf config --format json | jh_run 0.25 128m -i "$NODE_IMAGE" node -e '
    const s = JSON.parse(require("fs").readFileSync(0, "utf8")).services.k6;
    console.log(`k6 (rendered compose) cpus=${s.cpus} mem=${s.mem_limit} memswap=${s.memswap_limit}`);')"
  echo "dataset: seed --perf $TICKETS (fixed seed); rows: $(docker exec -i "$DB" psql -U postgres -d workflow -Atq < deploy/counts.sql)"
  echo "request mix per session iteration: list, list page 2 (cursor), list filtered by status, detail; then 1 s pause"
  echo "plus 1 comment/s from Ada during the measurement (notification work for the queue-age sample)"
  echo "warm-up 1 min, measurement 5 min, 20 sessions, $REPS repetitions; cache warm after warm-up; TLS through the proxy"
} > "$OUT/environment.txt"
cat "$OUT/environment.txt" >> "$OUT/run.log"
# Results taken while a service swaps past its cap would mislead: refuse to measure unless swap equals memory.
while read -r name memory swap; do
  [ "$swap" = "$memory" ] || { log "$name can swap past its memory cap; aborting"; exit 1; }
done < <(docker inspect $(perf ps -q) --format '{{.Name}} {{.HostConfig.Memory}} {{.HostConfig.MemorySwap}}')

for rep in $(seq 1 "$REPS"); do
  REP_DIR="$OUT/rep$rep"
  mkdir -p "$REP_DIR"
  log "repetition $rep: k6 starting"
  # Queue age: the oldest pending notification work row, sampled every 2 s while k6 runs.
  (
    echo "utc,pending,oldest_pending_age_s"
    while :; do
      echo "$(date -u +%H:%M:%S),$(sql "SELECT count(*) || ',' || coalesce(round(extract(epoch FROM now() - min(created_at))::numeric, 3)::text, '') FROM notification_work WHERE state = 'pending'")"
      sleep 2
    done
  ) > "$REP_DIR/queue-age.csv" &
  sampler=$!
  # The track budget, judged on the running stack while k6 runs. Recorded, not enforced here: a measurement over
  # budget is reported as such (docs/results).
  # Two snapshots: after warm-up starts, and 10 s before the end, while k6 still runs (its cgroup, and so its
  # memory.events, are gone once it exits). Together they cover limit hits for the whole repetition.
  footprint_snapshot 30 "$REP_DIR/footprint.txt"
  footprint_snapshot "$(( $(seconds "$WARMUP") + $(seconds "$DURATION") - 10 ))" "$REP_DIR/footprint-end.txt"
  footprint_end=$!
  perf --profile perf run --rm -T -e OUT_DIR="/perf/results/$RUN/rep$rep" -e WARMUP="$WARMUP" -e DURATION="$DURATION" k6 \
    run --out "csv=/perf/results/$RUN/rep$rep/raw.csv.gz" /perf/k6/list-detail.js > "$REP_DIR/k6.log" 2>&1 || {
    kill "$sampler"; log "repetition $rep: k6 failed (see $REP_DIR/k6.log)"; exit 1; }
  kill "$sampler"; wait "$sampler" 2>/dev/null || true
  wait "$footprint_end" || true
  log "repetition $rep: done; footprint: $(tail -1 "$REP_DIR/footprint-end.txt")"
  sed -n '/^endpoint/,/^$/p' "$REP_DIR/k6.log" | tee -a "$OUT/run.log"
done

# Time to usable content: Playwright (the browser suite's pinned image) in the proxy's network namespace, so the
# browser reaches https://localhost:8443 like a local user. 10 samples per width, after the k6 runs.
log "time to usable content: 10 samples at 1280 and 375 px"
PROXY="$(perf ps -q proxy)"
footprint_snapshot 3 "$OUT/time-to-usable-footprint.txt"
jh_run 1 2g --network "container:$PROXY" -v "$PWD:/workspace" -w /workspace/tests/e2e \
  -e HOME=/tmp -e NODE_PATH=/workspace/tests/e2e/node_modules -e BASE_URL=https://localhost:8443 \
  -e TTU_OUT="/workspace/$OUT/time-to-usable" -e TTU_SAMPLES=10 \
  mcr.microsoft.com/playwright:v1.64.0-noble@sha256:06a9939e57531807f8d5fd76ce44b53165ffb7d7501d87ab10e285c20b1e971f \
  npx playwright test specs/time-to-usable.spec.ts --reporter=line --output "/tmp/ttu-results" > "$OUT/time-to-usable.log" 2>&1 \
  || { log "time to usable: failed (see $OUT/time-to-usable.log)"; exit 1; }
cat "$OUT"/time-to-usable-*.json >> "$OUT/run.log"

log "measurement complete: $OUT"
