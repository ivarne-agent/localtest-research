#!/usr/bin/env bash
# Lists the architectures of the published altinn-auth images at a tag (default: the tags the 2026-12-25 experiment
# picked, nearest the vendored pin 189fab6d) and prints each index digest. Re-run it when upstream changes its bake
# files; the experiment in altinn-auth.md can start once arm64 appears.
set -euo pipefail

images=(
  "authorization-api:${1:-7ee2666e02a2c8389bf0ee6e6215bffa6dabfb93}"
  "resource-registry-api:${1:-7ee2666e02a2c8389bf0ee6e6215bffa6dabfb93}"
  "access-management-api:${1:-189fab6d7cc7b01a9f329494e8c824bec110933b}"
  "authentication-api:${1:-ce6b3f317ee1c207710ecfbe3c71ade4228437fe}"
)

for image in "${images[@]}"; do
  skopeo inspect --raw "docker://ghcr.io/altinn/altinn-auth/$image" | python3 -I -c '
import hashlib, json, sys
raw = sys.stdin.buffer.read()
index = json.loads(raw)
arches = [m["platform"]["architecture"] for m in index.get("manifests", []) if m["platform"]["architecture"] != "unknown"]
print(sys.argv[1], "sha256:" + hashlib.sha256(raw).hexdigest(), ",".join(arches))
' "$image"
done
