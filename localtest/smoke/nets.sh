#!/usr/bin/env bash
# Smoke test of the front door's fake Nets Easy (localtest/localtest/Nets/) on the running stack, in either mode
# (studioctl env up -r localtest-v2 [--minimal], or an Aspire AppHost): the Payment API as app-lib's NetsClient calls it
# (create and retrieve at the root /v1/payments, terminate under the base URL's path), a payment paid through the
# inspection API, one paid through the hosted page (the form post a browser makes; the redirect to returnUrl), one
# cancelled on the page and terminated, the 401 without a key, the 404 for an unknown payment, and the org the API's
# root path reserves. Leaves its three payments in the front door's memory (DELETE localtest/api/nets/payments clears
# every payment, also an app's, so it is not called). 22 checks. Needs curl and python3.
#   ./nets.sh [BASE]   (default $LOCALTEST_ORIGIN, else http://local.altinn.cloud:8000)
set -u
BASE=${1:-${LOCALTEST_ORIGIN:-http://local.altinn.cloud:8000}}
NETS="$BASE/localtest/api/nets"
KEY=localtest-nets-fake-key
RETURN_URL="$BASE/ttd/nets-smoke/#/instance/501337/00000000-0000-0000-0000-000000000001"
CANCEL_URL="$RETURN_URL?cancelled=1"
FAIL=0
check() { local label=$1 expected=$2 actual=$3; if [[ "$actual" == "$expected" ]]; then printf 'ok   %-70s %s\n' "$label" "$actual"; else printf 'FAIL %-70s %s (expected %s)\n' "$label" "$actual" "$expected"; FAIL=1; fi; }
code() { curl -s -m 10 -o /dev/null -w '%{http_code}' "$@"; }
field() { python3 -I -c 'import sys,json
try: v=json.load(sys.stdin)
except ValueError: v=None
for k in sys.argv[1].split("."):
    v = (v[int(k)] if int(k) < len(v) else None) if isinstance(v, list) else (v if isinstance(v, dict) else {}).get(k)
print("" if v is None else v)' "$1"; }
# A create request as app-lib's NetsPaymentProcessor writes it: two lines with 25 % VAT, 1 250,00 NOK.
order() { cat <<JSON
{"order": {"items": [
   {"reference": "0", "name": "Smoke line one", "quantity": 1, "unit": "stk", "unitPrice": 80000, "taxRate": 2500, "taxAmount": 20000, "grossTotalAmount": 100000, "netTotalAmount": 80000},
   {"reference": "1", "name": "Smoke line two", "quantity": 1, "unit": "stk", "unitPrice": 20000, "taxRate": 2500, "taxAmount": 5000, "grossTotalAmount": 25000, "netTotalAmount": 20000}],
  "amount": 125000, "currency": "NOK", "reference": "smoke-$1"},
 "checkout": {"integrationType": "HostedPaymentPage", "returnUrl": "$RETURN_URL", "cancelUrl": "$CANCEL_URL",
  "termsUrl": "https://example.invalid/terms", "charge": true, "merchantHandlesConsumerData": false},
 "myReference": "00000000-0000-0000-0000-000000000001"}
JSON
}
create() { curl -s -m 10 -X POST -H "Authorization: $KEY" -H 'Content-Type: application/json' -H 'CommercePlatformTag: Altinn 3' --data-binary "$(order "$1")" "$BASE/v1/payments"; }
retrieve() { curl -s -m 10 -H "Authorization: $KEY" "$BASE/v1/payments/$1"; }
for _ in $(seq 1 30); do curl -sf -m 2 -o /dev/null "$BASE/health" && break; sleep 1; done

echo "== the Payment API as app-lib calls it"
check "create without the key is 401" 401 "$(code -X POST -H 'Content-Type: application/json' --data-binary "$(order x)" "$BASE/v1/payments")"
CREATED=$(create api)
ID=$(field paymentId <<<"$CREATED")
check "create at the root /v1/payments answers a paymentId" 32 "${#ID}"
check "the hosted page is on the public origin" "$NETS/hostedpaymentpage/?pid=$ID" "$(field hostedPaymentPageUrl <<<"$CREATED")"
check "a new payment is not charged" "" "$(retrieve "$ID" | field payment.summary.chargedAmount)"
check "checkout.url is the hosted page" "$NETS/hostedpaymentpage/?pid=$ID" "$(retrieve "$ID" | field payment.checkout.url)"
check "retrieve under the base URL's path too" 200 "$(code -H "Authorization: $KEY" "$NETS/v1/payments/$ID")"
check "an unknown payment is 404" 404 "$(code -H "Authorization: $KEY" "$BASE/v1/payments/00000000000000000000000000000000")"
check "create refuses an amount that is not the items' sum (400)" 400 "$(code -X POST -H "Authorization: $KEY" -H 'Content-Type: application/json' --data-binary "$(order bad | sed 's/"amount": 125000/"amount": 1/')" "$BASE/v1/payments")"

echo "== paid through the inspection API"
check "outcome paid" paid "$(curl -s -m 10 -X POST -H 'Content-Type: application/json' -d '{"outcome":"paid"}' "$NETS/payments/$ID/outcome" | field state)"
check "the app's retrieve sees the full amount charged" 125000 "$(retrieve "$ID" | field payment.summary.chargedAmount)"
check "the inspection API has the order lines" "Smoke line two" "$(curl -s -m 10 "$NETS/payments/$ID" | field orderLines.1.name)"
check "and the reference" smoke-api "$(curl -s -m 10 "$NETS/payments/$ID" | field reference)"
check "a paid payment cannot be terminated (400)" 400 "$(code -X PUT -H "Authorization: $KEY" "$NETS/v1/payments/$ID/terminate")"

echo "== paid through the hosted page"
PAGE_ID=$(create page | field paymentId)
PAGE=$(curl -s -m 10 "$NETS/hostedpaymentpage/?pid=$PAGE_ID&language=nb-NO")
check "the page shows the amount and the pay button" "2" "$(grep -oE '1,250\.00 NOK|id="nets-pay"' <<<"$PAGE" | sort -u | wc -l | tr -d ' ')"
check "pressing pay redirects to returnUrl" "302 $RETURN_URL" "$(curl -s -m 10 -o /dev/null -w '%{http_code} %{redirect_url}' -X POST -d language=nb-NO "$NETS/hostedpaymentpage/$PAGE_ID/pay")"
check "the app's retrieve sees it charged" 125000 "$(retrieve "$PAGE_ID" | field payment.summary.chargedAmount)"
check "one charge, with the order lines" 2 "$(retrieve "$PAGE_ID" | python3 -I -c 'import sys,json; c=json.load(sys.stdin)["payment"]["charges"]; print(len(c[0]["orderItems"]) if len(c) == 1 else "charges: %d" % len(c))')"

echo "== cancelled on the page, then terminated by the app"
CANCEL_ID=$(create cancel | field paymentId)
check "pressing cancel redirects to cancelUrl" "302 $CANCEL_URL" "$(curl -s -m 10 -o /dev/null -w '%{http_code} %{redirect_url}' -X POST "$NETS/hostedpaymentpage/$CANCEL_ID/cancel")"
check "cancelled, nothing charged" "cancelled " "$(curl -s -m 10 "$NETS/payments/$CANCEL_ID" | field state) $(retrieve "$CANCEL_ID" | field payment.summary.chargedAmount)"
check "terminate under the base URL's path (as app-lib's relative path) is 204" 204 "$(code -X PUT -H "Authorization: $KEY" "$NETS/v1/payments/$CANCEL_ID/terminate")"
check "terminated" terminated "$(curl -s -m 10 "$NETS/payments/$CANCEL_ID" | field state)"

echo "== the root path is the fake's"
check "no app can be registered as org v1 (400)" 400 "$(code -X PUT -H 'Content-Type: application/json' -d '{"url":"http://host.docker.internal:5005"}' "$BASE/localtest/api/apps/v1/payments")"

if [[ $FAIL == 0 ]]; then echo "ALL PASSED"; else echo "SOME FAILED"; exit 1; fi
