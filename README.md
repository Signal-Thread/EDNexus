# EDNexus — Commander Console for Elite Dangerous

<p align="center">
  <img src="assets/logo/ednexus-lockup.svg" width="460" alt="EDNexus — commander console for Elite Dangerous">
</p>

<p align="center">
  <a href="https://github.com/Signal-Thread/EDNexus/actions/workflows/ci.yml"><img src="https://github.com/Signal-Thread/EDNexus/actions/workflows/ci.yml/badge.svg" alt="CI status"></a>
  <a href="https://github.com/Signal-Thread/EDNexus/releases/latest"><img src="https://img.shields.io/github/v/release/Signal-Thread/EDNexus" alt="Latest release"></a>
  <a href="https://signal-thread.github.io/EDNexus/"><img src="https://img.shields.io/badge/homepage-signal--thread.github.io%2FEDNexus-F07100" alt="Homepage"></a>
</p>

A single, does-it-all **[Elite Dangerous](https://www.elitedangerous.com/) commander console** — a
free, open-source tool that replaces the sprawl of separate market, trade route, engineering,
exobiology, colonisation, and materials tools with one desktop app for Windows. A Flatpak bundle
for Linux (including Steam Deck) is attached to each release; macOS is not yet supported. The
in-game overlay and voice callouts are Windows-only.

**[📖 Homepage & downloads](https://signal-thread.github.io/EDNexus/)** ·
**[⬇ Latest release](https://github.com/Signal-Thread/EDNexus/releases/latest)** ·
**[🐛 Report an issue](https://github.com/Signal-Thread/EDNexus/issues)**

It works off the game's own data: a watcher tails the journal (`Journal.*.log`) and the sidecar
status files (`Status.json`, `Cargo.json`, `Market.json`, …), turns them into a typed event stream,
and folds that into a single live commander state that every feature reads from.

## Features

- **Colonisation tracker** — construction depot progress, commodity shopping lists, and hauling
  progress for system colonisation.
- **Market & trade route search** — commodity market lookups, and a trade route planner: the most
  profitable chain of buy-here-sell-there legs from the station you're docked at, sized to your cargo
  rack and credits. Powered by [Spansh](https://spansh.co.uk/) and [EDSM](https://www.edsm.net/).
- **Engineering** — blueprint pinning, material shopping lists across every engineering grade and
  roll count, and Odyssey on-foot suit/weapon upgrades.
- **Fleet carrier** — your own carrier in one card: location, booked jump and cooldown, fuel, the
  carrier bank and tariffs, weekly upkeep and how many weeks the balance covers (with a low-balance
  warning), services and crew, tritium on hand against a plotted carrier route, buy and sell orders, and
  the next waypoint of that route to copy into the carrier's galaxy map. Carrier finance stays on your
  machine; it is never sent to the Twitch card or Discord. Upkeep figures are in
  `src/EDNexus.Core/Carrier/Data/`, with their sources.
- **Materials & exobiology** — raw/manufactured/encoded material tracking and exobiology genus/species
  scan data as you play.
- **Exploration** — every body in the current system, from your own scans and Spansh, with estimated
  cartography and exobiology value; terraformable worlds and likely first-footfall bonuses stand out.
- **EDDN & Inara integration** — opt-in, anonymized contributions to the
  [Elite Dangerous Data Network](https://github.com/EDCD/EDDN), and opt-in sync of your commander
  profile to [Inara](https://inara.cz).
- **Missions, community goals & Galnet** — held missions (including massacre stacks), active
  community goals, and the Galnet news feed.
- **Ranks** — Combat, Trade, Exploration, Exobiologist and Mercenary ranks with progress to the next tier.
- **Bounties** — a running tally of the bounties and fines on you, the five factions holding the most (unconfirmed amounts flagged, update 4.5), and what this session added.
- **Mining** — prospector results, session yield, a "worth mining" price threshold (prices learned
  from the markets you visit) and remembered surface mining spots.
- **Radio** — a background internet-radio player with station, volume and mute remembered.
- **In-game overlay & voice callouts** — a transparent click-through HUD over the game and spoken
  callouts (fuel low, scan complete, shopping-list item acquired, carrier jump locked in, carrier ready to
  jump, carrier balance low, scanned with stolen cargo aboard). Windows-only; both are off by default.
- **Discord Rich Presence** — mirrors your system/ship/activity onto your own Discord client, with
  options to hide the system and commander name.
- **Twitch stream card** — publishes a viewer-facing card of your session to a Twitch extension
  through the EDNexus Extension Backend Service (EBS). Opt-in; you choose which sections are shown.
- **Plugin SDK (in development)** — `EDNexus.Plugins.Abstractions` and `EDNexus.Plugins.Hosting`
  define the plugin contract and loader. The desktop app loads plugins but is deny-all: it runs one only
  after you allow it under **Settings → Plugins**, which lists installed plugins with their state and
  last error and lets you enable / disable, grant or revoke each declared capability, reload, and open
  the plugins folder. Plugin developers can also use the CLI harness (`--once --plugin <folder> --trust-plugins`; without `--trust-plugins` it applies the app's consent). See the **[plugin developer guide](docs/PLUGINS.md)** and the
  [`Hello Commander` sample](samples/HelloCommander/README.md).
- **Live journal parsing** — a watcher tails the game's own `Journal.*.log` and status sidecar files
  (no third-party account or API key required to get started).
- **Auto-update (Windows)** — opt-in: downloads the new installer, checks it against the SHA-256
  checksum published with the release, and only then offers to install it. Linux updates come
  through Flatpak.

## Stack

- **.NET 10** — cross-platform (Windows / Linux / macOS)
- **Avalonia 12** — the desktop UI
- **CommunityToolkit.Mvvm** — view models

## Design

The desktop app and the Twitch extension share one dark HUD palette, type scale, and icon set,
documented in the **[EDNexus design system](https://claude.ai/artifact/8G7pW33gGu6SFvVockTpcd)**.
The tokens it documents are wired into the code as shared constants —
`src/EDNexus.App/Themes/Theme.axaml` for the desktop app, `extension/css/tokens.css` for the
extension — rather than duplicated hex values, so changing a color means editing one file, not
every window.

## Projects

| Project | Role |
|---|---|
| `src/EDNexus.Core` | Engine: journal watcher → event bus → commander state, the feature services (colonisation, market, routes, mining, radio, Discord presence, Twitch stream card, …), the reporting bridge and the updater |
| `src/EDNexus.App` | Avalonia dashboard |
| `src/EDNexus.Cli` | Headless harness (`--once` replays the latest journal and prints state) |
| `src/EDNexus.Ebs` | Twitch Extension Backend Service: relays the commander's stream card to viewers (ASP.NET, Docker image) |
| `extension/` | The Twitch extension frontend (vanilla HTML/CSS/JS, no build step) |
| `src/EDNexus.Plugins.Abstractions` | Plugin SDK contract (interfaces a plugin implements) |
| `src/EDNexus.Plugins.Hosting` | Plugin package installer and loader (isolated load contexts; not a security sandbox) |
| `samples/HelloCommander` | Sample plugin and copy-paste template; see [`docs/PLUGINS.md`](docs/PLUGINS.md) |
| `src/EliteDangerous.Eddn` | Standalone, reusable EDDN upload client (no EDNexus dependency) |
| `src/EliteDangerous.Inara` | Standalone, reusable Inara API client (no EDNexus dependency) |
| `src/EliteDangerous.Spansh` | Standalone Spansh route/search client |
| `src/EliteDangerous.Edsm` | Standalone EDSM client |
| `src/EliteDangerous.EliteBgs` | Standalone EliteBGS faction-influence client |
| `src/EliteDangerous.Galnet` | Standalone Galnet news-feed client |
| `src/EliteDangerous.RavenColonial` | Standalone RavenColonial (shared colonisation project) client |
| `tests/` | xUnit test projects |

## Running

```sh
# Live dashboard
dotnet run --project src/EDNexus.App

# Headless: replay the latest journal and print current state
dotnet run --project src/EDNexus.Cli -- --once

# What do I still need for grade 5 Increased FSD Range, over 3 rolls?
# (omit the blueprint id to list every blueprint that can be planned)
dotnet run --project src/EDNexus.Cli -- --once --plan fsd_increased_range 5 3
```

The journal folder is auto-detected (Windows Saved Games, and the Steam/Proton prefix on Linux).
Override it with the `EDNEXUS_JOURNAL_DIR` environment variable.

Run the unit tests with:

```sh
dotnet test --solution EDNexus.slnx
```

## Privacy & crash reporting

The full privacy policy, covering the app, the Twitch extension and its backend, is at
<https://signal-thread.github.io/EDNexus/privacy.html> (terms: <https://signal-thread.github.io/EDNexus/terms.html>).
That page is the authoritative version; this section summarises the crash and usage reporting.

EDNexus can send **anonymized** crash and error reports (via [Sentry](https://sentry.io)) so bugs
get found and fixed. It is **opt-in**: nothing is sent until you agree to the first-run prompt, and
you can change your mind any time in **Settings**.

**What is sent** (only with your consent):
- App version, operating system, and the error with its stack trace
- A random *install id* generated on your machine — not linked to your commander, account, or OS user

**What is never sent:**
- Your commander name, systems visited, or any journal contents
- Your OS/user name, or file paths that contain it (scrubbed before sending — see `PiiScrubber`)

### Usage statistics

Separately, EDNexus can send **anonymous usage statistics** (as Sentry metrics, to the same project)
so effort goes into the features people actually use. This is a **separate opt-in**, off by default:
you are asked once (existing installs too) and can change it any time in **Settings**. Nothing is
counted in developer mode.

**What is sent** (only with your consent), all defined in `src/EDNexus.App/Telemetry/UsageStats.cs`:
- `app.launch`: once per launch, with the on/off state of each feature in `FeatureStates`
  (radio, Twitch sign-in and stream card, Discord Rich Presence and its privacy options, overlay,
  voice callouts, EDDN, Inara, EliteBGS, Raven Colonial options, system-body lookup, mining
  announcements, auto-update, close with game, crash reports)
- `settings.feature_toggled`: when one of those features is switched on or off (`feature`, `enabled`)
- `settings.opened`, `twitch.sign_in` (with its outcome), `twitch.sign_out`
- `radio.play_started` and `radio.listen_duration` (seconds), with the station id
- `route.plotted` (plotter mode), `services.search` (service id), `trade.search` (buy or sell), `trade.route`
- App version and the same random install id as crash reports

**What is never sent:** what you typed or searched for (systems, commodities), API keys or tokens,
your commander name, or any journal contents.

The Sentry DSN is **not stored in this repository**. It is injected at release-build time from a CI
secret (`SENTRY_DSN`), so source builds have no DSN and reporting stays disabled. Developers can set
`EDNEXUS_SENTRY_DSN` locally to test.

## Everything EDNexus sends over the network

EDNexus reads the game's journal locally and only talks to the services below. Nothing is sent
that is not listed here.

| What | Where | Sent when | Contents |
|---|---|---|---|
| Crash reports | Sentry | **Opt-in** (first-run prompt / Settings) | See above |
| Usage statistics | Sentry | **Opt-in**, separate from crash reports (prompt / Settings) | Feature on/off states and usage counts; see above |
| Market/scan/travel data | EDDN | **Opt-in**, live events, plus ones the game logged while EDNexus was closed (from its first run on; never ones logged while EDDN was off) | Anonymized game-world data |
| Commander sync | Inara | **Opt-in**, needs your Inara API key | Identity, credits, ranks, travel (see below) |
| Stream card | EDNexus EBS (`ednexus.signal-and-thread.com`) → Twitch viewers | **Opt-in**: you log in with Twitch and switch the card on | A public snapshot of the sections you enable: commander name and rank, ship, location, carrier, exobiology, mining, missions, cargo. The credit balance is off by default. Cleared when you switch it off or sign out |
| Discord Rich Presence | Your own Discord client (local IPC, not an upload by EDNexus) | When enabled in Settings | System/ship/activity; options hide the system and the commander name |
| Colonisation lookups (read) | Raven Colonial | When you dock at a construction depot, unless switched off in Settings → Data reporting | The depot's system name and market id, then the matched project's id |
| Adopted colonisation projects (read) | Raven Colonial | When you adopt a project by pasting its link or id into the Colonisation card, and each time an adopted project is shown or refreshed; not at all while the lookup above is switched off | The project's id |
| Colonisation deliveries (write) | Raven Colonial | **Opt-in, default off**; each live delivery you make at a depot that has a shared project, and only while the lookup above is also on | **Your commander name**, the project id, and the commodities and tons you delivered (see below) |
| Fleet carrier cargo (write) | Raven Colonial | **Opt-in, default off, needs your Raven Colonial API key**; each live change to the cargo in **your own** carrier (transfers, and trades at its market), and only if that carrier is registered to you on Raven Colonial | The carrier's market id and the commodities and tons that moved, sent with your API key (see below) |
| Exobiology points of interest | EDAstro (Galactic Exploration Catalog, `edastro.com/gec/json/all`) | **Not available yet** - the code exists but no setting, UI or wiring uses it. Planned as opt-in, default off | When enabled: one request for the public POI catalogue, then cached; after a failure it waits 5 minutes before trying again (a flaky link does not retry on every lookup). No commander, system or journal data is sent. Content is CC BY-NC-SA 3.0 and is **not** covered by EDNexus's own licence: it is fetched at runtime, never bundled, and credited to EDAstro in Settings > Open source contributions |
| Route & market search | Spansh, EDSM | When you run a search | The search/route parameters (systems, ranges, commodities) |
| Trade route planner | Spansh (`spansh.co.uk/api/trade/route`) | When you press Plot route on the Trade card (Route mode) | The starting system and station (or its market id), the cargo space and credits shown in the card (filled from your journal unless you change them), and the hop and station filters. Plotted routes are cached on disk for 30 minutes |
| Region surveys (read) | Spansh (`spansh.co.uk/api/systems/search`) | When you create a survey on the Region Survey card (never for replayed history or in developer mode) | The centre system and radius, or the boxel name. Up to 10 pages of 500 systems, 1 s apart; the listing is cached on disk for 7 days. Progress is worked out locally from your journal and saved in `surveys.json` beside the settings |
| System bodies (read) | Spansh (`spansh.co.uk/api/dump/<address>`) | Once per system when you arrive (never for replayed history or in developer mode), unless switched off in Settings → Data reporting | The system's address (its `SystemAddress` id). Replies are cached on disk for a day |
| Faction influence & BGS states (read) | EliteBGS (elitebgs.app) | Not yet wired into the app. Will be **opt-in, default off** once the Settings toggle lands (#95); only when a faction or system is looked up | The faction or system name being looked up, plus a `User-Agent` with the software name and version. Replies are cached briefly in memory |
| News | Galnet | When the Galnet card refreshes | A plain request for the public RSS feed |
| Update check | GitHub (api.github.com / github.com) | Only if **Automatically download updates on startup** is on, or you press **Check for updates now** | A request for the latest release; no identifying data and no token is sent |
| Star Citizen ship specs (read) | Star Citizen Wiki API (`api.star-citizen.wiki`) | Star Citizen mode only, **opt-in, default off** (Settings → Game), when you board a ship | The ship's class name (e.g. `DRAK_Cutlass_Black`). Cached in memory for 24 h |
| Star Citizen commodity prices (read) | UEX Corp (`api.uexcorp.uk`) | Star Citizen mode only, **opt-in, default off**, when you press Find trade routes | Nothing about you: every price is downloaded and filtered on your PC. Cached in memory for 10 min |
| Star Citizen Discord presence | Your own Discord client (local IPC) | Star Citizen mode only, **opt-in, default off**, on top of the Discord switch | See [Star Citizen mode](#star-citizen-mode-experimental) |

Replaying an old journal (e.g. the CLI `--once` harness) never uploads anything.

**Sharing your colonisation deliveries (Raven Colonial).** Turning on *Also share my deliveries with that
project* (Settings → Data reporting) reports each delivery you make at a construction depot to the shared
[Raven Colonial](https://ravencolonial.com) project for that depot, so squadmates see the remaining need fall.
Two caveats, both on Raven Colonial's side rather than something EDNexus can fix:

- **It is unauthenticated.** The commander is just a name in the request URL, so Raven Colonial cannot tell your
  delivery from one somebody else posted under your name (or you under theirs). Only enable it for projects you
  are comfortable being open to that.
- **It can double-count.** Raven Colonial adds up whatever it is sent. If another tool that also reports
  deliveries (SrvSurvey, for example) is running against the same project, each delivery is counted twice.
  Use one reporter per project.

Only live deliveries are sent (never a replayed journal, never developer-mode data), commodities the project does
not list are skipped, and a failed send is logged and not queued for a later re-send.

**Sharing your fleet carrier's cargo (Raven Colonial).** Turning on *Share my fleet carrier's cargo with Raven
Colonial* (Settings → Data reporting, with your Raven Colonial API key) reports each change to the cargo in your
**own** carrier — a `CargoTransfer` to or from your ship, or a trade at the carrier's market — as a signed change
to that carrier on [Raven Colonial](https://ravencolonial.com), so your squadron can see what is stocked.

- **What is sent:** the carrier's market id and the commodities and tons that moved, with your API key in the
  `rcc-key` header (the key identifies your Raven Colonial account; it is kept in your settings file on this
  machine, like the Inara key, and removed from crash reports). Raven Colonial decides who can see a carrier's
  cargo; EDNexus cannot restrict that.
- **Own carrier only.** A squadron carrier, another commander's carrier, or any other station's market is never
  reported. A carrier that is not registered to you on Raven Colonial (linked to your account, as listed under your
  commander name there) is skipped without an error.
- **Changes, not a snapshot.** Without the Frontier companion API the journal cannot list a carrier's cargo, so
  EDNexus sends only the movements it sees live and never overwrites the totals Raven Colonial holds.
- **Two reporters double everything.** Raven Colonial adds up what it is told; if the RavenColonial EDMC plugin or
  SrvSurvey also reports your carrier, each movement is counted twice. EDNexus checks Raven Colonial's reply
  against what it expects; if the carrier's totals stop adding up in the way a second reporter causes, it switches
  sharing off and shows a red error on the main window. The same happens if Raven Colonial refuses your key.
  Use one reporter at a time, then switch it back on in Settings.

Only live movements are sent (never a replayed journal, never developer-mode data), and a failed send is logged
and not queued for a later re-send.

## Star Citizen mode (experimental)

> **Moving to its own app.** Star Citizen support is moving out of EDNexus into a separate app, **VerseNexus**
> (a companion app for Star Citizen), so EDNexus stays an Elite Dangerous app. See
> [docs/VERSENEXUS.md](docs/VERSENEXUS.md) and [ADR 0001](docs/adr/0001-split-elite-and-star-citizen-apps.md).
> Until VerseNexus ships, the mode below stays in EDNexus.

EDNexus also works with Star Citizen. **This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.**

**What it does.** Turned on in Settings → Game (or from the bar EDNexus shows when the game's telemetry
answers), it replaces the Elite dashboard with a Star Citizen one: pilot, vitals, ship, location, contracts,
earnings, alerts and voice callouts. Details in [docs/STAR_CITIZEN.md](docs/STAR_CITIZEN.md).

**Limits.** Experimental; it only shows what the game's local telemetry service and its `Game.log` report, and
the log changes between patches. It reads the game and never sends game commands on its own. It needs Game
Telemetry turned on in the game (5.0 asks for a passphrase, which EDNexus reads from your profile or takes
from Settings). The overlay and voice callouts are Windows-only.

**What data is used and where it goes.**
- The game's telemetry (`127.0.0.1:2942`) and `Game.log` are read **on your PC and stay there**: nothing is
  pooled across players, and nothing is used for tracking or profiling.
- **Online lookups** (opt-in, default off): the ship's class name to the Star Citizen Wiki API for specs; a
  plain download of every UEX Corp price for trade routes. Never your position, balance or handle.
- **Discord presence** (opt-in, default off, separate from the Elite presence): the ship, flying / landed / on
  foot / in quantum, party size and session start; the location, jurisdiction and quantum destination only with
  *Show current star system name*; your RSI handle (as a profile link) only with *Show commander identity*.
  Never your aUEC balance. EDNexus hands it to the Discord app on your PC; Discord shows it to your friends.
- **Twitch**: the stream card and the EBS never receive Star Citizen data (a test enforces this).
- Crash reports and usage statistics follow their own opt-ins above and carry no telemetry; the telemetry
  passphrase is removed from crash reports.
- Settings (including a pasted passphrase) stay in your settings file on this PC. EDNexus keeps no telemetry
  history on disk (its own log records errors only) and runs no server that receives Star Citizen data, so there is nothing to retain or delete.

**Support and privacy contact:** [support@signal-and-thread.com](mailto:support@signal-and-thread.com).

The official telemetry schemas EDNexus uses are vendored unmodified under the Star Citizen Developer Terms
(see `src/StarCitizen.Telemetry/Protos/`); they are not covered by EDNexus's MIT licence.

## Data reporting (EDDN & Inara)

EDNexus can feed the two community services every commander tool is expected to. Both are **opt-in,
default off**, and are toggled in **Settings**:

- **EDDN** — contributes **anonymized** market, scan, and travel data to the
  [Elite Dangerous Data Network](https://github.com/EDCD/EDDN). The relay obfuscates the uploader id,
  and messages carry only game-world data (no personal identity). Uploads happen live as you play.
- **Inara** — syncs **your** commander (identity, credits, ranks, and travel) to your
  [Inara](https://inara.cz) profile using your personal Inara API key. To respect Inara's rate
  guidance, it only sends on session start, docking, FSD jumps, and session end — never continuously.

Neither reporter sends anything until you enable it. Replaying an old journal (e.g. the CLI `--once`
harness) never transmits — only live events are reported.

The two clients live in **standalone libraries** (`EliteDangerous.Eddn`, `EliteDangerous.Inara`) with
no dependency on the EDNexus engine, so they can be reused by other tools or split out later. EDNexus
drives them through a small bridge in `EDNexus.Core/Reporting`.

> Filling gaps the journal misses via the **Frontier CAPI** is planned but not yet implemented — it
> needs an approved Frontier developer client id. The reporting layer leaves a clean seam for it.

## Installation

Installers are self-contained (no separate .NET install needed).

- **Windows** — run `EDNexus-<version>-setup.exe`. Installs to
  `C:\Program Files\Signal & Thread\EDNexus\` (path is changeable in the wizard). Built with
  [Inno Setup](https://jrsoftware.org/isinfo.php). Requires Windows 10 (1607) or newer, 64-bit.
- **Linux (including Steam Deck)** — install the `EDNexus-<version>.flatpak` bundle attached to the
  release (`flatpak install --user ./EDNexus-<version>.flatpak`); see
  [`packaging/flatpak/`](packaging/flatpak/). There is no in-app self-update on Linux; reinstall the
  newer bundle or update through Flathub once listed. The overlay and voice callouts are not
  available on Linux, and the radio needs the system's LibVLC.

macOS is not yet supported.

Preferences are stored in **`%LOCALAPPDATA%\EDNexus`**, alongside the logs — never in the install
directory, so the app folder can stay read-only.
They deliberately do **not** live in Documents: that folder is commonly cloud-synced (OneDrive
Known Folder Move), which would copy the settings — including your Inara API key — off-machine, and
invite sync conflicts on a file that is rewritten every time you tweak the dashboard. An older
install's settings are migrated out of `Documents\EDNexus` automatically on first run.

To carry your **dashboard arrangement** between machines, use **Settings → Dashboard → Export…**
and **Import…**. That file contains only the card layout — never your API key — so it is safe to
sync, share or keep in version control.

### Building the installers locally

```powershell
# Windows (needs Inno Setup 6: choco install innosetup). -App EDNexus|VerseNexus|All (default All).
installer\windows\build.ps1 -Version 0.1.0
```
```sh
# Linux (self-contained payload the Flatpak consumes; prints the tarball + sha256). App: EDNexus|VerseNexus.
packaging/flatpak/build-flatpak.sh 0.1.0 EDNexus
```

## Releases

Tagging a release (`git tag v0.1.0 && git push --tags`) triggers `.github/workflows/release.yml`,
(after the test suite passes) builds, for each app (EDNexus, and VerseNexus once its project exists; see
[ADR 0001](docs/adr/0001-split-elite-and-star-citizen-apps.md)), the Windows installer, the Linux
self-contained tarball (the payload the Flatpak consumes) and the `.flatpak` bundle, every asset prefixed
with the app's name (`EDNexus-…` / `VerseNexus-…`, which is what each app's updater matches), with a `.sha256` checksum beside every file —
injecting the DSN from the `SENTRY_DSN` secret (and uploading debug symbols when
`SENTRY_AUTH_TOKEN` is set) — and attaches them to a GitHub Release. See the workflow header for
the required Actions secrets. The Windows installer is not yet Authenticode-signed (the workflow has
an optional signing step that activates when signing secrets are configured), so Windows SmartScreen
may warn on first run.

## Roadmap

- [x] Journal engine (watcher, event bus, commander state)
- [x] Avalonia dashboard shell
- [x] Colonisation tracker (construction depots, shopping lists, hauling progress)
- [x] Market / trade search, trade route planner + route plotting (Spansh, EDSM)
- [x] Engineering (blueprint pinning, material guidance, Odyssey on-foot upgrades)
- [x] Materials & exobiology tracking
- [x] Missions, community goals & Galnet news
- [x] Progression & rank trackers
- [x] In-game overlay + voice callouts (Windows)
- [x] Mining, radio, Discord Rich Presence
- [x] Twitch stream card (extension + EBS)
- [x] Plugin loading in the desktop app (SDK, host and loader are wired in, deny-all; plugins are approved in Settings → Plugins, #61)
- [ ] Signed Windows installer
- [ ] macOS build

## License

EDNexus is released under the [MIT License](LICENSE). Copyright (c) 2026 Signal & Thread.

The app ships with third-party components under their own licences, including LibVLC (LGPL-2.1-or-later)
and the Inter typeface (SIL OFL 1.1). See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is also
installed next to the app. VerseNexus has its own notices file (see
[packaging/notices/README.md](packaging/notices/README.md)). Data fetched at runtime from community services is not covered by the EDNexus
licence; see the data-source table above.

Elite Dangerous is a trademark of Frontier Developments plc. EDNexus is not affiliated with or endorsed by
Frontier Developments.

Star Citizen, Roberts Space Industries and Cloud Imperium are trademarks of Cloud Imperium.
This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.
