#!/usr/bin/env bash
# Scans the panel's image for known vulnerabilities with Trivy. A HIGH or CRITICAL one
# that has a fix fails the scan; the fix is usually a newer base image, which Dependabot
# proposes. A finding that is accepted goes in .trivyignore, with the reason.
#
# usage: scan-image.sh <image> [<SARIF file>]
#   With a SARIF file, every finding, of any severity, is also written to it, for
#   GitHub's Security tab.
set -euo pipefail

image="$1"
sarif="${2:-}"

blocking=(--severity "HIGH,CRITICAL" --ignore-unfixed --exit-code 1)
if [ -n "$sarif" ]; then
  trivy image --quiet --scanners vuln --format sarif --output "$sarif" "$image"
  # The database is fresh from the scan just now.
  blocking+=(--skip-db-update)
fi

trivy image --quiet --scanners vuln "${blocking[@]}" "$image"
