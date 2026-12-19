#!/bin/sh
# GameDeck's updater. It runs in the updater container (see compose.yaml), which has
# Docker's socket and the installation folder, and no network: requests reach it only as
# a file in the updates volume, in requests/, the one folder there that the panel may
# write to.
#
# usage: updater.sh watch               waits for requests and starts an update for each
#        updater.sh request <version>   asks for an update to that release
#        updater.sh restore [<backup>]  goes back to a backup, to the release and the data
#                                       in it; without one, lists the backups
#        updater.sh verify <image>@sha256:<digest>
#                                       checks, as an update does, that GameDeck's release
#                                       workflow built and signed that image
#
# watch and restore leave the work itself to a container of its own, which outlives the
# updater's own replacement, running one of:
#        updater.sh apply <version>     updates to that release
#        updater.sh recover             ends an update that was interrupted
#        updater.sh revert <backup>     goes back to that backup
#
# An update takes only a newer release that GameDeck's release workflow built and signed.
# It backs up the panel's data and the installation's files, runs the release's install.sh,
# and goes back to both if the new release does not become healthy. If the update is
# interrupted, by a restart of Docker or of the host, the updater goes back to the backup
# when it runs again. The outcome is in /updates/status, which the panel shows.
set -eu

dir=${GAMEDECK_DIR:?}
project=${GAMEDECK_PROJECT:?}
cosign=${GAMEDECK_COSIGN_IMAGE:?}
updates=/updates
requests=$updates/requests
backups=$updates/backups
# What the update under way has changed so far, for ending it if it is interrupted.
underway=$updates/underway
identity='https://github.com/IEVM/game-deck/.github/workflows/ci.yml@refs/heads/main'
issuer='https://token.actions.githubusercontent.com'
backups_kept=3
# The space, in KiB, a backup leaves free on the disk, for the panel and the game servers.
spare=65536
# The installation's files, which an update replaces.
files='.env compose.yaml socket-proxy.env updater.sh'
version=

# Records where the update stands, for the panel, and says it. An update that ended without
# changing anything says so, as the schedule asks for its release again if it failed.
report() { # <state> <message> [unchanged]
  {
    printf 'state=%s\nversion=%s\nmessage=%s\nat=%s\n' "$1" "$version" "$2" "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    [ "${3:-}" != unchanged ] || printf 'changed=no\n'
  } >"$updates/status.new"
  mv "$updates/status.new" "$updates/status"
  printf '%s\n' "$2"
}

setting() { sed -n "s/^$1=//p" "$dir/.env" | tail -n 1; }

is_version() { expr "$1" : '[0-9]\{4\}\.[0-9]\{2\}\.[0-9]\{2\}\.[1-9][0-9]*$' >/dev/null; }

# A backup's name: when it was made, and the release it goes back to.
is_backup() { expr "$1" : '[0-9]\{8\}T[0-9]\{6\}Z-[0-9]\{4\}\.[0-9]\{2\}\.[0-9]\{2\}\.[1-9][0-9]*$' >/dev/null; }

# Whether release $1 is newer than release $2.
is_newer() {
  awk -v a="$1" -v b="$2" 'BEGIN {
    split(a, x, "."); split(b, y, ".")
    for (i = 1; i <= 4; i++) { if (x[i] + 0 > y[i] + 0) exit 0; if (x[i] + 0 < y[i] + 0) exit 1 }
    exit 1
  }'
}

# Whether cosign's image is here, downloaded if not. It is pinned by digest, so one that is
# here already is the one asked for.
have_cosign() {
  docker image inspect "$cosign" >/dev/null 2>&1 || docker pull --quiet "$cosign" >/dev/null 2>&1
}

# Whether GameDeck's release workflow signed the SLSA provenance of the image at $1, a
# reference by digest, so that it built the image from main. cosign says why not on
# standard error.
signed() { # <reference>
  docker run --rm "$cosign" verify-attestation --type slsaprovenance1 \
    --certificate-oidc-issuer "$issuer" --certificate-identity "$identity" "$1" >/dev/null
}

# Records how the update ended. Nothing it changed is left to undo then.
finish() { # <state> <message> [unchanged]
  finished=yes
  report "$1" "$2" "${3:-}"
  rm -f "$underway"
}

# Notes what the update has changed so far: only the backup it makes, or the installation.
note() { # <backing-up | installing>
  printf 'phase=%s\nversion=%s\nbackup=%s\n' "$1" "$version" "$backup" >"$underway.new"
  mv "$underway.new" "$underway"
}

compose() { (cd "$dir" && docker compose "$@"); }

# Ends an update that has changed nothing but its backup, which goes, with the panel
# running as before.
abandon() { # <message>
  [ -z "${backup:-}" ] || rm -rf "$backup"
  compose start panel >/dev/null 2>&1 || true
  finish failed "$1" unchanged
  exit 1
}

