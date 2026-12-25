#!/usr/bin/env bash
#
# Adds a <release> entry for a new version to the top of both apps' metainfo release lists: EDNexus and
# OrbitOS ship from one tag (ADR 0001), so their lists always name the same versions.
# Leaves a list alone when it already has the version, and does nothing for a pre-release (1.0.0-rc), so
# release.yml can run it on every build. Run it by hand before tagging to write proper notes (README.md, "Release list").
#
# Usage:   ./add-release.sh <version> [date]      e.g. ./add-release.sh 1.0.2 2026-12-31  (date defaults to today, UTC)
set -euo pipefail

VERSION="${1:?usage: add-release.sh <version> [date]}"
DATE="${2:-$(date -u +%F)}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if ! [[ "$VERSION" =~ ^[0-9]+(\.[0-9]+)+$ ]]; then
  echo "==> $VERSION is not a plain x.y.z version; release lists unchanged."
  exit 0
fi

TMP="$(mktemp)"
trap 'rm -f "$TMP"' EXIT
for APP in EDNexus OrbitOS; do
  METAINFO="$HERE/io.github.Signal_Thread.$APP.metainfo.xml"
  if grep -qF "<release version=\"$VERSION\"" "$METAINFO"; then
    echo "==> $APP: $VERSION is already in the release list."
    continue
  fi
  # The new entry goes right after <releases>; the file is only replaced once the edit has succeeded.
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
  echo "==> $APP: added $VERSION ($DATE) to the release list."
done
