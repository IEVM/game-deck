#!/usr/bin/env bash
# Updates an installation through the updater, asked as the panel asks it, with test
# releases of the panel's image in a registry of its own: one that works, one that never
# becomes healthy, one that is not signed, one that is older, one whose install never
# ends, and one that is healthy but serves none of its scripts. Checks that the first is
# installed, that the second is rolled back to the release and data from before, that the
# next two change nothing, and that an update interrupted at any stage, as by a restart of
# the host, ends as well when the updater starts again. Then goes back to the first
# backup, as the owner can on the host, and from there, the last release is rolled back.
# The test's own settings are in compose.override.yaml, where an owner's changes go, and
# stay as they are and in effect throughout. Installed in a private folder with a strict
# umask, the installation's files stay the installer's and readable by everyone
# throughout, as the updater must read them. The panel runs as the game data folder's
# owner, and an update gives it the data and the updater's requests that a release from
# before ran as the image's own user, and the secret key that release had none of. It
# keeps the backups folder, which it cannot see. Signatures are checked by a stand-in for cosign,
# which only signs what it is told to and only for GameDeck's release workflow.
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

# A release: the panel's image with that release's install.sh, edited by the sed script in
# $edit_install if there is one, and anything else given.
release() { # <version> [<Dockerfile line>...]
  local version="$1"
  shift
  .github/scripts/build-install.sh "$version" "$repository:$version" >"$work/install-$version.sh"
  [ -z "${edit_install:-}" ] || sed -i "$edit_install" "$work/install-$version.sh"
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
stuck=2026.01.05.1
unusable=2026.01.06.1
release "$first"
release "$good"
release "$broken" 'HEALTHCHECK --interval=2s --start-period=5s --retries=2 CMD ["false"]'
release "$unsigned"
# Its install writes the release's files, then never starts it.
edit_install='/^docker compose up /i sleep 600' release "$stuck"
# Healthy, as its database answers, but its pages name scripts and style sheets it does
# not serve, so no button on them would work.
release "$unusable" 'ENV ASPNETCORE_WEBROOT=/tmp'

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
# Built again after the test without it.
build_cosign() { docker build --quiet --tag "$cosign" --file "$work/Dockerfile.cosign" "$work" >/dev/null; }
build_cosign

# Installed as the install script installs it, with every container labelled as a test
# container, the updater's included, and faster health checks. These are set in
# compose.override.yaml, where an owner makes their own changes, so they also show that
# such changes stay in effect.
mkdir "$dir"
cat >"$dir/compose.override.yaml" <<'YAML'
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
  updater:
    labels:
      gamedeck.test: "true"
YAML
# Readable by everyone, as the guide says, as the updater reads it without owning it.
chmod 644 "$dir/compose.override.yaml"
cp "$dir/compose.override.yaml" "$work/compose.override.yaml"
cat >"$dir/.env" <<EOF
COMPOSE_PROJECT_NAME=$project
GAMEDECK_COSIGN_IMAGE=$cosign
EOF
port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')
chmod 700 "$dir"
mkdir "$work/games" "$work/backups"
(umask 077 && sh "$work/install-$first.sh" --yes --no-tailscale --dir "$dir" --port "$port" --games "$work/games" --backups "$work/backups" >/dev/null 2>&1) \
  || fail "Installing $first failed."

# The installation's folder and files are the installer's, and everyone may read them.
# The owner's compose.override.yaml is as they left it, and in effect.
kept() { # <after what>
  local file
  cmp -s "$dir/compose.override.yaml" "$work/compose.override.yaml" \
    && [ "$(stat -c %u:%a "$dir/compose.override.yaml")" = "$(id -u):644" ] \
    || fail "After $1, compose.override.yaml is not as it was."
  [ "$(docker inspect --format '{{index .Config.Labels "gamedeck.test"}}' "$(compose ps --quiet panel)")" = true ] \
    || fail "After $1, the panel does not run with compose.override.yaml."
  [ "$(stat -c %u:%a "$dir")" = "$(id -u):755" ] || fail "After $1, the folder is not the installer's and readable by everyone."
  for file in .env compose.yaml socket-proxy.env updater.sh; do
    [ "$(stat -c %u:%a "$dir/$file")" = "$(id -u):644" ] || fail "After $1, $file is not the installer's and readable by everyone."
  done
  # The secret key stays as it was made, the game data owner's alone.
  [ "$(stat -c %u:%a "$dir/secret-key")" = "$(id -u):400" ] || fail "After $1, the panel's secret key is not the installer's alone."
  cmp -s "$dir/secret-key" "$work/secret-key" || fail "After $1, the panel's secret key is not the one it had."
}
cp -f "$dir/secret-key" "$work/secret-key"
kept "installing"

# Runs a command in the updates volume as the user the panel runs as: the game data's owner.
panel_user="$(id -u):$(id -g)"
as_panel() {
  docker run --rm --label gamedeck.test --user "$panel_user" --volume "${project}_updates:/updates" busybox:1.37 "$@"
}
data() { docker run --rm --label gamedeck.test --volume "${project}_data:/data" busybox:1.37 "$@"; }

# The panel asks for a release in requests/, which the updater gives it once it has started.
requests_given() { # <after what>
  for _ in $(seq 1 30); do
    as_panel test -w /updates/requests 2>/dev/null && return
    sleep 1
  done
  fail "After $1, the panel cannot write to /updates/requests."
}
requests_given "installing"

# As a release from before left them, which ran as the image's own user: its data and its
# requests are that user's. It had no secret key either.
image_user=$(docker image inspect --format '{{.Config.User}}' "$base")
compose stop panel >/dev/null 2>&1
compose stop updater >/dev/null 2>&1
data chown -R "$image_user:$image_user" /data
mv "$dir/secret-key" "$work/secret-key-before"
docker run --rm --label gamedeck.test --volume "${project}_updates:/updates" busybox:1.37 \
  sh -c "touch /updates/requests/left-before && chown -R $image_user:0 /updates/requests"
compose start updater >/dev/null 2>&1
requests_given "the updater started again"
as_panel test -w /updates/requests/left-before || fail "The updater did not give the panel what is in requests/."
as_panel rm /updates/requests/left-before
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

# Waits until the update under way has ended, one way or another, running the command
# given once, while the release is being installed.
ended() { # [<command>...]
  for _ in $(seq 1 240); do
    state=$(updater sed -n 's/^state=//p' /updates/status 2>/dev/null || true)
    case "$state" in
      installing) if [ $# -gt 0 ]; then "$@"; set --; fi ;;
      done | rolled-back | refused | failed) return ;;
    esac
    sleep 1
  done
  fail "The update did not end."
}