# Gives the folder for requests to the user the panel runs as: the game data's owner, as
# .env says, or, in a release from before that, the image's own user. That user has no
# rights of its own here. The folder's group is root's, so the updater, root but without
# the capabilities that get past file permissions, can still take requests out.
prepare() {
  mkdir -p "$requests"
  panel=$(setting GAMEDECK_UID)
  if [ -z "$panel" ]; then
    panel=$(docker image inspect --format '{{.Config.User}}' "$(setting GAMEDECK_IMAGE)" 2>/dev/null) || return 0
    panel=${panel%%:*}
  fi
  case "$panel" in '' | 0 | *[!0-9]*) return 0 ;; esac
  # Only while it is root's: changing another user's folder takes more than the updater has.
  [ "$(stat -c %u "$requests")" != 0 ] || chmod 770 "$requests"
  [ "$(stat -c %u "$requests")" = "$panel" ] || chown -R "$panel:0" "$requests"
}

updating() { docker container inspect "$project-update" >/dev/null 2>&1; }

# Whether an update stopped before it ended: the status says it is under way, but nothing
# runs it.
interrupted() {
  case "$(sed -n 's/^state=//p' "$updates/status" 2>/dev/null)" in
    verifying | backing-up | installing | rolling-back) ! updating ;;
    *) return 1 ;;
  esac
}

watch() {
  while :; do
    prepare || true
    if interrupted; then
      start recover || true
    # One update at a time: a request waits while one runs.
    elif [ -f "$requests/request" ] && ! updating; then
      version=$(head -n 1 "$requests/request" | tr -d '[:space:]')
      # Left by an update that ended while it recorded how: it is not under way.
      rm -f "$underway"
      # The status takes the request over before it goes: it says an update is under way
      # until one ends, so if this stops before the update starts, recover says so.
      if is_version "$version"; then
        report verifying "Starting the update to $version."
        rm -f "$requests/request"
        start apply "$version" || report failed "The update to $version could not be started; nothing was changed." unchanged
      else
        report refused "'$version' is not a release, such as 2026.12.16.1." unchanged
        rm -f "$requests/request"
      fi
    fi
    sleep 5
  done
}

request() {
  mkdir -p "$requests"
  printf '%s\n' "$1" >"$requests/request.new"
  mv "$requests/request.new" "$requests/request"
  printf 'Asked for an update to %s.\n' "$1"
}

