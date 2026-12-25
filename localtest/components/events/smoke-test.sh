#!/usr/bin/env bash
# Smoke test for the events component (production Altinn Events on the shared Postgres) in the running stack,
# everything through the proxy. Publishes app events the way app-lib does (service-owner token, the app's platform
# access token, an idempotency key), subscribes the way an integrator does, and reads the outcome back from the
# localtest inspection API. Resets the component's data first. Requires the stack (`studioctl env up -r localtest-v2`, see ../../README.md).
#   ./smoke-test.sh [BASE]   (default http://local.altinn.cloud:8000)
# 37 checks, 38 with the monitoring group (the OTLP span check). Run it before the Dialogporten and adapter smoke tests (or a few seconds after): their late dialog events
# would land after the reset and break "stored once".
set -uo pipefail
shopt -s lastpipe   # `inspect … | check` runs check in this shell, so a failure counts
HERE=$(cd "$(dirname "$0")" && pwd)
BASE=${1:-${LOCALTEST_ORIGIN:-http://local.altinn.cloud:8000}}
FAIL=0
check() { # name python-expression-on-d (stdin is JSON)
  if python3 -c "import json,sys; d=json.load(sys.stdin); sys.exit(0 if ($2) else 1)" 2>/dev/null; then echo "ok   $1"; else echo "FAIL $1"; FAIL=1; fi
}
expect() { # name expected actual
  if [[ "$2" == "$3" ]]; then echo "ok   $1"; else echo "FAIL $1 (expected $2, got $3)"; FAIL=1; fi
}
inspect() { curl -s "$BASE/events/api/localtest/$1"; }
# The pipeline is asynchronous (local queues, the claim loop): wait until the inspection API shows the expected state.
waitfor() { # path python-expression
  for _ in $(seq 1 30); do inspect "$1" | python3 -c "import json,sys; d=json.load(sys.stdin); sys.exit(0 if ($2) else 1)" 2>/dev/null && return 0; sleep 1; done; return 1
}
uuid() { cat /proc/sys/kernel/random/uuid; }

for _ in $(seq 1 60); do curl -sf -o /dev/null "$BASE/events/api/localtest/events" && break; sleep 1; done
expect "reset" 204 "$(curl -s -o /dev/null -w '%{http_code}' -X DELETE "$BASE/events/api/localtest/events?subscriptions=true")"

ORG=$(curl -s "$BASE/Home/GetTestOrgToken?org=ttd&orgNumber=991825827" | tr -d '"')
PAT=$("$HERE/../../certs/mint-platform-access-token.sh" ttd testapp)
# The PDP decides who may receive ttd/testapp events from the app policy, as the app runner pushes it.
STUDIO=$(curl -s "$BASE/Home/GetTestStudioToken" | tr -d '"')
expect "push ttd/testapp policy" 200 "$(sed -e 's/\[ORG\]/ttd/g' -e 's/\[org\]/ttd/g' -e 's/\[APP\]/testapp/g' -e 's/\[app\]/testapp/g' "$HERE/../../smoke/apps/ttd/testapp/policy.xml" \
  | curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $STUDIO" -H 'Content-Type: application/xml' -X POST "$BASE/authorization/api/v1/policies?org=ttd&app=testapp" --data-binary @-)"
# The PDP caches policies; drop its caches so the pushed version is the one decided on.
curl -s -o /dev/null -X POST "$BASE/authorization/api/localtest/refresh"

event() { # type party alternativesubject
  printf '{"specversion":"1.0","source":"%s/ttd/testapp/instances/%s/%s","type":"%s","subject":"/party/%s","alternativesubject":"%s"}' "$BASE" "$2" "$(uuid)" "$1" "$2" "$3"
}
publish() { # body [idempotency-key] [platform-access-token]
  curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/events/api/v1/app" -H "Authorization: Bearer $ORG" -H "PlatformAccessToken: ${3:-$PAT}" \
    ${2:+-H "Idempotency-Key: $2"} -H Content-Type:application/json -d "$1"
}

echo "== publish"
KEY=$(uuid); BODY=$(event app.instance.created 512345 /person/01039012345)
expect "POST app with service-owner and platform access token" 201 "$(publish "$BODY" "$KEY")"
expect "same idempotency key again (accepted, not stored)" 201 "$(publish "$BODY" "$KEY")"
expect "platform access token of another org" 401 "$(publish "$(event app.instance.created 512345 /person/01039012345)" "" "$("$HERE/../../certs/mint-platform-access-token.sh" skd testapp)")"
expect "no platform access token" 403 "$(curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/events/api/v1/app" -H "Authorization: Bearer $ORG" -H Content-Type:application/json -d "$BODY")"
waitfor events 'len(d["items"]) == 1 and d["items"][0]["status"] == "processed"' && echo "ok   stored once and processed by the claim loop" || { echo "FAIL stored once and processed"; FAIL=1; }
inspect events | check "org, app and instance derived" 'd["items"][0]["org"] == "ttd" and d["items"][0]["app"] == "testapp" and d["items"][0]["instance"].startswith("512345/") and d["items"][0]["idempotencyKey"] is not None'
inspect tracelog | check "trace log: Registered twice, DuplicateIdempotencyKeySkipped once" '[t["activity"] for t in d].count("Registered") == 2 and [t["activity"] for t in d].count("DuplicateIdempotencyKeySkipped") == 1'

