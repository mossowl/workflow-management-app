#!/usr/bin/env bash
# Smoke test of a local deployment (U16, R27): sign in, create, assign, comment, progress, resolve, read the
# notification, sign out. Prints each step with its request ID and exits non-zero at the first failure.
#   deploy/smoke.sh https://127.0.0.1:8443
# Only localhost URLs are accepted. The deployment is plain loopback behind a local TLS proxy; this script is not a
# check for remote environments, and it sends the demo password.
# Runs its client in a pinned Node container that shares the network namespace of the deployment's proxy (the one
# publishing that port), so nothing but Docker is needed on the host and no host networking is used.
set -euo pipefail
cd "$(dirname "$0")/.."
source scripts/lib.sh

URL="${1:-}"
if ! [[ "$URL" =~ ^https://(127\.0\.0\.1|localhost|\[::1\]):([0-9]+)/?$ ]]; then
  echo "usage: deploy/smoke.sh https://127.0.0.1:<port>  (only localhost URLs are allowed)" >&2
  exit 2
fi
PORT="${BASH_REMATCH[2]}"

PROXY="$(docker ps -q --filter label=jobs.team=jh --filter label=com.docker.compose.service=proxy --filter "publish=$PORT")"
if [ -z "$PROXY" ] || [ "$(wc -l <<< "$PROXY")" -ne 1 ]; then
  echo "no single JH deployment proxy publishes port $PORT" >&2
  exit 1
fi
CA="$(docker exec "$PROXY" cat /tmp/caddy/data/caddy/pki/authorities/local/root.crt)"

jh_run 0.5 256m --network "container:$PROXY" -e SMOKE_CA="$CA" -v "$PWD/deploy/smoke.mjs:/smoke/smoke.mjs:ro" -v "$PWD/deploy/cookie-jar.mjs:/smoke/cookie-jar.mjs:ro" \
  "$NODE_IMAGE" node /smoke/smoke.mjs
