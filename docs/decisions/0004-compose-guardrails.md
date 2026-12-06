# 0004: Compose guardrails are checked, including the running stack's total

Date: 2026-10-12. Implements the workspace rules in `Projects/CLAUDE.md` for this repo.

## Context

The workspace caps each track at about 3 CPUs and 5 GB, keeps containers unprivileged, and binds only the repo
directory. Two gaps showed up across teams:

- With `mem_limit` alone, Docker allows twice the memory as swap. Another team's Grafana breached its cap that way.
- Checking each compose file on its own says nothing about the total when the dev, deploy and perf stacks run at
  once, which matters most during the k6 measurement.

## Decision

`scripts/check-compose.sh` is CI's first step. It runs its rules from `scripts/compose-rules.mjs` in the pinned Node
container.

- **Allowlist, not denylist.** A service may use only `build`, `command`, `cpus`, `depends_on`, `entrypoint`,
  `environment`, `healthcheck`, `image`, `labels`, `mem_limit`, `memswap_limit`, `networks`, `ports`, `profiles`,
  `restart`, `user`, `volumes` and `working_dir`. These keys are refused by name, with the reason:
  - `privileged`, `cap_add`, `security_opt`, `devices`, `sysctls`;
  - the namespace keys `pid`, `ipc`, `uts`, `userns_mode`, `network_mode` and `cgroup`, plus `cgroup_parent`.
  Any other key fails as "not on the allowlist", so a new capability needs a deliberate rule change.
- **Per service:**
  - the `jobs.team`/`jobs.repo` labels, a `user`, `cpus`, and a `mem_limit` with **`memswap_limit` equal to it**;
  - ports bound to 127.0.0.1;
  - bind mounts inside the repo, and never the Docker socket.
  Named volumes and networks must be labeled. Volumes may not use bind-type `driver_opts`, which would put a host
  path behind a named volume. Every `docker run` in the scripts sets `--memory-swap` equal to `--memory`.
- **No limit hits while running.** `--running` also reads each container's cgroup `memory.events`. `max`, `oom`
  and `oom_kill` must be 0, `RestartCount` 0 (a restart makes a new cgroup and resets the counters), and
  `OOMKilled` false.
- **Messages name the location and rule, never the offending value.** A canary fixture plants `canary7f3a` in every
  value field of a violating file; the check must fail and must not print it.
- **The running stack in total.** `--running` sums the caps of every running `jobs.team=jh` container and fails
  above 3 CPUs or 5 GiB (`CHECK_CPU_BUDGET`, `CHECK_MEM_BUDGET_GIB`). It also fails on an uncapped container and on
  one whose `MemorySwap` differs from `Memory`. Two runs snapshot it at their heaviest moment:
  - CI's browser step fails on a violation;
  - each k6 repetition and the time-to-usable step record the result beside the measurement. A measurement over
    budget is reported as such, not hidden.
- **Controls for every rule.** `tests/compose-rules/` holds one rendered negative fixture per rule; its header names
  the message it must produce. It also holds a compliant positive fixture. Ten synthetic running stacks cover the
  budget rules: within budget, over CPU, over memory, no CPU cap, no memory cap, swap past the cap, a memory.events
  `max` hit, an `oom_kill`, a restart, and an OOM kill (35 controls in all, the canary included).
  - The check runs the controls before judging the real files, so a rule that stopped rejecting anything fails CI.
  - Verified by mutation: disabling the 127.0.0.1 port rule fails its control.

## Disclosure: the checker's own container

The running snapshot is taken before the checker's rules container starts, so the total excludes the checker
itself: a Node container capped at 0.5 CPU and 256 MiB that runs for about a second.

At the heaviest moments (CI's browser step and the k6 run, each at exactly 3.00 CPUs), the real peak is therefore
3.50 CPUs for that second. One check during CI read 3.50, while the snapshot still raced the checker; that was
fixed by taking the snapshot first.

The checker is not counted deliberately. Counting it would make every check at those moments fail on its own
footprint. This disclosure stands in its place (release review).

## Consequences

- The perf stack (db 0.5, app 1, proxy 0.5, k6 1) and the browser-test stack (db 0.5, app-e2e 1,
  app-short-session 0.5, runner 1) each sit at exactly 3 CPUs. They cannot run beside the development stack, and
  the scripts check rather than assume it.
- The rules judge caps, not usage. A container below its cap still competes for the host's real CPUs; the
  performance results record the host alongside the caps.
