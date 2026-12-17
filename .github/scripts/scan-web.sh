#!/usr/bin/env bash
# Scans the panel's image with ZAP's baseline scan, as it is seen over tailscale serve:
# first a fresh panel, which offers only its setup page, then the same panel with an owner,
# which offers its sign-in pages, then signed in as that owner, with two-factor, which
# offers every page. Each scan spiders the pages and checks every response, without
# attacking, and so without changing anything. Any alert fails it, unless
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

# Scans through the proxy, with the cookies given if any; returns ZAP's exit code: 1 for
# a failure, 2 for a warning. It follows links but posts no forms, so it never signs out.
scan() { # <name> [<cookies>]
  local name="$1" cookies="${2:-}" status=0 options=(-config spider.postform=false)
  if [ -n "$cookies" ]; then
    options+=(-config replacer.full_list\(0\).description=session
      -config replacer.full_list\(0\).enabled=true
      -config replacer.full_list\(0\).matchtype=REQ_HEADER
      -config replacer.full_list\(0\).matchstr=Cookie
      -config replacer.full_list\(0\).regex=false
      -config "replacer.full_list(0).replacement=$cookies")
  fi
  "${compose[@]}" run --rm --quiet-pull zap zap-baseline.py \
    -t https://deck.zap.test -c rules.tsv -s -z "${options[*]}" \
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
# Named, so its requests are told apart from the scan's.
browser=(curl --silent --show-error --fail --insecure --resolve "deck.zap.test:$port:127.0.0.1"
  --user-agent gamedeck-scan-setup --cookie "$work/cookies" --cookie-jar "$work/cookies")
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

# Signs in as the owner would, with the code an authenticator app shows for the key the
# panel gives. Setting up signed the owner in, until two-factor is set up.
page=$("${browser[@]}" "$base/account/two-factor")
key=$(sed -n 's/.*<code class="gd-shared-key">\([^<]*\)<\/code>.*/\1/p' <<<"$page")
token=$(grep -o 'name="__RequestVerificationToken"[^>]*' <<<"$page" | sed -n 's/.*value="\([^"]*\)".*/\1/p' | head -n 1)
[ -n "$key" ] && [ -n "$token" ] || fail "The two-factor page has no key or no antiforgery token."
totp=$(python3 - "$key" <<'PYTHON'
import base64, hashlib, hmac, struct, sys, time
key = base64.b32decode(sys.argv[1].replace(" ", "").upper() + "=" * (-len(sys.argv[1].replace(" ", "")) % 8))
digest = hmac.new(key, struct.pack(">Q", int(time.time()) // 30), hashlib.sha1).digest()
offset = digest[-1] & 15
print(f"{(struct.unpack('>I', digest[offset:offset + 4])[0] & 0x7FFFFFFF) % 1000000:06d}")
PYTHON
)
"${browser[@]}" --output /dev/null \
  --data-urlencode "_handler=enable-two-factor" \
  --data-urlencode "__RequestVerificationToken=$token" \
  --data-urlencode "Input.Code=$totp" \
  "$base/account/two-factor"
servers=$("${browser[@]}" --output /dev/null --write-out '%{http_code}' "$base/")
[ "$servers" = 200 ] || fail "Signed in as the owner, the servers page answered $servers."
# Every cookie the browser has, as one header.
cookies=$(awk -F '\t' 'NF == 7 { printf "%s%s=%s", sep, $6, $7; sep = ";" }' "$work/cookies")

echo "Scanning the panel signed in as the owner"
scan signed-in "$cookies" || status=$?

# The scan saw the owner's pages, not the sign-in page they lead to otherwise: the
# servers, users, activity and updates.
seen=$("${compose[@]}" logs --no-color proxy | grep -v gamedeck-scan-setup)
for path in / /users /activity /updates; do
  grep -q "\"uri\":\"$path\".*\"status\":200" <<<"$seen" || fail "Signed in, the scan did not see $path."
done

if [ "$status" -ne 0 ]; then
  echo "::error::ZAP found what .github/zap/rules.tsv does not accept; see the reports in $reports."
  exit "$status"
fi
