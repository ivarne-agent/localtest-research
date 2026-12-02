#!/usr/bin/env bash
# Manual test of Storage's authorization (altinn-storage#1226) and API scope check (altinn-storage#1235) against the
# running stack: tokens with different scopes on read and write endpoints, the ProblemDetails answers, and the Storage
# log lines the scope check writes. Prints one line per request: label, status, problem type, whether a traceId came
# back. It asserts nothing: compare the output with the mode the Storage container runs in (EXPECT_MODE, for the
# header only).
#
#   ./scope-check-test.sh              # against http://local.altinn.cloud:8000
#   LOCALTEST_ORIGIN=... ./scope-check-test.sh
set -uo pipefail
BASE="${LOCALTEST_ORIGIN:-http://local.altinn.cloud:8000}"
HERE="$(cd "$(dirname "$0")" && pwd)"
FX="$HERE/../../smoke/apps/ttd/testapp"
S="$BASE/storage/api/v1"
echo "== mode: ${EXPECT_MODE:-unknown}; origin $BASE"

tok() { tr -d '"'; }
USR=$(curl -s "$BASE/Home/GetTestUserToken?userId=1337" | tok)
U2=$(curl -s "$BASE/Home/GetTestUserToken?userId=1003" | tok)
DES=$(curl -s "$BASE/Home/GetTestStudioToken" | tok)
org() { curl -s "$BASE/Home/GetTestOrgToken?scopes=$1" | tok; }
ORG_RW=$(org 'altinn:serviceowner/instances.read%20altinn:serviceowner/instances.write')
ORG_R=$(org 'altinn:serviceowner/instances.read')
# Authentication's Maskinporten exchange sets urn:altinn:org only when a scope contains altinn:serviceowner.
ORG_NONE=$(org 'altinn:serviceowner/notifications.create')
ORG_NOORG=$(org 'altinn:events.publish')
ORG_APP=$(org 'altinn:serviceowner%20ttd:scopeapp/so.read%20ttd:scopeapp/so.write')
ORG_APPONLY=$(org 'ttd:scopeapp/so.read%20ttd:scopeapp/so.write')
SYNC=$(org 'altinn:storage/instances.syncadapter')
# The Dialogporten adapter's production scope list (its appsettings.json), less the Dialogporten and Register scopes.
ADAPTER=$(org 'altinn:serviceowner/instances.write%20altinn:serviceowner/instances.read%20altinn:storage/instances.syncadapter')

# One request: label, token, method, url, [body]. Prints status, problem type and traceId presence.
req() {
  local label=$1 token=$2 method=$3 url=$4 body=${5:-}
  local args=(-s -o /tmp/sct.body -w '%{http_code}' -X "$method" -H "Authorization: Bearer $token")
  [[ -n "$body" ]] && args+=(-H 'Content-Type: application/json' --data-binary "$body")
  local code; code=$(curl "${args[@]}" "$url")
  local info; info=$(python3 - <<'EOF'
import json
try:
    d = json.load(open("/tmp/sct.body"))
except Exception:
    d = None
if isinstance(d, dict) and ("title" in d or "type" in d) and "status" in d:
    print(f'{d.get("type")} | traceId={"yes" if d.get("traceId") else "no"} | {d.get("detail") or d.get("title")}')
else:
    print("-")
EOF
)
  printf '%-62s %s  %s\n' "$label" "$code" "$info"
}

# Apps: ttd/testapp (no apiScopes) and ttd/scopeapp (its own scopes for users and service owners).
push_app() {
  local app=$1 meta=$2
  local c; c=$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $DES" -H 'Content-Type: application/json' -X POST "$S/applications?appId=ttd/$app" --data-binary "$meta")
  [[ "$c" == 201 ]] || curl -s -o /dev/null -H "Authorization: Bearer $DES" -H 'Content-Type: application/json' -X PUT "$S/applications/ttd/$app" --data-binary "$meta"
  sed -e 's/\[ORG\]/ttd/g' -e 's/\[org\]/ttd/g' -e "s/\[APP\]/$app/g" -e "s/\[app\]/$app/g" "$FX/policy.xml" \
    | curl -s -o /dev/null -H "Authorization: Bearer $DES" -H 'Content-Type: application/xml' -X POST "$BASE/authorization/api/v1/policies?org=ttd&app=$app" --data-binary @-
}
push_app testapp "$(cat "$FX/applicationmetadata.json")"
push_app scopeapp "$(python3 -c '
import json,sys
m = json.load(open(sys.argv[1]))
m["id"] = "ttd/scopeapp"
m["apiScopes"] = {"users": {"read": "[org]:[app]/user.read", "write": "[org]:[app]/user.write"},
                  "serviceOwners": {"read": "[org]:[app]/so.read", "write": "[org]:[app]/so.write"}}
