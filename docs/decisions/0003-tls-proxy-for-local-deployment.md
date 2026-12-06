# 0003: The local deployment terminates TLS in a proxy

Date: 2026-10-12. Supersedes the "plain HTTP on 127.0.0.1" approach in plan U16, step 1.

## Context

Plan U16 deployed the app over plain HTTP on 127.0.0.1. It kept the deployed cookie policy,
`CookieSecurePolicy=Always`, and did not copy the development stack's `SameAsRequest` (carried from the M2
review). It relied on browsers treating localhost as a secure context.

The first deployment run failed on the first anti-forgery request with a 500:
`InvalidOperationException: The antiforgery system has the configuration value
AntiforgeryOptions.Cookie.SecurePolicy = Always, but the current request is not an SSL request.` ASP.NET Core
checks the scheme of the request itself, not the client's idea of a secure context. So `Always` plus plain HTTP
cannot sign anyone in, on localhost or anywhere else.

The production shape the runbook prescribed, TLS terminated in front of the app, was broken the same way. The app
never read `X-Forwarded-Proto`, so behind a TLS proxy every request still looked like HTTP.

## Decision

- **A TLS-terminating proxy in the deployment.** `deploy/compose.deploy.yaml` adds `proxy`: Caddy, pinned by digest
  (`caddy:2.11.3-alpine`). It is published only on `127.0.0.1:${WMA_PORT}`, and its internal CA issues
  certificates for `localhost`, `127.0.0.1` and the service name `proxy`. The app has no published port.
- **Cookies stay `Always`.** Nothing in the deployment copies `SameAsRequest`. The smoke test asserts that the
  session and token cookies are `Secure`.
- **A trust gate for forwarded headers.** `Proxy:TrustForwardedHeaders` (default false) turns on
  `UseForwardedHeaders` for `X-Forwarded-For` and `X-Forwarded-Proto`. They count only from
  `Proxy:TrustedNetworks`, the deployment's own subnet. Each deploy-shaped project has a fixed one
  (`scripts/lib.sh`), and the app refuses to start with trust on and no network. The proxy is also the app's sole
  client. (Release review: this replaced the earlier "from any address".)
  - `SessionTests.Behind_a_TLS_proxy_…` sets the request's remote address. From the trusted subnet, the token is
    issued with a `Secure` cookie. From another address, or with trust off, the forwarded scheme is ignored.
  - Another test checks that the app refuses to start with trust on and no network.
- **The smoke client runs in the proxy's network namespace.** `deploy/smoke.sh` accepts only `https` localhost
  URLs and finds the JH proxy container that publishes that port. It runs `deploy/smoke.mjs` in a pinned Node
  container with `--network container:<proxy>`, so `https://127.0.0.1:8443` inside is the proxy itself.
  - TLS is verified against the proxy's own root CA, read from the container.
  - The host needs only Docker: no host curl or Python, no host networking, no published app port.
- Clients on the deployment network (the k6 performance run) use `https://proxy:8443` and skip verification of the
  local CA. They measure latency, not trust.

## Consequences

- Caddy keeps its state under `/tmp` in the container, because the image's `/data` is root-owned and the container
  runs as the host user. A recreated proxy issues a new local CA; clients read it again each run.
- Measured latency includes the TLS hop through the proxy, as a real client's would.
- Anything beyond the local machine needs a real certificate in place of `tls internal` (`docs/runbooks/deploy.md`).
