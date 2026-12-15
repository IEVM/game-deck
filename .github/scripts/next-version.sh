#!/usr/bin/env bash
# Prints the version of the next release: the date, then the number of the release on
# that day, such as 2026.12.16.1 for the first one on 16 December 2026 and 2026.12.16.2
# for the second.
#
# usage: next-version.sh <date as YYYY.MM.DD> < the existing tags, one per line
set -euo pipefail

date="$1"
if [[ ! "$date" =~ ^[0-9]{4}\.[0-9]{2}\.[0-9]{2}$ ]]; then
  echo "Not a date as YYYY.MM.DD: $date" >&2
  exit 2
fi

last=0
while read -r tag; do
  if [[ "$tag" =~ ^${date//./\\.}\.([1-9][0-9]*)$ ]] && ((BASH_REMATCH[1] > last)); then
    last=${BASH_REMATCH[1]}
  fi
done

echo "$date.$((last + 1))"
