#!/usr/bin/env bash
#
# Builds one app's Linux artifacts for release (ADR 0001: EDNexus and OrbitOS ship from one tag):
#   1. A self-contained linux-x64 tarball — the payload the Flathub manifest consumes
#      (Flathub builders have no network, so we publish here rather than `dotnet restore` there).
#   2. A standalone, installable `.flatpak` bundle — a single-file download users sideload with
#      `flatpak install ./<App>-<version>.flatpak`. Requires flatpak + flatpak-builder; skipped
#      with a notice if they aren't installed (the tarball is still produced).
#
#   App         Project                                   Flatpak id                           Assets
#   EDNexus     src/EDNexus.App/EDNexus.App.csproj        io.github.Signal_Thread.EDNexus      EDNexus-<v>-linux-x64.tar.gz, EDNexus-<v>.flatpak
#   OrbitOS  src/OrbitOS.App/OrbitOS.App.csproj  io.github.Signal_Thread.OrbitOS   OrbitOS-<v>-linux-x64.tar.gz, OrbitOS-<v>.flatpak
#
# An app whose project is not in the tree yet is skipped with a notice (exit 0), so CI stays green
# before OrbitOS lands.
#
# Usage:   ./build-flatpak.sh [version] [app]      e.g. ./build-flatpak.sh 0.1.0 OrbitOS  (app defaults to EDNexus)
# SENTRY_DSN (EDNexus) and ORBITOS_SENTRY_DSN (OrbitOS), if exported, are injected into the published app (kept out of the repo).
# SKIP_FLATPAK_BUNDLE=1 builds the tarball only (CI uses it to check the publish without flatpak tooling).
set -euo pipefail

VERSION="${1:-0.1.0}"
APP="${2:-EDNexus}"
RUNTIME="linux-x64"
FLATHUB_REPO="https://flathub.org/repo/flathub.flatpakrepo"

# One entry per app. Add the next app here (and its manifest, .desktop, metainfo and launcher beside this script).
case "$APP" in
  EDNexus)    PROJECT="src/EDNexus.App/EDNexus.App.csproj"; DSN="${SENTRY_DSN:-}" ;;
  OrbitOS) PROJECT="src/OrbitOS.App/OrbitOS.App.csproj"; DSN="${ORBITOS_SENTRY_DSN:-}" ;;
  *) echo "Unknown app '$APP' (expected EDNexus or OrbitOS)" >&2; exit 2 ;;
esac
APP_ID="io.github.Signal_Thread.$APP"

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
if [ ! -f "$ROOT/$PROJECT" ]; then
  echo "==> Skipping $APP: $PROJECT is not in the tree yet."
  exit 0
fi

PUBLISH="$HERE/publish/$APP"
OUT="$HERE/out"
MANIFEST="$HERE/$APP_ID.yml"
# Every release asset carries the app prefix: each app's updater only takes its own (ADR 0001).
TARBALL="$OUT/${APP}-${VERSION}-${RUNTIME}.tar.gz"
BUNDLE="$OUT/${APP}-${VERSION}.flatpak"

# Only this app's outputs are cleared, so both apps can be built into the same out/ in turn.
rm -rf "$PUBLISH" "$TARBALL" "$BUNDLE"
mkdir -p "$PUBLISH" "$OUT"

echo "==> Publishing self-contained $RUNTIME build of $APP..."
# InvariantGlobalization drops the ICU dependency, keeping the bundle self-contained.
dotnet publish "$ROOT/$PROJECT" \
  --configuration Release \
  --runtime "$RUNTIME" --self-contained true \
  -p:Version="$VERSION" \
  -p:SentryDsn="$DSN" \
  -p:InvariantGlobalization=true \
  --output "$PUBLISH"

echo "==> Creating payload tarball (files at archive root)..."
tar -czf "$TARBALL" -C "$PUBLISH" .
SHA="$(sha256sum "$TARBALL" | cut -d' ' -f1)"

# --- Standalone .flatpak bundle -----------------------------------------------------------
if [ "${SKIP_FLATPAK_BUNDLE:-0}" != 1 ] && command -v flatpak-builder >/dev/null 2>&1; then
  echo "==> Building standalone .flatpak bundle for $APP..."
  DEV_MANIFEST="$HERE/.dev.$APP_ID.yml"
  REPO="$HERE/repo-$APP"
  BUILDDIR="$HERE/build-dir-$APP"
  rm -rf "$REPO" "$BUILDDIR" "$DEV_MANIFEST"

  # Build from the freshly published files rather than the release URL (which doesn't exist
  # yet at build time): swap the checksummed `archive` source for a local `dir` source.
  sed -e "s#^\( *\)- type: archive#\1- type: dir#" \
      -e "s#^\( *\)url: .*#\1path: $PUBLISH#" \
      -e "/^ *sha256: /d" \
      "$MANIFEST" > "$DEV_MANIFEST"

  flatpak-builder --force-clean --repo="$REPO" "$BUILDDIR" "$DEV_MANIFEST"
  # --runtime-repo embeds Flathub so `flatpak install` can fetch the platform runtime if the
  # target machine doesn't already have it (Steam Deck ships Flathub preconfigured).
  flatpak build-bundle --runtime-repo="$FLATHUB_REPO" "$REPO" "$BUNDLE" "$APP_ID"
  rm -rf "$REPO" "$BUILDDIR" "$DEV_MANIFEST"
  BUNDLE_BUILT=1
else
  echo "==> flatpak-builder not found or SKIP_FLATPAK_BUNDLE=1 — skipping .flatpak bundle (tarball still produced)."
  echo "    Install it on Linux with: sudo apt-get install flatpak-builder"
  BUNDLE_BUILT=0
fi

# --- Summary ------------------------------------------------------------------------------
cat <<EOF

==> Done.
    tarball : $TARBALL
    sha256  : $SHA
EOF
if [ "$BUNDLE_BUILT" = 1 ]; then
  cat <<EOF
    bundle  : $BUNDLE

Install the standalone bundle (Steam Deck / any Flathub-configured system):
  flatpak install --user ./$(basename "$BUNDLE")
  flatpak run $APP_ID
EOF
fi
cat <<EOF

For a Flathub submission, upload the tarball as a GitHub Release asset and set in $APP_ID.yml:
  url:    https://github.com/Signal-Thread/EDNexus/releases/download/v$VERSION/$(basename "$TARBALL")
  sha256: $SHA
EOF
