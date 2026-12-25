#!/usr/bin/env bash
# Builds the arm64 stand-ins (see Dockerfile.standin). Run under the stack lock.
#   build-standin.sh <altinn-auth checkout at 189fab6d> <folder with ctx-<image>/app-layer.tar.gz>
set -euo pipefail
AUTH=$1 CTX=$2 HERE=$(cd "$(dirname "$0")" && pwd)
# upstream's aspnet-runtime target, unchanged, for this machine's platform (linux/arm64)
podman build --platform linux/arm64 -t localhost/pubauth-aspnet-runtime:arm64 -f "$AUTH/containers/Dockerfile.aspnet-runtime" "$AUTH"
while read -r image entry; do
  sed "s/@ENTRY@/$entry/" "$HERE/Dockerfile.standin" | podman build --platform linux/arm64 -t "localhost/pubauth-$image:standin" -f - "$CTX/ctx-$image"
done <<'LIST'
authorization-api Altinn.Authorization.dll
resource-registry-api Altinn.ResourceRegistry.dll
access-management-api Altinn.AccessManagement.dll
authentication-api Altinn.Platform.Authentication.dll
LIST
