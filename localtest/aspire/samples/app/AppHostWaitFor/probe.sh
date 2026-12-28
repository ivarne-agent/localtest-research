#!/bin/bash
# probe.sh <name>: the dependent resource of the AppHostWaitFor experiment. Records when it started, the front door's
# provisioning state of ttd/testapp, then signs in the sample's test user (20001, party 520001, level 2) and instantiates,
# 0.25 s apart, recording each status (and the body of anything but 201/204). Output: $AWF_OUT/<name>.txt.
NAME=$1; O=${ORIGIN:-http://local.altinn.cloud:8000}; OUT=$AWF_OUT/$NAME.txt; N=${N:-60}
ts() { date +%T.%3N; }
echo "$(ts) START $NAME" | tee -a "$OUT"
apps=$(curl -s -m 5 "$O/localtest/api/apps")
echo "$(ts) APPS $(jq -c '[.[] | select(.org=="ttd" and .app=="testapp") | {registered, provisioning: .provisioning.state, at: .provisioning.at}]' <<<"$apps" 2>/dev/null || head -c 300 <<<"$apps")" | tee -a "$OUT"
for i in $(seq 1 "$N"); do
  t0=$(ts)
  jar=$(mktemp)
  sbody=$(mktemp)
  s=$(curl -s -m 10 -o "$sbody" -w '%{http_code} %{time_total}' -c "$jar" -X POST "$O/Home/LogInTestUser" --data-urlencode action=reauthenticate --data-urlencode "UserSelect=20001.520001" --data-urlencode AuthenticationLevel=2)
  stime=${s#* }; s=${s% *}
  tok=$(awk '$6=="AltinnStudioRuntime"{print $7}' "$jar")
  hdr=$(mktemp)
  body=$(curl -s -m 10 -D "$hdr" -w '\n%{http_code}' -X POST -H "Authorization: Bearer $tok" -H 'Accept: application/json' "$O/ttd/testapp/instances?instanceOwnerPartyId=520001")
  code=$(tail -1 <<<"$body")
  line="$(ts) try=$i from=$t0 signin=$s signin_s=$stime token=$([ -n "$tok" ] && echo yes || echo no) instantiate=$code"
  [ "$s" != 204 ] && line="$line signin_body=$(head -c 160 "$sbody" | tr '\n' ' ')"
  if [ "$code" != 201 ]; then
    line="$line www_auth=$(grep -i '^www-authenticate' "$hdr" | tr -d '\r' | head -c 160) body=$(head -n -1 <<<"$body" | head -c 160 | tr '\n' ' ')"
  fi
  echo "$line" | tee -a "$OUT"
  rm -f "$jar" "$sbody" "$hdr"
  sleep 0.25
done
echo "$(ts) END $NAME" | tee -a "$OUT"