# Asks the updater for an update, as the panel unless $ask says otherwise, and waits until
# it has ended.
update() { # <version> [<command>...]
  local version="$1"
  shift
  updater rm -f /updates/status
  "${ask:-ask_as_panel}" "$version"
  ended "$@"
}

expect() { # <state> <release running>
  [ "$state" = "$1" ] || fail "Expected the update to end $1, not $state."
  [ "$(compose ps --format '{{.Image}}' panel)" = "$repository:$2" ] || fail "Expected $2 to run."
  # Started again without waiting, it may need a moment.
  for _ in $(seq 1 60); do
    [ "$(curl --silent "http://127.0.0.1:$port/health")" = Healthy ] && return
    sleep 1
  done
  fail "The panel is not healthy."
}

backups() { updater find /updates/backups -mindepth 1 -maxdepth 1 -type d 2>/dev/null | wc -l; }
said() { updater grep -q "^message=.*$1" /updates/status || fail "The updater did not say \"$1\"."; }
# Whether the status says the update changed nothing, as the schedule then asks again if it failed.
unchanged() { updater grep -q -x "changed=no" /updates/status; }

update "$good"
expect "done" "$good"
! unchanged || fail "An update that installed says it changed nothing."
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
# The updater cannot see the backups folder, and keeps it as .env names it.
grep -q -x "GAMEDECK_BACKUPS=$(realpath "$work/backups")" "$dir/.env" || fail "The update lost the backups folder."
# The update made the panel's secret key, which the updater cannot read, for the panel.
[ "$(base64 -d "$dir/secret-key" | wc -c)" -eq 32 ] || fail "The update did not make the panel's secret key."
cp -f "$dir/secret-key" "$work/secret-key"
[ "$(backups)" -eq 1 ] || fail "The update did not back up the data first."
kept "an update"
owners=$(data find /data ! -user "$(id -u)" -o ! -group "$(id -g)")
[ -z "$owners" ] || fail "After the update, these of the panel's data are not the game data's owner's: $owners"

# The rollback puts back the data as it was when the update began.
data touch /data/written-before-the-update
update "$broken" data touch /data/written-during-the-update
expect rolled-back "$good"
! unchanged || fail "An update that went back says it changed nothing."
data test -f /data/written-before-the-update || fail "The rollback lost the data from before the update."
data test ! -e /data/written-during-the-update || fail "The rollback kept data written during the update."
grep -q -x "GAMEDECK_IMAGE=$repository:$good" "$dir/.env" || fail "The rollback did not restore .env."
kept "a rollback"

# The owner can check a release on the host as an update does.
updater sh "$dir/updater.sh" verify "$(docker image inspect --format '{{index .RepoDigests 0}}' "$repository:$good")" >/dev/null \
  || fail "verify does not accept $good."
if updater sh "$dir/updater.sh" verify "$rejected" >/dev/null 2>&1; then
  fail "verify accepts the unsigned release."
fi

update "$unsigned"
expect refused "$good"
unchanged || fail "A refused update does not say it changed nothing."
[ "$(backups)" -eq 2 ] || fail "A refused update made a backup."

# Without cosign, which cannot be downloaded either, as the stand-in is in no registry, a
# release cannot be checked: that is not the same as unsigned.
docker rmi "$cosign" >/dev/null
update "$unsigned"
expect failed "$good"
said "could not be checked, as cosign could not be downloaded"
unchanged || fail "An update that could not check the release does not say it changed nothing."
checked=$(updater sh "$dir/updater.sh" verify "$rejected" 2>&1) && fail "verify accepts a release it could not check."
case "$checked" in
  *"could not be checked, as cosign could not be downloaded"*) ;;
  *) fail "verify does not say it could not check the release: $checked" ;;