restore() { # [<backup>]
  if [ $# -eq 0 ]; then
    echo "The backups, newest first, each named for when it was made and the release it goes back to:"
    find "$backups" -mindepth 1 -maxdepth 1 -type d -exec basename {} \; 2>/dev/null | sort -r
    echo "To go back to one: updater.sh restore <backup>"
    return
  fi
  is_backup "$1" && [ -f "$backups/$1/data.tar" ] || { echo "There is no backup '$1'." >&2; exit 1; }
  ! updating || { echo "An update is under way; try again once it has ended." >&2; exit 1; }
  tar -xOf "$backups/$1/data.tar" >/dev/null 2>&1 \
    || { echo "The backup $1 cannot be read whole, so it cannot be gone back to; nothing was changed." >&2; exit 1; }
  start revert "$1"
  echo "Going back to $1; /updates/status says how it went."
}

# Starts updater.sh with the arguments given, in a container of its own, from the
# updater's image and with its labels, as installing a release can replace the updater's
# container. As root, it keeps only what it needs to write the installation's folder,
# which belongs to whoever installed GameDeck, and to restore the panel's data with its
# owner.
start() { # <command> [<argument>]
  self=$(hostname)
  labels=$(docker container inspect --format '{{range $name, $value := .Config.Labels}}{{$name}}={{$value}}{{"\n"}}{{end}}' "$self" \
    | sed -n 's/^\(gamedeck\.[^=]*=.*\)$/--label \1/p' | tr '\n' ' ')
  # shellcheck disable=SC2086 # one word per label
  docker run --detach --rm --name "$project-update" $labels --label "gamedeck.update=$project" \
    --network none --read-only --tmpfs /tmp --security-opt no-new-privileges \
    --cap-drop ALL --cap-add CHOWN --cap-add DAC_OVERRIDE --cap-add FOWNER \
    --volume /var/run/docker.sock:/var/run/docker.sock --volume "$dir:$dir" \
    --volume "${project}_updates:/updates" --volume "${project}_data:/data" \
    --env GAMEDECK_DIR="$dir" --env GAMEDECK_PROJECT="$project" --env GAMEDECK_COSIGN_IMAGE="$cosign" \
    --env DOCKER_CONFIG=/tmp/docker \
    --entrypoint sh "$(docker container inspect --format '{{.Config.Image}}' "$self")" "$dir/updater.sh" "$@" >/dev/null
}

# Whatever ends the work early, it does not stay under way for the panel: until it has
# changed something it failed, and after that recover ends it.
begin() {
  finished=no
  trap 'if [ "$finished" = no ] && [ ! -f "$underway" ]; then finish failed "The update to $version stopped unexpectedly; nothing was changed." unchanged; fi' EXIT
}

# Whether a backup fits: the size of the panel's data, in KiB, in the updates volume, and
# again beside the data, where going back first puts the backup's. Both are often on the
# same disk.
fits() {
  size=$(du -sk /data | cut -f 1)
  free=$(df -Pk "$updates" | awk 'NR == 2 { print $4 }')
  if [ "$(stat -c %d /data)" = "$(stat -c %d "$updates")" ]; then
    [ "$free" -ge $((2 * size + spare)) ]
  else
    [ "$free" -ge $((size + spare)) ] && [ "$(df -Pk /data | awk 'NR == 2 { print $4 }')" -ge $((size + spare)) ]
  fi
}

# Whether the archive holds every file of the panel's data, each readable to its end. A
# backup cut short can still be listed without an error.
whole() { # <archive>
  [ "$(tar -tf "$1" | wc -l)" -eq "$(find /data | grep -c -v -e '^/data/\.gamedeck-restore' -e '^/data/\.gamedeck-replaced')" ] \
    && tar -xOf "$1" >/dev/null
}

# Stops the panel and backs up its data and the installation's files, as of release
# $installed, to $backup; ends the work if it cannot.
back_up() {
  backup="$backups/$(date -u +%Y%m%dT%H%M%SZ)-$installed"
  note backing-up
  mkdir -p "$backup"
  for file in $files; do
    cp "$dir/$file" "$backup/" 2>/dev/null || true
  done
  compose stop panel >/dev/null 2>&1 || abandon "The panel could not be stopped for the backup; nothing was changed."
  fits || abandon "There is no space for a backup of the panel's data, $((size / 1024)) MiB, with $((spare / 1024)) MiB to spare; nothing was changed."
  tar -C /data -cf "$backup/data.tar" --exclude ./.gamedeck-restore --exclude ./.gamedeck-replaced . \
    || abandon "The panel's data could not be backed up; nothing was changed."
  whole "$backup/data.tar" || abandon "The backup of the panel's data could not be read back whole; nothing was changed."
  sync
}

# Keeps the newest backups, once the one just made has proved whole.
prune() {
  find "$backups" -mindepth 1 -maxdepth 1 -type d | sort -r | tail -n +$((backups_kept + 1)) \
    | while read -r old; do rm -rf "$old"; done
}

# Puts the panel's data back as it is in the backup. The data there now stays until the
# backup's is out whole beside it, so a backup that cannot be read changes nothing. Run
# again after an interruption, it starts over from the backup.
restore_data() { # <backup>
  staged=/data/.gamedeck-restore
  replaced=/data/.gamedeck-replaced
  rm -rf "$staged" "$replaced"
  mkdir "$staged"
  tar -C "$staged" -xf "$1/data.tar" || { rm -rf "$staged"; return 1; }
  mkdir "$replaced"
  find /data -mindepth 1 -maxdepth 1 ! -name .gamedeck-restore ! -name .gamedeck-replaced -exec mv {} "$replaced/" \;
  find "$staged" -mindepth 1 -maxdepth 1 -exec mv {} /data/ \;
  rm -rf "$staged" "$replaced"
}

# Goes back to the release and the data in $backup.
go_back() { # <why>
  to=${backup##*-}
  report rolling-back "$1; going back to $to."
  compose stop panel >/dev/null 2>&1 || true
  if ! restore_data "$backup"; then
    finish failed "$1, and the data in $backup could not be put back, so the panel stays stopped; see docs/deployment.md."
    exit 1
  fi
  # As install.sh leaves them: the folder owner's, and readable by everyone.
  owner=$(stat -c %u:%g "$dir")
  for file in $files; do
    if [ -f "$backup/$file" ]; then
      cp "$backup/$file" "$dir/$file.restored" && chmod 644 "$dir/$file.restored" \
        && chown "$owner" "$dir/$file.restored" && mv "$dir/$file.restored" "$dir/$file"
    fi
  done
  if compose up --detach --wait --wait-timeout 180 --remove-orphans >>"$updates/install.log" 2>&1; then
    finish rolled-back "$1, so $to runs again, with its data from the backup."
  else
    finish failed "$1, and going back to $to failed too; see $updates/install.log."
    exit 1
  fi
}

apply() {
  version=$1
  begin
  is_version "$version" || { finish refused "'$version' is not a release, such as 2026.12.16.1." unchanged; exit 1; }
  image=$(setting GAMEDECK_IMAGE)
  repository=${image%:*}
  installed=${image##*:}
  if is_version "$installed" && ! is_newer "$version" "$installed"; then
    finish refused "Release $version is not newer than $installed, which is installed; nothing was changed." unchanged
    exit 1
  fi

  report verifying "Checking release $version."
  docker pull --quiet "$repository:$version" >/dev/null 2>&1 \
    || { finish failed "Release $version could not be downloaded; nothing was changed." unchanged; exit 1; }
  reference=$(docker image inspect --format '{{range .RepoDigests}}{{println .}}{{end}}' "$repository:$version" \
    | grep "^$repository@sha256:" | head -n 1)
  [ -n "$reference" ] || { finish failed "Release $version has no digest from the registry; nothing was changed." unchanged; exit 1; }
  have_cosign \
    || { finish failed "Release $version could not be checked, as cosign could not be downloaded; nothing was changed." unchanged; exit 1; }
  if ! signed "$reference" 2>/dev/null; then
    finish refused "Release $version is not signed by GameDeck's release workflow; nothing was changed." unchanged
    exit 1
  fi
  container=$(docker create "$reference")
  copied=yes
  docker cp "$container:/app/install.sh" "$updates/install.sh" >/dev/null 2>&1 || copied=no
  docker rm "$container" >/dev/null
  [ "$copied" = yes ] || { finish failed "Release $version has no install script; nothing was changed." unchanged; exit 1; }

  report backing-up "Backing up the panel's data before updating from $installed to $version."
  back_up
  prune

  note installing
  report installing "Installing release $version."
  if sh "$updates/install.sh" --yes --no-tailscale --dir "$dir" >"$updates/install.log" 2>&1; then
    # The updater loads the release's updater.sh when it starts again.
    compose restart updater >/dev/null 2>&1 || true
    finish "done" "Updated from $installed to $version."
    return
  fi
  go_back "Release $version did not start or did not work"
}

# Ends an update that stopped before it ended: one that changed only its backup is
# abandoned, and one that may have changed the installation goes back to the backup.
recover() {
  finished=no
  trap '[ "$finished" = yes ] || finish failed "Ending an interrupted update stopped unexpectedly; see $updates/install.log."' EXIT
  if [ ! -f "$underway" ]; then
    version=$(sed -n 's/^version=//p' "$updates/status")
    finish failed "The update was interrupted before it changed anything." unchanged
    return
  fi
  version=$(sed -n 's/^version=//p' "$underway")
  backup=$(sed -n 's/^backup=//p' "$underway")
  case "$(sed -n 's/^phase=//p' "$underway")" in
    backing-up) abandon "The update was interrupted while it backed up the panel's data; nothing was changed." ;;
    *) go_back "The update was interrupted" ;;
  esac
}

# Goes back to the backup the owner chose, after backing up the data as it is now, which
# later updates' backups replace in turn.
revert() { # <backup>
  is_backup "$1" && [ -f "$backups/$1/data.tar" ] || { echo "There is no backup '$1'." >&2; exit 1; }
  # The release gone back from, which the schedule then does not install again on its own.
  image=$(setting GAMEDECK_IMAGE)
  installed=${image##*:}
  version=$installed
  begin
  report backing-up "Backing up the panel's data before going back to $1."
  back_up
  backup=$backups/$1
  note installing
  go_back "Asked to go back to $1"
}

verify() { # <reference>
  case "$1" in
    *@sha256:*) ;;
    *) echo "usage: updater.sh verify <image>@sha256:<digest>" >&2; exit 2 ;;
  esac
  have_cosign || { printf "%s could not be checked, as cosign could not be downloaded.\n" "$1" >&2; exit 1; }
  if signed "$1"; then
    printf "GameDeck's release workflow built and signed %s.\n" "$1"
  else
    printf "%s is not signed by GameDeck's release workflow.\n" "$1" >&2
    exit 1
  fi
}

case "${1:-}" in
  watch) watch ;;
  request) [ $# -eq 2 ] || { echo "usage: updater.sh request <version>" >&2; exit 2; }; request "$2" ;;
  restore) [ $# -le 2 ] || { echo "usage: updater.sh restore [<backup>]" >&2; exit 2; }; shift; restore "$@" ;;
  apply) [ $# -eq 2 ] || { echo "usage: updater.sh apply <version>" >&2; exit 2; }; apply "$2" ;;
  recover) recover ;;
  revert) [ $# -eq 2 ] || { echo "usage: updater.sh revert <backup>" >&2; exit 2; }; revert "$2" ;;
  verify) [ $# -eq 2 ] || { echo "usage: updater.sh verify <image>@sha256:<digest>" >&2; exit 2; }; verify "$2" ;;
  *) echo "usage: updater.sh watch | request <version> | restore [<backup>] | verify <image>@sha256:<digest>" >&2; exit 2 ;;
esac
