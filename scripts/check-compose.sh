#!/usr/bin/env bash
# Checks the JH stack against the workspace rules (Projects/CLAUDE.md; docs/decisions/0004-compose-guardrails.md):
#   scripts/check-compose.sh            the compose files, the rules' own controls, and the running JH stack
#   scripts/check-compose.sh --running  only the running JH stack (used while a heavy step runs)
#
# 1. Compose files: compose.yaml and deploy/compose.deploy.yaml, rendered with all profiles. Each service may use
#    only allowlisted keys (cap_add, security_opt, devices, sysctls, privileged and host or shared namespaces are
#    refused by name). It needs the jobs.team/jobs.repo labels, the host user, a CPU cap, and a mem_limit with
#    memswap_limit equal to it. Ports bind 127.0.0.1; bind mounts stay inside the repo; no Docker socket; named
#    volumes and networks are labeled; no bind-type volume driver_opts.
# 2. Controls: every rule must reject its rendered negative fixture in tests/compose-rules/ with the expected
#    message, and the compliant fixture must pass. Synthetic running stacks check the budget rule the same way.
# 3. Running stack: the caps of all running jobs.team=jh containers must total at most CHECK_CPU_BUDGET CPUs (3) and
#    CHECK_MEM_BUDGET_GIB GiB (5). Every container must be capped, must not swap past its cap, and must show no
#    limit hits: memory.events max, oom and oom_kill at 0, RestartCount 0 (a restart resets memory.events), and not
#    OOM-killed.
# Messages never echo the offending value; a canary control plants one in every field and checks the output.
# 4. Every `docker run` in the scripts caps memory with an equal --memory-swap.
# Rendering uses Docker; the JSON is judged by scripts/compose-rules.mjs in the pinned Node container, so the host
# needs only Docker.
set -euo pipefail
cd "$(dirname "$0")/.."

CPU_BUDGET="${CHECK_CPU_BUDGET:-3}"
MEM_BUDGET_BYTES=$(( ${CHECK_MEM_BUDGET_GIB:-5} * 1024 * 1024 * 1024 ))
NODE_IMAGE="node:24.21.0-bookworm-slim@sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20"