echo "== subscriptions"
subscribe() { curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/events/api/v1/subscriptions" -H "Authorization: Bearer $ORG" -H Content-Type:application/json -d "{\"endPoint\":\"$1\",\"sourceFilter\":\"$BASE/ttd/testapp\"}"; }
SINK="$BASE/events/api/v1/tests/webhookreceiver"; EXTERNAL="https://webhook.example.com/altinn"
expect "subscribe the production test sink (http, inside the stack)" 201 "$(subscribe "$SINK")"
expect "subscribe an external endpoint" 201 "$(subscribe "$EXTERNAL")"
waitfor subscriptions 'len(d) == 2 and all(s["validated"] for s in d)' && echo "ok   both validated by the production handshake" || { echo "FAIL both validated"; FAIL=1; }
inspect deliveries | check "validation delivered to the sink, captured for the external endpoint" \
  '{(x["kind"], x["mode"], x["endpoint"], x["responseStatus"]) for x in d} == {("validation", "delivered", "'"$SINK"'", 200), ("validation", "captured", "'"$EXTERNAL"'", 200)}'

echo "== delivery"
expect "publish an org-owned event (Register main-unit lookup)" 201 "$(publish "$(event app.instance.process.completed 500000 /org/991825827)")"
waitfor events 'len(d["items"]) == 2 and d["items"][1]["status"] == "processed" and d["items"][1]["deliveries"]["total"] == 2' \
  && echo "ok   processed and sent to both subscribers" || { echo "FAIL processed and sent to both subscribers"; FAIL=1; }
inspect events | check "one delivered, one captured" 'd["items"][1]["deliveries"] == {"total": 2, "delivered": 1, "captured": 1, "failed": 0}'
inspect tracelog | check "trace log: OutboundQueue (PDP permit) and WebhookPostResponse 200 per subscription" \
  'sum(t["activity"] == "OutboundQueue" for t in d) == 2 and sum(t["activity"] == "WebhookPostResponse" and t.get("responseCode") == 200 for t in d) == 2'
ID=$(inspect events | python3 -c 'import json,sys; print(json.load(sys.stdin)["items"][1]["id"])')
inspect "events/$ID" | check "event detail: CloudEvent, trace log and deliveries" 'd["items"][0]["cloudEvent"]["id"] == "'"$ID"'" and len(d["traceLog"]) >= 5 and len(d["deliveries"]) == 2'

echo "== production read API"
# registeredtime comes from upstream's column default `now() at time zone 'utc'`, right only on a Postgres session in UTC
# (studioctl runs the stack's Postgres in UTC since task 12; under Europe/Oslo it was stored two hours early).
expect "registeredTime within 60 s of now (UTC)" "yes" "$(inspect events | python3 -c 'import json,sys,datetime as t; now=t.datetime.now(t.timezone.utc); ages=[(now-t.datetime.fromisoformat(e["registeredTime"])).total_seconds() for e in json.load(sys.stdin)["items"]]; print("yes" if ages and all(abs(a) < 60 for a in ages) else "ages %s" % [round(a) for a in ages])')"
# Production returns only events up to the last one registered at least 30 seconds ago (getappevents_v2; while no event is
# that old there is no limit at all, so the hold-back is checked with a third event published after the wait).
sleep 31
curl -s "$BASE/events/api/v1/app/ttd/testapp?after=0" -H "Authorization: Bearer $ORG" | check "GET app/ttd/testapp returns both events (PDP-filtered, after the 30 s delay)" 'len(d) == 2'
publish "$(event app.instance.process.completed 500000 /org/991825827)" >/dev/null
waitfor events 'len(d["items"]) == 3' || { echo "FAIL third event registered"; FAIL=1; }
curl -s "$BASE/events/api/v1/app/ttd/testapp?after=0" -H "Authorization: Bearer $ORG" | check "GET app/ttd/testapp holds back the event registered seconds ago" 'len(d) == 2'

echo "== reset"
expect "DELETE events keeps subscriptions" 204 "$(curl -s -o /dev/null -w '%{http_code}' -X DELETE "$BASE/events/api/localtest/events")"
inspect events | check "no events left" 'd["items"] == []'
inspect subscriptions | check "subscriptions kept" 'len(d) == 2'

echo "== Slack endpoints (task 12)"
# Production wraps the event for hooks.slack.com as {"text": "<event>"} (SlackEnvelope); under LocalOnly it is captured.
curl -s -o /dev/null -X DELETE "$BASE/events/api/localtest/events?subscriptions=true"
SLACK="https://hooks.slack.com/services/T0LOCAL/B0LOCAL/localtest"
expect "subscribe a Slack endpoint" 201 "$(subscribe "$SLACK")"
waitfor subscriptions 'len(d) == 1 and d[0]["validated"]' || { echo "FAIL Slack subscription validated"; FAIL=1; }
publish "$(event app.instance.created 512345 /person/01039012345)" >/dev/null
waitfor events 'len(d["items"]) == 1 and d["items"][0]["deliveries"]["total"] == 1' || true
ID=$(inspect events | python3 -c 'import json,sys; i=json.load(sys.stdin)["items"]; print(i[0]["id"] if i else "")')
inspect deliveries | check "Slack deliveries recorded with their event: the validation as a validation, the event under its id" \
  'sorted((x["kind"], x["eventType"], x["eventId"] is not None) for x in d) == [("event", "app.instance.created", True), ("validation", "platform.events.validatesubscription", True)] and any(x["eventId"] == "'"$ID"'" and x["requestBody"].startswith("{\"text\": ") for x in d)'
inspect events | check "the event's delivery counts include the Slack delivery" 'd["items"][0]["deliveries"] == {"total": 1, "delivered": 0, "captured": 1, "failed": 0}'

echo "== reset drops what is still queued (task 12)"
# A receiver on this machine (host.docker.internal, delivered under LocalOnly) accepts the validation and answers 503
# to events, so the event's delivery is retried from Wolverine's in-memory queues (1 s, then 2 s, 5 s, ...).
curl -s -o /dev/null -X DELETE "$BASE/events/api/localtest/events?subscriptions=true"
RECV_DIR=$(mktemp -d)
python3 -I -c '
import http.server, json, sys, time
log = open(sys.argv[1], "a", buffering=1)
class H(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0)) or 0)
        try: kind = json.loads(body).get("type")
        except Exception: kind = None
        log.write("%f %s\n" % (time.time(), kind))
        self.send_response(200 if kind == "platform.events.validatesubscription" else 503); self.send_header("Content-Length", "0"); self.end_headers()
    def log_message(self, *a): pass
