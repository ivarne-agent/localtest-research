#!/usr/bin/env python3
"""Creates blob containers (and queues) in Azurite with the well-known devstoreaccount1 key, from outside the services.

    azurite-containers.py http://127.0.0.1:10000 blob metadata delegationpolicies
    azurite-containers.py http://127.0.0.1:10001 queue authorizationeventlog

Prints one line per name with the HTTP status (201 created, 409 exists).
"""
import base64
import hashlib
import hmac
import sys
import urllib.error
import urllib.request
from email.utils import formatdate

ACCOUNT = "devstoreaccount1"
KEY = base64.b64decode(
    "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw=="
)


def put(base: str, kind: str, name: str) -> int:
    query = "?restype=container" if kind == "blob" else ""
    date = formatdate(usegmt=True)
    version = "2021-12-02"
    canon_headers = f"x-ms-date:{date}\nx-ms-version:{version}\n"
    canon_resource = f"/{ACCOUNT}/{ACCOUNT}/{name}" + ("\nrestype:container" if kind == "blob" else "")
    # Content-Length is empty for 0 since version 2015-02-21
    to_sign = "PUT\n\n\n\n\n\n\n\n\n\n\n\n" + canon_headers + canon_resource
    sig = base64.b64encode(hmac.new(KEY, to_sign.encode(), hashlib.sha256).digest()).decode()
    req = urllib.request.Request(
        f"{base}/{ACCOUNT}/{name}{query}",
        method="PUT",
        data=None,  # with a body urllib adds a Content-Type, which is signed
        headers={
            "x-ms-date": date,
            "x-ms-version": version,
            "Content-Length": "0",
            "Authorization": f"SharedKey {ACCOUNT}:{sig}",
        },
    )
    try:
        with urllib.request.urlopen(req) as resp:
            return resp.status
    except urllib.error.HTTPError as err:
        return err.code


if __name__ == "__main__":
    base, kind, *names = sys.argv[1:]
    for n in names:
        print(kind, n, put(base, kind, n))
