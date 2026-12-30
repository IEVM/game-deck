#!/usr/bin/env bash
# Installs GameDeck with a built install.sh, as on a new host, and runs it twice more, as a
# repair and next to another tailscale serve setup. Checks that the panel runs on the port
# asked for, as the owner of the game data folder it guessed from the game servers' mounts,
# that tailscale serve is set up through sudo once and then left alone, that the setup
# code is shown, that a repair restores the files, keeps .env and the data, gives back
# files that root wrote, as older self-updates did, and has the updater run the new
# updater.sh, which gives the panel the folder for requests, that a game data folder
# that holds the installation or belongs to root is refused, and that a backups folder is
# mounted and kept, with a warning on the game data's disk, refused where the panel may not
# have it, and taken away again. Tailscale and sudo are
# stand-ins that record how they are called.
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
  data-owner:
    labels:
      gamedeck.test: "true"
YAML

game_servers=("gamedeck-test-install-minecraft-$$" "gamedeck-test-install-valheim-$$")

cleanup() {
  docker rm --force "${game_servers[@]}" >/dev/null 2>&1 || true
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

# install.sh refuses, saying why, and changes nothing.
refused() { # <why> <option>...
  local why="$1"
  shift
  cp "$dir/.env" "$work/env"
  if PATH="$work/bin:$PATH" sh "$script" --yes --dir "$dir" "$@" >"$work/output" 2>&1; then
    fail "install.sh did not refuse $*."
  fi
  grep -q "$why" "$work/output" || fail "install.sh refused $* without saying that $why."
  cmp --quiet "$dir/.env" "$work/env" || fail "install.sh changed .env, refusing $*."
}

healthy() {
  [ "$(curl --silent "http://127.0.0.1:$1/health")" = Healthy ] || fail "The panel does not answer on port $1."
}

port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')

# The game servers, each with its data in a folder of the game data folder, which is the
# user's running the test. Other containers with folders of the host would spoil the guess.
games=$(realpath "$work")/games
mkdir -p "$games/minecraft/data" "$games/valheim/data"
docker run --detach --name "${game_servers[0]}" --label gamedeck.test --volume "$games/minecraft/data:/data" busybox:1.37 sleep 600 >/dev/null
docker run --detach --name "${game_servers[1]}" --label gamedeck.test --volume "$games/valheim/data:/data" busybox:1.37 sleep 600 >/dev/null
others=$(docker ps --format '{{.Names}} {{.Mounts}}' | grep -v -e '^gamedeck-test-' -e ' $' || true)

# A new installation, which finds the game data folder by itself.
if [ -z "$others" ]; then
  install --port "$port"
else
  echo "Other containers with folders of the host run here, so the game data folder is given: $others"
  install --port "$port" --games "$games"
fi
healthy "$port"
for setting in "GAMEDECK_GAMES=$games" "GAMEDECK_UID=$(id -u)" "GAMEDECK_GID=$(id -g)"; do
  grep -q -x "$setting" "$dir/.env" || fail ".env does not have $setting."
done
user=$(cd "$dir" && docker container inspect --format '{{.Config.User}}' "$(docker compose ps --quiet panel)")
[ "$user" = "$(id -u):$(id -g)" ] || fail "The panel runs as $user, not as the game data's owner."
[ "$(cat "$work/serve.log")" = "serve --bg $port" ] || fail "tailscale serve was not set up for port $port."
grep -q "open https://deck.example.ts.net/account/setup and enter the setup code [A-Z0-9-]" "$work/output" \
  || fail "install.sh did not show the setup code and the address."
grep -q -x "GAMEDECK_PORT=$port" "$dir/.env" || fail ".env does not have the port."
[ "$(stat -c %u:%g:%a "$dir/secret-key")" = "$(id -u):$(id -g):400" ] \
  || fail "The panel's secret key is not for the game data's owner alone: $(stat -c %u:%g:%a "$dir/secret-key")."
[ "$(base64 -d "$dir/secret-key" | wc -c)" -eq 32 ] || fail "The panel's secret key does not hold 32 bytes."
grep -q "Made the panel's secret key, $dir/secret-key. Keep a copy" "$work/output" \
  || fail "install.sh did not say to keep a copy of the secret key."
cp "$dir/secret-key" "$work/secret-key"
volume=$(docker volume inspect --format '{{.CreatedAt}}' "${COMPOSE_PROJECT_NAME}_data")

# An updater that still runs an older updater.sh, which leaves the folder for requests to
# the user an older panel ran as: the repair has it run the new one, which gives the folder
# to the panel.
sed 's/^prepare() {$/prepare() { return 0/' "$dir/updater.sh" >"$work/old-updater.sh"
cp "$dir/updater.sh" "$work/updater.sh"
cp "$work/old-updater.sh" "$dir/updater.sh"
(cd "$dir" && docker compose restart updater >/dev/null)
cp "$work/updater.sh" "$dir/updater.sh"
docker run --rm --label gamedeck.test --volume "${COMPOSE_PROJECT_NAME}_updates:/updates" busybox:1.37 chown -R 1654:0 /updates/requests

# A repair: a lost file comes back; the port, .env's other lines, the data and the secret
# key stay; files that root wrote are the installer's again, and only the game data's
# owner may read the key again.
rm "$dir/compose.yaml"
chmod 644 "$dir/secret-key"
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
[ "$(stat -c %u:%a "$dir/secret-key")" = "$(id -u):400" ] || fail "After the repair, the panel's secret key is not for the game data's owner alone."
cmp --quiet "$dir/secret-key" "$work/secret-key" || fail "The repair changed the panel's secret key."
! grep -q "Made the panel's secret key" "$work/output" || fail "The repair made a new secret key."
requests_owner() {
  docker run --rm --label gamedeck.test --volume "${COMPOSE_PROJECT_NAME}_updates:/updates" busybox:1.37 stat -c %u /updates/requests
}
for _ in $(seq 1 20); do
  [ "$(requests_owner)" = "$(id -u)" ] && break
  sleep 1
done
[ "$(requests_owner)" = "$(id -u)" ] || fail "After the repair, the updater left the folder for requests to $(requests_owner), not to the panel's user."
grep -q "already serves GameDeck" "$work/output" || fail "The repair did not see that tailscale serve serves GameDeck."
[ "$(wc -l <"$work/serve.log")" -eq 1 ] || fail "The repair set up tailscale serve again."

# The panel's mount at the path given in its container: where from, and whether writable.
panel_mount() { # <path in the container>
  (cd "$dir" && docker container inspect \
    --format "{{range .Mounts}}{{if eq .Destination \"$1\"}}{{.Source}} {{.RW}}{{end}}{{end}}" \
    "$(docker compose ps --quiet panel)")
}
panel_told() { # <setting>
  (cd "$dir" && docker container inspect --format '{{json .Config.Env}}' "$(docker compose ps --quiet panel)") | grep -q "\"$1\""
}

# A backups folder of the game data's owner is mounted, and a repair keeps it. This one is
# on the game data's disk, which install.sh warns of and, asking nothing, goes on with.
backups=$(realpath "$work")/backups
mkdir "$backups"
install --backups "$backups"
healthy "$port"
grep -q -x "GAMEDECK_BACKUPS=$backups" "$dir/.env" || fail ".env does not have the backups folder."
grep -q "$backups is on the same disk as the game data" "$work/output" \
  || fail "install.sh did not warn that the backups folder is on the game data's disk."
[ "$(panel_mount /backups)" = "$backups true" ] || fail "The panel has /backups from: $(panel_mount /backups)"
panel_told "Backups__Directory=/backups" || fail "The panel is not told of its backups folder."
install
grep -q -x "GAMEDECK_BACKUPS=$backups" "$dir/.env" || fail "The repair lost the backups folder."

# A backups folder the panel may not have is refused: the game data folder or one in it,
# one that holds the installation, one that is not the game data owner's, and one that is
# not there.
refused "is or is inside $games" --backups "$games/minecraft"
refused "it holds $dir" --backups "$work"
docker run --rm --label gamedeck.test --volume "$work:$work" busybox:1.37 mkdir "$work/root"
refused "belongs to 0:0, but the panel writes it as the game data's owner" --backups "$work/root"
docker run --rm --label gamedeck.test --volume "$work:$work" busybox:1.37 rmdir "$work/root"
refused "there is no folder" --backups "$work/missing"

# --no-backups takes it away, which leaves the panel without a backups folder.
install --no-backups
healthy "$port"
grep -q -x "GAMEDECK_BACKUPS=" "$dir/.env" || fail "--no-backups did not take the backups folder away."
[ "$(panel_mount /backups)" = "/dev/null true" ] || fail "Without a backups folder, the panel has /backups from: $(panel_mount /backups)"
panel_told "Backups__Directory=" || fail "Without a backups folder, the panel is told of one."

# A game data folder the panel may not have is refused: one that holds the installation,
# whose files the updater runs as root, and one that belongs to root.
refused "it holds $dir" --games "$work"
docker run --rm --label gamedeck.test --volume "$work:$work" busybox:1.37 mkdir "$work/root"
refused "belongs to root" --games "$work/root"
docker run --rm --label gamedeck.test --volume "$work:$work" busybox:1.37 rmdir "$work/root"
refused "there is no folder" --games "$work/missing"
healthy "$port"

# Something else served by tailscale serve is left alone.
echo '{"Web": {"deck.example.ts.net:443": {"Handlers": {"/": {"Proxy": "http://127.0.0.1:8096"}}}}}' >"$work/serve.json"
install
grep -q "serves something else, which this script leaves alone" "$work/output" \
  || fail "install.sh did not leave another tailscale serve setup alone."
[ "$(wc -l <"$work/serve.log")" -eq 1 ] || fail "install.sh replaced another tailscale serve setup."

echo "install.sh installs as the game data folder's owner, mounts a backups folder and takes it away, refuses folders the panel may not have, repairs, and leaves other tailscale serve setups alone."
