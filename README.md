# workflow-management-app

A small team issue tracker: one ASP.NET Core 10 application that serves a React SPA, the same-origin
HTTP API, and an in-process notification worker, backed by PostgreSQL 18.

- Plan: [`docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md`](docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md)
- Architecture, contracts and non-goals: [`docs/architecture/overview.md`](docs/architecture/overview.md), [`contracts/`](contracts/)
- Demo accounts: [`seed/README.md`](seed/README.md)

## Everything runs in Docker

The host needs only Docker (with Compose v2) and git. Toolchains are pinned inside images;
see [`docs/decisions/0001-toolchain-pins.md`](docs/decisions/0001-toolchain-pins.md).

```sh
cp .env.example .env          # then replace every placeholder password
docker compose build dev
```

Containers run as your host user. Bash does not export `UID`/`GID`, so if yours are not 1000, set them in `.env`.

### Development commands

Run every build, restore, install and test through the `dev` service:

```sh
docker compose run --rm dev dotnet build WorkflowApp.sln
docker compose run --rm dev dotnet test tests/unit/Backend.UnitTests
docker compose up -d --wait db
docker compose run --rm dev dotnet test tests/integration/Backend.IntegrationTests
docker compose run --rm dev bash -c 'cd frontend && npm ci'
docker compose run --rm dev npm --prefix frontend run test -- --run
docker compose run --rm dev npm --prefix frontend run lint
docker compose run --rm dev npm --prefix frontend run typecheck
docker compose run --rm dev bash -c 'dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/Persistence'
```

Integration tests create and drop one `test_<guid>` database per test class on the `db` service.
`dotnet tool restore` is needed in each fresh `dev` container before `dotnet ef`; the tool package itself is
cached in the NuGet volume.

New migrations: `docker compose run --rm dev bash -c 'dotnet tool restore && dotnet ef migrations add <Name> --project backend/Persistence'`.
State in each migration's summary comment whether it can be reversed.

### Running the application

```sh
docker compose up -d --wait app     # builds images; starts db, runs the one-shot migrate, then app
docker compose run --rm app seed    # idempotent demo bootstrap
```

The app listens on `http://127.0.0.1:${APP_PORT:-8280}`. Health: `/health/live` (process) and
`/health/ready` (database). The image's Docker healthcheck runs the app's own `healthcheck` subcommand.

Migrations run only as an explicit step: the `migrate` service runs the EF migrations bundle as the
schema-owning `wma_migrator` role, and the app connects as the DML-only `wma_app` role.

### Services

| Service | Purpose | Cap |
|---|---|---|
| `dev` | .NET SDK + Node toolchain; repo bind-mounted at `/workspace`; NuGet and npm caches in named volumes | 1.5 CPU / 3 GB |
| `db` | PostgreSQL 18, data volume at `/var/lib/postgresql` | 0.5 CPU / 768 MB |
| `migrate` | One-shot EF migrations bundle; runs after `db` is healthy | 0.5 CPU / 512 MB |
| `app` | Runtime image: API + SPA (+ worker from M4); starts after `migrate` succeeds | 1 CPU / 1 GB |
| `app-e2e` (profile `e2e`) | Same image with the test reset endpoint enabled; network alias `wma-web` | 1 CPU / 1 GB |
| `app-short-session` (profile `e2e`) | Same, with a 20-second idle timeout for session-expiry specs; alias `wma-short` | 0.5 CPU / 512 MB |
| `e2e` (profile `e2e`) | Pinned Playwright image running `tests/e2e` against the two aliases | 1 CPU / 2 GB |

The `k6` service is added with U17. Stop `dev` and `app` before browser runs so the track stays near 3 CPUs.

### Browser tests

```sh
docker compose build app migrate
docker compose --profile e2e up -d --wait app-e2e app-short-session
docker compose --profile e2e run --rm e2e      # npm ci, then every spec in tests/e2e and tests/accessibility at 375px and 1280px
docker compose --profile e2e stop
```

Browsers must reach the app through the `wma-web` / `wma-short` aliases, never `http://app:8080`: Chromium treats
`app` and `dev` as HSTS-preloaded TLDs and forces HTTPS
(`docs/solutions/test-failures/chromium-hsts-preload-breaks-compose-host-app.md`).

### Cleanup

```sh
docker compose down -v   # this repo's containers, network and volumes only
```

Everything is labeled `jobs.team: jh` and `jobs.repo: workflow-management-app`, and the compose
project name is `jh-workflow-management-app`.