esac
[ "$(backups)" -eq 2 ] || fail "An update that could not check the release made a backup."
build_cosign

ask=ask_on_host update "$first"
expect refused "$good"

# Not releases. The first looks newer than the installed one, so only the check of the
# format refuses it.
update "2099.01.01.1-evil"
expect refused "$good"
update "../../$good"
expect refused "$good"

# Interrupted for good while installing, as by a restart of the host: the update's
# container is killed once the release's files are written, and the updater, killed too,
# starts again. It goes back to the release and the data from before.
interrupt() {
  for _ in $(seq 1 60); do
    grep -q -x "GAMEDECK_IMAGE=$repository:$stuck" "$dir/.env" && break
    sleep 1
  done
  docker kill "$project-update" >/dev/null
  compose kill updater >/dev/null 2>&1
  compose start updater >/dev/null 2>&1
}
data touch /data/written-before-the-interruption
update "$stuck" interrupt
expect rolled-back "$good"
said "The update was interrupted, so $good runs again"
data test -f /data/written-before-the-interruption || fail "Going back after the interruption lost the data."
grep -q -x "GAMEDECK_IMAGE=$repository:$good" "$dir/.env" || fail "Going back after the interruption did not restore .env."
[ "$(backups)" -eq 3 ] || fail "Expected three backups, not $(backups)."

