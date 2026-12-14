#!/usr/bin/env bash
# Checks that every commit between two revisions follows Conventional Commits:
#
#   <type>(<optional scope>)<optional !>: <description>
#
# and that its subject line is at most 72 characters long.
#
# Usage: check-commit-messages.sh <base> <head>
set -euo pipefail

if [[ $# -ne 2 ]]; then
  echo "usage: $0 <base> <head>" >&2
  exit 2
fi

types='build|chore|ci|docs|feat|fix|perf|refactor|revert|style|test'
pattern="^(${types})(\([a-z0-9-]+\))?!?: [^ ].*$"
max_length=72

failed=0
while IFS= read -r line; do
  sha=${line%% *}
  subject=${line#* }
  if [[ ! $subject =~ $pattern ]]; then
    echo "::error::${sha} \"${subject}\" does not follow Conventional Commits: <type>(<scope>): <description>, where type is one of ${types//|/, }"
    failed=1
  elif ((${#subject} > max_length)); then
    echo "::error::${sha} \"${subject}\" is longer than ${max_length} characters"
    failed=1
  fi
done < <(git log --no-merges --format='%h %s' "$1..$2")

exit "$failed"
