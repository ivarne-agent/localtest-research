#!/usr/bin/env bash
# Start-up time of a container: from `podman start` returning to the first 200 on its health endpoint, called on the
# container's address in the stack's network (the runner's own probe; the front door does not route /health), polling
# every 0.1 s; then its resident memory after a settle time.
#   time-start.sh <container> <port> [path, default /health] [settle seconds, default 20]
set -euo pipefail
C=$1 PORT=$2 HPATH=${3:-/health} SETTLE=${4:-20}
podman stop -t 5 "$C" >/dev/null
t0=$(date +%s%N)
podman start "$C" >/dev/null
IP=$(podman inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$C")
until [[ "$(curl -s -o /dev/null -w '%{http_code}' "http://$IP:$PORT$HPATH")" == 200 ]]; do
  sleep 0.1
  if (( ($(date +%s%N) - t0) / 1000000000 > 120 )); then echo "$C: not healthy after 120 s"; exit 1; fi
done
t1=$(date +%s%N)
sleep "$SETTLE"
echo "$C: healthy after $(( (t1 - t0) / 1000000 )) ms; memory ${SETTLE} s later: $(podman stats --no-stream --format '{{.MemUsage}}' "$C")"
