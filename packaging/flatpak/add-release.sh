#!/usr/bin/env bash
#
# Adds a <release> entry for a new version to the top of the EDNexus metainfo's release list.
# Does nothing when the version is already listed or is a pre-release (1.0.0-rc), so release.yml can
# run it on every build. Run it by hand before tagging to write proper notes (README.md, "Release list").
#
# Usage:   ./add-release.sh <version> [date]      e.g. ./add-release.sh 1.0.2 2026-12-31  (date defaults to today, UTC)
set -euo pipefail

VERSION="${1:?usage: add-release.sh <version> [date]}"
DATE="${2:-$(date -u +%F)}"
METAINFO="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/io.github.Signal_Thread.EDNexus.metainfo.xml"

if ! [[ "$VERSION" =~ ^[0-9]+(\.[0-9]+)+$ ]]; then
  echo "==> $VERSION is not a plain x.y.z version; release list unchanged."
  exit 0
fi
if grep -qF "<release version=\"$VERSION\"" "$METAINFO"; then
  echo "==> $VERSION is already in the release list."
  exit 0
fi

# The new entry goes right after <releases>; the file is only replaced once the edit has succeeded.
TMP="$(mktemp)"
trap 'rm -f "$TMP"' EXIT
awk -v version="$VERSION" -v date="$DATE" '
  { print }
  /^  <releases>$/ {
    print "    <release version=\"" version "\" date=\"" date "\">"
    print "      <url type=\"details\">https://github.com/Signal-Thread/EDNexus/releases/tag/v" version "</url>"
    print "    </release>"
    added = 1
  }
  END { exit !added }
' "$METAINFO" > "$TMP"
cat "$TMP" > "$METAINFO"
echo "==> Added $VERSION ($DATE) to the release list."
