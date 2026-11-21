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
