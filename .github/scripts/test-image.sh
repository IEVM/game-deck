#!/usr/bin/env bash
# Starts the panel's image as production runs it, locked down, and checks that Docker
# reports it healthy and that it serves the sign-in page. Then checks folders of manifests
# with it, as the catalog's own checks do: the samples pass, and a broken one does not.
#
# usage: test-image.sh <image>
set -euo pipefail

image="$1"
name="gamedeck-test-image-$$"
volume="$name-data"
work=$(mktemp -d)

cleanup() {
  docker rm --force "$name" >/dev/null 2>&1 || true
  docker volume rm "$volume" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() {
  echo "::error::$1"
  docker logs "$name" 2>&1 | tail -n 50 || true
  exit 1
}

user=$(docker image inspect --format '{{.Config.User}}' "$image")
case "$user" in
  "" | root | 0 | 0:*) fail "The image runs as root." ;;
esac

# Read-only, without capabilities, with a volume for its data: as production runs it.
docker run --detach --name "$name" --label gamedeck.test \
  --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges \
  --volume "$volume:/data" --publish 127.0.0.1::8080 \
  --health-interval 2s --health-start-period 60s \
  "$image" >/dev/null

status=starting
for _ in $(seq 1 60); do
  status=$(docker inspect --format '{{.State.Health.Status}}' "$name")
  if [ "$status" != starting ]; then
    break
  fi
  if [ "$(docker inspect --format '{{.State.Running}}' "$name")" != true ]; then
    fail "The panel stopped while starting."
  fi
  sleep 1
done
[ "$status" = healthy ] || fail "Docker reports the panel $status."

port=$(docker port "$name" 8080/tcp | head -n 1 | sed 's/.*://')
health=$(curl --fail --silent --show-error "http://127.0.0.1:$port/health")
[ "$health" = Healthy ] || fail "The health endpoint answered: $health"
curl --fail --silent --show-error --output /dev/null "http://127.0.0.1:$port/account/sign-in" \
  || fail "The sign-in page is not served."

# As the catalog checks its manifests, with the folder mounted read-only and nothing else.
check_catalog() { # <folder>
  docker run --rm --label gamedeck.test --read-only --network none --cap-drop ALL \
    --security-opt no-new-privileges --volume "$1:/catalog:ro" "$image" --check-catalog /catalog 2>&1
}
samples=$(check_catalog "$(pwd)/src/GameDeck.Simulation/Catalog") || fail "The samples did not pass the catalog check: $samples"
grep -q "GameDeck reads all 2 manifests" <<<"$samples" || fail "The catalog check said: $samples"
cp src/GameDeck.Simulation/Catalog/*.yaml "$work/"
printf 'schema: 1\nid: valheim\n' >"$work/valheim.yaml"
chmod 755 "$work" && chmod 644 "$work"/*.yaml
if broken=$(check_catalog "$work"); then
  fail "A broken manifest passed the catalog check: $broken"
fi
grep -q "^valheim.yaml: name is missing" <<<"$broken" || fail "The catalog check did not say what is wrong: $broken"

echo "The image runs as user $user, read-only, and is healthy, and checks catalogs."
