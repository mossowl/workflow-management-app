#!/usr/bin/env bash
# Tests scripts/lib.sh's run_step, the runner of scripts/ci.sh's steps: a failing command inside a step must fail the
# step even when the step's last command succeeds. Run from the repo root: bash tests/scripts/run-step.test.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
source scripts/lib.sh

log_file="$(mktemp)"
trap 'rm -f "$log_file"' EXIT

failing_step() { false; echo "ran past the failure"; } # like a test run followed by `compose down`
passing_step() { echo one; echo two; }

set +e; run_step "$log_file" failing_step; rc=$?; set -e
[ "$rc" -ne 0 ] || { echo "FAIL: a failing command inside the step did not fail it" >&2; exit 1; }
! grep -q "ran past the failure" "$log_file" || { echo "FAIL: the step kept running after its failing command" >&2; exit 1; }

set +e; run_step "$log_file" passing_step; rc=$?; set -e
[ "$rc" -eq 0 ] && [ "$(cat "$log_file")" = $'one\ntwo' ] || { echo "FAIL: a passing step did not pass with its output" >&2; exit 1; }

# Control: the pattern this replaces (the step as an `if` condition) does mask the failure, which is why it is gone.
if failing_step > "$log_file" 2>&1; then masked=yes; else masked=no; fi
[ "$masked" = yes ] || { echo "FAIL: the control no longer reproduces the masking" >&2; exit 1; }

echo "run_step tests passed: a failing inner command fails its step; a passing step passes; the old pattern masks"
