#!/usr/bin/env bash
# The local CI pipeline (U15, R28, KTD18). Run on the host from a clean checkout:
#   scripts/ci.sh
# Steps, in order: check the compose caps (scripts/check-compose.sh), check that committed performance summaries
# match their raw outputs (performance/summarize.sh --check), build images, restore, lint and typecheck, unit tests (backend and Vitest), integration tests,
# migration checks, the versioned runtime image, browser and accessibility tests, crash recovery, and a smoke test
# against a fresh deployment of the versioned image. Each step's output goes to $CI_LOG_DIR/<nn>-<step>.log
# (default .ci-logs/<short sha>, git-ignored); the run stops at the first failing step.
#
# It runs as its own compose projects (jh-wma-ci, jh-wma-ci-deploy) with fresh volumes, so it neither reuses nor
# disturbs the development stack, and removes them when it ends (CI_KEEP=1 keeps them for debugging). The versioned
# images workflow-management-app[-migrator]:<VERSION>-<short sha> are kept.
# Needs only Docker and git on the host. .github/workflows/ci.yml runs this script; it is committed, never executed.
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

# Logs go to a git-ignored directory, so a run never dirties the tree it tests. CI_PROMOTE=1 copies a passing run's
# logs to docs/evidence/m5/ci-<short sha>/ for committing as evidence.
LOG_DIR="${CI_LOG_DIR:-.ci-logs/$(git rev-parse --short=7 HEAD)}"
export COMPOSE_PROJECT_NAME=jh-wma-ci
export APP_PORT=8281          # the ci project's own app port, clear of the development stack's 8280

log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*"; }
die() { log "$*" >&2; exit 1; }

# A version tag must name a commit: refuse uncommitted changes.
[ -z "$(git status --porcelain)" ] || die "the working tree has uncommitted changes; commit or stash them first"
VERSION="$(tr -d '[:space:]' < VERSION)"
SHA="$(git rev-parse --short=12 HEAD)"
TAG="$VERSION-$SHA"

# One driver per shared stack (docs/solutions/workflow-issues/one-playwright-runner-at-a-time-on-the-shared-e2e-database.md).
if e2e_runner_active; then
  die "another JH e2e run is active; aborting"
fi
if docker ps -q --filter label=jobs.team=jh --filter "label=com.docker.compose.project=$COMPOSE_PROJECT_NAME" | grep -q .; then
  die "another CI run ($COMPOSE_PROJECT_NAME) is active; aborting"
fi

# A clean clone has no credentials: generate throwaway ones (git-ignored, owner-only).
random_hex() { od -An -N16 -tx1 /dev/urandom | tr -d ' \n'; }
new_env() {
  local file=$1 port_line=$2
  [ -f "$file" ] && return
  (umask 077; {
    echo "POSTGRES_PASSWORD=$(random_hex)"
    echo "MIGRATOR_DB_PASSWORD=$(random_hex)"
    echo "APP_DB_PASSWORD=$(random_hex)"
    echo "$port_line"
  } > "$file")
  log "generated $file with throwaway credentials"
}
new_env .env "APP_PORT=$APP_PORT"
new_env deploy/.env "WMA_PORT=$CI_DEPLOY_PORT"

deploy() { WMA_TAG="$TAG" WMA_PORT="$CI_DEPLOY_PORT" WMA_SUBNET="$CI_DEPLOY_SUBNET" docker compose -p "$CI_DEPLOY_PROJECT" -f deploy/compose.deploy.yaml --env-file deploy/.env "$@"; }
cleanup() {
  local status=$?
  if [ "${CI_KEEP:-0}" != 1 ]; then
    docker compose --profile e2e down -v >/dev/null 2>&1 || true
    deploy down -v >/dev/null 2>&1 || true
  fi
  [ $status -eq 0 ] || log "CI FAILED (status $status); logs in $LOG_DIR"
}
trap cleanup EXIT

