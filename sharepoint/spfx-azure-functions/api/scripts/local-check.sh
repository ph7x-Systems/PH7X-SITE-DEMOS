#!/usr/bin/env bash
# Runs the Orders API under the local Functions host and checks how it refuses calls. It needs no Azure
# subscription and no sign-in: every directory publishes its OpenID metadata, and the API reads its
# signing keys from there. A token signed by Microsoft Entra ID is not part of this check.
#
#   scripts/local-check.sh <directory-tenant-id> [port]      (from the api folder)
#
# Requires Azure Functions Core Tools 4, the .NET 10 SDK, Node.js and curl. The host listens on
# 127.0.0.1 only and is stopped when the script ends.
set -euo pipefail

TENANT="${1:?usage: scripts/local-check.sh <directory-tenant-id> [port]}"
PORT="${2:-7171}"
ORIGIN="https://contoso.sharepoint.com"
CLIENT_ID="6e1c3a52-0000-4000-8000-000000000002"   # any GUID: no real token is issued for it
URL="http://127.0.0.1:$PORT/api/orders"

for tool in func node curl; do
  command -v "$tool" >/dev/null || { echo "local-check: $tool is required" >&2; exit 2; }
done
if curl -s -o /dev/null "http://127.0.0.1:$PORT/"; then
  echo "local-check: port $PORT is in use; pass another port" >&2
  exit 2
fi

LOG="$(mktemp)"
cd "$(dirname "$0")/../src/Contoso.Orders"
# Settings as environment variables, so no local.settings.json is written. An app with only HTTP
# triggers runs locally without AzureWebJobsStorage.
FUNCTIONS_WORKER_RUNTIME=dotnet-isolated AzureWebJobsStorage= \
EntraApi__TenantId="$TENANT" EntraApi__ClientId="$CLIENT_ID" EntraApi__RequiredScope=Orders.Read \
  func start --port "$PORT" --cors "$ORIGIN" >"$LOG" 2>&1 &
HOST_PID=$!
trap 'kill "$HOST_PID" 2>/dev/null || true; wait "$HOST_PID" 2>/dev/null || true; rm -f "$LOG"' EXIT

for _ in $(seq 1 180); do
  if curl -s -o /dev/null "$URL"; then break; fi
  if ! kill -0 "$HOST_PID" 2>/dev/null; then cat "$LOG" >&2; exit 1; fi
  sleep 1
done

# A JWT signed with a key Microsoft Entra ID never published: it must be refused.
FORGED="$(TENANT="$TENANT" CLIENT_ID="$CLIENT_ID" node -e '
const c = require("crypto");
const { privateKey } = c.generateKeyPairSync("rsa", { modulusLength: 2048 });
const part = (o) => Buffer.from(JSON.stringify(o)).toString("base64url");
const now = Math.floor(Date.now() / 1000), t = process.env.TENANT;
const head = part({ alg: "RS256", typ: "JWT", kid: "not-a-published-key" });
const body = part({ aud: process.env.CLIENT_ID, iss: `https://login.microsoftonline.com/${t}/v2.0`, tid: t,
  oid: "0b5f2c1e-0000-4000-8000-000000000003", scp: "Orders.Read", iat: now, nbf: now, exp: now + 600 });
const sig = c.sign("sha256", Buffer.from(`${head}.${body}`), privateKey).toString("base64url");
process.stdout.write(`${head}.${body}.${sig}`);')"

failed=0
check() { # name, expected text, curl arguments...
  local name="$1" expected="$2"; shift 2
  local got
  got="$(curl -s -i "$@" | tr -d '\r')"
  if grep -qiF -- "$expected" <<<"$got"; then echo "PASS  $name"; else echo "FAIL  $name"; echo "$got"; failed=1; fi
}
refuse() { # name, header that must be absent, curl arguments...
  local name="$1" absent="$2"; shift 2
  if curl -s -i "$@" | tr -d '\r' | grep -qi "^$absent"; then echo "FAIL  $name"; failed=1; else echo "PASS  $name"; fi
}

check  "no token: 401 with a bare challenge" "WWW-Authenticate: Bearer" "$URL"
check  "a function key changes nothing: 401" "HTTP/1.1 401" "$URL?code=anything"
check  "a forged token: 401 invalid_token, in the body too" '"error":"invalid_token"' \
       -H "Origin: $ORIGIN" -H "Authorization: Bearer $FORGED" "$URL"
check  "the refusal carries the CORS header for the page" "Access-Control-Allow-Origin: $ORIGIN" \
       -H "Origin: $ORIGIN" -H "Authorization: Bearer $FORGED" "$URL"
check  "preflight from the SharePoint origin is allowed" "Access-Control-Allow-Origin: $ORIGIN" -X OPTIONS \
       -H "Origin: $ORIGIN" -H "Access-Control-Request-Method: GET" -H "Access-Control-Request-Headers: authorization" "$URL"
refuse "preflight from another origin is not allowed" "Access-Control-Allow-Origin" -X OPTIONS \
       -H "Origin: https://attacker.example" -H "Access-Control-Request-Method: GET" \
       -H "Access-Control-Request-Headers: authorization" "$URL"
# Locally the host checks no key at all; in Azure, /admin needs the master key or is isolated.
check  "locally, /admin answers without the master key" "HTTP/1.1 200" "http://127.0.0.1:$PORT/admin/host/status"

echo "host log:"
grep -E "Core Tools Version|Function Runtime Version|Refused a call|Could not read" "$LOG" | sed -E 's/\x1b\[[0-9;]*m//g' || true
exit "$failed"
