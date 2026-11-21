#!/usr/bin/env bash
# Writes performance/results/<run>/summary.md from the run's raw outputs, or with --check regenerates it and fails
# if it differs from the committed file (the drift test for evidence the results cite).
#   performance/summarize.sh performance/results/<run>
#   performance/summarize.sh --check [performance/results/<run> ...]   (default: every run with a summary.md)
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

generate() { jh_run 0.5 256m -v "$PWD:/workspace" -w /workspace "$NODE_IMAGE" node performance/summarize.mjs "$@"; }

if [ "${1:-}" != "--check" ]; then
  generate "${1:?usage: performance/summarize.sh <run dir> | --check [run dirs]}"
  echo "wrote ${1%/}/summary.md"
  exit
fi

shift
runs=("$@")
if [ ${#runs[@]} -eq 0 ]; then
  for summary in performance/results/*/summary.md; do [ -f "$summary" ] && runs+=("${summary%/summary.md}"); done
fi
for run in "${runs[@]}"; do cp "$run/summary.md" "$run/.summary.committed"; done
generate "${runs[@]}"
status=0
for run in "${runs[@]}"; do
  if cmp -s "$run/summary.md" "$run/.summary.committed"; then echo "$run/summary.md: up to date"
  else echo "$run/summary.md: differs from what its raw outputs give" >&2; diff "$run/.summary.committed" "$run/summary.md" >&2 || true; status=1; fi
  mv "$run/.summary.committed" "$run/summary.md"
done
exit $status
