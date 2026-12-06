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

source scripts/lib.sh
CPU_BUDGET="${CHECK_CPU_BUDGET:-3}"
MEM_BUDGET_BYTES=$(( ${CHECK_MEM_BUDGET_GIB:-5} * 1024 * 1024 * 1024 ))

# One rules container judges every line: the controls, the real files and the running stack.
rules() { jh_run 0.5 256m -i -e REPO_ROOT="$PWD" -v "$PWD/scripts/compose-rules.mjs:/rules/compose-rules.mjs:ro" "$NODE_IMAGE" node /rules/compose-rules.mjs; }
# render <label> <control JSON or null> <compose args...>: one config line for the rules.
render() {
  local label=$1 control=$2
  shift 2
  printf '{"kind":"config","file":"%s","control":%s,"config":%s}\n' "$label" "$control" "$(docker compose "$@" config --format json | tr -d '\n')"
}
# The running JH containers: one inspect, and their memory.events read in parallel.
running_input() {
  local ids events_dir
  ids="$(docker ps -q --no-trunc --filter label=jobs.team=jh)"
  events_dir="$(mktemp -d)"
  for id in $ids; do docker exec "$id" cat /sys/fs/cgroup/memory.events > "$events_dir/$id" 2>/dev/null & done
  wait
  local events="{" sep=""
  for id in $ids; do
    [ -s "$events_dir/$id" ] || continue
    events+="$sep\"$id\":\"$(sed -z 's/\n/\\n/g' "$events_dir/$id")\""
    sep=","
  done
  rm -rf "$events_dir"
  printf '{"kind":"running","cpuBudget":%s,"memBudgetBytes":%s,"memoryEvents":%s},"containers":%s}\n' "$CPU_BUDGET" "$MEM_BUDGET_BYTES" \
    "$events" "$( [ -n "$ids" ] && docker inspect $ids | tr -d '\n' || echo '[]')"
}

# Snapshot first: in a pipeline the rules container would start alongside the snapshot and could count itself.
RUNNING="$(running_input)"
if [ "${1:-}" = "--running" ]; then
  rules <<< "$RUNNING"
  exit
fi

# Placeholders for the variables the files require: nothing is started.
export POSTGRES_PASSWORD=x MIGRATOR_DB_PASSWORD=x APP_DB_PASSWORD=x WMA_TAG=check

c() { # <name> <nanocpus> <memory> <memoryswap> [memory.events] [restarts] [oomkilled]: one synthetic container
  printf '{"Name":"/%s","HostConfig":{"NanoCpus":%s,"Memory":%s,"MemorySwap":%s},"MemoryEvents":"%s","RestartCount":%s,"State":{"OOMKilled":%s}}' \
    "$1" "$2" "$3" "$4" "${5:-low 0\\nhigh 0\\nmax 0\\noom 0\\noom_kill 0}" "${6:-0}" "${7:-false}"
}
# The synthetic stacks carry their own budget, independent of CHECK_CPU_BUDGET/CHECK_MEM_BUDGET_GIB, so the controls
# test the rule the same way whatever budget the real check uses. Their containers are sized against these.
G=$((1024 * 1024 * 1024))
SYNTHETIC_CPU_BUDGET=3
SYNTHETIC_MEM_BUDGET_BYTES=$((5 * G))
synthetic() { # <id> <expected message or PASS> <containers JSON>
  printf '{"kind":"running","control":{"id":"running/%s","expect":"%s"},"cpuBudget":%s,"memBudgetBytes":%s,"containers":%s}\n' \
    "$1" "$2" "$SYNTHETIC_CPU_BUDGET" "$SYNTHETIC_MEM_BUDGET_BYTES" "$3"
}

{
  # 2. The controls: one rendered fixture per rule, a compliant one, the canary, and synthetic running stacks.
  for fixture in tests/compose-rules/*.yaml; do
    expect="$(sed -n 's/^# expect: //p' "$fixture")"
    [ "$fixture" = tests/compose-rules/canary.yaml ] && expect=CANARY
    render "$fixture" "{\"id\":\"$fixture\",\"expect\":\"$expect\"}" -p compose-rule-check -f "$fixture" --env-file /dev/null
  done
  synthetic within-budget PASS "[$(c a 1500000000 $((2 * G)) $((2 * G))),$(c b 1500000000 $((3 * G)) $((3 * G)))]"
  synthetic over-cpu "over the 3 budget" "[$(c a 2000000000 $G $G),$(c b 1500000000 $G $G)]"
  synthetic over-memory "over the 5.00 GiB budget" "[$(c a 1000000000 $((3 * G)) $((3 * G))),$(c b 1000000000 $((3 * G)) $((3 * G)))]"
  synthetic no-cpu-cap "has no CPU cap" "[$(c a 0 $G $G)]"
  synthetic no-memory-cap "has no memory cap" "[$(c a 1000000000 0 0)]"
  synthetic swap "can swap past its cap" "[$(c a 1000000000 $G $((2 * G)))]"
  synthetic memory-max "hit its memory limit (memory.events max > 0)" "[$(c a 1000000000 $G $G 'low 0\nhigh 0\nmax 3\noom 0\noom_kill 0')]"
  synthetic oom-kill "hit its memory limit (memory.events oom_kill > 0)" "[$(c a 1000000000 $G $G 'low 0\nhigh 0\nmax 0\noom 1\noom_kill 1')]"
  synthetic restarted "has restarted, so its memory.events were reset" "[$(c a 1000000000 $G $G '' 2)]"
  synthetic oom-killed "was OOM-killed" "[$(c a 1000000000 $G $G '' 0 true)]"
  # 1 and 3. The real files and the running stack.
  render compose.yaml null -f compose.yaml --env-file /dev/null --profile e2e
  render deploy/compose.deploy.yaml null -f deploy/compose.deploy.yaml --env-file /dev/null --profile perf
  echo "$RUNNING"
} | rules
echo "compose files passed: compose.yaml, deploy/compose.deploy.yaml"

# 4. docker run in scripts (scripts/lib.sh's jh_run is one): a --memory cap needs the same --memory-swap.
status=0
while IFS= read -r file; do
  if grep -q -- '--memory ' "$file"; then
    mem="$(grep -o -- '--memory [^ ]*' "$file" | awk '{print $2}' | sort -u)"
    swap="$(grep -o -- '--memory-swap [^ ]*' "$file" | awk '{print $2}' | sort -u)"
    [ -n "$swap" ] && [ "$mem" = "$swap" ] || { echo "$file: docker run --memory $mem without an equal --memory-swap" >&2; status=1; }
  fi
done < <(grep -rl --include=*.sh 'docker run' scripts deploy performance | grep -v '^scripts/check-compose.sh$')
[ $status -eq 0 ] && echo "docker run check passed"
exit $status
