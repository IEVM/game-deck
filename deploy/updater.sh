#!/bin/sh
# GameDeck's updater. It runs in the updater container (see compose.yaml), which has
# Docker's socket and the installation folder, and no network: requests reach it only as
# a file in the updates volume, in requests/, the one folder there that the panel may
# write to.
#
# usage: updater.sh watch               waits for requests and starts an update for each
#        updater.sh request <version>   asks for an update to that release
#        updater.sh apply <version>     updates to that release; watch runs it in a
#                                       container of its own, which outlives the updater's
#                                       own replacement
#
# An update takes only a newer release that GameDeck's release workflow built and signed.
# It backs up the panel's data and the installation's files, runs the release's install.sh,
# and goes back to both if the new release does not become healthy. The outcome is in
# /updates/status, which the panel shows.
set -eu

dir=${GAMEDECK_DIR:?}
project=${GAMEDECK_PROJECT:?}
cosign=${GAMEDECK_COSIGN_IMAGE:?}
updates=/updates
requests=$updates/requests
identity='https://github.com/IEVM/game-deck/.github/workflows/ci.yml@refs/heads/main'
issuer='https://token.actions.githubusercontent.com'
backups_kept=3
version=

# Records where the update stands, for the panel, and says it.
report() { # <state> <message>
  printf 'state=%s\nversion=%s\nmessage=%s\nat=%s\n' \
    "$1" "$version" "$2" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" >"$updates/status.new"
  mv "$updates/status.new" "$updates/status"
  printf '%s\n' "$2"
}

setting() { sed -n "s/^$1=//p" "$dir/.env" | tail -n 1; }

is_version() { expr "$1" : '[0-9]\{4\}\.[0-9]\{2\}\.[0-9]\{2\}\.[1-9][0-9]*$' >/dev/null; }

# Whether release $1 is newer than release $2.
is_newer() {
  awk -v a="$1" -v b="$2" 'BEGIN {
    split(a, x, "."); split(b, y, ".")
    for (i = 1; i <= 4; i++) { if (x[i] + 0 > y[i] + 0) exit 0; if (x[i] + 0 < y[i] + 0) exit 1 }
    exit 1
  }'
}

# Records how the update ended.
finish() { # <state> <message>
  finished=yes
  report "$1" "$2"
}

compose() { (cd "$dir" && docker compose "$@"); }

# Ends an update that has changed nothing yet, with the panel running as before.
abandon() { # <message>
  compose start panel >/dev/null 2>&1 || true
  finish failed "$1"
  exit 1
}

# Gives the folder for requests to the user the panel runs as, which has no rights of its
# own. Its group is root's, so the updater, root but without the capabilities that get
# past file permissions, can still take requests out.
prepare() {
  mkdir -p "$requests"
  [ "$(stat -c %u "$requests")" = 0 ] || return 0
  panel=$(docker image inspect --format '{{.Config.User}}' "$(setting GAMEDECK_IMAGE)" 2>/dev/null) || return 0
  panel=${panel%%:*}
  case "$panel" in '' | *[!0-9]*) return 0 ;; esac
  chmod 770 "$requests" && chown "$panel:0" "$requests"
}

