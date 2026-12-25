# EDNexus / OrbitOS Flatpaks (Flathub-ready)

Two apps ship from this repo and one release tag (docs/adr/0001-split-elite-and-star-citizen-apps.md):
**EDNexus** (Elite Dangerous, `io.github.Signal_Thread.EDNexus`) and **OrbitOS** (companion app for
Star Citizen, `io.github.Signal_Thread.OrbitOS`). Each has its own manifest, `.desktop`, metainfo and
launcher below; `build-flatpak.sh <version> <app>` builds one of them. The rest of this page uses
EDNexus as the example; swap in the OrbitOS names for the other app.

Flatpak is the packaging target for **SteamOS / Steam Deck** — the Deck's root filesystem is
immutable, so `.deb`/`pacman` installs don't stick, and Flathub is preconfigured in Desktop
Mode's Discover store. The same build also runs on Ubuntu, Debian, Fedora, Arch, etc.

## Files

| File | Purpose |
|------|---------|
| `io.github.Signal_Thread.EDNexus.yml` | The Flatpak manifest |
| `io.github.Signal_Thread.EDNexus.metainfo.xml` | AppStream metadata (**required** by Flathub) |
| `io.github.Signal_Thread.EDNexus.desktop` | Desktop entry |
| `ednexus` | In-sandbox launcher (`/app/bin/ednexus` → the .NET apphost) |
| `io.github.Signal_Thread.OrbitOS.*`, `orbitos` | The same four files for OrbitOS |
| `flathub.json` | Limits Flathub builds to x86_64, the only architecture we publish |
| `add-release.sh` | Adds a version to both apps' metainfo release lists (see [Release list](#release-list)) |
| `build-flatpak.sh` | Publishes one app's payload tarball **and** standalone `.flatpak` bundle (skips an app whose project isn't in the tree yet) |

The app ID is `io.github.Signal_Thread.EDNexus` (hyphens aren't allowed in Flatpak IDs,
so the `Signal-Thread` org becomes `Signal_Thread`). If you'd rather verify the
`signal-and-thread.com` domain on Flathub, rename everything to `com.signal_and_thread.EDNexus`.

## Two ways to ship

1. **Standalone `.flatpak` bundle** — a single file users download from the GitHub Release and
   sideload. No Flathub account or review needed; good for immediate distribution.
   ```sh
   flatpak install --user ./EDNexus-<version>.flatpak
   flatpak run io.github.Signal_Thread.EDNexus
   ```
   The bundle carries the app, not the runtime; `flatpak` pulls `org.freedesktop.Platform`
   from Flathub on install (Steam Deck has Flathub preconfigured). Trade-off vs. Flathub:
   **no automatic updates** — the user reinstalls to upgrade.

