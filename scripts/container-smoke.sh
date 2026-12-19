#!/usr/bin/env bash
# Smoke test for a running InvoiceLint API (the container image in CI and release).
# Waits for /health, then checks one accepted, one rejected and one non-XML request.
#
# Usage: scripts/container-smoke.sh [base-url]      (default http://localhost:8080)
set -euo pipefail

base="${1:-http://localhost:8080}"
root="$(cd "$(dirname "$0")/.." && pwd)"
body="$(mktemp)"
trap 'rm -f "$body"' EXIT

health=""
for _ in $(seq 1 60); do
  health="$(curl -sf --max-time 5 "$base/health" || true)"
  [[ -n "$health" ]] && break
  sleep 1
done
[[ "$health" == *'"status":"ok"'* ]] || { echo "FAIL: /health not ok after 60 tries: $health"; exit 1; }
echo "ok: /health"

validate() { # file, expected HTTP status, expected text in the body
  local status
  status="$(curl -s --max-time 30 -o "$body" -w '%{http_code}' -X POST "$base/validate" \
    -H 'Content-Type: application/xml' --data-binary "@$1" || true)"
  if [[ "$status" != "$2" ]] || ! grep -q "$3" "$body"; then
    echo "FAIL: $1 gave HTTP ${status:-none}, expected $2 with $3"; cat "$body"; echo; exit 1
  fi
  echo "ok: $1 -> $2 $3"
}

validate "$root/samples/demo-invoice.xml" 200 '"isAccepted":true'
validate "$root/tests/corpus/generated/ubl-no-buyer-reference.xml" 200 '"code":"BR-DE-15"'
validate "$root/README.md" 400 'Not an XML invoice'