watch() {
  while :; do
    prepare || true
    # One update at a time: a request waits while one runs.
    if [ -f "$requests/request" ] && ! docker container inspect "$project-update" >/dev/null 2>&1; then
      requested=$(head -n 1 "$requests/request" | tr -d '[:space:]')
      rm -f "$requests/request"
      start "$requested" || true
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

# Starts the update in a container of its own, from the updater's image and with its
# labels, as installing the release can replace the updater's container. As root, it
# keeps only what it needs to write the installation's folder, which belongs to whoever
# installed GameDeck, and to restore the panel's data with its owner.
start() {
  version=$1
  is_version "$version" || { report refused "'$version' is not a release, such as 2026.12.16.1."; return 1; }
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
    --entrypoint sh "$(docker container inspect --format '{{.Config.Image}}' "$self")" "$dir/updater.sh" apply "$version" >/dev/null
}

apply() {
  version=$1
  # Whatever ends an update early, it does not stay "installing" for the panel.
  finished=no
  trap '[ "$finished" = yes ] || finish failed "The update to $version stopped unexpectedly; see $updates/install.log."' EXIT
  is_version "$version" || { finish refused "'$version' is not a release, such as 2026.12.16.1."; exit 1; }
  image=$(setting GAMEDECK_IMAGE)
  repository=${image%:*}
  installed=${image##*:}
  if is_version "$installed" && ! is_newer "$version" "$installed"; then
    finish refused "Release $version is not newer than $installed, which is installed; nothing was changed."
    exit 1
  fi

  report verifying "Checking release $version."
  docker pull --quiet "$repository:$version" >/dev/null 2>&1 \
    || { finish failed "Release $version could not be downloaded; nothing was changed."; exit 1; }
  reference=$(docker image inspect --format '{{range .RepoDigests}}{{println .}}{{end}}' "$repository:$version" \
    | grep "^$repository@sha256:" | head -n 1)
  [ -n "$reference" ] || { finish failed "Release $version has no digest from the registry; nothing was changed."; exit 1; }
  if ! docker run --rm "$cosign" verify-attestation --type slsaprovenance1 \
    --certificate-oidc-issuer "$issuer" --certificate-identity "$identity" "$reference" >/dev/null 2>&1; then
    finish refused "Release $version is not signed by GameDeck's release workflow; nothing was changed."
    exit 1
  fi
  container=$(docker create "$reference")
  copied=yes
  docker cp "$container:/app/install.sh" "$updates/install.sh" >/dev/null 2>&1 || copied=no
  docker rm "$container" >/dev/null
  [ "$copied" = yes ] || { finish failed "Release $version has no install script; nothing was changed."; exit 1; }

  report backing-up "Backing up the panel's data before updating from $installed to $version."
  backup="$updates/backups/$(date -u +%Y%m%dT%H%M%SZ)-$installed"
  mkdir -p "$backup"
  for file in .env compose.yaml socket-proxy.env updater.sh; do
    cp "$dir/$file" "$backup/" 2>/dev/null || true
  done
  compose stop panel >/dev/null 2>&1 || abandon "The panel could not be stopped for the backup; nothing was changed."
  tar -C /data -cf "$backup/data.tar" . || abandon "The panel's data could not be backed up; nothing was changed."
  # The oldest go once more than enough are kept.
  find "$updates/backups" -mindepth 1 -maxdepth 1 -type d | sort -r | tail -n +$((backups_kept + 1)) \
    | while read -r old; do rm -rf "$old"; done

  report installing "Installing release $version."
  if sh "$updates/install.sh" --yes --no-tailscale --dir "$dir" >"$updates/install.log" 2>&1; then
    # The updater loads the release's updater.sh when it starts again.
    compose restart updater >/dev/null 2>&1 || true
    finish "done" "Updated from $installed to $version."
    return
  fi

  report rolling-back "Release $version did not start; going back to $installed."
  compose stop panel >/dev/null 2>&1 || true
  find /data -mindepth 1 -delete
  tar -C /data -xf "$backup/data.tar"
  for file in .env compose.yaml socket-proxy.env updater.sh; do
    if [ -f "$backup/$file" ]; then
      cp "$backup/$file" "$dir/$file.restored" && mv "$dir/$file.restored" "$dir/$file"
    fi
  done
  if compose up --detach --wait --wait-timeout 180 --remove-orphans >>"$updates/install.log" 2>&1; then
    finish rolled-back "Release $version did not start, so $installed runs again, with its data as before the update."
  else
    finish failed "Release $version did not start, and going back to $installed failed too; see $updates/install.log."
    exit 1
  fi
}

case "${1:-}" in
  watch) watch ;;
  request) [ $# -eq 2 ] || { echo "usage: updater.sh request <version>" >&2; exit 2; }; request "$2" ;;
  apply) [ $# -eq 2 ] || { echo "usage: updater.sh apply <version>" >&2; exit 2; }; apply "$2" ;;
  *) echo "usage: updater.sh watch | request <version> | apply <version>" >&2; exit 2 ;;
esac