s = http.server.ThreadingHTTPServer(("0.0.0.0", 0), H)
open(sys.argv[2], "w").write(str(s.server_port))
s.serve_forever()' "$RECV_DIR/posts" "$RECV_DIR/port" &
RECV_PID=$!
for _ in $(seq 1 50); do [[ -s "$RECV_DIR/port" ]] && break; sleep 0.1; done
RECEIVER="http://host.docker.internal:$(cat "$RECV_DIR/port")/hook"
expect "subscribe a receiver on this machine that fails event deliveries" 201 "$(subscribe "$RECEIVER")"
waitfor subscriptions 'len(d) == 1 and d[0]["validated"]' || { echo "FAIL receiver subscription validated"; FAIL=1; }
publish "$(event app.instance.created 512345 /person/01039012345)" >/dev/null
waitfor deliveries 'any(x["kind"] == "event" and x["responseStatus"] == 503 for x in d)' \
  && echo "ok   the delivery failed with 503 and is queued for retry" || { echo "FAIL the delivery failed with 503"; FAIL=1; }
expect "DELETE events while the retry is queued" 204 "$(curl -s -o /dev/null -w '%{http_code}' -X DELETE "$BASE/events/api/localtest/events")"
RESET_AT=$(date +%s.%N)
sleep 10   # the cooldown retry (1 s) and the first two scheduled ones (2 s, 5 s) would have run by now
EVENT_POSTS_AFTER=$(python3 -I -c 'import sys; print(sum(1 for l in open(sys.argv[1]) if float(l.split()[0]) > float(sys.argv[2]) and l.split()[1] != "platform.events.validatesubscription"))' "$RECV_DIR/posts" "$RESET_AT")
inspect deliveries | check "no delivery recorded after the reset (the queued retries were dropped)" 'd == []'
inspect tracelog | check "no trace log row after the reset" 'd == []'
expect "the receiver got no event POST after the reset" 0 "$EVENT_POSTS_AFTER"
publish "$(event app.instance.created 512345 /person/01039012345)" >/dev/null
waitfor deliveries 'any(x["kind"] == "event" for x in d)' \
  && echo "ok   an event published after the reset is still delivered" || { echo "FAIL an event published after the reset is still delivered"; FAIL=1; }
