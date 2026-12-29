#!/usr/bin/env bash
#
# Completes the metainfo release list: adds a <release> entry for <version> and for every earlier release that is
# missing, taken from the git tags. release.yml runs it on each build, so the list in the repository never needs a
# follow-up commit. Entries that exist are left alone, so notes written before tagging are kept (README.md, "Release list").
# Pre-releases (1.0.0-rc) are never listed. Needs the tags: a shallow clone only gets <version>.
#
# Usage:   ./add-release.sh <version> [date]      e.g. ./add-release.sh 1.0.2 2026-12-31  (date defaults to today, UTC)
set -euo pipefail

VERSION="${1:?usage: add-release.sh <version> [date]}"
DATE="${2:-$(date -u +%F)}"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
METAINFO="$HERE/io.github.Signal_Thread.EDNexus.metainfo.xml"
PLAIN='^[0-9]+(\.[0-9]+)+$'

TMP="$(mktemp)"
trap 'rm -f "$TMP"' EXIT

listed() { sed -n 's/^    <release version="\([^"]*\)".*/\1/p' "$METAINFO"; }

add() {
  local version="$1" date="$2" below
  if grep -qF "    <release version=\"$version\"" "$METAINFO"; then return; fi
  # Newest first: the entry goes above the newest listed version that is older. If there is none, the version is from
  # before the list starts, and stays out.
  below="$({ listed; echo "$version"; } | sort -V | grep -xF -B1 "$version" | head -n1)"
  if [ "$below" = "$version" ]; then return; fi
  # The file is only replaced once the edit has succeeded.
  awk -v version="$version" -v date="$date" -v below="$below" '
    !added && index($0, "    <release version=\"" below "\"") == 1 {
      print "    <release version=\"" version "\" date=\"" date "\">"
      print "      <url type=\"details\">https://github.com/Signal-Thread/EDNexus/releases/tag/v" version "</url>"
      print "    </release>"
      added = 1
    }
    { print }
    END { exit !added }
  ' "$METAINFO" > "$TMP"
  cat "$TMP" > "$METAINFO"
  echo "==> added $version ($date) to the release list."
}

if [[ "$VERSION" =~ $PLAIN ]]; then add "$VERSION" "$DATE"; fi

while read -r tag date; do
  if [[ "${tag#v}" =~ $PLAIN ]]; then add "${tag#v}" "$date"; fi
done < <(TZ=UTC git -C "$HERE" tag --merged HEAD --list 'v*' --format='%(refname:short) %(creatordate:format-local:%Y-%m-%d)')
