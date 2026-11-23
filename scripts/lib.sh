# Shared by the host scripts (sourced, not run).

# The pinned Node image: the same pin as the Dockerfile's node stage.
NODE_IMAGE="node:24.21.0-bookworm-slim@sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20"

# jh_run <cpus> <memory> <docker run arguments...>: a throwaway container, labeled for the JH track, run as the host
# user, with CPU and memory caps and swap equal to memory (Projects/CLAUDE.md).
jh_run() {
  local cpus=$1 memory=$2
  shift 2
  docker run --rm --label jobs.team=jh --label jobs.repo=workflow-management-app \
    --cpus "$cpus" --memory "$memory" --memory-swap "$memory" --user "$(id -u):$(id -g)" "$@"
}

# The deployment-shaped stacks (deploy/compose.deploy.yaml): compose project and the proxy's port on 127.0.0.1.
DEPLOY_PROJECT=jh-wma-deploy DEPLOY_PORT=8443
RESTORE_PROJECT=jh-wma-restore RESTORE_PORT=8444
CI_DEPLOY_PROJECT=jh-wma-ci-deploy CI_DEPLOY_PORT=8445
PERF_PROJECT=jh-wma-perf PERF_PORT=8446

# One browser-test runner at a time on the shared e2e database
# (docs/solutions/workflow-issues/one-playwright-runner-at-a-time-on-the-shared-e2e-database.md).
e2e_runner_active() { docker ps -q --filter label=jobs.team=jh --filter label=com.docker.compose.service=e2e | grep -q .; }

# footprint_snapshot <delay in s> <file>: in the background, judge the running JH stack after the delay
# (scripts/check-compose.sh --running). $! is its PID.
footprint_snapshot() { (sleep "$1"; scripts/check-compose.sh --running) > "$2" 2>&1 & }