curl -s -o /dev/null -X DELETE "$BASE/events/api/localtest/events?subscriptions=true"
kill "$RECV_PID" 2>/dev/null; wait "$RECV_PID" 2>/dev/null; rm -rf "$RECV_DIR"

echo "== Dialogporten sources are not one app (sites 4 and 5, task 12)"
# Two dialogs on the platform host, one for ttd/testapp (its policy lets org ttd read) and one for an app whose policy does not.
# Production caches org ttd's decision per dialog URL; cut to .../dialogporten/api, the second would reuse the first's Permit.
curl -s -o /dev/null -X DELETE "$BASE/events/api/localtest/events?subscriptions=true"
PUB=$(curl -s "$BASE/Home/GetTestOrgToken?org=ttd&orgNumber=991825827&scopes=altinn:events.publish%20altinn:events.publish.admin" | tr -d '"')
# The second app gets the fixture policy so org ttd may subscribe, then a copy for org skd, so its events are not
# authorized for org ttd (the PDP's caches dropped after each push).
OTHER=events-smoke-other
pushpol() { sed -e "$1" -e 's/\[ORG\]/ttd/g' -e 's/\[org\]/ttd/g' -e "s/\[APP\]/$OTHER/g" -e "s/\[app\]/$OTHER/g" "$HERE/../../smoke/apps/ttd/testapp/policy.xml" \
  | curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $STUDIO" -H 'Content-Type: application/xml' -X POST "$BASE/authorization/api/v1/policies?org=ttd&app=$OTHER" --data-binary @-
  curl -s -o /dev/null -X POST "$BASE/authorization/api/localtest/refresh"; }
