#!/usr/bin/env python3
"""brreg (KoFuVi) stand-in for running the published Profile image unmodified (experiment, 2026-12-25).

Serves what Profile's production OrganizationNotificationAddressHttpClient calls, a plain HttpClient with no
authentication:
  GET  /kof-sync?pageSize=N[&since=ISO]   the change log ("entries", ascending on "updated", "since" exclusive)
  POST /kof-reception/define              a new address; answers {"boolResult": true, "addressId": ...}
  POST /kof-reception/replace/<id>        a changed address, or with an empty body a deletion
The seed is the organisations' notificationAddresses from the Register component's localtest API, dated
2026-01-01, so once Profile's watermark has passed them they never come back (a user's change wins). Every write is
accepted and reported in the change log at once, as the localtest fake does.

A neighbour, not code in the image. Usage: brreg-standin.py <bind-host> <port> <register-localtest-base-url>
"""
import datetime
import itertools
import json
import sys
import threading
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

BIND, PORT, REGISTER = sys.argv[1], int(sys.argv[2]), sys.argv[3].rstrip("/")
SEED_TIME = datetime.datetime(2026, 1, 1, tzinfo=datetime.timezone.utc)
lock = threading.Lock()
written = {}  # registry id -> entry
ids = itertools.count(1)


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%S.%fZ")


def parse(s):
    s = s.replace("Z", "+00:00")
    if "." in s:  # .NET sends seven fractional digits
        head, frac = s.split(".", 1)
        digits = "".join(itertools.takewhile(str.isdigit, frac))
        s = head + "." + digits[:6].ljust(6, "0") + frac[len(digits):]
    return datetime.datetime.fromisoformat(s)


def entry(reg_id, org, updated, email=None, mobile=None, deleted=False):
    point = {}
    if email:
        user, _, domain = email.partition("@")
        point["epostadresse"] = {"brukernavn": user, "domenenavn": domain}
    elif mobile:
        prefix, number = (mobile[:3], mobile[3:]) if mobile.startswith("+") else ("+47", mobile)
        point["mobiltelefon"] = {"internasjonaltPrefiks": prefix, "nasjonaltNummer": number}
    content = {"Kontaktinformasjon": {
        "identifikator": reg_id,
        "digitalVarslingsinformasjon": point,
        "kontaktinformasjonForEnhet": {"enhetsidentifikator": {"type": "ORGANISASJONSNUMMER", "verdi": org}},
    }}
    return {"title": "varslingsadresse", "id": reg_id, "updated": iso(updated), "isdeleted": deleted,
            "content": json.dumps(content), "_t": updated}


def seed():
    with urllib.request.urlopen(REGISTER + "/organizations", timeout=10) as r:
        orgs = json.load(r)
    out, n = [], 0
    for o in orgs:
        for i, a in enumerate(o.get("notificationAddresses") or []):
            n += 1
            out.append(entry(f"lt-seed-{o['orgNumber']}-{i + 1}", o["orgNumber"],
                             SEED_TIME + datetime.timedelta(milliseconds=n), a.get("email"), a.get("mobileNumber")))
    return out


class Handler(BaseHTTPRequestHandler):
    def reply(self, body, status=200):
        out = json.dumps(body).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)

    def do_GET(self):
        url = urllib.parse.urlparse(self.path)
        q = urllib.parse.parse_qs(url.query)
        since = parse(q["since"][0]) if "since" in q else None
        with lock:
            entries = seed() + list(written.values())
        entries = sorted((e for e in entries if since is None or e["_t"] > since), key=lambda e: e["_t"])
        self.reply({"title": "localtest brreg stand-in", "updated": iso(datetime.datetime.now(datetime.timezone.utc)),
                    "entries": [{k: v for k, v in e.items() if not k.startswith("_")} for e in entries]})
        sys.stderr.write(f"kof-sync since {since}: {len(entries)} entries\n")

    def do_POST(self):
        raw = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        parts = urllib.parse.urlparse(self.path).path.rstrip("/").split("/")
        now = datetime.datetime.now(datetime.timezone.utc)
        if parts[-1] == "define":
            reg_id = f"lt-{next(ids)}"
        elif len(parts) >= 2 and parts[-2] == "replace":
            reg_id = parts[-1]
        else:
            return self.reply({"boolResult": False, "status": "NOT_FOUND"}, 404)
        req = json.loads(raw) if raw.strip() else None
        with lock:
            if req is None:
                org = written.get(reg_id, {}).get("_org", "")
                written[reg_id] = entry(reg_id, org, now, deleted=True) | {"_org": org}
            else:
                info = req.get("Kontaktinformasjon") or {}
                org = info["kontaktinformasjonForEnhet"]["enhetsidentifikator"]["verdi"]
                point = info.get("digitalVarslingsinformasjon") or {}
                email = mobile = None
                if point.get("epostadresse"):
                    email = point["epostadresse"]["brukernavn"] + "@" + point["epostadresse"]["domenenavn"]
                elif point.get("mobiltelefon"):
                    mobile = (point["mobiltelefon"].get("internasjonaltPrefiks") or "+47") + point["mobiltelefon"]["nasjonaltNummer"]
                written[reg_id] = entry(reg_id, org, now, email, mobile) | {"_org": org}
        sys.stderr.write(f"kof-reception {parts[-1] if parts[-1] == 'define' else 'replace'} {reg_id}\n")
        self.reply({"boolResult": True, "addressId": reg_id, "status": "OK"})


ThreadingHTTPServer((BIND, PORT), Handler).serve_forever()