print(json.dumps(m))' "$FX/applicationmetadata.json")"
sleep 1

create() { curl -s -H "Authorization: Bearer $1" -H 'Content-Type: application/json' -X POST "$S/instances?appId=ttd/$2" -d "{\"instanceOwner\":{\"partyId\":\"500000\"},\"appId\":\"ttd/$2\",\"org\":\"ttd\"}" | python3 -c 'import sys,json; print(json.load(sys.stdin).get("id",""))'; }
ID=$(create "$USR" testapp)
SID=$(create "$ORG_APP" scopeapp)
echo "instances: testapp $ID, scopeapp $SID"
[[ -n "$ID" ]] || { echo "could not create an instance"; exit 1; }
GUID=${ID#*/}
PROC='{"started":"2026-12-02T07:00:00Z","startEvent":"StartEvent_1","currentTask":{"flow":2,"elementId":"Task_1","name":"Utfylling","altinnTaskType":"data","started":"2026-12-02T07:00:00Z"}}'
curl -s -o /dev/null -H "Authorization: Bearer $ORG_RW" -H 'Content-Type: application/json' -X PUT "$S/instances/$ID/process" -d "$PROC"
[[ -n "$SID" ]] && curl -s -o /dev/null -H "Authorization: Bearer $ORG_APP" -H 'Content-Type: application/json' -X PUT "$S/instances/$SID/process" -d "$PROC"
START=$(date -u +%Y-%m-%dT%H:%M:%SZ)
DV='{"values":{"scopecheck":"x"}}'
MISSING="500000/$(python3 -c 'import uuid; print(uuid.uuid4())')"

echo "== #1226: authorization answers"
req "user reads own instance"                       "$USR"  GET "$S/instances/$ID"
req "user without rights reads it"                  "$U2"   GET "$S/instances/$ID"
req "user reads a missing instance"                 "$USR"  GET "$S/instances/$MISSING"
req "user reads data of a missing instance"         "$USR"  GET "$S/instances/$MISSING/dataelements"
req "event for another instance (400)"              "$USR"  POST "$S/instances/$ID/events" "{\"instanceId\":\"$MISSING\",\"eventType\":\"Saved\"}"
req "event for the route instance"                  "$USR"  POST "$S/instances/$ID/events" "{\"instanceId\":\"$ID\",\"eventType\":\"Saved\"}"
req "event with only the guid"                      "$USR"  POST "$S/instances/$ID/events" "{\"instanceId\":\"$GUID\",\"eventType\":\"Saved\"}"
req "messagebox: user reads the instance"           "$USR"  GET "$S/sbl/instances/500000/$GUID?language=nb"
req "messagebox: user without rights"               "$U2"   GET "$S/sbl/instances/500000/$GUID?language=nb"
req "messagebox: user searches 500000"              "$USR"  POST "$S/sbl/instances/search" '{"instanceOwnerPartyIdList":[500000],"language":"nb"}'
req "messagebox: user searches 500005 (no rights)"  "$USR"  POST "$S/sbl/instances/search" '{"instanceOwnerPartyIdList":[500005],"language":"nb"}'
echo "   search 500000 count: $(curl -s -H "Authorization: Bearer $USR" -H 'Content-Type: application/json' -X POST "$S/sbl/instances/search" -d '{"instanceOwnerPartyIdList":[500000],"language":"nb"}' | python3 -c 'import sys,json; d=json.load(sys.stdin); print(len(d) if isinstance(d,list) else "-")')"

echo "== #1235: built-in scopes, ttd/testapp"
req "org read+write: GET instance"                  "$ORG_RW"   GET "$S/instances/$ID"
req "org read+write: PUT datavalues"                "$ORG_RW"   PUT "$S/instances/$ID/datavalues" "$DV"
req "org read only: GET instance"                   "$ORG_R"    GET "$S/instances/$ID"
req "org read only: PUT datavalues (write)"         "$ORG_R"    PUT "$S/instances/$ID/datavalues" "$DV"
req "org read only: GET instances?appId (list)"     "$ORG_R"    GET "$S/instances?appId=ttd/testapp"
req "org read only: POST instance (write)"          "$ORG_R"    POST "$S/instances?appId=ttd/testapp" '{"instanceOwner":{"partyId":"500000"},"appId":"ttd/testapp","org":"ttd"}'
req "org no instance scope: GET instance"           "$ORG_NONE" GET "$S/instances/$ID"
req "org no instance scope: list"                   "$ORG_NONE" GET "$S/instances?appId=ttd/testapp"
req "org app scopes only: GET testapp instance"     "$ORG_APP"  GET "$S/instances/$ID"
req "token without org or user claim: list"         "$ORG_NOORG" GET "$S/instances?appId=ttd/testapp"
req "user: PUT datavalues (portal scope)"           "$USR"      PUT "$S/instances/$ID/datavalues" "$DV"

echo "== #1235: app-defined scopes, ttd/scopeapp"
if [[ -n "$SID" ]]; then
req "org app scopes: GET instance"                  "$ORG_APP"  GET "$S/instances/$SID"
req "org app scopes: PUT datavalues"                "$ORG_APP"  PUT "$S/instances/$SID/datavalues" "$DV"
req "org built-in scopes: GET instance"             "$ORG_RW"   GET "$S/instances/$SID"
req "org built-in scopes: PUT datavalues"           "$ORG_RW"   PUT "$S/instances/$SID/datavalues" "$DV"
req "org no instance scope: GET instance"           "$ORG_NONE" GET "$S/instances/$SID"
req "org app scopes: list"                          "$ORG_APP"  GET "$S/instances?appId=ttd/scopeapp"
req "org built-in read: list"                       "$ORG_R"    GET "$S/instances?appId=ttd/scopeapp"
req "app scopes without altinn:serviceowner: GET"   "$ORG_APPONLY" GET "$S/instances/$SID"
req "user (portal scope): GET instance"             "$USR"      GET "$S/instances/$SID"
fi

echo "== #1235: the sync adapter and the messagebox"
req "sync adapter: GET instance"                    "$SYNC"   GET "$S/instances/$ID"
req "sync adapter: GET missing instance"            "$SYNC"   GET "$S/instances/$MISSING"
req "sync adapter: messagebox GET"                  "$SYNC"   GET "$S/sbl/instances/500000/$GUID?language=nb"
req "org without sync scope: messagebox GET"        "$ORG_RW" GET "$S/sbl/instances/500000/$GUID?language=nb"
req "sync adapter: messagebox DELETE missing"       "$SYNC"   DELETE "$S/sbl/instances/$MISSING?hard=false"
req "org without sync scope: messagebox DELETE"     "$ORG_RW" DELETE "$S/sbl/instances/500000/$GUID?hard=false"
req "adapter token: GET instance"                   "$ADAPTER" GET "$S/instances/$ID"
req "adapter token: list instances of ttd/testapp"  "$ADAPTER" GET "$S/instances?appId=ttd/testapp"
req "adapter token: GET scopeapp instance"          "$ADAPTER" GET "$S/instances/$SID"
req "adapter token: messagebox DELETE (soft)"       "$ADAPTER" DELETE "$S/sbl/instances/500000/$GUID?hard=false"
req "adapter token: PUT datavalues (dialog.id)"     "$ADAPTER" PUT "$S/instances/$ID/datavalues" '{"values":{"dialog.id":"x"}}'
req "sync adapter: messagebox DELETE (soft)"         "$SYNC"   DELETE "$S/sbl/instances/500000/$GUID?hard=false"
req "user: messagebox restore after adapter delete" "$USR"    PUT "$S/sbl/instances/500000/$GUID/undelete"
req "user: messagebox DELETE (soft)"                "$USR"    DELETE "$S/sbl/instances/500000/$GUID?hard=false"
req "user: messagebox restore"                      "$USR"    PUT "$S/sbl/instances/500000/$GUID/undelete"

echo "== Storage log: scope check and authorization lines since the first request"
C=$(podman ps --format '{{.Names}}' | grep -E 'storage$' | head -1)
sleep 1
podman logs --since "$START" "$C" 2>&1 | grep -E "API scope check|scope|Authorization gave|warn|fail" | sed -E 's/\x1b\[[0-9;]*m//g' | cut -c1-400
