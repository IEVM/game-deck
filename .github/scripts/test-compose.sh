#!/usr/bin/env bash
# Runs deploy/compose.yaml as a host runs it, with the panel's image given, and checks
# that the panel comes up healthy and reaches Docker through the proxy, that it runs as the
# game data folder's owner with that folder, its own data and its secret key, and with no
# backups folder when none is set, that its redirects stay on HTTPS behind tailscale serve, that it passes the check install.sh runs once it
# has started, that resetting the owner runs in it, that each container is labelled as part
# of GameDeck, that nothing but the panel may use the proxy, and that game servers on the
# games network reach the panel.
#
# usage: test-compose.sh <image>
set -euo pipefail

image="$1"
project="gamedeck-test-compose-$$"
work=$(mktemp -d)

compose=(docker compose --project-name "$project" --file deploy/compose.yaml --file "$work/test.yaml")

cleanup() {
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() {
  echo "::error::$1"
  "${compose[@]}" logs --no-color --tail 50 2>&1 || true
  exit 1
}

# Marks every container as a test container, so nothing else is ever touched, and checks
# the panel's health every two seconds instead of every thirty.
cat >"$work/test.yaml" <<'EOF'
services:
  panel:
    labels:
      gamedeck.test: "true"
    healthcheck:
      interval: 2s
      start_period: 60s
  docker-proxy:
    labels:
      gamedeck.test: "true"
  data-owner:
    labels:
      gamedeck.test: "true"
  updater:
    labels:
      gamedeck.test: "true"
EOF

export GAMEDECK_IMAGE="$image"
GAMEDECK_DIR="$(pwd)/deploy"
export GAMEDECK_DIR
export GAMEDECK_PORT=0
DOCKER_GID=$(stat --format %g /var/run/docker.sock)
export DOCKER_GID
# The game data folder, which is the user's running the test, as it is the owner's on a
# host. The panel runs as that user.
mkdir "$work/games"
export GAMEDECK_GAMES="$work/games"
GAMEDECK_UID=$(id -u)
GAMEDECK_GID=$(id -g)
export GAMEDECK_UID GAMEDECK_GID

# The panel's secret key, as install.sh makes it, which compose.yaml takes from beside it.
(umask 077 && head -c 32 /dev/urandom | base64 >"$work/secret-key")
chmod 400 "$work/secret-key"
cat >>"$work/test.yaml" <<EOF
secrets:
  secret-key:
    file: $work/secret-key
EOF

"${compose[@]}" up --detach --quiet-pull --wait --wait-timeout 120 \
  || fail "The panel and the proxy did not both become healthy."

# Each container says which part of GameDeck it is, so the panel leaves it alone, the one
# that has ended included.
for service in panel docker-proxy data-owner updater; do
  role=$(docker container inspect --format '{{index .Config.Labels "gamedeck.role"}}' "$("${compose[@]}" ps --all --quiet "$service")")
  [ "$role" = "$service" ] || fail "The $service container is labelled as GameDeck's '$role'."
done

# The panel runs as the game data folder's owner, with that folder, and its data is theirs.
panel=$("${compose[@]}" ps --quiet panel)
user=$(docker container inspect --format '{{.Config.User}}' "$panel")
[ "$user" = "$GAMEDECK_UID:$GAMEDECK_GID" ] || fail "The panel runs as $user, not as the game data's owner."
games=$(docker container inspect --format '{{range .Mounts}}{{if eq .Destination "/games"}}{{.Source}} {{.RW}}{{end}}{{end}}' "$panel")
[ "$games" = "$GAMEDECK_GAMES true" ] || fail "The panel has /games from: $games"
key=$(docker container inspect --format '{{range .Mounts}}{{if eq .Destination "/run/secrets/secret-key"}}{{.Source}}{{end}}{{end}}' "$panel")
[ "$key" = "$work/secret-key" ] || fail "The panel has its secret key from: $key"
docker container inspect --format '{{json .Config.Env}}' "$panel" | grep -q "Secrets__KeyFile=/run/secrets/secret-key" \
  || fail "The panel is not told where its secret key is."
backups=$(docker container inspect --format '{{range .Mounts}}{{if eq .Destination "/backups"}}{{.Source}}{{end}}{{end}}' "$panel")
[ "$backups" = /dev/null ] || fail "Without a backups folder, the panel has /backups from: $backups"
docker container inspect --format '{{json .Config.Env}}' "$panel" | grep -q '"Backups__Directory="' \
  || fail "Without a backups folder, the panel is told of one."
owners=$(docker run --rm --label gamedeck.test --volume "${project}_data:/data" busybox:1.37 \
  find /data ! -user "$GAMEDECK_UID" -o ! -group "$GAMEDECK_GID")
[ -z "$owners" ] || fail "Of the panel's data, these are not the game data's owner's: $owners"

port=$("${compose[@]}" port panel 8080 | sed 's/.*://')
health=$(curl --fail --silent --show-error "http://127.0.0.1:$port/health")
[ "$health" = Healthy ] || fail "The health endpoint answered: $health"

# tailscale serve passes requests on over HTTP, with the address they came to.
location=$(curl --silent --output /dev/null --write-out '%{redirect_url}' \
  --header 'Host: deck.example.ts.net' --header 'X-Forwarded-Proto: https' \
  "http://127.0.0.1:$port/")
case "$location" in
  https://deck.example.ts.net/account/sign-in*) ;;
  *) fail "Behind tailscale serve, the panel redirected to: $location" ;;
