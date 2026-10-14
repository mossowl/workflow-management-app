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

Not yet pinned, because their units come later: the Playwright image (`mcr.microsoft.com/playwright:v1.64.0-noble`, U11)
and `grafana/k6` (U17). They are added here with digests when those services are added to `compose.yaml`.

The `migrator` stage uses `runtime-deps` rather than `aspnet` because the EF bundle is self-contained (KTD2).

### Plan assumption checked

The plan assumed the Node binary from the Debian bookworm image runs on the Ubuntu noble SDK image. It does:
`docker compose run --rm dev node --version` prints `v24.21.0` and `npm --version` prints `11.19.0`, so `dev`
stays a single service.

## Host constraint found during setup

This host's Docker has no buildx plugin. Compose builds with its built-in BuildKit client, which works,
but `docker buildx` commands are unavailable. Nothing in the `Dockerfile` relies on buildx-only syntax.
