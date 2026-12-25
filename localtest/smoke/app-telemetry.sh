#!/usr/bin/env bash
# An app's telemetry reaches the stack's OTLP receiver, in one trace with the front door's and the platform's spans
# (TODO.md task 54). Run it while the app runs against localtest-v2 (studioctl run, or the Aspire package's dashboard is
# not covered) and the stack has a receiver: the monitoring group (read back from VictoriaTraces through Grafana, as
# smoke/lib/traces.sh does) or minimal mode (read from otel-files' JSON Lines files in TELEMETRY_DIR, default
# $STUDIOCTL_HOME/data/infra/localtest-v2/telemetry).
#
#   smoke/app-telemetry.sh ORG/APP [USER_ID PARTY_ID]
#
# It creates one instance through the front door as the test user (default 1337, party 501337; the v8 sample ttd/testapp
# has 20001 and 520001 in its testData.json) with a traceparent of its own, then checks:
#   1. the app's service.name (the app's name) has a server span in the receiver within 90 s;
#   2. one of the app's traces also has spans of the front door (localtest) and of Storage (storage, or in minimal mode
#      the front door's emulation and the real Storage): the app's outgoing calls go through the front door, which
#      continues the app's trace, on to the platform;
# and reports, without failing, whether the app's server span joined the caller's trace: app-lib starts a trace of its
# own for every incoming request (ConfigureRootRequestPropagation, both app-lib 8 and 9), so it does not.
# Prints one ok/FAIL line per check and the trace ids; exit status non-zero when a check fails.
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
# shellcheck source-path=SCRIPTDIR source=lib/traces.sh
. "$HERE/lib/traces.sh"
BASE=${BASE:-${LOCALTEST_ORIGIN:-http://local.altinn.cloud:8000}}
APP_ID=${1:?usage: app-telemetry.sh ORG/APP [USER_ID PARTY_ID]}
USER_ID=${2:-1337} PARTY_ID=${3:-501337}
SERVICE=${APP_ID#*/}
TELEMETRY_DIR=${TELEMETRY_DIR:-${STUDIOCTL_HOME:-$HOME/.config/altinn-studio}/data/infra/localtest-v2/telemetry}
FAIL=0
check() { local label=$1 expected=$2 actual=$3; if [[ "$actual" == "$expected" ]]; then printf 'ok   %-60s %s\n' "$label" "$actual"; else printf 'FAIL %-60s %s (expected %s)\n' "$label" "$actual" "$expected"; FAIL=1; fi; }

if localtest_monitoring_up "$BASE"; then MODE=monitoring; elif [[ -d "$TELEMETRY_DIR" ]]; then MODE=files; else
  echo "FAIL no receiver: neither the monitoring group (Grafana) nor the telemetry folder $TELEMETRY_DIR"; exit 1
fi
echo "receiver: $MODE"

TOKEN=$(curl -sf "$BASE/Home/GetTestUserToken?userId=$USER_ID&authenticationLevel=2" | tr -d '"')
read -r CALLER TP < <(localtest_traceparent)
STATUS=$(curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/$APP_ID/instances?instanceOwnerPartyId=$PARTY_ID" \
  -H "Authorization: Bearer $TOKEN" -H "traceparent: $TP")
check "an instance created through the front door" 201 "$STATUS"

# files_traces SERVICE: the trace ids of SERVICE's server spans, newest first. files_services TRACE: service:count.
files_traces() {
  cat "$TELEMETRY_DIR/$1"/traces*.jsonl 2>/dev/null | python3 -I -c 'import sys, json
spans = []
for l in sys.stdin:
    if l.strip():
        for rs in json.loads(l).get("resourceSpans", []):
            for ss in rs["scopeSpans"]:
                spans += [(s["startTimeUnixNano"], s["traceId"]) for s in ss["spans"] if s.get("kind") == 2]
seen = []
for _, t in sorted(spans, reverse=True):
    if t not in seen:
        seen.append(t)
print("\n".join(seen))'
}
files_services() {
  cat "$TELEMETRY_DIR"/*/traces*.jsonl 2>/dev/null | python3 -I -c 'import sys, json, collections
c = collections.Counter()
for l in sys.stdin:
    if l.strip():
        for rs in json.loads(l).get("resourceSpans", []):
            svc = next(a["value"]["stringValue"] for a in rs["resource"]["attributes"] if a["key"] == "service.name")
            c[svc] += sum(1 for ss in rs["scopeSpans"] for s in ss["spans"] if s["traceId"] == sys.argv[1])
print(" ".join(f"{k}:{v}" for k, v in sorted(c.items()) if v))' "$1"
}
traces() { if [[ $MODE == monitoring ]]; then localtest_server_traces "$BASE" "$1"; else files_traces "$1"; fi; }
services() { if [[ $MODE == monitoring ]]; then localtest_trace_services "$BASE" "$1"; else files_services "$1"; fi; }

JOINED="" FOUND=""
for _ in $(seq 1 90); do
  TRACES=$(traces "$SERVICE")
  if [[ -n "$TRACES" ]]; then
    for T in $TRACES; do
      S=$(services "$T")
      if [[ " $S" == *" localtest:"* && " $S" == *" storage:"* && " $S" == *" $SERVICE:"* ]]; then JOINED="$T $S"; break; fi
    done
    FOUND=yes
    [[ -n "$JOINED" ]] && break
  fi
  sleep 1
done
check "a server span from service.name $SERVICE" yes "${FOUND:-no}"
check "one trace with $SERVICE, localtest and storage spans" yes "$([[ -n "$JOINED" ]] && echo yes || echo "no (traces: $(echo "$TRACES" | wc -w))")"
[[ -n "$JOINED" ]] && echo "     trace ${JOINED%% *}: ${JOINED#* }"
echo "info the caller's trace $CALLER: $(services "$CALLER") (app-lib starts its own trace for an incoming request; $SERVICE in it: $([[ " $(services "$CALLER")" == *" $SERVICE:"* ]] && echo yes || echo no))"
exit $FAIL
