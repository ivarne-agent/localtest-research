#!/usr/bin/env bash
# Sets a secret in the Lowkey Vault neighbour (Key Vault REST API) from the host, through its published port.
#   vault-secret.sh <vault name> <secret name> <value>      e.g. vault-secret.sh authorization platform-access-token-public-cert "$(base64 -w0 cert.der)"
# Lowkey Vault accepts any bearer token; TLS is its own test CA (CA_CERT, default the scratch tls/ca.crt).
set -euo pipefail
VAULT=$1 NAME=$2 VALUE=$3
CA=${CA_CERT:?set CA_CERT to the CA that signed the vault certificate} HOSTPORT=${VAULT_HOSTPORT:-127.0.0.1:28443}
python3 -I -c 'import json,sys; print(json.dumps({"value": sys.argv[1]}))' "$VALUE" |
  curl -sS --cacert "$CA" --connect-to "$VAULT.vault.localtest:8443:$HOSTPORT" -X PUT \
    -H 'Authorization: Bearer local' -H 'Content-Type: application/json' --data-binary @- \
    "https://$VAULT.vault.localtest:8443/secrets/$NAME?api-version=7.4" -o /dev/null -w "$VAULT/$NAME %{http_code}\n"
