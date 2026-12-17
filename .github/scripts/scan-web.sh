#!/usr/bin/env bash
# Scans the panel's image with ZAP's baseline scan, as anyone who reaches it over
# tailscale serve sees it without signing in: first a fresh panel, which offers only its
# setup page, then the same panel with an owner, which offers its sign-in pages. The scan
# spiders each and checks every response, without attacking. Any alert fails it, unless
# .github/zap/rules.tsv accepts it, with the reason.
#
# usage: scan-web.sh <image> <report folder>
#   The report folder gets an HTML, a JSON and a Markdown report for each scan.
set -euo pipefail

image="$1"
reports="$2"
project="gamedeck-test-zap-$$"
work=$(mktemp -d)

compose=(docker compose --project-name "$project" --file .github/zap/compose.yaml)

cleanup() {
  "${compose[@]}" --profile scan down --volumes --remove-orphans >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() {
  echo "::error::$1"
  "${compose[@]}" logs --no-color --tail 50 2>&1 || true
  exit 1
}

# ZAP runs as a user of its own and writes its reports next to the rules.
mkdir -p "$reports"
chmod 777 "$work"
cp .github/zap/rules.tsv "$work/"
export GAMEDECK_IMAGE="$image"
export ZAP_WORK="$work"

"${compose[@]}" up --detach --quiet-pull --wait --wait-timeout 120 \
  || fail "The panel and the proxy did not come up."

# Scans through the proxy; returns ZAP's exit code: 1 for a failure, 2 for a warning.
scan() {
  local name="$1" status=0
  "${compose[@]}" run --rm --quiet-pull zap zap-baseline.py \
    -t https://deck.zap.test -c rules.tsv -s \
    -r "$name.html" -J "$name.json" -w "$name.md" || status=$?
  cp "$work/$name".* "$reports/" 2>/dev/null || true
  return "$status"
}

status=0
echo "Scanning the fresh panel"
scan fresh || status=$?

# Sets up the owner as someone would in the browser, with the setup code from the log.
port=$("${compose[@]}" port proxy 443 | sed 's/.*://')
base="https://deck.zap.test:$port"
browser=(curl --silent --show-error --fail --insecure --resolve "deck.zap.test:$port:127.0.0.1"
  --cookie "$work/cookies" --cookie-jar "$work/cookies")
code=$("${compose[@]}" logs --no-color panel | sed -n 's/.*enter this setup code: \([^[:space:]]*\).*/\1/p' | tail -n 1)
[ -n "$code" ] || fail "The panel did not log a setup code."
form=$("${browser[@]}" "$base/account/setup")
token=$(grep -o 'name="__RequestVerificationToken"[^>]*' <<<"$form" | sed -n 's/.*value="\([^"]*\)".*/\1/p' | head -n 1)
[ -n "$token" ] || fail "The setup page has no antiforgery token."
"${browser[@]}" --output /dev/null \
  --data-urlencode "_handler=setup" \
  --data-urlencode "__RequestVerificationToken=$token" \
  --data-urlencode "Input.SetupCode=$code" \
  --data-urlencode "Input.UserName=owner" \
  --data-urlencode "Input.Password=only for the scan, thrown away" \
  --data-urlencode "Input.ConfirmPassword=only for the scan, thrown away" \
  "$base/account/setup"
signin=$(curl --silent --insecure --resolve "deck.zap.test:$port:127.0.0.1" --output /dev/null \
  --write-out '%{http_code}' "$base/account/sign-in")
[ "$signin" = 200 ] || fail "After setting up the owner, the sign-in page answered $signin."

echo "Scanning the panel with an owner"
scan owned || status=$?

if [ "$status" -ne 0 ]; then
  echo "::error::ZAP found what .github/zap/rules.tsv does not accept; see the reports in $reports."
  exit "$status"
fi
