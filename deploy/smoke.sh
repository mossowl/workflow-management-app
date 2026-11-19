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

NODE_IMAGE="node:24.21.0-bookworm-slim@sha256:d6aa754f16b3197301076f047b5def2f02ea1dbbc2ca920407d46d7ec7f87b20"
exec docker run --rm --network "container:$PROXY" --user "$(id -u):$(id -g)" \
  --label jobs.team=jh --label jobs.repo=workflow-management-app --cpus 0.5 --memory 256m --memory-swap 256m \
  -e SMOKE_CA="$CA" -v "$PWD/deploy/smoke.mjs:/smoke/smoke.mjs:ro" \
  "$NODE_IMAGE" node /smoke/smoke.mjs