rules() {
  docker run --rm -i --label jobs.team=jh --label jobs.repo=workflow-management-app --cpus 0.5 --memory 256m --memory-swap 256m \
    --user "$(id -u):$(id -g)" -e REPO_ROOT="$PWD" -v "$PWD/scripts/compose-rules.mjs:/rules/compose-rules.mjs:ro" \
    "$NODE_IMAGE" node /rules/compose-rules.mjs
}
render() { # <label> <compose args...>: one config line for the rules
  local label=$1; shift
  printf '{"kind":"config","file":"%s","config":%s}\n' "$label" "$(docker compose "$@" config --format json | tr -d '\n')"
}
# The running JH containers, snapshotted before the checker's own container starts.
running_input() {
  local ids
  ids="$(docker ps -q --filter label=jobs.team=jh)"
  local containers="[" sep=""
  for id in $ids; do
    # cgroup v2 inside the container; every JH image ships cat.
    local events
    events="$(docker exec "$id" cat /sys/fs/cgroup/memory.events 2>/dev/null | tr '\n' ';' || true)"
    containers+="$sep$(docker inspect "$id" --format '{"Name":{{json .Name}},"HostConfig":{"NanoCpus":{{.HostConfig.NanoCpus}},"Memory":{{.HostConfig.Memory}},"MemorySwap":{{.HostConfig.MemorySwap}}},"RestartCount":{{.RestartCount}},"State":{"OOMKilled":{{.State.OOMKilled}}}')"
    containers+="$( [ -n "$events" ] && printf ',"MemoryEvents":"%s"}' "${events//;/\\n}" || printf '}')"
    sep=","
  done
  printf '{"kind":"running","cpuBudget":%s,"memBudgetBytes":%s,"containers":%s]}\n' "$CPU_BUDGET" "$MEM_BUDGET_BYTES" "$containers"
}

if [ "${1:-}" = "--running" ]; then
  running_input | rules
  exit
fi

# Placeholders for the variables the files require: nothing is started.
export POSTGRES_PASSWORD=x MIGRATOR_DB_PASSWORD=x APP_DB_PASSWORD=x WMA_TAG=check

# 2. The controls first: a rule that rejects nothing would pass every file.
controls=0
for fixture in tests/compose-rules/*.yaml; do
  [ "$fixture" = tests/compose-rules/canary.yaml ] && continue
  expect="$(sed -n 's/^# expect: //p' "$fixture")"
  set +e
  output="$(render "$fixture" -p compose-rule-check -f "$fixture" --env-file /dev/null | rules 2>&1)"
  status=$?
  set -e
  if [ "$expect" = PASS ]; then
    [ $status -eq 0 ] || { echo "control $fixture should pass but failed:" >&2; echo "$output" >&2; exit 1; }
  elif [ $status -eq 0 ] || ! grep -qF -- "$expect" <<< "$output"; then
    echo "control $fixture was not rejected with \"$expect\"; got:" >&2; echo "$output" >&2; exit 1
  fi
  controls=$((controls + 1))
done
synthetic() { # <expected message or PASS> <containers JSON>
  set +e
  output="$(printf '{"kind":"running","cpuBudget":3,"memBudgetBytes":%s,"containers":%s}\n' $((5 * 1024 * 1024 * 1024)) "$2" | rules 2>&1)"
  status=$?
  set -e
  if [ "$1" = PASS ]; then [ $status -eq 0 ] || { echo "running control should pass: $output" >&2; exit 1; }
  elif [ $status -eq 0 ] || ! grep -qF -- "$1" <<< "$output"; then echo "running control not rejected with \"$1\": $output" >&2; exit 1; fi
  controls=$((controls + 1))
}
c() { # <name> <nanocpus> <memory> <memoryswap> [memory.events] [restarts] [oomkilled]
  printf '{"Name":"/%s","HostConfig":{"NanoCpus":%s,"Memory":%s,"MemorySwap":%s},"MemoryEvents":"%s","RestartCount":%s,"State":{"OOMKilled":%s}}' \
    "$1" "$2" "$3" "$4" "${5:-low 0\\nhigh 0\\nmax 0\\noom 0\\noom_kill 0}" "${6:-0}" "${7:-false}"
}
G=$((1024 * 1024 * 1024))
synthetic PASS "[$(c a 1500000000 $((2 * G)) $((2 * G))),$(c b 1500000000 $((3 * G)) $((3 * G)))]"
synthetic "over the 3 budget" "[$(c a 2000000000 $G $G),$(c b 1500000000 $G $G)]"
synthetic "over the 5.00 GiB budget" "[$(c a 1000000000 $((3 * G)) $((3 * G))),$(c b 1000000000 $((3 * G)) $((3 * G)))]"
synthetic "has no CPU cap" "[$(c a 0 $G $G)]"
synthetic "has no memory cap" "[$(c a 1000000000 0 0)]"
synthetic "can swap past its cap" "[$(c a 1000000000 $G $((2 * G)))]"
synthetic "hit its memory limit (memory.events max > 0)" "[$(c a 1000000000 $G $G 'low 0\nhigh 0\nmax 3\noom 0\noom_kill 0')]"
synthetic "hit its memory limit (memory.events oom_kill > 0)" "[$(c a 1000000000 $G $G 'low 0\nhigh 0\nmax 0\noom 1\noom_kill 1')]"
synthetic "has restarted, so its memory.events were reset" "[$(c a 1000000000 $G $G '' 2)]"
synthetic "was OOM-killed" "[$(c a 1000000000 $G $G '' 0 true)]"

# Canary: a value planted in every field of a violating file must never appear in the output.
set +e
canary_output="$(render tests/compose-rules/canary.yaml -p compose-rule-check -f tests/compose-rules/canary.yaml --env-file /dev/null | rules 2>&1)"
canary_status=$?
set -e
# It must fail for the planted violations (so the rules ran on it), and never show the planted value.
if [ $canary_status -eq 0 ] || ! grep -qF "memswap_limit" <<< "$canary_output" || ! grep -qF "outside the repo" <<< "$canary_output" \
  || grep -qi "canary7f3a\|7f3a" <<< "$canary_output"; then
  echo "canary control failed: the check passed or echoed a planted value:" >&2; echo "$canary_output" >&2; exit 1
fi
controls=$((controls + 1))
echo "rule controls passed: $controls"

# 1 and 3. The real files and the running stack.
{
  render compose.yaml -f compose.yaml --env-file /dev/null --profile e2e
  render deploy/compose.deploy.yaml -f deploy/compose.deploy.yaml --env-file /dev/null --profile perf
  running_input
} | rules
echo "compose files passed: compose.yaml, deploy/compose.deploy.yaml"

# 4. docker run in scripts: a --memory cap needs the same --memory-swap.
status=0
while IFS= read -r file; do
  if grep -q -- '--memory ' "$file"; then
    mem="$(grep -o -- '--memory [0-9a-z]*' "$file" | awk '{print $2}' | sort -u)"
    swap="$(grep -o -- '--memory-swap [0-9a-z]*' "$file" | awk '{print $2}' | sort -u)"
    [ -n "$swap" ] && [ "$mem" = "$swap" ] || { echo "$file: docker run --memory $mem without an equal --memory-swap" >&2; status=1; }
  fi
done < <(grep -rl --include=*.sh 'docker run' scripts deploy performance | grep -v '^scripts/check-compose.sh$')
[ $status -eq 0 ] && echo "docker run check passed"
exit $status
