#!/usr/bin/env bash
# Checks every JH compose service against the workspace rules (Projects/CLAUDE.md): jobs.team/jobs.repo labels, runs
# as the host user, a CPU cap, a memory cap, and memswap_limit equal to mem_limit (no swap past the cap). Also checks
# that every `docker run` in the scripts caps memory with an equal --memory-swap. Exits 1 listing each violation.
#   scripts/check-compose.sh
# Renders the files with `docker compose config` (all profiles) and checks the JSON in the pinned Node container,
# so the host needs only Docker.
set -euo pipefail
cd "$(dirname "$0")/.."

NODE_IMAGE="node:24.21.0-bookworm-slim@sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20"
# Rendering needs the variables the files require; placeholders do, since nothing is started.
export POSTGRES_PASSWORD=x MIGRATOR_DB_PASSWORD=x APP_DB_PASSWORD=x WMA_TAG=check
{
  echo '{"file":"compose.yaml","config":'
  docker compose -f compose.yaml --env-file /dev/null --profile e2e config --format json
  echo '}'
  echo '{"file":"deploy/compose.deploy.yaml","config":'
  docker compose -f deploy/compose.deploy.yaml --env-file /dev/null --profile perf config --format json
  echo '}'
} | tr -d '\n' | sed 's/}{"file"/}\n{"file"/g' | docker run --rm -i --label jobs.team=jh --label jobs.repo=workflow-management-app \
    --cpus 0.5 --memory 256m --memory-swap 256m --user "$(id -u):$(id -g)" "$NODE_IMAGE" node -e '
  const lines = require("fs").readFileSync(0, "utf8").split("\n").filter(Boolean);
  const problems = [];
  for (const line of lines) {
    const { file, config } = JSON.parse(line);
    for (const [name, s] of Object.entries(config.services)) {
      const where = `${file}: ${name}`;
      const labels = s.labels ?? {};
      if (labels["jobs.team"] !== "jh" || labels["jobs.repo"] !== "workflow-management-app") problems.push(`${where}: missing jobs.team/jobs.repo labels`);
      if (!s.user) problems.push(`${where}: no user (must run as the host user)`);
      if (!s.cpus) problems.push(`${where}: no cpus cap`);
      if (!s.mem_limit) problems.push(`${where}: no mem_limit`);
      else if (String(s.memswap_limit) !== String(s.mem_limit)) problems.push(`${where}: memswap_limit (${s.memswap_limit ?? "unset"}) must equal mem_limit (${s.mem_limit})`);
      if (s.privileged || s.network_mode === "host") problems.push(`${where}: privileged or host networking`);
      for (const v of s.volumes ?? []) if (String(v.source ?? "").includes("docker.sock")) problems.push(`${where}: mounts the Docker socket`);
    }
    for (const [name, v] of Object.entries(config.volumes ?? {})) if ((v.labels ?? {})["jobs.team"] !== "jh") problems.push(`${file}: volume ${name} unlabeled`);
    for (const [name, n] of Object.entries(config.networks ?? {})) if ((n.labels ?? {})["jobs.team"] !== "jh") problems.push(`${file}: network ${name} unlabeled`);
  }
  if (problems.length) { console.error(problems.join("\n")); process.exit(1); }
  console.log(`compose check passed: ${lines.length} files`);
'

# docker run in scripts: a --memory cap needs the same --memory-swap.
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
