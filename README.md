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

The `e2e`, `app-short-session` and `k6` services are added with the units that use them (U6, U11, U17).

### Cleanup

```sh
docker compose down -v   # this repo's containers, network and volumes only
```

Everything is labeled `jobs.team: jh` and `jobs.repo: workflow-management-app`, and the compose
project name is `jh-workflow-management-app`.
