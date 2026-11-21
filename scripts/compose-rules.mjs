// Rules for JH compose services and the running JH stack (Projects/CLAUDE.md), used by scripts/check-compose.sh.
// Input on stdin, one JSON document per line:
//   {"kind":"config","file":...,"config":<docker compose config --format json>}
//   {"kind":"running","containers":[<docker inspect>...],"cpuBudget":3,"memBudgetBytes":...}
// Prints "<source>: <problem>" for each violation and exits 1 if there is any.

// Every key a JH service may use. Anything else is refused, so a new capability needs a deliberate rule change.
const ALLOWED_SERVICE_KEYS = new Set([
  "build", "command", "cpus", "depends_on", "entrypoint", "environment", "healthcheck", "image", "labels",
  "mem_limit", "memswap_limit", "networks", "ports", "profiles", "restart", "user", "volumes", "working_dir",
]);
// Named in messages, because each widens what a container can do to the host.
const FORBIDDEN_SERVICE_KEYS = {
  privileged: "privileged mode", cap_add: "added capabilities", security_opt: "security options",
  devices: "host devices", sysctls: "sysctls", pid: "a host or shared PID namespace", ipc: "a host or shared IPC namespace",
  uts: "a host UTS namespace", userns_mode: "a user namespace mode", network_mode: "a host or shared network namespace",
  cgroup_parent: "a custom cgroup parent", cgroup: "a host cgroup namespace",
};

export function checkConfig(file, config, repoRoot) {
  const problems = [];
  for (const [name, s] of Object.entries(config.services ?? {})) {
    const at = `${file}: service ${name}`;
    for (const key of Object.keys(s)) {
      if (FORBIDDEN_SERVICE_KEYS[key]) problems.push(`${at}: ${key} (${FORBIDDEN_SERVICE_KEYS[key]}) is not allowed`);
      else if (!ALLOWED_SERVICE_KEYS.has(key)) problems.push(`${at}: key ${key} is not on the allowlist`);
    }
    const labels = s.labels ?? {};
    if (labels["jobs.team"] !== "jh" || labels["jobs.repo"] !== "workflow-management-app") problems.push(`${at}: missing jobs.team/jobs.repo labels`);
    if (!s.user) problems.push(`${at}: no user (must run as the host user)`);
    if (!s.cpus) problems.push(`${at}: no cpus cap`);
    if (!s.mem_limit) problems.push(`${at}: no mem_limit`);
    else if (String(s.memswap_limit) !== String(s.mem_limit)) {
      problems.push(`${at}: memswap_limit (${s.memswap_limit ?? "unset"}) must equal mem_limit (${s.mem_limit})`);
    }
    for (const p of s.ports ?? []) {
      if (p.host_ip !== "127.0.0.1") problems.push(`${at}: port ${p.published ?? "?"} must bind 127.0.0.1 (binds ${p.host_ip ?? "all interfaces"})`);
    }
    for (const v of s.volumes ?? []) {
      const source = String(v.source ?? "");
      if (source.includes("docker.sock")) problems.push(`${at}: mounts the Docker socket`);
      else if (v.type === "bind" && !(source === repoRoot || source.startsWith(`${repoRoot}/`))) {
        problems.push(`${at}: bind mount ${source} is outside the repo`);
      }
      else if (v.type !== "bind" && v.type !== "volume") problems.push(`${at}: volume type ${v.type} is not allowed`);
    }
  }
  for (const [name, v] of Object.entries(config.volumes ?? {})) {
    if ((v.labels ?? {})["jobs.team"] !== "jh") problems.push(`${file}: volume ${name} unlabeled`);
    const opts = v.driver_opts ?? {};
    if (opts.type === "bind" || opts.type === "none" || /\bbind\b/.test(String(opts.o ?? ""))) {
      problems.push(`${file}: volume ${name} uses bind-type driver_opts (a host path behind a named volume)`);
    }
    if (v.driver && v.driver !== "local") problems.push(`${file}: volume ${name} uses driver ${v.driver}`);
  }
  for (const [name, n] of Object.entries(config.networks ?? {})) {
    if ((n.labels ?? {})["jobs.team"] !== "jh") problems.push(`${file}: network ${name} unlabeled`);
    if (n.driver === "host" || n.driver === "none") problems.push(`${file}: network ${name} uses driver ${n.driver}`);
  }
  return problems;
}

export function checkRunning({ containers, cpuBudget, memBudgetBytes }) {
  const problems = [];
  let cpus = 0;
  let memory = 0;
  for (const c of containers) {
    const h = c.HostConfig;
    if (!h.NanoCpus) problems.push(`running: ${c.Name} has no CPU cap`);
    if (!h.Memory) problems.push(`running: ${c.Name} has no memory cap`);
    else if (h.MemorySwap !== h.Memory) problems.push(`running: ${c.Name} can swap past its cap (MemorySwap ${h.MemorySwap}, Memory ${h.Memory})`);
    cpus += h.NanoCpus / 1e9;
    memory += h.Memory;
  }
  const gib = (b) => (b / 2 ** 30).toFixed(2);
  const total = `${containers.length} JH containers: ${cpus.toFixed(2)} CPUs, ${gib(memory)} GiB (budget ${cpuBudget} CPUs, ${gib(memBudgetBytes)} GiB)`;
  if (cpus > cpuBudget + 1e-9) problems.push(`running: CPU caps total ${cpus.toFixed(2)}, over the ${cpuBudget} budget; ${total}`);
  if (memory > memBudgetBytes) problems.push(`running: memory caps total ${gib(memory)} GiB, over the ${gib(memBudgetBytes)} GiB budget; ${total}`);
  return { problems, total };
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const repoRoot = process.env.REPO_ROOT;
  const lines = (await new Promise((resolve) => {
    let text = "";
    process.stdin.setEncoding("utf8").on("data", (c) => (text += c)).on("end", () => resolve(text));
  })).split("\n").filter(Boolean);
  const problems = [];
  for (const line of lines) {
    const input = JSON.parse(line);
    if (input.kind === "config") problems.push(...checkConfig(input.file, input.config, repoRoot));
    else {
      const result = checkRunning(input);
      problems.push(...result.problems);
      if (!result.problems.length) console.log(`running stack within budget: ${result.total}`);
    }
  }
  if (problems.length) {
    console.error(problems.join("\n"));
    process.exit(1);
  }
}
