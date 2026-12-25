#!/usr/bin/env python3
"""Prints SQL that seeds Authentication's registered OIDC clients into its own table (oidcserver.client, migration
v0.23/02-setup-client-table.sql), the same three the research image keeps in memory
(components/authentication/fakes/LocaltestOidcClients.cs). Secrets are stored as production verifies them:
hmac$sha256$<base64 HMAC-SHA256(pepper, secret)> (Core/Helpers/Pbkdf2SecretVerifier.cs), with the pepper the stack sets
as GeneralSettings__OidcRefreshTokenPepper (base64 of "localtest-pepper").

    authentication-clients.py [platform endpoint, default http://local.altinn.cloud:8000/] | psql ...
"""
import base64
import hashlib
import hmac
import sys
from urllib.parse import urlsplit

PLATFORM = (sys.argv[1] if len(sys.argv) > 1 else "http://local.altinn.cloud:8000/").rstrip("/") + "/"
PEPPER = b"localtest-pepper"
SCOPES = ["openid", "digdir:dialogporten.noconsent", "altinn:portal/enduser", "altinn:correspondence.forward.check"]
u = urlsplit(PLATFORM)
AF = f"{u.scheme}://af.{u.netloc}/"

CLIENTS = [
    ("localtest-smoke", "Localtest code-flow helper", "localtest-smoke-secret",
     [PLATFORM + "localtest/api/authentication/callback"], SCOPES, None),
    ("arbeidsflate-localtest", "Arbeidsflate (localtest)", "arbeidsflate-localtest-secret",
     [AF + "api/cb"], SCOPES, AF + "api/frontchannel-logout"),
    ("correspondence-localtest", "Correspondence attachment download (localtest)", "correspondence-localtest-secret",
     [PLATFORM + "correspondence/api/v1/idporten-callback"], ["openid", "profile"], None),
]


def q(s):
    return "NULL" if s is None else "'" + s.replace("'", "''") + "'"


def arr(values):
    return "ARRAY[" + ",".join(q(v) for v in values) + "]::text[]"


for cid, name, secret, redirects, scopes, front in CLIENTS:
    digest = base64.b64encode(hmac.new(PEPPER, secret.encode(), hashlib.sha256).digest()).decode()
    print(
        "INSERT INTO oidcserver.client (client_id, client_name, client_type, token_endpoint_auth_method, redirect_uris,"
        " allowed_scopes, client_secret_hash, frontchannel_logout_uri) VALUES ("
        f"{q(cid)}, {q(name)}, 'Confidential', 'ClientSecretBasic', {arr(redirects)}, {arr(scopes)},"
        f" {q('hmac$sha256$' + digest)}, {q(front)}) ON CONFLICT (client_id) DO NOTHING;"
    )
