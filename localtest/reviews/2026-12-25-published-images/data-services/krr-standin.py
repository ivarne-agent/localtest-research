#!/usr/bin/env python3
"""KRR change-log stand-in for running the published Profile image unmodified (experiment, 2026-12-25).

Serves KRR's `POST /rest/v2/krr/hentEndringer` ({"fraEndringsId": n}) in the shape Profile's production
ContactRegisterHttpClient reads, from the Register component's localtest API (the test data's single source).
The whole test population is one change, numbered 1: asked from 0 it answers every test person, asked from 1 or
more it answers an empty list. Contact points are stamped "updated now", so Profile's 18-month rule never hides them.

A neighbour, not code in the image. Usage: krr-standin.py <bind-host> <port> <register-localtest-base-url>
"""
import datetime
import json
import sys
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

BIND, PORT, REGISTER = sys.argv[1], int(sys.argv[2]), sys.argv[3].rstrip("/")


def fetch(url, body=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(url, data=data, headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=10) as r:
        return json.load(r)


class Handler(BaseHTTPRequestHandler):
    def do_POST(self):
        length = int(self.headers.get("Content-Length") or 0)
        try:
            start = int(json.loads(self.rfile.read(length) or b"{}").get("fraEndringsId") or 0)
        except ValueError:
            start = 0
        persons = []
        if start < 1:
            ssns = [u["ssn"] for u in fetch(REGISTER + "/test-users") if u.get("ssn") and len(u["ssn"]) == 11]
            now = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
            for p in fetch(REGISTER + "/krr/rest/v2/personer", {"personidentifikatorer": ssns}).get("personer", []):
                k = p.get("kontaktinformasjon") or {}
                email, mobile = k.get("epostadresse") or None, k.get("mobiltelefonnummer") or None
                persons.append({
                    "personidentifikator": p["personidentifikator"],
                    "reservasjon": p.get("reservasjon"),
                    "status": p.get("status"),
                    "varslingsstatus": p.get("varslingsstatus"),
                    "spraak": p.get("spraak"),
                    "kontaktinformasjon": {
                        "epostadresse": email,
                        "epostadresse_oppdatert": now if email else None,
                        "mobiltelefonnummer": mobile,
                        "mobiltelefonnummer_oppdatert": now if mobile else None,
                    },
                })
        body = {"fraEndringsId": start, "tilEndringsId": 1 if persons else start, "sisteEndringsId": max(start, 1),
                "list": persons}
        out = json.dumps(body).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)
        sys.stderr.write(f"hentEndringer from {start}: {len(persons)} persons; Authorization: "
                         f"{'present' if self.headers.get('Authorization') else 'absent'}\n")


ThreadingHTTPServer((BIND, PORT), Handler).serve_forever()
