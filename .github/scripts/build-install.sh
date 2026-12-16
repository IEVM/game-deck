#!/usr/bin/env bash
# Prints a release's install.sh: the template deploy/install.sh with the version, the
# panel's image and the files from deploy/ filled in.
#
# usage: build-install.sh <version> <image>
set -euo pipefail

version="$1"
image="$2"

# Both go into the script between single quotes, and into awk's replacement.
[[ "$version" =~ ^[0-9A-Za-z.-]+$ ]] || { echo "Not a version: $version" >&2; exit 2; }
[[ "$image" =~ ^[0-9a-z./:@_-]+$ ]] || { echo "Not an image: $image" >&2; exit 2; }

# A line that ends a file's here-document would cut the script short.
if grep -q -x -e GAMEDECK_COMPOSE_YAML -e GAMEDECK_SOCKET_PROXY_ENV -e GAMEDECK_UPDATER_SH \
  deploy/compose.yaml deploy/socket-proxy.env deploy/updater.sh; then
  echo "A file in deploy/ has a line that ends install.sh's here-documents." >&2
  exit 1
fi

awk -v version="$version" -v image="$image" '
  $0 == "@COMPOSE_YAML@" { while ((getline line < "deploy/compose.yaml") > 0) print line; next }
  $0 == "@SOCKET_PROXY_ENV@" { while ((getline line < "deploy/socket-proxy.env") > 0) print line; next }
  $0 == "@UPDATER_SH@" { while ((getline line < "deploy/updater.sh") > 0) print line; next }
  { gsub(/@VERSION@/, version); gsub(/@IMAGE@/, image); print }
' deploy/install.sh
