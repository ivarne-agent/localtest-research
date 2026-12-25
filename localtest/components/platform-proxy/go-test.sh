#!/usr/bin/env bash
# Builds and tests the platform proxy as the image does, outside a container: upstream's tree from vendor/ with
# patches/ applied and fakes/ copied in, in a scratch directory (vendor/ is never touched). Runs go vet, go build and
# upstream's go test ./... twice: without the localtest tag (upstream's build with the two seams, which must behave as
# upstream) and with it (the localtest build, fakes' tests included).
#
#   ./go-test.sh            # both builds
#   KEEP=1 ./go-test.sh     # keep the scratch tree and print its path
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
tree="$(mktemp -d)"
if [[ -z "${KEEP:-}" ]]; then
  trap 'rm -rf "$tree"' EXIT
fi

cp -r "$here/vendor/." "$tree/"
rm -f "$tree/UPSTREAM.md"
(cd "$tree" && git init -q && git apply --check -p1 "$here"/patches/*.patch && git apply -p1 "$here"/patches/*.patch && rm -rf .git)
cp -r "$here/fakes/." "$tree/src/Runtime/platform-proxy/"

cd "$tree/src/Runtime/platform-proxy"
unformatted="$(gofmt -l .)"
if [[ -n "$unformatted" ]]; then
  echo "gofmt: $unformatted" >&2
  exit 1
fi
for tags in "" "localtest"; do
  echo "== go build, vet and test${tags:+ -tags $tags}"
  go vet -tags "$tags" ./...
  go build -tags "$tags" ./...
  go test -count=1 -tags "$tags" ./...
done
[[ -n "${KEEP:-}" ]] && echo "tree: $tree"
echo "go-test.sh: both builds pass"
