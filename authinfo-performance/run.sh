#!/usr/bin/env bash
# Runs the four scenarios of authinfo.k6.js against the running stack and prints, per scenario, the request rate,
# the latency and the CPU the Storage and PDP containers used per request (from their cgroups' cpu.stat).
#   ./run.sh <label> [VUS] [DURATION]   output and k6 summaries in $OUT (default ./results/<label>)
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
LABEL=${1:?label}; VUS=${2:-8}; DURATION=${3:-30s}; WARMUP=${WARMUP:-10s}
OUT=${OUT:-$HERE/results/$LABEL}; mkdir -p "$OUT"
RT=$(command -v podman || command -v docker)
cpu_usec() { # container -> usage_usec of its cgroup
  local path; path=$("$RT" inspect --format '{{.State.CgroupPath}}' "$1")
  awk '/^usage_usec/ {print $2}' "/sys/fs/cgroup${path}/cpu.stat"
}
{
printf '%-20s %8s %9s %9s %9s %14s %12s %8s\n' scenario req/s med_ms p95_ms p99_ms storage_ms/req pdp_ms/req failed
for scenario in decision decision-with-task authinfo authinfo-no-token; do
  expect=200; [[ "$scenario" == authinfo-no-token && "${REQUIRES_TOKEN:-0}" == 1 ]] && expect=401
  # Warm-up run first (JIT, caches, connection pools), not measured.
  k6 run -q -e SCENARIO="$scenario" -e EXPECT="$expect" -e VUS="$VUS" -e DURATION="$WARMUP" "$HERE/authinfo.k6.js" >/dev/null 2>&1 || true
  s0=$(cpu_usec localtest-v2-storage); p0=$(cpu_usec localtest-v2-authorization)
  k6 run -q -e SCENARIO="$scenario" -e EXPECT="$expect" -e VUS="$VUS" -e DURATION="$DURATION" \
    --summary-export "$OUT/$scenario.json" "$HERE/authinfo.k6.js" >"$OUT/$scenario.txt" 2>&1 || true
  s1=$(cpu_usec localtest-v2-storage); p1=$(cpu_usec localtest-v2-authorization)
  python3 -I - "$OUT/$scenario.json" "$scenario" "$((s1 - s0))" "$((p1 - p0))" <<'PY'
import json, sys
f, name, s, p = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
m = json.load(open(f))["metrics"]
d = m["http_req_duration{scenario:load}"] if "http_req_duration{scenario:load}" in m else m["http_req_duration"]
n = m["iterations"]["count"]; rate = m["iterations"]["rate"]
failed = m["checks"]["fails"]
print(f"{name:<20} {rate:8.0f} {d['med']:9.2f} {d['p(95)']:9.2f} {d['p(99)']:9.2f} {s/1000/n:14.3f} {p/1000/n:12.3f} {failed:8d}")
PY
done
} | tee "$OUT/summary.txt"
