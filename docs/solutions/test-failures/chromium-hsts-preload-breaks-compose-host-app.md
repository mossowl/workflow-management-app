---
title: Chromium forces HTTPS for a compose service named app, so browser tests cannot reach http://app:8080
date: 2026-10-11
category: test-failures
module: browser tests
problem_type: test_failure
component: infrastructure
symptoms:
  - "Headless Chromium in the Playwright container fails http://app:8080 with ERR_SSL_PROTOCOL_ERROR"
  - "curl to the same URL from another container succeeds, and the app is healthy"
root_cause: config_error
resolution_type: config_change
severity: medium
retire_when: "The browser-facing service is no longer reached by a hostname that is (or ends in) an HSTS-preloaded TLD; check the host in the Playwright baseURL and any browser-driven script."
tags: [playwright, chromium, hsts, preload, docker-compose, hostname, app-tld, dev-tld]
---

# Chromium forces HTTPS for a compose service named app, so browser tests cannot reach http://app:8080

## Problem

The compose service that serves the application is named `app`. Inside the compose network its DNS name is `app`, so `http://app:8080` is the obvious base URL for a browser running in the Playwright container. Chromium never sends that plain-HTTP request: it treats the host `app` as the `.app` top-level domain, which is on the HSTS preload list, upgrades the URL to `https://app:8080`, and the TLS handshake against the plain-HTTP server fails.

## Symptoms

- In the M1 browser check, Chromium (pinned Playwright image `v1.64.0-noble`) failed `http://app:8080/...` with `ERR_SSL_PROTOCOL_ERROR`.
- The app was healthy. The same URL works from non-browser clients, because only browsers apply the HSTS preload list.

## What Didn't Work

- **Treating it as an app or TLS misconfiguration.** The server never offered TLS, and every non-browser client succeeded. The upgrade happens inside the browser before any request is sent.
- **Expecting the dev-only `Secure`/`SameAsRequest` cookie settings to matter.** The failure is earlier than cookies: no HTTP request reaches the server at all.

## Solution

Do not let a browser reach the app through a host that is an HSTS-preloaded TLD.

- **Verified in M1:** the browser check pointed Chromium at the app container's IP address, and the deep link, assets, and `/health/ready` all returned 200 (`docs/evidence/m1.md`, exit criterion 2).
- **For U11 (the Playwright suites):** give the app service a network alias that is not a preloaded TLD, and use it as the Playwright `baseURL`. A container IP is not stable across runs, so the alias is the durable form:

  ```yaml
  # compose.yaml, app service (directional)
  networks:
    default:
      aliases: [wma-web]
  ```

  Then `baseURL: http://wma-web:8080`. The same applies to the `app-short-session` instance in the `e2e` profile.

The alias form is the planned U11 fix and has not yet been run. It rests on the same mechanism as the verified IP workaround: any host that is not a preloaded name is left on plain HTTP.

## Why This Works

Chromium ships a compiled-in HSTS preload list, and Google's own TLDs, including `.app` and `.dev`, are preloaded as whole TLDs. A single-label host such as `app` is that TLD itself, so Chromium applies the rule before resolving or connecting and rewrites the scheme to HTTPS. Compose DNS is irrelevant: the name resolves correctly, but the browser never makes a plain-HTTP connection to it. An IP literal or a non-preloaded alias has no HSTS entry, so the request stays on HTTP.

## Prevention

- Name browser-facing compose hosts (service names or aliases) with something that is not a TLD. Avoid at least `app` and `dev`. In this repo the `dev` service is never browsed, so it is safe as long as it stays that way.
- When a browser test fails with `ERR_SSL_PROTOCOL_ERROR` or a TLS error against a plain-HTTP compose service, check the hostname against the HSTS preload list before debugging the server.
- U11's first browser spec exercises the `baseURL`, so a regression to `http://app:8080` fails immediately rather than silently.

## Related Issues

- `docs/evidence/m1.md`: the M1 browser check and the observed failure.
- Plan KTD17 and U11 in `docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md`: where the Playwright `baseURL` and the `app-short-session` instance are defined.
