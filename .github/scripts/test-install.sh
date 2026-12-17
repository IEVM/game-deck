#!/usr/bin/env bash
# Installs GameDeck with a built install.sh, as on a new host, and runs it twice more, as a
# repair and next to another tailscale serve setup. Checks that the panel runs on the port
# asked for, that tailscale serve is set up through sudo once and then left alone, that
# the setup code is shown, and that a repair restores the files, keeps .env and the data,
# and gives back files that root wrote, as older self-updates did. Tailscale and sudo are stand-ins that record how they are called.
#
# usage: test-install.sh <install.sh>
set -euo pipefail

script=$(realpath "$1")
work=$(mktemp -d)
dir="$work/gamedeck"

# Every container gets the test label, so nothing else is ever touched.
export COMPOSE_PROJECT_NAME="gamedeck-test-install-$$"
export COMPOSE_FILE="compose.yaml:$work/test.yaml"
cat >"$work/test.yaml" <<'YAML'
services:
  panel:
    labels:
      gamedeck.test: "true"
    healthcheck:
      interval: 2s
  docker-proxy:
    labels:
      gamedeck.test: "true"
YAML

cleanup() {
  if [ -d "$dir" ]; then
    (cd "$dir" && docker compose down --volumes --remove-orphans >/dev/null 2>&1) || true
  fi
  rm -rf "$work"
}
trap cleanup EXIT

fail() {
  echo "::error::$1"
  [ -f "$work/output" ] && cat "$work/output"
  exit 1
}

# Tailscale, signed in with HTTPS certificates, serving nothing yet. Changing what it
# serves needs root, which only the sudo stand-in gives.
mkdir "$work/bin"
echo '{"BackendState": "Running", "CertDomains": ["deck.example.ts.net"]}' >"$work/status.json"
echo '{}' >"$work/serve.json"
cat >"$work/bin/tailscale" <<SH
#!/bin/sh
case "\$1 \$2" in
  "status --json") cat "$work/status.json" ;;
  "serve status") cat "$work/serve.json" ;;
  "serve --bg")
    [ "\${AS_ROOT:-}" = 1 ] || { echo "Access denied: serve config denied" >&2; exit 1; }
    echo "\$*" >>"$work/serve.log"
    echo "{\"Web\": {\"deck.example.ts.net:443\": {\"Handlers\": {\"/\": {\"Proxy\": \"http://127.0.0.1:\$3\"}}}}}" >"$work/serve.json"
    ;;
  *) echo "unexpected: tailscale \$*" >&2; exit 1 ;;
esac
SH
printf '#!/bin/sh\nAS_ROOT=1 exec "$@"\n' >"$work/bin/sudo"
chmod +x "$work/bin/tailscale" "$work/bin/sudo"

install() {
  PATH="$work/bin:$PATH" sh "$script" --yes --dir "$dir" "$@" >"$work/output" 2>&1 \
    || fail "install.sh failed."
}

healthy() {
  [ "$(curl --silent "http://127.0.0.1:$1/health")" = Healthy ] || fail "The panel does not answer on port $1."
}

port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')

# A new installation.
install --port "$port"
healthy "$port"
[ "$(cat "$work/serve.log")" = "serve --bg $port" ] || fail "tailscale serve was not set up for port $port."
grep -q "open https://deck.example.ts.net/account/setup and enter the setup code [A-Z0-9-]" "$work/output" \
  || fail "install.sh did not show the setup code and the address."
grep -q -x "GAMEDECK_PORT=$port" "$dir/.env" || fail ".env does not have the port."
volume=$(docker volume inspect --format '{{.CreatedAt}}' "${COMPOSE_PROJECT_NAME}_data")

# A repair: a lost file comes back; the port, .env's other lines and the data stay; files
# that root wrote are the installer's again.
rm "$dir/compose.yaml"
echo "MY_SETTING=kept" >>"$dir/.env"
docker run --rm --label gamedeck.test --volume "$dir:$dir" busybox:1.37 chown 0:0 "$dir/.env" "$dir/updater.sh"
install
healthy "$port"
cmp --quiet "$dir/compose.yaml" deploy/compose.yaml || fail "The repair did not restore compose.yaml."
grep -q -x "MY_SETTING=kept" "$dir/.env" || fail "The repair lost a line of .env."
for file in .env updater.sh; do
  [ "$(stat -c %u "$dir/$file")" = "$(id -u)" ] || fail "The repair did not give $file back to the installer."
done
[ "$(docker volume inspect --format '{{.CreatedAt}}' "${COMPOSE_PROJECT_NAME}_data")" = "$volume" ] \
  || fail "The repair replaced the data volume."
grep -q "already serves GameDeck" "$work/output" || fail "The repair did not see that tailscale serve serves GameDeck."
[ "$(wc -l <"$work/serve.log")" -eq 1 ] || fail "The repair set up tailscale serve again."

# Something else served by tailscale serve is left alone.
echo '{"Web": {"deck.example.ts.net:443": {"Handlers": {"/": {"Proxy": "http://127.0.0.1:8096"}}}}}' >"$work/serve.json"
install
grep -q "serves something else, which this script leaves alone" "$work/output" \
  || fail "install.sh did not leave another tailscale serve setup alone."
[ "$(wc -l <"$work/serve.log")" -eq 1 ] || fail "install.sh replaced another tailscale serve setup."

echo "install.sh installs, repairs, and leaves other tailscale serve setups alone."
