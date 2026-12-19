#!/usr/bin/env bash
# Checks a published image of GameDeck as the updater checks a release before installing
# it: with updater.sh's own verify command, in the updater's image, with the cosign image
# that compose.yaml gives it, and restricted as the update container is. Then checks that
# the same command refuses an image that GameDeck's release workflow did not build. The
# updater's own test decides with a stand-in for cosign; this shows that real cosign
# accepts what the release workflow really signs.
#
# usage: verify-release.sh <image>@sha256:<digest>
set -euo pipefail

reference="$1"

fail() {
  echo "::error::$1"
  exit 1
}

# The images compose.yaml runs the updater with.
updater_image=$(awk '/^  [a-z-]+:$/ { service = $1 } service == "updater:" && $1 == "image:" { print $2 }' deploy/compose.yaml)
cosign=$(sed -n 's/.*GAMEDECK_COSIGN_IMAGE:-\([^}]*\)}.*/\1/p' deploy/compose.yaml)
[ -n "$updater_image" ] && [ -n "$cosign" ] || fail "compose.yaml names no updater or cosign image."

# Without network, capabilities or a writable file system: the cosign container it starts
# through Docker's socket fetches the signature.
verify() { # <reference>
  docker run --rm --label gamedeck.test --network none --read-only --tmpfs /tmp \
    --cap-drop ALL --security-opt no-new-privileges \
    --volume /var/run/docker.sock:/var/run/docker.sock --volume "$PWD/deploy:/deploy:ro" \
    --env GAMEDECK_DIR=/deploy --env GAMEDECK_PROJECT=gamedeck --env GAMEDECK_COSIGN_IMAGE="$cosign" \
    --env DOCKER_CONFIG=/tmp/docker \
    "$updater_image" sh /deploy/updater.sh verify "$1"
}

# Downloaded first, a few times if need be, so a moment of trouble with the registry is not
# taken for a release the updater refuses.
for attempt in 1 2 3; do
  docker pull --quiet "$cosign" >/dev/null && break
  [ "$attempt" -lt 3 ] || fail "cosign's image could not be downloaded."
  sleep 10
done

verify "$reference" || fail "The updater does not accept $reference."

# cosign's own image is signed, but by sigstore's workflow, not GameDeck's.
if verify "${cosign%%:*}@${cosign##*@}" 2>/dev/null; then
  fail "The updater accepted an image that GameDeck's release workflow did not build."
fi

echo "The updater accepts $reference, and refuses an image that GameDeck did not build."
