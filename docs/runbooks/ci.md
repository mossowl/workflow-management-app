# Local CI pipeline

`scripts/ci.sh` is the pipeline (R28, KTD18). Run it on the host, from a clean checkout of the commit to test:

```sh
scripts/ci.sh
```

It needs only Docker and git. It refuses to run with uncommitted changes (the image tag names the commit), while
another JH browser-test runner is active, or while another CI run is active.

## What it runs

| # | Step | What it does |
|---|---|---|
| 1 | compose-check | `scripts/check-compose.sh`: labels, host user, CPU and memory caps, and `memswap_limit` equal to `mem_limit` on every service (and `--memory-swap` on every `docker run`). |
| 2 | build-images | Builds the `dev`, `migrate` and `app` images. |
| 3 | restore | `dotnet restore --locked-mode` and `npm ci` against the committed lockfiles. |
| 4 | lint-typecheck | ESLint, the TypeScript check, and the backend build with warnings as errors. |
| 5 | unit-tests | Backend unit tests and Vitest. |
| 6 | integration-tests | Backend integration tests against the compose `db`, including the prior-schema round trip. |
| 7 | migration-checks | `dotnet ef migrations has-pending-model-changes`. |
| 8 | versioned-image | Tags `workflow-management-app:<VERSION>-<short sha>` and the matching migrator image. |
| 9 | browser-and-accessibility | The Playwright journeys and the axe checks at 1280 and 375 px. |
| 10 | crash-recovery | `scripts/crash-recovery.sh`: kills the worker mid-batch and checks exactly-once delivery. |
| 11 | smoke-fresh-deployment | Deploys the versioned image with `deploy/compose.deploy.yaml` on fresh volumes, seeds the demo accounts, and runs `deploy/smoke.sh`. |

Each step writes `docs/evidence/m5/ci/<nn>-<step>.log` (set `CI_LOG_DIR` to change it). `summary.txt` lists the
step results, durations, the commit, the tag and the image IDs. The first failing step stops the run and prints the
end of its log.

## Isolation

The pipeline uses its own compose projects, `jh-wma-ci` and `jh-wma-ci-deploy`, so its volumes start empty and the
development stack (`jh-workflow-management-app`) is untouched. In a clean clone it writes throwaway credentials to
`.env` and `deploy/.env` (both git-ignored). It removes both projects, volumes included, when it ends. Set
`CI_KEEP=1` to keep them for debugging. The versioned images are kept.

It stays within the track's resource caps when the development and deployment stacks are stopped first.

## Hosted CI

`.github/workflows/ci.yml` runs the same script on an `ubuntu-24.04` runner. It is committed and has **never been
executed**, because this workspace has no remotes (`JH/BLOCKERS.md` #1). Its status is pending.
