---
title: Two Playwright runners on the shared e2e database corrupt each other's results
date: 2026-10-12
category: workflow-issues
module: browser tests
problem_type: workflow_issue
component: development_workflow
symptoms:
  - "Browser specs failed with data that no step in the spec created, or with rows missing right after creation"
  - "A docker compose run of the e2e service whose output was piped through head kept running after the command returned"
root_cause: test_isolation
resolution_type: workflow_improvement
severity: medium
retire_when: "Each e2e runner gets its own database (or its own compose project), so concurrent runs no longer share state; check compose.yaml's e2e profile and tests/e2e/playwright.config.ts."
tags: [playwright, docker-compose, e2e, shared-database, test-isolation, sigpipe, head, verification]
---

# Two Playwright runners on the shared e2e database corrupt each other's results

## Problem

The `e2e` profile runs one database, two app instances (`app-e2e`, `app-short-session`) and a Playwright runner. Every spec calls `POST /api/test/reset` before it starts, and Playwright runs with `workers: 1` (`tests/e2e/playwright.config.ts`), because the specs share that database. Isolation only holds within one runner. A second runner started against the same stack resets the database in the middle of the first runner's specs, and both report failures that have nothing to do with the code.

During M3 verification, an earlier runner was still alive when the next run started. Its output had been piped through `head`. When `head` exits, the `docker compose run` client goes away, but the runner container does not stop, so it kept resetting and writing to the shared database.

## Symptoms

- Specs failed on data they never created, or on rows that vanished right after creation, and the failures moved between specs from run to run.
- `docker ps` still listed a `jobs.team=jh` e2e runner container after the command that started it had returned.

## What Didn't Work

- **Rerunning the suite.** If an orphaned runner is still alive, every rerun collides with it.
- **Truncating output with `head` to keep the log short.** That is what leaves the runner orphaned.

## Solution

Treat the e2e stack as single-tenant (`docs/evidence/m3.md`, Environment, "Isolation"):

1. Before a run, confirm that no runner is alive: `docker ps --filter label=jobs.team=jh --filter label=com.docker.compose.service=e2e` must print nothing.
2. Clear `tests/e2e/test-results` so stale traces cannot be mistaken for the new run's.
3. Run `docker compose --profile e2e run --rm e2e` with its output redirected to a file, never through `head`, `tail -f` or any reader that can exit early. Read the file afterwards.
4. Start the next run only after the previous command has exited and its container is gone.

## Why This Works

The reset endpoint and `workers: 1` serialize specs within one Playwright process. Nothing serializes two processes. Writing output to a file means the run's lifetime is the command's lifetime, so "the command returned" again means "the runner is gone".

## Prevention

- Follow the four steps above for every milestone's browser gate (M4 notifications specs, M5 CI and demo recording). The planned `scripts/ci.sh` (U15, not written yet) should run the pre-run check and redirect the output itself.
- Agents verifying in parallel (implementer, reviewer, team lead) must not each start the e2e runner. One run at a time per stack.
- If a run fails in ways that look random, check for a second runner before debugging the app.

## Related Issues

- `docs/solutions/test-failures/playwright-text-locators-match-polite-live-region.md`: the other source of browser-suite flakes in this repo.
- Plan KTD17 and U11 in `docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md`.