2. **Flathub** — listed in software centres (incl. the Deck's Discover) with automatic updates.
   Requires a submission (see below) and consumes the payload tarball.

Both artifacts are produced by `build-flatpak.sh` and attached to each GitHub Release by
`.github/workflows/release.yml`.

## Why a pre-built payload (not build-from-source)

Flathub's builders block network access during the build, so `dotnet restore` can't run there.
Since EDNexus already publishes a **self-contained** bundle (its own .NET runtime, no ICU via
`InvariantGlobalization`), the manifest consumes that bundle as a checksummed `archive` source.
The Windows installer is likewise built from a self-contained publish, so each platform ships
one pre-built artifact.

## Local build & test

```sh
# 1. Publish the payload (creates ./publish/EDNexus and ./out/EDNexus-*.tar.gz, prints the sha256).
#    Second argument picks the app: EDNexus (default) or OrbitOS.
./build-flatpak.sh 0.1.0 EDNexus

# 2. For a fast local loop, swap the manifest's `archive` source for the publish dir:
#      - type: dir
#        path: publish/EDNexus
#        dest: app-payload
#    (leave the other file: sources as-is), then:
flatpak install -y flathub org.freedesktop.Platform//26.08 org.freedesktop.Sdk//26.08
flatpak-builder --user --install --force-clean build-dir \
  io.github.Signal_Thread.EDNexus.yml
flatpak run io.github.Signal_Thread.EDNexus
```

## Linting

Flathub's linter checks the manifest and the metainfo:

```sh
flatpak install -y flathub org.flatpak.Builder
flatpak run --command=flatpak-builder-lint org.flatpak.Builder manifest \
  io.github.Signal_Thread.EDNexus.yml
flatpak run --command=flatpak-builder-lint org.flatpak.Builder appstream \
  io.github.Signal_Thread.EDNexus.metainfo.xml
```

`.github/workflows/flatpak-lint.yml` runs both on changes to this folder or the screenshots. It also builds,
installs and starts both apps' bundles, so a runtime bump is tried before a release. The linter
downloads each screenshot, and GitHub Pages serves a new one only after it reaches `main`, so CI lints a
copy of the metainfo whose screenshot URLs point at the same files in the commit under test. Locally, a
screenshot that is not on `main` yet is reported as `screenshot-image-not-found`; add `--no-net` to
`appstreamcli validate` to skip the downloads.

The screenshots are rendered from sample data (our own UI, no game art):

```sh
dotnet run --project tools/Screenshots -- docs/assets/screenshots store
```

## Release list

Each app's metainfo lists the shipped versions, newest first, with a short note for users. Both apps ship from
every tag, so both lists name the same versions. Before tagging:

1. Run `./add-release.sh <version> <date>`, write a `<description>` for the new entry in both files, and commit it.
2. If that was not done, `release.yml` runs the same script on its own checkout, so the bundles still list
   their version (with a link to the GitHub release, no notes). That edit is not committed: add the entries to
   `main` afterwards.

Once the release is published, point each manifest's `archive` source at its tarball: set `url` and `sha256`
(from the `.tar.gz.sha256` asset). The hash cannot be known before the release is built.

`flatpak-lint.yml` fails when the two apps' runtimes or release lists differ. A runtime is supported for about
two years; after that, software stores warn that the app no longer gets updates, so move both manifests to a
newer one before then.

## Submitting to Flathub

Passing the linter is not acceptance. Read the current
[requirements](https://docs.flathub.org/docs/for-app-authors/requirements) first; as of December 2026 these
affect us:

- **AI-generated content.** Flathub manifests must not contain AI-generated or AI-assisted content, other
  AI-generated material in the app or its packaging must be disclosed, and AI tools must not open the
  submission PR or write its text or replies. The manifest in this folder was edited with AI assistance, so
  a person has to write the submitted manifest, and the disclosure has to cover the app's code.
- **Build from source.** Projects whose source is available must be built from source. Exceptions are case by
  case, and this manifest uses a pre-built payload.
- **Runtime.** It must be the latest version at the time of submission.

Then:

1. Open a PR at [github.com/flathub/flathub](https://github.com/flathub/flathub) with the manifest and
   `flathub.json`. Flathub wants the `.desktop` file, metainfo and icon to come from the project's own source
   (a tag of this repo), not to be copied into the PR.
2. Justify the permissions in the PR, from the next section.

## Sandbox permissions

What the EDNexus manifest grants, and what needs it:

| Permission | Needed by |
|---|---|
| `--socket=x11`, `--share=ipc` | The window. Avalonia has no Wayland backend here and runs through XWayland. X11 needs IPC for shared memory. |
| `--device=dri` | GPU rendering. |
| `--share=network` | Lookups (Spansh, EDSM, Raven Colonial, Galnet), opt-in uploads (EDDN, Inara, Twitch card, crash reports), the update check and radio streams. |
| `--socket=pulseaudio` | The mining alert sound (`MiningAlertSound` runs the runtime's `paplay`). |
| `xdg-run/discord-ipc-0` | Discord Rich Presence, over the running Discord client's socket. |
| `xdg-run/app/com.discordapp.Discord` | The same, when Discord itself is the Flatpak: its socket is in that directory. |
| `~/.local/share/Steam/steamapps/compatdata/359320:ro` | The journals and keybinds, in the game's own Proton prefix (359320 is Elite Dangerous). |
| `~/.steam/steam/steamapps/compatdata/359320:ro` | The same, where Steam's library is not in `~/.local/share/Steam` (`~/.steam/steam` is Steam's own link to it). |
| `/run/media:ro` | The same, for games moved to a Steam Deck microSD card. The path includes the card's name, so it can't be narrower. |

- Don't switch `x11` to `wayland` + `fallback-x11`: that withholds X11 on every Wayland session and the app
  dies at startup with `XOpenDisplay failed`.
- Only Discord's first socket is granted. A client uses `discord-ipc-1` and up only when another one already
  holds `-0`, so a second Discord client running at the same time gets no presence.
- A path that does not exist when the app starts is not mounted. After the game's first ever launch, or
  if Discord was started later, restart EDNexus.
- The radio card needs LibVLC, which is not part of `org.freedesktop.Platform`; without it the radio reports
  an error state rather than crashing. Voice callouts are Windows-only.

OrbitOS has its own list in its manifest.

## Journal detection under the sandbox (read this)

The EDNexus manifest grants **read-only** access to the game's Proton prefix in the default Steam
libraries, and to `/run/media` for games moved to a Steam Deck microSD card (see the table above).

Those grants expose the real journals at their host paths (e.g. `/home/deck/.local/share/Steam/...`).
[`JournalPaths`](../../src/EDNexus.Core/Journal/JournalPaths.cs) builds its candidates from the host home:
if `$HOME` is the app's private directory (`~/.var/app/<app-id>`) it strips that suffix first. It also scans
`/run/media` for microSD Steam libraries. So auto-detection works under the sandbox with no manual
folder picking.

For a Steam library anywhere else, set `EDNEXUS_JOURNAL_DIR` and grant that folder to the app
(`flatpak override --user --filesystem=<folder>:ro io.github.Signal_Thread.EDNexus`). App settings are
unaffected: they are written under `~/.var/app/<app-id>`, which is persistent and writable.
