#!/usr/bin/env bash
# Writes performance/results/<run>/summary.md from the run's raw outputs, or with --check regenerates it and fails
# if it differs from the committed file (the drift test for evidence the results cite).
#   performance/summarize.sh performance/results/<run>
#   performance/summarize.sh --check [performance/results/<run> ...]   (default: every run with a summary.md)
set -euo pipefail
cd "$(dirname "$0")/.."

NODE_IMAGE="node:24.21.0-bookworm-slim@sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20"
generate() {
  docker run --rm --label jobs.team=jh --label jobs.repo=workflow-management-app --cpus 0.5 --memory 256m --memory-swap 256m \
    --user "$(id -u):$(id -g)" -v "$PWD:/workspace" -w /workspace "$NODE_IMAGE" node performance/summarize.mjs "$1"
}

if [ "${1:-}" = "--check" ]; then
  shift
  runs=("$@")
  [ ${#runs[@]} -gt 0 ] || mapfile -t runs < <(ls -d performance/results/*/ | sed 's:/$::' | while read -r d; do [ -f "$d/summary.md" ] && echo "$d"; done)
  status=0
  for run in "${runs[@]}"; do
    cp "$run/summary.md" "$run/.summary.committed"
    generate "$run"
    if cmp -s "$run/summary.md" "$run/.summary.committed"; then echo "$run/summary.md: up to date"
    else echo "$run/summary.md: differs from what its raw outputs give" >&2; diff "$run/.summary.committed" "$run/summary.md" >&2 || true; status=1; fi
    mv "$run/.summary.committed" "$run/summary.md"
  done
  exit $status
fi
generate "${1:?usage: performance/summarize.sh <run dir> | --check [run dirs]}"
echo "wrote ${1%/}/summary.md"