resub() { curl -s -o /dev/null -w '%{http_code}' -X POST "$BASE/events/api/v1/subscriptions" -H "Authorization: Bearer $ORG" -H Content-Type:application/json -d "{\"endPoint\":\"$SINK\",\"resourceFilter\":\"urn:altinn:resource:app_ttd_$1\"}"; }
pushpol 's/x/x/' >/dev/null
expect "org ttd subscribes to app_ttd_testapp and app_ttd_$OTHER by resource" "201 201" "$(resub testapp) $(resub $OTHER)"
waitfor subscriptions 'len(d) == 2 and all(s["validated"] for s in d)' || { echo "FAIL subscriptions validated"; FAIL=1; }
pushpol 's/\[ORG\]/skd/g' >/dev/null   # every rule now names org skd (org ttd itself is a subject of the read rules)
dialog() { # app -> event id
  local id; id=$(uuid)
  curl -s -o /dev/null -X POST "$BASE/events/api/v1/events" -H "Authorization: Bearer $PUB" -H 'Content-Type: application/cloudevents+json' \
    -d "{\"specversion\":\"1.0\",\"id\":\"$id\",\"time\":\"$(date -u +%Y-%m-%dT%H:%M:%SZ)\",\"type\":\"dialogporten.dialog.created.v1\",\"source\":\"$BASE/dialogporten/api/v1/enduser/dialogs/$(uuid)\",\"subject\":\"/party/500000\",\"resource\":\"urn:altinn:resource:app_ttd_$1\"}"
  echo "$id"
}
D1=$(dialog testapp)
waitfor "events/$D1" 'd["items"][0]["status"] == "processed" and len(d["deliveries"]) == 1' || { echo "FAIL dialog event for ttd/testapp delivered"; FAIL=1; }
D2=$(dialog $OTHER)   # within the 5 s cache lifetime of the first decision
waitfor "events/$D2" 'd["items"][0]["status"] == "processed" and any(t["activity"] == "Unauthorized" for t in d["traceLog"])' || true
inspect "events/$D2" | check "the other app's dialog event is not authorized by the first one's cached decision" \
  'any(t["activity"] == "Unauthorized" for t in d["traceLog"]) and not any(t["activity"] == "OutboundQueue" for t in d["traceLog"]) and d["deliveries"] == []'
# With the subscribe scope a generic subscription is refused for its missing resource filter; without sites 4 and 5
# the filter took the app path (AppSubscriptionService: 400 "A valid subject to the authenticated identity is required").
SUB=$(curl -s "$BASE/Home/GetTestOrgToken?org=ttd&orgNumber=991825827&scopes=altinn:events.subscribe" | tr -d '"')
expect "a .../dialogporten/api source filter is a generic subscription (400 'Resource filter is required.')" "400 Resource filter is required." \
  "$(curl -s -w ' %{http_code}' -X POST "$BASE/events/api/v1/subscriptions" -H "Authorization: Bearer $SUB" -H Content-Type:application/json -d "{\"endPoint\":\"$SINK\",\"sourceFilter\":\"$BASE/dialogporten/api\"}" | python3 -I -c 'import sys; b,c=sys.stdin.read().rsplit(" ",1); print(c, b.strip().strip(chr(34)))')"
curl -s -o /dev/null -X DELETE "$BASE/events/api/localtest/events?subscriptions=true"

# OTLP (TODO.md task 53): with the monitoring group up, studioctl sets OTEL_EXPORTER_OTLP_ENDPOINT and OTEL_SERVICE_NAME,
# so a request with our traceparent shows up as a server span named events in VictoriaTraces (../../smoke/lib/traces.sh).
# shellcheck source-path=SCRIPTDIR source=../../smoke/lib/traces.sh
. "$(cd "$(dirname "$0")" && pwd)/../../smoke/lib/traces.sh"
if localtest_monitoring_up "$BASE"; then
  read -r TRACE TP < <(localtest_traceparent)
  curl -s -o /dev/null -H "traceparent: $TP" "$BASE/events/api/v1/subscriptions"
  SPANS=$(localtest_wait_spans "$BASE" "$TRACE" events)
  expect "OTLP: a server span from service.name events" yes "$([[ " $SPANS" == *" 2:"* ]] && echo yes || echo "no: $SPANS")"
else
  echo "skip the OTLP span check (the monitoring group is not up)"
fi
[[ $FAIL == 0 ]] && echo "all ok" || { echo "some checks failed"; exit 1; }
