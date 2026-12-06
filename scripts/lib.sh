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

# The deployment-shaped stacks (deploy/compose.deploy.yaml): compose project, the proxy's port on 127.0.0.1, and the
# project's own subnet (the only network whose forwarded headers the app trusts). The subnets sit outside Docker's
# default address pools (172.17-31.0.0/16, 192.168.0.0/16): a fixed subnet inside them collides with networks Docker
# hands out a /16 at a time.
DEPLOY_PROJECT=jh-wma-deploy DEPLOY_PORT=8443 DEPLOY_SUBNET=10.231.10.0/24
RESTORE_PROJECT=jh-wma-restore RESTORE_PORT=8444 RESTORE_SUBNET=10.231.11.0/24
PERF_PROJECT=jh-wma-perf PERF_PORT=8446 PERF_SUBNET=10.231.12.0/24
CI_DEPLOY_PROJECT=jh-wma-ci-deploy CI_DEPLOY_PORT=8445 CI_DEPLOY_SUBNET=10.231.13.0/24

# One browser-test runner at a time on the shared e2e database
# (docs/solutions/workflow-issues/one-playwright-runner-at-a-time-on-the-shared-e2e-database.md).
e2e_runner_active() { docker ps -q --filter label=jobs.team=jh --filter label=com.docker.compose.service=e2e | grep -q .; }

# footprint_snapshot <delay in s> <file>: in the background, judge the running JH stack after the delay
# (scripts/check-compose.sh --running). $! is its PID.
footprint_snapshot() { (sleep "$1"; scripts/check-compose.sh --running) > "$2" 2>&1 & }

# Every script that sources this file: `$(...)` inherits errexit too, so a failing command inside a substituted
# function stops it instead of returning partial output.
shopt -s inherit_errexit

# run_step <log file> <command...>: runs the command (often a function) in a subshell with errexit on, output to the
# log file, and returns its status. Call it as `set +e; run_step ...; rc=$?; set -e`, never as the condition of
# `if`, `&&` or `||`: bash ignores errexit inside a condition, even in a subshell that sets it, so a failed command
# would be masked by the status of the last one (tests/scripts/run-step.test.sh).
run_step() {
  local file=$1
  shift
  ( set -e; "$@" ) > "$file" 2>&1
}