esac

# As install.sh checks it: its pages, their scripts and style sheets, and Docker.
problems=$("${compose[@]}" exec -T panel dotnet GameDeck.Web.dll --verify 2>&1) \
  || fail "The panel does not work: $problems"

# Resetting the owner, as the deployment guide says, runs in the container too, and on a
# panel without an owner says how to set it up instead.
if reset=$("${compose[@]}" exec -T panel dotnet GameDeck.Web.dll --reset-owner 2>&1); then
  fail "Resetting the owner of a panel without one worked: $reset"
fi
grep --quiet "has no owner yet" <<<"$reset" || fail "Resetting the owner of a panel without one said: $reset"

# The panel watches and lists the containers as soon as it starts, and logs at once when
# that fails; the proxy logs every request it blocks. Read whole, as grep may stop early.
sleep 5
proxy_log=$("${compose[@]}" logs --no-color docker-proxy)
panel_log=$("${compose[@]}" logs --no-color panel)
if grep 'msg="blocked request"' <<<"$proxy_log"; then
  fail "The proxy blocked requests of the panel."
fi
if grep --quiet 'Lost the connection to the container runtime' <<<"$panel_log"; then
  fail "The panel could not reach Docker through the proxy."
fi

# A new installation asks for its owner with a code in the log.
grep --quiet 'enter this setup code' <<<"$panel_log" \
  || fail "The panel did not log a setup code for its owner."

# The update schedule runs, on the host's clock that compose.yaml mounts.
grep "follows the host's clock" <<<"$panel_log" \
  || fail "The panel's update schedule did not start."

# Any other container on the proxy's network is turned away.
network="${project}_docker"
answer=$(docker run --rm --label gamedeck.test --network "$network" busybox:1.37 \
  wget --server-response --output-document - http://docker-proxy:2375/info 2>&1 || true)
case "$answer" in
  *"HTTP/1.1 403"*) ;;
  *) fail "Another container on the proxy's network got: $answer" ;;
esac

# A game server on the games network reaches the panel by name, as the panel reaches it,
# and that network is not cut off from the internet.
games="${project}_games"
[ "$(docker network inspect --format '{{.Internal}}' "$games")" = false ] \
  || fail "The games network is internal, which cuts game servers off from the internet."
docker run --rm --label gamedeck.test --network "$games" busybox:1.37 \
  wget --spider --quiet http://panel:8080/health >/dev/null 2>&1 \
  || fail "A container on the games network did not reach the panel."

echo "The panel runs behind the socket proxy as the game data's owner, healthy, with HTTPS redirects."
