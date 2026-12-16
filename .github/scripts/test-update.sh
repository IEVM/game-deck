#!/usr/bin/env bash
# Updates an installation through the updater, asked as the panel asks it, with test
# releases of the panel's image in a registry of its own: one that works, one that never
# becomes healthy, one that is not signed, and one that is older. Checks that the first is
# installed, that the second is rolled back to the release and data from before, and that
# the others change nothing. Signatures are checked by a stand-in for cosign, which only
# signs what it is told to and only for GameDeck's release workflow.
#
# usage: test-update.sh <image>
set -euo pipefail

base="$1"
id=$$
work=$(mktemp -d)
chmod 755 "$work"
dir="$work/gamedeck"
project="gamedeck-test-update-$id"
registry="gamedeck-test-registry-$id"
cosign="gamedeck-test-cosign-$id:stub"
built=()

cleanup() {
  if [ -f "$dir/compose.yaml" ]; then
    (cd "$dir" && docker compose down --volumes --remove-orphans >/dev/null 2>&1) || true
  fi
  docker rm --force "$project-update" "$registry" >/dev/null 2>&1 || true
  docker rmi --force "${built[@]}" "$cosign" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() {
  echo "::error::$1"
  [ -f "$dir/compose.yaml" ] && updater cat /updates/status /updates/install.log 2>/dev/null
  exit 1
}

compose() { (cd "$dir" && docker compose "$@"); }
updater() { compose exec -T updater "$@"; }

docker run --detach --name "$registry" --label gamedeck.test --publish 127.0.0.1::5000 registry:2 >/dev/null
repository="localhost:$(docker port "$registry" 5000/tcp | head -n 1 | sed 's/.*://')/game-deck"

# A release: the panel's image with that release's install.sh, and anything else given.
release() { # <version> [<Dockerfile line>...]
  local version="$1"
  shift
  .github/scripts/build-install.sh "$version" "$repository:$version" >"$work/install-$version.sh"
  printf 'FROM %s\nCOPY install-%s.sh /app/install.sh\n' "$base" "$version" >"$work/Dockerfile.$version"
  printf '%s\n' "$@" >>"$work/Dockerfile.$version"
  docker build --quiet --tag "$repository:$version" --file "$work/Dockerfile.$version" "$work" >/dev/null
  docker push --quiet "$repository:$version" >/dev/null
  built+=("$repository:$version")
}

first=2026.01.01.1
good=2026.01.02.1
broken=2026.01.03.1
unsigned=2026.01.04.1
release "$first"
release "$good"
release "$broken" 'HEALTHCHECK --interval=2s --start-period=5s --retries=2 CMD ["false"]'
release "$unsigned"

# The cosign stand-in signs every release but the unsigned one, for GameDeck's workflow only.
rejected=$(docker image inspect --format '{{index .RepoDigests 0}}' "$repository:$unsigned")
cat >"$work/Dockerfile.cosign" <<EOF
FROM busybox:1.37
RUN printf '%s\n' \
  'case "\$*" in *"$rejected"*) exit 1 ;; esac' \
  'case "\$*" in *"--certificate-identity https://github.com/IEVM/game-deck/.github/workflows/ci.yml@refs/heads/main"*) exit 0 ;; esac' \
  'exit 1' >/verify.sh
ENTRYPOINT ["sh", "/verify.sh"]
EOF
docker build --quiet --tag "$cosign" --file "$work/Dockerfile.cosign" "$work" >/dev/null

# Installed as the install script installs it, with every container labelled as a test
# container, the updater's included, and faster health checks.
mkdir "$dir"
cat >"$dir/test.yaml" <<'YAML'
services:
  panel:
    labels:
      gamedeck.test: "true"
    healthcheck:
      interval: 2s
  docker-proxy:
    labels:
      gamedeck.test: "true"
  updater:
    labels:
      gamedeck.test: "true"
YAML
cat >"$dir/.env" <<EOF
COMPOSE_PROJECT_NAME=$project
COMPOSE_FILE=compose.yaml:test.yaml
GAMEDECK_COSIGN_IMAGE=$cosign
EOF
port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')
sh "$work/install-$first.sh" --yes --no-tailscale --dir "$dir" --port "$port" >/dev/null 2>&1 \
  || fail "Installing $first failed."

# Runs a command in the updates volume as the user the panel runs as.
panel_user=$(docker image inspect --format '{{.Config.User}}' "$base")
as_panel() {
  docker run --rm --label gamedeck.test --user "$panel_user" --volume "${project}_updates:/updates" busybox:1.37 "$@"
}

# The panel asks for a release in requests/, which the updater gives it once it has started.
for _ in $(seq 1 30); do
  as_panel test -w /updates/requests 2>/dev/null && break
  sleep 1
done
as_panel test -w /updates/requests || fail "The panel cannot write to /updates/requests."
if as_panel touch /updates/request 2>/dev/null; then
  fail "The panel can write to the updates volume outside requests/."
fi

# As the panel asks: the version written beside, then moved into place.
ask_as_panel() { # <version>
  # shellcheck disable=SC2016 # expanded by the container's shell
  as_panel sh -c 'printf "%s\n" "$1" >/updates/requests/request.new && mv /updates/requests/request.new /updates/requests/request' sh "$1"
}

# As the owner can ask on the host.
ask_on_host() { # <version>
  updater sh "$dir/updater.sh" request "$1" >/dev/null
}

# Asks the updater for an update, as the panel unless $ask says otherwise, and waits until
# it has finished, one way or another, running the command given once, while the release
# is being installed.
update() { # <version> [<command>...]
  local version="$1"
  shift
  updater rm -f /updates/status
  "${ask:-ask_as_panel}" "$version"
  for _ in $(seq 1 240); do
    state=$(updater sed -n 's/^state=//p' /updates/status 2>/dev/null || true)
    case "$state" in
      installing) if [ $# -gt 0 ]; then "$@"; set --; fi ;;
      done | rolled-back | refused | failed) return ;;
    esac
    sleep 1
  done
  fail "The update to $version did not finish."
}

