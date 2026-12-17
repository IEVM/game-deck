#!/usr/bin/env bash
# Opens the panel's image in a real browser, as its owner would the first time: starts it
# fresh behind a proxy that ends TLS as tailscale serve does, and runs the browser tests
# (tests/GameDeck.Browser.Tests) against it, with the setup code from its log.
#
# usage: nix develop .#browser --command .github/scripts/test-browser.sh <image>
#   The browser shell has the Chromium and the Node.js that Playwright runs with.
set -euo pipefail

image="$1"
project="gamedeck-test-browser-$$"

# The same panel and proxy that ZAP scans, without ZAP.
compose=(docker compose --project-name "$project" --file .github/zap/compose.yaml)
export GAMEDECK_IMAGE="$image"
# Compose wants ZAP's folder even though ZAP does not run.
export ZAP_WORK=/nonexistent

cleanup() {
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
}
trap cleanup EXIT

fail() {
  echo "::error::$1"
  "${compose[@]}" logs --no-color --tail 50 2>&1 || true
  exit 1
}

chromium=$(command -v chromium) || fail "No Chromium: run this in the flake's browser shell."

"${compose[@]}" up --detach --quiet-pull --wait --wait-timeout 120 \
  || fail "The panel and the proxy did not come up."

port=$("${compose[@]}" port proxy 443 | sed 's/.*://')
code=$("${compose[@]}" logs --no-color panel | sed -n 's/.*enter this setup code: \([^[:space:]]*\).*/\1/p' | tail -n 1)
[ -n "$code" ] || fail "The panel did not log a setup code."

# A skipped test fails, so the run cannot pass without having opened the panel.
GAMEDECK_BROWSER_URL="https://deck.zap.test:$port" \
  GAMEDECK_BROWSER_HOST=127.0.0.1 \
  GAMEDECK_BROWSER_SETUP_CODE="$code" \
  GAMEDECK_BROWSER_CHROMIUM="$chromium" \
  dotnet test --project tests/GameDeck.Browser.Tests --fail-skips on \
  || fail "The panel did not work in the browser."
