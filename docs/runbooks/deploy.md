# Deploying locally

The deployment runs the versioned image built by `scripts/ci.sh` with `deploy/compose.deploy.yaml` (R27). It has
four services: `db` (PostgreSQL 18, persistent volume), `migrate` (the EF migrations bundle, run once before the
app starts; KTD14), `app`, and `proxy` (Caddy, which terminates TLS).

## Topology and why there is a proxy

- The app is **not published**. Only the proxy is, on `127.0.0.1:${WMA_PORT}` (default 8443), over HTTPS with a
  certificate from Caddy's local CA.
- Session and anti-forgery cookies keep the deployed policy, `CookieSecurePolicy=Always`. The deployment never copies
  the development stack's `SameAsRequest`. ASP.NET Core refuses to issue an anti-forgery token on a request that is
  not HTTPS when the policy is `Always`. So plain HTTP, even on 127.0.0.1, cannot work. TLS in front is required.
- The app trusts the proxy's `X-Forwarded-Proto` (`Proxy__TrustForwardedHeaders=true`) only from the deployment's
  own network, `Proxy__TrustedNetworks`.
  - Each project has a fixed subnet (`WMA_SUBNET`; `scripts/lib.sh`): deploy 10.231.10.0/24, restore .11, perf .12,
    ci-deploy .13.
  - These are outside Docker's default address pools (172.17–31.0.0/16 and 192.168.0.0/16), which other networks
    take a /16 at a time.
  - The app refuses to start with trust on and no network. Nothing but the proxy can reach the app anyway; never
    publish the app's port with this setting on.
- **Anything beyond the local machine** needs a real certificate in front (replace `tls internal` in
  `deploy/Caddyfile`, or put another TLS terminator in its place). Then open the published port beyond 127.0.0.1.
  This repo deploys only to localhost.

## Configuration

All configuration is outside the image (R25), in `deploy/.env` (git-ignored). Copy `deploy/.env.example` and set
every password. The example holds placeholders, not secrets.

| Variable | Use |
|---|---|
| `POSTGRES_PASSWORD`, `MIGRATOR_DB_PASSWORD`, `APP_DB_PASSWORD` | Database superuser, schema-owning migrator role, DML-only app role. |
| `WMA_PORT` | Host port of the proxy on 127.0.0.1 (default 8443). |
| `WMA_TAG` (environment) | The versioned image tag, `<VERSION>-<short sha>`, from `scripts/ci.sh`. |
| `WMA_QUERY_COUNT` (environment) | `true` adds `X-Query-Count` to responses. Performance runs only. |

## Deploy

```sh
export WMA_TAG=0.1.0-<sha>          # docker image ls workflow-management-app
docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env up -d --wait
docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env run --rm app seed   # demo accounts (R3), idempotent
deploy/smoke.sh https://127.0.0.1:8443
```

`up --wait` returns after `db` is healthy, `migrate` has exited 0, and the `app` health check (`/health/ready`,
which needs the database) passes. A failed migration stops the app from starting.

## Smoke test

`deploy/smoke.sh https://127.0.0.1:<port>` signs in as Ada, creates a ticket assigned to Ben, and comments. It then
signs in as Ben, starts progress, resolves, waits for the assignment notification and reads it. Finally both users
sign out and their sessions are checked to be gone. It also checks that the session and token cookies are
`Secure`. Each step prints its status and request ID. The script refuses any URL that is not `https` on localhost.

It runs its client in a pinned Node container that shares the proxy container's network namespace, so the host
needs only Docker. The client verifies TLS against the proxy's local CA.

## Upgrade

Build and test the new commit with `scripts/ci.sh`, back up (`backup-restore.md`), then repeat "Deploy" with the
new `WMA_TAG`. `migrate` applies only the migrations that are new. See `migrations.md` for which application and
schema versions can run together.

## Remove

```sh
docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env down        # keeps the database volume
docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env down -v     # deletes the data too
```
