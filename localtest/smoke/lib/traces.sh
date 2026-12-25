# shellcheck shell=bash
# Spans in the monitoring group's trace store, for the components' OTLP checks (TODO.md task 53: a component exports
# over OTLP exactly when OTEL_EXPORTER_OTLP_ENDPOINT is set, which studioctl does while the collector runs, with
# OTEL_SERVICE_NAME set to the manifest name). Source it; it defines six functions and sets nothing else:
#
#   localtest_monitoring_up BASE          status 0 when the front door at BASE routes Grafana (the monitoring group is up)
#   localtest_traceparent                 prints "TRACE_ID TRACEPARENT": a new sampled trace id and a W3C traceparent
#                                         header value in it, to send with the request whose spans are looked up
#   localtest_spans BASE TRACE SERVICE    prints "kind:name" of the spans in TRACE whose service.name is SERVICE, sorted
#                                         by kind (2 server, 3 client), space separated; empty when there are none
#   localtest_wait_spans BASE TRACE SERVICE [SECONDS]
#                                         polls localtest_spans until it prints a server span (default 90 s; the exporters
#                                         batch for up to 5 s and VictoriaTraces makes spans searchable about 30 s later)
#                                         and prints its last answer
#   localtest_server_traces BASE SERVICE [MINUTES]
#                                         prints the trace ids of SERVICE's server spans in the last MINUTES (default
#                                         10), newest first, one per line: an app's own traces, which it starts for each
#                                         incoming request (app-lib's root request spans)
#   localtest_trace_services BASE TRACE   prints "service:count" for every service.name with spans in TRACE, sorted
#
# The spans are read from VictoriaTraces through Grafana's datasource proxy (LogsQL), as the front door's check does
# (../../localtest/smoke-test.sh).
#
#   . "$HERE/../../smoke/lib/traces.sh"
#   if localtest_monitoring_up "$BASE"; then
#     read -r TRACE TP < <(localtest_traceparent)
#     curl -s -o /dev/null -H "traceparent: $TP" "$BASE/register/api/localtest/test-users"
#     SPANS=$(localtest_wait_spans "$BASE" "$TRACE" register)
#   fi

localtest_monitoring_up() {
  local base=${1:?localtest_monitoring_up: BASE}
  [[ -n "$(curl -s -m 10 "$base/localtest/api/routes" 2>/dev/null | python3 -I -c 'import sys, json; print(next((r.get("address") or "" for r in json.load(sys.stdin)["platform"] if r["service"] == "grafana"), ""))' 2>/dev/null)" ]]
}

localtest_traceparent() {
  python3 -I -c 'import secrets; t = secrets.token_hex(16); print(t, f"00-{t}-{secrets.token_hex(8)}-01")'
}

localtest_spans() {
  local base=${1:?localtest_spans: BASE} trace=${2:?localtest_spans: TRACE} service=${3:?localtest_spans: SERVICE}
  curl -s -m 10 "$base/grafana/api/datasources/proxy/uid/altinn-studio-traces-logsql/select/logsql/query" \
    --data-urlencode "query=_time:10m trace_id:=\"$trace\" \"resource_attr:service.name\":=\"$service\" | fields name, kind | sort by (kind)" \
    | python3 -I -c 'import sys, json; print(" ".join(json.loads(l)["kind"] + ":" + json.loads(l)["name"] for l in sys.stdin if l.strip()))' 2>/dev/null
}

localtest_wait_spans() {
  local base=${1:?localtest_wait_spans: BASE} trace=${2:?localtest_wait_spans: TRACE} service=${3:?localtest_wait_spans: SERVICE}
  local seconds=${4:-90} found=""
  for _ in $(seq 1 "$seconds"); do
    found=$(localtest_spans "$base" "$trace" "$service")
    [[ " $found" == *" 2:"* ]] && break
    sleep 1
  done
  printf '%s\n' "$found"
}

localtest_server_traces() {
  local base=${1:?localtest_server_traces: BASE} service=${2:?localtest_server_traces: SERVICE} minutes=${3:-10}
  curl -s -m 10 "$base/grafana/api/datasources/proxy/uid/altinn-studio-traces-logsql/select/logsql/query" \
    --data-urlencode "query=_time:${minutes}m \"resource_attr:service.name\":=\"$service\" kind:=2 | fields _time, trace_id | sort by (_time desc)" \
    | python3 -I -c 'import sys, json
seen = []
for l in sys.stdin:
    t = json.loads(l)["trace_id"] if l.strip() else ""
    if t and t not in seen:
        seen.append(t)
print("\n".join(seen))' 2>/dev/null
}

localtest_trace_services() {
  local base=${1:?localtest_trace_services: BASE} trace=${2:?localtest_trace_services: TRACE}
  curl -s -m 10 "$base/grafana/api/datasources/proxy/uid/altinn-studio-traces-logsql/select/logsql/query" \
    --data-urlencode "query=_time:30m trace_id:=\"$trace\" | stats by (\"resource_attr:service.name\") count() n" \
    | python3 -I -c 'import sys, json
r = [json.loads(l) for l in sys.stdin if l.strip()]
print(" ".join(sorted(x["resource_attr:service.name"] + ":" + x["n"] for x in r)))' 2>/dev/null
}