# The others the stages leave, set up as a restart finds them, with the updater stopped.
# As root in the updates volume, which only the updater may write.
as_updater() { docker run --rm --label gamedeck.test --volume "${project}_updates:/updates" busybox:1.37 "$@"; }
interrupted() { # <state> [<phase> <backup>]
  compose stop updater >/dev/null 2>&1
  # shellcheck disable=SC2016 # expanded by the container's shell
  as_updater sh -c 'printf "state=%s\nversion=%s\nmessage=Interrupted.\nat=2026-01-06T00:00:00Z\n" "$1" "$2" >/updates/status' sh "$1" "$stuck"
  if [ $# -eq 3 ]; then
    # shellcheck disable=SC2016 # expanded by the container's shell
    as_updater sh -c 'printf "phase=%s\nversion=%s\nbackup=%s\n" "$1" "$2" "$3" >/updates/underway' sh "$2" "$stuck" "$3"
  fi
}
newest=$(updater sh -c 'find /updates/backups -mindepth 1 -maxdepth 1 -type d | sort -r | head -n 1')

# Going back to a backup that cannot be read changes nothing: the data stays.
compose stop panel >/dev/null 2>&1
updater sh -c "cp -r $newest /updates/backups/20990101T000000Z-$good && head -c 1000 $newest/data.tar >/updates/backups/20990101T000000Z-$good/data.tar"
interrupted installing installing "/updates/backups/20990101T000000Z-$good"
compose start updater >/dev/null 2>&1
ended
[ "$state" = failed ] || fail "Going back to a backup that cannot be read ended $state."
said "could not be put back, so the panel stays stopped"
! unchanged || fail "Going back that failed says it changed nothing."
data test -f /data/written-before-the-interruption || fail "Going back to a backup that cannot be read lost the data."
data sh -c '! ls -d /data/.gamedeck-* 2>/dev/null' || fail "Going back to a backup that cannot be read left its folders in the data."
updater rm -r "/updates/backups/20990101T000000Z-$good"
compose start panel >/dev/null 2>&1

# While it went back, halfway through putting the data back: it starts over from the backup.
compose stop panel >/dev/null 2>&1
data sh -c 'mkdir /data/.gamedeck-replaced && mv /data/* /data/.gamedeck-replaced/ && mkdir /data/.gamedeck-restore && touch /data/.gamedeck-restore/half'
interrupted rolling-back installing "$newest"
compose start updater >/dev/null 2>&1
ended
expect rolled-back "$good"
said "The update was interrupted, so $good runs again"
data test -f /data/written-before-the-interruption || fail "Going back again lost the data."
data sh -c '! ls -d /data/.gamedeck-* 2>/dev/null' || fail "Going back again left its folders in the data."

# While backing up: the backup, half made, goes, and the panel runs as before.
compose stop panel >/dev/null 2>&1
updater sh -c 'mkdir /updates/backups/20990101T000000Z-'"$good"' && echo half >/updates/backups/20990101T000000Z-'"$good"'/data.tar'
interrupted backing-up backing-up "/updates/backups/20990101T000000Z-$good"
compose start updater >/dev/null 2>&1
ended
expect failed "$good"
said "while it backed up the panel's data; nothing was changed"
unchanged || fail "An update interrupted while backing up does not say it changed nothing."
[ "$(backups)" -eq 3 ] || fail "The backup made when interrupted was kept."

# Before anything was changed: the update failed, and nothing else happens.
interrupted verifying
compose start updater >/dev/null 2>&1
ended
expect failed "$good"
said "before it changed anything"
unchanged || fail "An update interrupted before it changed anything does not say so."
updater test ! -e /updates/underway || fail "The updater still notes an update under way."

# The owner can go back to a backup on the host, but not to one that cannot be read whole.
first_backup=$(updater sh "$dir/updater.sh" restore | grep -e "-$first\$") || fail "The backups listed do not include $first's."
updater sh -c "cp -r /updates/backups/$first_backup /updates/backups/20990101T000000Z-$first && head -c 1000 /updates/backups/$first_backup/data.tar >/updates/backups/20990101T000000Z-$first/data.tar"
if updater sh "$dir/updater.sh" restore "20990101T000000Z-$first" 2>/dev/null; then
  fail "The updater went back to a backup that cannot be read."
fi
updater rm -r "/updates/backups/20990101T000000Z-$first"
expect failed "$good"
updater sh "$dir/updater.sh" restore "$first_backup" >/dev/null
ended
expect rolled-back "$first"
said "Asked to go back to $first_backup, so $first runs again"
updater grep -q -x "version=$good" /updates/status || fail "The status does not name the release gone back from."
grep -q -x "GAMEDECK_IMAGE=$repository:$first" "$dir/.env" || fail "Going back to $first did not restore .env."
data test ! -e /data/written-before-the-update || fail "Going back to $first kept data written after its backup."
[ "$(backups)" -eq 4 ] || fail "Going back did not back up the data as it was."
kept "going back to a backup"

# The check after installing finds what the health check does not, and the update goes back.
update "$unusable"
expect rolled-back "$first"
said "Release $unusable did not start or did not work"
updater grep -q "does not serve _framework/blazor.web." /updates/install.log \
  || fail "The update did not say that the release does not serve Blazor's script."

# The updater is still waiting for requests, and no update container is left.
[ "$(compose ps --format '{{.State}}' updater)" = running ] || fail "The updater stopped."
if docker container inspect "$project-update" >/dev/null 2>&1; then
  fail "An update container was left behind."
fi

echo "The updater installs signed newer releases, rolls back one that fails, does not work or is interrupted, refuses the rest, and goes back to a backup."
