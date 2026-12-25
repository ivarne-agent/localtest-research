#!/usr/bin/env bash
# Starts the two neighbours the published altinn-auth images need beside the localtest-v2 stack, on its network:
#   pubauth-azurite  Azurite (blob, queue) with the containers and queue the services use, created from outside;
#   pubauth-vault    Lowkey Vault (Key Vault API and a managed-identity token endpoint), one vault per service as
#                    <service>.vault.localtest, holding <issuer>-access-token-public-cert for the issuers "platform"
#                    and "ttd" (the shared test certificate), as production's Key Vault holds the issuers' certificates.
#   neighbours.sh <tls folder: vault.p12 (CN/SAN *.vault.localtest), ca.crt>
# Host ports: 20000 (blob), 20001 (queue), 28443 (vault), all on 127.0.0.1, for the set-up calls only.
set -euo pipefail
TLS=$1 HERE=$(cd "$(dirname "$0")" && pwd) NET=${NET:-localtest-v2_network}
CER=${CER:-$HERE/../../../certs/localtest-accesstoken.cer}
VAULTS=(authorization resource-registry access-management authentication)
podman rm -f pubauth-azurite pubauth-vault >/dev/null 2>&1 || true
podman run -d --name pubauth-azurite --network "$NET" --network-alias pubauth-azurite \
  -p 127.0.0.1:20000:10000 -p 127.0.0.1:20001:10001 mcr.microsoft.com/azure-storage/azurite:3.35.0 \
  azurite --blobHost 0.0.0.0 --queueHost 0.0.0.0 --tableHost 0.0.0.0 --skipApiVersionCheck --loose >/dev/null
aliases=() names=() lowkey=()
for v in "${VAULTS[@]}"; do aliases+=(--network-alias "$v.vault.localtest"); names+=("$v"); lowkey+=("$v.localhost=$v.vault.localtest:<port>"); done
podman run -d --name pubauth-vault --network "$NET" "${aliases[@]}" -p 127.0.0.1:28443:8443 -v "$TLS:/certs:ro" \
  -e JAVA_TOOL_OPTIONS='-Xmx64m -Xss512k -XX:+UseSerialGC -XX:MaxMetaspaceSize=96m -XX:TieredStopAtLevel=1' \
  -e LOWKEY_ARGS="--server.port=8443 --LOWKEY_VAULT_NAMES=$(IFS=,; echo "${names[*]}") --LOWKEY_VAULT_ALIASES=$(IFS=,; echo "${lowkey[*]}") --LOWKEY_AUTH_RESOURCE=vault.localtest --server.ssl.key-store=/certs/vault.p12 --server.ssl.key-store-type=PKCS12 --server.ssl.key-store-password=changeit" \
  docker.io/nagyesta/lowkey-vault:7.4.38-ubi10-minimal >/dev/null
for _ in $(seq 1 60); do
  curl -s -o /dev/null --cacert "$TLS/ca.crt" --connect-to "authorization.vault.localtest:8443:127.0.0.1:28443" https://authorization.vault.localtest:8443/ping && break
  sleep 1
done
python3 -I "$HERE/azurite-containers.py" http://127.0.0.1:20000 blob metadata delegationpolicies resourceregistry
python3 -I "$HERE/azurite-containers.py" http://127.0.0.1:20001 queue authorizationeventlog
B64=$(openssl x509 -in "$CER" -outform DER | base64 -w0)
for v in "${VAULTS[@]}"; do for issuer in platform ttd; do
  CA_CERT=$TLS/ca.crt "$HERE/vault-secret.sh" "$v" "$issuer-access-token-public-cert" "$B64"
done; done
