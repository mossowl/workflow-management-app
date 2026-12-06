# 0001 — Toolchain pins

Date: 2026-10-11. Implements KTD1 and KTD2 of the plan.

## Base images

Each `FROM` in the `Dockerfile` (and the `db` image in `compose.yaml`) carries both the tag and the
multi-platform index digest it resolved to on 2026-10-11, so a rebuild cannot silently move.

| Use | Tag | Digest |
|---|---|---|
| `dev`, `backend-build` | `mcr.microsoft.com/dotnet/sdk:10.0.401-noble` | `sha256:e70cdb7f80b0348f5cb85f19a8f670fca061f033d57eed12fa003d58b0e06317` |
| `runtime` | `mcr.microsoft.com/dotnet/aspnet:10.0.12-noble` | `sha256:222759b391a1aaf241166672c8f99b2d4ada452e7b5319f3c6e8f265a37b5ad4` |
| `migrator` | `mcr.microsoft.com/dotnet/runtime-deps:10.0.12-noble` | `sha256:12dd273c196e92aa91542749b8df0996f497f812811abba9e6613b484f681dd0` |
| `node` (Node binary for `dev`), `frontend-build` | `node:24.21.0-bookworm-slim` | `sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20` |
| `db` | `postgres:18.6-bookworm` | `sha256:afc7e2d441324c0388fa80c3d24f733b4194a4eb7f47dd8ee2b08eb1a24a647c` |
| `e2e` service (browser tests) | `mcr.microsoft.com/playwright:v1.64.0-noble` | `sha256:06a9939e57531807f8d5fd76ce44b53165ffb7d7501d87ab10e285c20b1e971f` |

`grafana/k6` is pinned in U17 when its service is added.

The `migrator` stage uses `runtime-deps` rather than `aspnet` because the EF bundle is self-contained (KTD2).

### Plan assumption checked

The plan assumed the Node binary from the Debian bookworm image runs on the Ubuntu noble SDK image. It does:
`docker compose run --rm dev node --version` prints `v24.21.0` and `npm --version` prints `11.19.0`, so `dev`
stays a single service.

## Host constraint found during setup

This host's Docker has no buildx plugin. Compose builds with its built-in BuildKit client, which works,
but `docker buildx` commands are unavailable. Nothing in the `Dockerfile` relies on buildx-only syntax.

## Packages

Exact versions; the lockfiles (`backend/*/packages.lock.json`, `tests/*/*/packages.lock.json`,
`frontend/package-lock.json`) are committed and the image build restores in locked mode / `npm ci`.

| Package | Version | Note |
|---|---|---|
| EF Core (`Microsoft.EntityFrameworkCore`, `.Relational`, `.Design`), ASP.NET packages | 10.0.12 | `Directory.Packages.props` (central package management) |
| `Npgsql.EntityFrameworkCore.PostgreSQL`, `Npgsql.DependencyInjection` | 10.0.3 | latest 10.0.x |
| `dotnet-ef` local tool | 10.0.12 | `.config/dotnet-tools.json` |
| `xunit.v3` / `xunit.runner.visualstudio` | 3.2.2 / 3.1.5 | latest 3.x line; 4.x was released recently and is a later bump |
| `Microsoft.NET.Test.Sdk` | 18.10.1 | |
| `react`, `react-dom`, `@types/react`, `@types/react-dom` | 19.3.0 | |
| `vite` / `@vitejs/plugin-react` | 8.3.4 / 6.1.2 | |
| `vitest` / `jsdom` / `@testing-library/react` | 5.0.3 / 30.1.2 / 16.3.3 | |
| `typescript` | 6.0.3 | `~6.0` per KTD1; 7.x tooling compatibility is unverified |
| `eslint` / `@eslint/js` / `typescript-eslint` / `eslint-plugin-react-hooks` | 10.12.0 / 10.0.1 / 8.71.1 / 7.1.1 | |
| `@types/node` | 24.19.2 | matches the Node 24 runtime; types the Vite config |

Added in M2 (U4–U6):

| Package | Version | Note |
|---|---|---|
| `react-router` | 8.4.0 | data routes (`createBrowserRouter`) |
| `@tanstack/react-query` | 5.104.2 | query keys start with `["org", orgId]` (KTD15) |
| `@playwright/test` (in `tests/e2e`) | 1.64.0 | exactly matches the Playwright image tag |
| `Microsoft.Extensions.TimeProvider.Testing` | 10.10.0 | `FakeTimeProvider` for session-expiry tests |

axe is added with U11.