expect() { # <state> <release running>
  [ "$state" = "$1" ] || fail "Expected the update to end $1, not $state."
  [ "$(compose ps --format '{{.Image}}' panel)" = "$repository:$2" ] || fail "Expected $2 to run."
  [ "$(curl --silent "http://127.0.0.1:$port/health")" = Healthy ] || fail "The panel is not healthy."
}

backups() { updater find /updates/backups -mindepth 1 -maxdepth 1 -type d 2>/dev/null | wc -l; }

update "$good"
expect "done" "$good"
as_panel test -r /updates/status || fail "The panel cannot read the updater's status."
# The panel itself, as its own user, notes in requests/ that it has recorded the outcome.
for _ in $(seq 1 30); do
  as_panel test -f /updates/requests/recorded && break
  sleep 1
done
as_panel test -f /updates/requests/recorded || fail "The panel did not record how the update ended."
if as_panel touch /updates/status 2>/dev/null; then
  fail "The panel can write the updater's status."
fi
grep -q -x "GAMEDECK_IMAGE=$repository:$good" "$dir/.env" || fail ".env does not name $good."
[ "$(backups)" -eq 1 ] || fail "The update did not back up the data first."

# The rollback puts back the data as it was when the update began.
data() { docker run --rm --label gamedeck.test --volume "${project}_data:/data" busybox:1.37 "$@"; }
data touch /data/written-before-the-update
update "$broken" data touch /data/written-during-the-update
expect rolled-back "$good"
data test -f /data/written-before-the-update || fail "The rollback lost the data from before the update."
data test ! -e /data/written-during-the-update || fail "The rollback kept data written during the update."
grep -q -x "GAMEDECK_IMAGE=$repository:$good" "$dir/.env" || fail "The rollback did not restore .env."

update "$unsigned"
expect refused "$good"
[ "$(backups)" -eq 2 ] || fail "A refused update made a backup."

ask=ask_on_host update "$first"
expect refused "$good"

# Not releases. The first looks newer than the installed one, so only the check of the
# format refuses it.
update "2099.01.01.1-evil"
expect refused "$good"
update "../../$good"
expect refused "$good"

# The updater is still waiting for requests, and no update container is left.
[ "$(compose ps --format '{{.State}}' updater)" = running ] || fail "The updater stopped."
if docker container inspect "$project-update" >/dev/null 2>&1; then
  fail "An update container was left behind."
fi

echo "The updater installs signed newer releases, rolls back one that fails, and refuses the rest."
