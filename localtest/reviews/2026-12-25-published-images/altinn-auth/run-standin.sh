#!/usr/bin/env bash
# Runs a published-image stand-in in place of the research container of the same name in a running localtest-v2
# stack: the same network alias, extra hosts and the runner's mounts (/certs, /accesstoken), so the rest of the stack
# reaches it as before. Only configuration differs: the env file (plus the runner's services__* variables, which the
# published image ignores) and any extra podman arguments (mounts) after the env file.
#   run-standin.sh <container> <image> <env file> [podman run args...]
# The research container is stopped, not removed (`podman start localtest-v2-<container>` after removing ours brings it
# back); studioctl's `env up` recreates it as well.
set -euo pipefail
NAME=$1 IMAGE=$2 ENVFILE=$3; shift 3
RT=${RT:-podman} NET=${NET:-localtest-v2_network} CERTS=${CERTS:?set CERTS to the certs folder of the stack home: data/infra/localtest-v2/certs}
"$RT" stop -t 5 "localtest-v2-$NAME" >/dev/null 2>&1 || true
"$RT" rm -f "pubauth-$NAME" >/dev/null 2>&1 || true
hosts=()
for h in local.altinn.cloud pdf.local.altinn.cloud workflow-engine.local.altinn.cloud app-frontend.local.altinn.cloud \
  af.local.altinn.cloud am.ui.local.altinn.cloud host.docker.internal; do hosts+=(--add-host "$h:host-gateway"); done
"$RT" run -d --name "pubauth-$NAME" --network "$NET" --network-alias "$NAME" "${hosts[@]}" \
  -v "$CERTS:/certs:ro" -v "$CERTS/localtest-accesstoken.pfx:/accesstoken/accesstokencredentials.pfx:ro" \
  --env-file "$ENVFILE" "$@" "$IMAGE"
