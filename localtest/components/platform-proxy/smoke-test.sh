#!/usr/bin/env bash
# Smoke test for the platform proxy (task 71) in the running stack, through the front door.
#   studioctl env up -r localtest-v2                         (the default stack; AddAltinnLocaltest() under Aspire)
#   ./smoke-test.sh [BASE]                                   (default http://local.altinn.cloud:8000)
# Minimal mode has no proxy container: the front door answers the route itself, which localtest/smoke-test.sh checks;
# this test says so and exits 0.
#
# In order: the proxy is part of the stack and its liveness probe answers; a probe app is registered with the front door
# (its route is kept although provisioning it fails: nothing answers at its address) and becomes known to the proxy;
# through the app's route, /platform-proxy/ttd/<app>/, Register's parties/partylist and Profile's users/{id} with a user
# token and no PlatformAccessToken answer 200, while the same calls straight to the platform answer 401/403, so the
# proxy's token made the difference; a forged PlatformAccessToken and an l5d-client-id naming another app, sent through
# the route, still get 200 (the front door replaces the identity, the proxy the token), while the forged token alone is
# refused by the platform; a path naming no registered app is a 404. An app of a second org (ORG2, default digdir) gets
# 200 through its own route (the supervisor's proxy for that org) while ttd still works, and an org with no registered
# app is a 404. Then the token as it leaves the proxy: a second
# instance of the same image, on the stack's network with the same mounts, forwards to a capture server on this host;
# a request with the front door's identity header, a forged token and a forged subscription key comes out with exactly
# one PlatformAccessToken, whose header (RS256, kid the certificate's SHA-1 thumbprint in hex, x5t) is the one the front
# door's mockporten (as Altinn.Common.AccessTokenClient) writes, and whose claims name ttd as issuer and the app in
# urn:altinn:app, with the local subscription key and no l5d- header; the second org's app's token names that org.
#
# Leaves behind: nothing (the probe app is deregistered, the capture container and server stopped). Needs podman or
# docker and python3 for the capture part (skipped without them).
set -uo pipefail
# check reads the JSON from a pipe; it must count in this shell.
shopt -s lastpipe
HERE=$(cd "$(dirname "$0")" && pwd)
# shellcheck source=../../smoke/lib/containers.sh
. "$HERE/../../smoke/lib/containers.sh"
BASE=${1:-${LOCALTEST_ORIGIN:-http://local.altinn.cloud:8000}}
ORG=ttd
APP=${APP:-proxy-smoke}
ROUTE="$BASE/platform-proxy/$ORG/$APP"
# A second service owner (one proxy per org, the supervisor): an app of it gets its own proxy, which signs as it.
ORG2=${ORG2:-digdir}
ROUTE2="$BASE/platform-proxy/$ORG2/$APP"
USER_ID=1337
PARTY_ID=501337
FAIL=0
OK=0
SKIP=0
T=$(mktemp -d)
CAPTURE_PID=
CAPTURE_CONTAINER=localtest-v2-platform-proxy-capture
cleanup() {
  curl -s -o /dev/null -X DELETE "$BASE/localtest/api/apps/$ORG/$APP"
  curl -s -o /dev/null -X DELETE "$BASE/localtest/api/apps/$ORG2/$APP"
  [[ -n "$CAPTURE_PID" ]] && kill "$CAPTURE_PID" 2>/dev/null
  if RT=$(localtest_runtime 2>/dev/null); then "$RT" rm -f "$CAPTURE_CONTAINER" >/dev/null 2>&1; fi
  rm -rf "$T"
}
trap cleanup EXIT

code() { curl -s -o /dev/null -w '%{http_code}' "$@"; }
pass() { echo "ok   $1"; OK=$((OK + 1)); }
fail() { echo "FAIL $1"; FAIL=1; }
skip() { echo "skip $1"; SKIP=$((SKIP + 1)); }
expect() { if [[ "$2" == "$3" ]]; then pass "$1"; else fail "$1 (expected $2, got $3)"; fi; }
expect_in() { if [[ " $2 " == *" $3 "* ]]; then pass "$1"; else fail "$1 (expected one of $2, got $3)"; fi; }
check() { # name python-expression-on-d (stdin is JSON)
  if python3 -c "import json,sys; d=json.load(sys.stdin); sys.exit(0 if ($2) else 1)" 2>/dev/null; then pass "$1"; else fail "$1"; fi
}
# jwt_part TOKEN INDEX: the decoded JSON of the token's header (0) or claims (1).
jwt_part() {
  python3 -c 'import sys,base64; p=sys.argv[1].split(".")[int(sys.argv[2])]; print(base64.urlsafe_b64decode(p + "=" * (-len(p) % 4)).decode())' "$1" "$2"
}

USR=$(curl -s "$BASE/Home/GetTestUserToken?userId=$USER_ID" | tr -d '"')
user=(-H "Authorization: Bearer $USR")
json=(-H "Content-Type: application/json")
FORGED="eyJhbGciOiJub25lIn0.eyJpc3MiOiJ0dGQiLCJ1cm46YWx0aW5uOmFwcCI6Im90aGVyIn0.forged"
OTHER_ID="ttd-other-app-deployment.default.serviceaccount.identity.linkerd.cluster.local"

# --- the proxy in the stack
PROXY_ADDRESS=$(curl -s "$BASE/localtest/api/routes" | python3 -c 'import json,sys; print(next((r["address"] for r in json.load(sys.stdin)["platform"] if r["service"] == "platform-proxy"), "") or "")' 2>/dev/null)
if [[ $PROXY_ADDRESS == emulated ]]; then
  echo "minimal mode: the front door answers the platform proxy's route itself; localtest/smoke-test.sh checks it"
  exit 0
fi
curl -s "$BASE/localtest/api/routes" | check "the front door has an address for platform-proxy (the default stack)" \
  'any(r["service"] == "platform-proxy" and r["address"] for r in d["platform"])'
if [[ -z "$PROXY_ADDRESS" ]]; then
  echo "platform-proxy is not running: start the default stack, studioctl env up -r localtest-v2"
  echo "$OK ok, 1 FAIL"
  exit 1
fi
PROXY_HOST=${PROXY_ADDRESS#http://}
PROXY_HOST=${PROXY_HOST%%:*}
if localtest_container postgres >/dev/null 2>&1; then
  expect "the proxy's liveness probe (port 5041) answers" 200 "$(localtest_stack_code "http://$PROXY_HOST:5041/health/live")"
else
  skip "the proxy's liveness probe (no container runtime or Postgres container)"
fi

# --- a registered app's route
reg=$(code -X PUT "${json[@]}" "$BASE/localtest/api/apps/$ORG/$APP" -d '{"url":"http://host.docker.internal:1"}')
expect_in "the probe app $ORG/$APP is registered (its route is kept though provisioning fails)" "200 502" "$reg"
curl -s "$BASE/localtest/api/apps" | check "the front door lists $ORG/$APP" "any(a['org'] == '$ORG' and a['app'] == '$APP' for a in d)"
partylist() { code "$@" -X POST "${json[@]}" -d "[$PARTY_ID]"; }
for _ in $(seq 1 20); do
  [[ $(partylist "${user[@]}" "$ROUTE/register/api/v1/parties/partylist") == 200 ]] && break
  sleep 0.5
done
expect "via the proxy: register parties/partylist, user token, no PlatformAccessToken" 200 \
  "$(partylist "${user[@]}" "$ROUTE/register/api/v1/parties/partylist")"
curl -s -X POST "${json[@]}" -d "[$PARTY_ID]" "${user[@]}" "$ROUTE/register/api/v1/parties/partylist" |
  check "... the party list holds party $PARTY_ID" "any(p.get('partyId') == $PARTY_ID for p in d)"
expect_in "direct: the same call without a token is refused" "401 403" \
  "$(partylist "${user[@]}" "$BASE/register/api/v1/parties/partylist")"
expect "via the proxy: profile users/$USER_ID, user token, no PlatformAccessToken" 200 \
  "$(code "${user[@]}" "$ROUTE/profile/api/v1/users/$USER_ID")"
curl -s "${user[@]}" "$ROUTE/profile/api/v1/users/$USER_ID" | check "... the profile is user $USER_ID's" "d['userId'] == $USER_ID"
expect_in "direct: the same call without a token is refused" "401 403" "$(code "${user[@]}" "$BASE/profile/api/v1/users/$USER_ID")"
expect "via the proxy: a forged PlatformAccessToken and an l5d-client-id naming another app are replaced (200)" 200 \
  "$(code "${user[@]}" -H "PlatformAccessToken: $FORGED" -H "l5d-client-id: $OTHER_ID" "$ROUTE/profile/api/v1/users/$USER_ID")"
expect_in "direct: the forged token alone is refused" "401 403" \
  "$(code "${user[@]}" -H "PlatformAccessToken: $FORGED" "$BASE/profile/api/v1/users/$USER_ID")"
expect "a route naming no registered app is a 404" 404 \
  "$(code "${user[@]}" "$BASE/platform-proxy/$ORG/not-registered/profile/api/v1/users/$USER_ID")"

# --- an app of a second service owner: its own proxy
reg=$(code -X PUT "${json[@]}" "$BASE/localtest/api/apps/$ORG2/$APP" -d '{"url":"http://host.docker.internal:1"}')
expect_in "an app of a second org, $ORG2/$APP, is registered" "200 502" "$reg"
for _ in $(seq 1 20); do
  [[ $(code "${user[@]}" "$ROUTE2/profile/api/v1/users/$USER_ID") == 200 ]] && break
  sleep 0.5
done
expect "via the proxy for $ORG2: profile users/$USER_ID, no PlatformAccessToken" 200 "$(code "${user[@]}" "$ROUTE2/profile/api/v1/users/$USER_ID")"
expect "via the proxy for $ORG2: register parties/partylist" 200 "$(partylist "${user[@]}" "$ROUTE2/register/api/v1/parties/partylist")"
expect "$ORG still works beside it" 200 "$(code "${user[@]}" "$ROUTE/profile/api/v1/users/$USER_ID")"
expect "an org with no registered app is a 404" 404 "$(code "${user[@]}" "$BASE/platform-proxy/skd/$APP/profile/api/v1/users/$USER_ID")"

# --- the token as it leaves the proxy
capture() {
  local rt proxy image network port
  rt=$(localtest_runtime) || { skip "the token's claims: $(localtest_runtime 2>&1)"; return; }
  command -v python3 >/dev/null || { skip "the token's claims: no python3"; return; }
  proxy=$(localtest_container platform-proxy 2>"$T/err") || { skip "the token's claims: $(cat "$T/err")"; return; }
  localtest_container postgres >/dev/null 2>&1 || { skip "the token's claims: no Postgres container to call from"; return; }
  image=$("$rt" inspect --format '{{.Config.Image}}' "$proxy")
  network=$("$rt" inspect --format '{{range $k, $v := .NetworkSettings.Networks}}{{$k}} {{end}}' "$proxy" | awk '{print $1}')
  # The capture server: records the first request's headers, answers 200.
  cat >"$T/capture.py" <<'PY'
import http.server, json, sys
out = sys.argv[1]
class H(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        with open(out, "w") as f:
            json.dump({"path": self.path, "headers": [[k, v] for k, v in self.headers.items()]}, f)
        self.send_response(200); self.send_header("Content-Length", "2"); self.end_headers(); self.wfile.write(b"{}")
    def log_message(self, *args): pass
server = http.server.HTTPServer(("0.0.0.0", 0), H)
print(server.server_address[1], flush=True)
server.serve_forever()
PY
  python3 -I "$T/capture.py" "$T/captured.json" >"$T/port" &
  CAPTURE_PID=$!
  for _ in $(seq 1 20); do [[ -s "$T/port" ]] && break; sleep 0.1; done
  port=$(cat "$T/port")
  "$rt" rm -f "$CAPTURE_CONTAINER" >/dev/null 2>&1
  if ! "$rt" run -d --name "$CAPTURE_CONTAINER" --network "$network" --volumes-from "$proxy" \
    --add-host host.docker.internal:host-gateway \
    -e PLATFORM_PROXY_UPSTREAM_URL="http://host.docker.internal:$port" -e PLATFORM_PROXY_ALLOW_HTTP_UPSTREAM=true \
    -e POD_NAMESPACE=platform-proxy \
    -e PLATFORM_PROXY_LOCAL_APPS_URL=http://localtest:8080/localtest/api/apps "$image" >/dev/null 2>"$T/err"; then
    fail "the capture instance of $image did not start: $(cat "$T/err")"
    return
  fi
  local id="$ORG-$APP-deployment.default.serviceaccount.identity.linkerd.cluster.local" status=
  for _ in $(seq 1 30); do
    status=$(localtest_stack_code "http://$CAPTURE_CONTAINER:5040/register/api/v1/parties?x=1" \
      "l5d-client-id: $id" "PlatformAccessToken: $FORGED" "Ocp-Apim-Subscription-Key: forged" "l5d-dst-override: x")
    [[ $status == 200 && -s "$T/captured.json" ]] && break
    sleep 0.5
  done
  expect "through a capture instance: the request is forwarded under its own path" 200 "$status"
  if [[ ! -s "$T/captured.json" ]]; then
    fail "nothing reached the capture server"
    return
  fi
  check "it arrives with exactly one PlatformAccessToken, not the forged one" \
    "[v for k, v in d['headers'] if k.lower() == 'platformaccesstoken'] and len([v for k, v in d['headers'] if k.lower() == 'platformaccesstoken']) == 1 and '$FORGED' not in [v for k, v in d['headers']]" <"$T/captured.json"
  check "... with the local subscription key in place of the forged one and no l5d- header" \
    "[v for k, v in d['headers'] if k.lower() == 'ocp-apim-subscription-key'] == ['localtest'] and not [k for k, v in d['headers'] if k.lower().startswith('l5d-')]" <"$T/captured.json"
  local token mock
  token=$(python3 -c 'import json,sys; print(next(v for k, v in json.load(open(sys.argv[1]))["headers"] if k.lower() == "platformaccesstoken"))' "$T/captured.json")
  mock=$(curl -s -u localtest:localtest "$BASE/mockporten/api/GetPlatformAccessToken?env=localtest&app=$APP&org=$ORG" | tr -d '"')
  echo "     the minted token's header: $(jwt_part "$token" 0)"
  echo "     the minted token's claims: $(jwt_part "$token" 1)"
  jwt_part "$token" 1 | check "its claims: iss $ORG, urn:altinn:app $APP, aud platform.altinn.no, valid 5 minutes" \
    "d['iss'] == '$ORG' and d['urn:altinn:app'] == '$APP' and d['aud'] == 'platform.altinn.no' and d['exp'] - d['iat'] == 300 and d['iat'] - d['nbf'] == 5"
  printf '{"proxy": %s, "mockporten": %s}' "$(jwt_part "$token" 0)" "$(jwt_part "$mock" 0)" |
    check "its header (alg, kid, x5t) is the one mockporten writes as AccessTokenGenerator does" \
      "d['proxy']['alg'] == 'RS256' and d['proxy']['kid'] == d['mockporten']['kid'] and d['proxy']['x5t'] == d['mockporten']['x5t'] and len(d['proxy']['kid']) == 40 and d['proxy']['kid'] == d['proxy']['kid'].upper()"
  expect "the minted token, sent straight to Profile, is accepted" 200 \
    "$(code "${user[@]}" -H "PlatformAccessToken: $token" "$BASE/profile/api/v1/users/$USER_ID")"
  # The second org's app: the capture instance's proxy for that org signs as it.
  rm -f "$T/captured.json"
  local id2="$ORG2-$APP-deployment.default.serviceaccount.identity.linkerd.cluster.local"
  for _ in $(seq 1 30); do
    status=$(localtest_stack_code "http://$CAPTURE_CONTAINER:5040/register/api/v1/parties?x=2" "l5d-client-id: $id2")
    [[ $status == 200 && -s "$T/captured.json" ]] && break
    sleep 0.5
  done
  if [[ ! -s "$T/captured.json" ]]; then
    fail "nothing of $ORG2's app reached the capture server"
    return
  fi
  token=$(python3 -c 'import json,sys; print(next(v for k, v in json.load(open(sys.argv[1]))["headers"] if k.lower() == "platformaccesstoken"))' "$T/captured.json")
  jwt_part "$token" 1 | check "$ORG2's app: its token's iss is $ORG2, urn:altinn:app $APP" "d['iss'] == '$ORG2' and d['urn:altinn:app'] == '$APP'"
}
capture

echo
echo "$OK ok, $([[ $FAIL == 0 ]] && echo 0 || echo some) FAIL, $SKIP skip"
exit "$FAIL"
