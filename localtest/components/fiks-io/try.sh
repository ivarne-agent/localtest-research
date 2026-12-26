#!/usr/bin/env bash
# Runs the broker and the fake on a network of their own, each port on a free loopback port, as a runner would
# (outside the stack: no manifest entry yet). Prints the two addresses for the harness. `./try.sh down` removes all.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
net=fiks-io-try
rabbitmq='docker.io/library/rabbitmq:4.4.2-alpine@sha256:7238c0fb55d0f18f338b675113e8d09222a2bf9749cd3bccc74e88a8fae99151'
image="${FIKS_IO_IMAGE:-localhost/localtest-fiks-io:try}"

if [[ "${1:-}" == down ]]; then
  podman rm -f fiks-io-try-broker fiks-io-try-fake >/dev/null 2>&1 || true
  podman network rm "$net" >/dev/null 2>&1 || true
  exit 0
fi

podman network exists "$net" || podman network create "$net" >/dev/null
podman run -d --name fiks-io-try-broker --network "$net" --network-alias fiks-io-broker -p 127.0.0.1::5672 \
  -v "$here/config/rabbitmq.conf:/etc/rabbitmq/rabbitmq.conf:ro,Z" \
  -v "$here/config/enabled_plugins:/etc/rabbitmq/enabled_plugins:ro,Z" \
  "$rabbitmq" >/dev/null
podman run -d --name fiks-io-try-fake --network "$net" --network-alias fiks-io -p 127.0.0.1::8080 \
  -v "$here/config:/etc/fiks-io:ro,Z" -e FiksIO__Amqp__Host=fiks-io-broker \
  "$image" >/dev/null
api="http://$(podman port fiks-io-try-fake 8080/tcp)"
amqp="$(podman port fiks-io-try-broker 5672/tcp)"
for _ in $(seq 1 120); do
  if curl -fsS "$api/health" >/dev/null 2>&1 && podman logs fiks-io-try-fake 2>&1 | grep -q "Queue fiksio.konto"; then break; fi
  sleep 0.5
done
echo "api=$api"
echo "amqp=$amqp"
