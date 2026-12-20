#!/usr/bin/env bash
# Runs the app on this machine against Azurite, sends a few requests, prints what came back,
# and stops everything it started. Nothing here reaches Azure.
# Needs: the .NET 10 SDK, Azure Functions Core Tools 4.x (func) and Node.js (for npx azurite).
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
PORT="${PORT:-7071}"

# UseDevelopmentStorage=true means Azurite on its default ports. If anything already listens on
# them, or on the host's port, stop here rather than write into an emulator somebody else runs.
for port in 10000 10001 10002 "$PORT"; do
  if (exec 3<>"/dev/tcp/127.0.0.1/$port") 2>/dev/null; then
    echo "Port $port on 127.0.0.1 is already in use; nothing was started." >&2
    exit 1
  fi
done

WORK="$(mktemp -d)"
BASE="http://localhost:$PORT/api/exports"
SETTINGS="src/Contoso.Intake/local.settings.json"
CREATED_SETTINGS=""

cleanup() {
  [[ -n "${FUNC_PID:-}" ]] && kill "$FUNC_PID" 2>/dev/null || true
  [[ -n "${AZURITE_PID:-}" ]] && kill "$AZURITE_PID" 2>/dev/null || true
  # npx and func each start a child process; stop exactly the ones this run started.
  pkill -f "azurite.*$WORK" 2>/dev/null || true
  pkill -f "$ROOT/src/Contoso.Intake/bin" 2>/dev/null || true
  wait 2>/dev/null || true
  [[ -n "$CREATED_SETTINGS" ]] && rm -f "$SETTINGS"
  rm -rf "$WORK"
}
trap cleanup EXIT

if [[ ! -f "$SETTINGS" ]]; then
  cp src/Contoso.Intake/local.settings.sample.json "$SETTINGS"
  CREATED_SETTINGS=1
fi

echo "== starting Azurite (in memory)"
npx --yes azurite --silent --inMemoryPersistence --skipApiVersionCheck \
  --location "$WORK/azurite" >"$WORK/azurite.log" 2>&1 &
AZURITE_PID=$!

echo "== starting the Functions host on port $PORT"
(cd src/Contoso.Intake && exec func start --port "$PORT") >"$WORK/func.log" 2>&1 &
FUNC_PID=$!

for _ in $(seq 1 120); do
  if grep -q "Worker process started and initialized" "$WORK/func.log" 2>/dev/null; then break; fi
  if ! kill -0 "$FUNC_PID" 2>/dev/null; then cat "$WORK/func.log"; exit 1; fi
  sleep 1
done
grep -E "^\s+(SubmitExport|GetExportStatus|ProcessExport):" "$WORK/func.log" || true

KEY="$(uuidgen | tr '[:upper:]' '[:lower:]')"
BODY='{"accountId":"ACC-000123","format":"csv","from":"2026-11-01","to":"2026-11-30"}'

request() { # label, then curl arguments
  local label="$1"; shift
  echo; echo "== $label"
  curl -sS -i "$@" | tr -d '\r' | grep -Ev '^(Date|Server|Transfer-Encoding):'
  echo
}

request "submit" -X POST "$BASE" -H 'Content-Type: application/json' -H "Idempotency-Key: \"$KEY\"" -d "$BODY"
request "submit again, same key and body" -X POST "$BASE" -H 'Content-Type: application/json' -H "Idempotency-Key: \"$KEY\"" -d "$BODY"
request "same key, another body" -X POST "$BASE" -H 'Content-Type: application/json' -H "Idempotency-Key: \"$KEY\"" -d "${BODY/csv/json}"
request "no Idempotency-Key" -X POST "$BASE" -H 'Content-Type: application/json' -d "$BODY"
request "invalid fields" -X POST "$BASE" -H 'Content-Type: application/json' -H "Idempotency-Key: \"$(uuidgen | tr '[:upper:]' '[:lower:]')\"" \
  -d '{"accountId":"ACC-1","format":"pdf","from":"2026-11-01","to":"2026-11-30"}'

for _ in $(seq 1 30); do
  if curl -sS "$BASE/$KEY" | grep -q '"state":"completed"'; then break; fi
  sleep 1
done
request "status" "$BASE/$KEY"

echo "== host log, function executions"
grep -E "Executed 'Functions\.|Export request|parked|Duplicate|Another delivery" "$WORK/func.log" \
  | sed -E 's/Id=[0-9a-f-]+/Id=<id>/; s/^\[[^]]*\] //' || true