mkdir -p "$LOG_DIR"
rm -f "$LOG_DIR"/*.log
SUMMARY="$LOG_DIR/summary.txt"
{
  echo "commit: $(git rev-parse HEAD)"
  echo "tag: $TAG"
  echo "started: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "host: $(uname -sr), $(nproc) CPUs; $(docker --version); $(docker compose version)"
} > "$SUMMARY"

n=0
step() {
  local name=$1; shift
  n=$((n + 1))
  local file
  file="$LOG_DIR/$(printf '%02d' $n)-$name.log"
  local started=$SECONDS
  log "step $n: $name"
  local rc
  # Not `if "$@"`: errexit would be off inside the step and a failing command masked by the last one (lib.sh).
  set +e
  run_step "$file" "$@"
  rc=$?
  set -e
  if [ "$rc" -eq 0 ]; then
    echo "step $(printf '%02d' $n) $name: passed in $((SECONDS - started)) s" >> "$SUMMARY"
  else
    echo "step $(printf '%02d' $n) $name: FAILED after $((SECONDS - started)) s (see $file)" >> "$SUMMARY"
    tail -n 30 "$file" >&2
    die "step $name failed"
  fi
}

dev() { docker compose run --rm -T dev bash -c "$1"; }

# Tests of the scripts' own logic: the step runner (a failing command fails its step) and the smoke client's
# per-user cookie jar.
script_tests() {
  bash tests/scripts/run-step.test.sh
  jh_run 0.5 256m -v "$PWD/deploy/cookie-jar.mjs:/t/cookie-jar.mjs:ro" -v "$PWD/deploy/cookie-jar.test.mjs:/t/cookie-jar.test.mjs:ro" \
    "$NODE_IMAGE" node --test /t/cookie-jar.test.mjs
}

build_images() { docker compose build dev migrate app; }
restore() { dev 'dotnet restore WorkflowApp.sln --locked-mode && npm --prefix frontend ci --no-audit --no-fund'; }
lint_typecheck() { dev 'npm --prefix frontend run lint && npm --prefix frontend run typecheck && dotnet build WorkflowApp.sln -warnaserror --no-restore'; }
# The lint-typecheck step built everything with warnings as errors; the test steps reuse that build.
unit_tests() { dev 'dotnet test tests/unit/Backend.UnitTests --no-build && npm --prefix frontend run test -- --run'; }
integration_tests() { docker compose up -d --wait db && dev 'dotnet test tests/integration/Backend.IntegrationTests --no-build'; }
migration_checks() {
  # The prior-schema round trip (M2Baseline to head) runs in the integration step (Migrations/PriorSchemaTests).
  dev 'dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/Persistence'
}
versioned_image() {
  docker tag jh-workflow-management-app:local "workflow-management-app:$TAG"
  docker tag jh-workflow-management-app-migrator:local "workflow-management-app-migrator:$TAG"
  docker image ls --format '{{.Repository}}:{{.Tag}} {{.ID}} {{.Size}}' | grep -E "^workflow-management-app(-migrator)?:$TAG "
}
browser_tests() {
  # Checked again here: the steps before this one take minutes.
  if e2e_runner_active; then echo "another JH e2e run is active"; return 1; fi
  rm -rf tests/e2e/test-results
  docker compose --profile e2e up -d --wait app-e2e app-short-session
  # The heaviest moment of the run: the whole JH stack's caps must stay within the track budget (checked once the
  # runner is up; the result is in this step's log and fails the step).
  footprint_snapshot 30 "$LOG_DIR/browser-footprint.txt"
  local footprint=$!
  docker compose --profile e2e run --rm -T e2e
  wait "$footprint" || { cat "$LOG_DIR/browser-footprint.txt"; return 1; }
  cat "$LOG_DIR/browser-footprint.txt"
  docker compose --profile e2e stop app-e2e app-short-session
}
crash_recovery() { CRASH_DIAG_DIR="$LOG_DIR/crash-recovery-diagnostics" scripts/crash-recovery.sh; }
smoke_fresh_deployment() {
  deploy down -v
  deploy up -d --wait
  deploy run --rm -T app seed
  deploy/smoke.sh "https://127.0.0.1:$CI_DEPLOY_PORT"
  deploy down -v
}

step compose-check scripts/check-compose.sh
step generated-evidence performance/summarize.sh --check
step script-tests script_tests
step build-images build_images
step restore restore
step lint-typecheck lint_typecheck
step unit-tests unit_tests
step integration-tests integration_tests
step migration-checks migration_checks
step versioned-image versioned_image
step browser-and-accessibility browser_tests
step crash-recovery crash_recovery
step smoke-fresh-deployment smoke_fresh_deployment

{
  echo "finished: $(date -u +%Y-%m-%dT%H:%M:%SZ)"
  docker image ls --format '{{.Repository}}:{{.Tag}} {{.ID}} {{.Size}}' | grep -E "^workflow-management-app(-migrator)?:$TAG "
  echo "result: PASS"
} >> "$SUMMARY"
if [ "${CI_PROMOTE:-0}" = 1 ]; then
  PROMOTED="docs/evidence/m5/ci-$(git rev-parse --short=7 HEAD)"
  rm -rf "${PROMOTED:?}"
  cp -r "$LOG_DIR" "$PROMOTED"
  log "logs promoted to $PROMOTED"
fi
log "CI PASS: workflow-management-app:$TAG"
