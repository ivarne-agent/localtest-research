#!/usr/bin/env bash
# The Resource Registry's built-in seed (components/resource-registry/fakes/Seed/<id>/resource.json and policy.xml),
# applied from outside through the production API instead of LocaltestSeedService: POST resource, then POST
# resource/{id}/policy (the same service calls the hosted seed makes), with a resource.admin org token from the front
# door. A resource that exists answers 409 and keeps its row; its policy is written again (idempotent).
#   seed-resource-registry.sh [BASE]   (default http://local.altinn.cloud:8000)
set -euo pipefail
HERE=$(cd "$(dirname "$0")" && pwd)
BASE=${1:-http://local.altinn.cloud:8000} SEED=${SEED:-$HERE/../../../components/resource-registry/fakes/Seed}
RR=$BASE/resourceregistry/api/v1/resource
TOKEN=$(curl -sf "$BASE/Home/GetTestOrgToken?org=digdir&orgNumber=991825827&scopes=altinn:resourceregistry/resource.admin" | tr -d '"')
for dir in "$SEED"/*/; do
  id=$(basename "$dir")
  r=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
    --data-binary @"$dir/resource.json" "$RR")
  p=$(curl -s -o /dev/null -w '%{http_code}' -X POST -H "Authorization: Bearer $TOKEN" -F "policyFile=@$dir/policy.xml;type=application/xml" \
    "$RR/$id/policy")
  echo "$id resource $r policy $p"
done
