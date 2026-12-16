#!/usr/bin/env bash
# Checks next-version.sh.
set -euo pipefail

next="$(dirname "$0")/next-version.sh"
failed=0

expect() {
  local tags="$1" want="$2" got
  got=$(printf '%s' "$tags" | "$next" 2026.12.16)
  if [ "$got" != "$want" ]; then
    echo "::error::With tags [${tags//$'\n'/, }]: expected $want, got $got"
    failed=1
  fi
}

expect "" 2026.12.16.1
expect $'2026.12.15.1\n2026.12.15.2' 2026.12.16.1
expect $'2026.12.16.1\n2026.12.15.3' 2026.12.16.2
expect $'2026.12.16.2\n2026.12.16.10\n2026.12.16.9' 2026.12.16.11
expect $'2026x12x16.5\n2026.12.16.1-rc\nv2026.12.16.7\n2026.12.16.03' 2026.12.16.1

if "$next" 16.12.2026 </dev/null >/dev/null 2>&1; then
  echo "::error::Accepted a date that is not YYYY.MM.DD"
  failed=1
fi

exit "$failed"
