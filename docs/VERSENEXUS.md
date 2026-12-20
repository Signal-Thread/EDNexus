# VerseNexus

A free desktop companion app for Star Citizen, by Signal & Thread.

**This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.**

> **Status.** VerseNexus is being split out of EDNexus ([ADR 0001](adr/0001-split-elite-and-star-citizen-apps.md),
> #402). The headless harness, `src/VerseNexus.Cli`, already exists; the desktop app, `src/VerseNexus.App`, is
> coming (#407). Until it ships, the same features are EDNexus's experimental Star Citizen mode
> ([STAR_CITIZEN.md](STAR_CITIZEN.md)). This page is the draft of `src/VerseNexus.App/README.md`; move it there
> when the project exists.

## What it does

VerseNexus shows a live dashboard while you play: pilot, vitals, ship, location, contracts, earnings, alerts
and voice callouts. It works from two sources on your own PC and never reads the game's memory, injects code
or captures network traffic. Details of every card and alert are in [STAR_CITIZEN.md](STAR_CITIZEN.md).

## What it reads

- **The game's local telemetry service** (gRPC on `127.0.0.1:2942`), which the game serves when you turn on
  Game Telemetry (Options > Comms, FOIP, VR & Head Tracking > **Game Telemetry: Yes**). It authenticates with
  the passphrase the game saves in your profile, or one you paste in Settings.
- **`Game.log`**, the text log the game writes in its install folder, for events the telemetry does not carry
  (contracts, party, crime, shard and so on).
- **Community data, optional and off by default**: ship specs from the Star Citizen Wiki API
  (`api.star-citizen.wiki`) and commodity prices from UEX Corp (`api.uexcorp.uk`).

## Data use

- The telemetry and `Game.log` are read **on your PC and stay there**: nothing is pooled across players, and
  nothing is used for tracking or profiling. Nothing leaves your device unless you turn on one of the opt-ins
  below.
- **Online lookups** (opt-in, default off): the ship's class name (e.g. `DRAK_Cutlass_Black`) to the Star
  Citizen Wiki API for specs, cached in memory for 24 h; a plain download of every UEX Corp price for trade
  routes, cached in memory for 10 min. Never your position, balance or handle.
- **Discord presence** (opt-in, default off): the ship, flying / landed / on foot / in quantum, party size and
  session start; the location, jurisdiction and quantum destination only with *Show current star system
  name*; your RSI handle (as a profile link) only with *Show commander identity*. Never your aUEC balance.
  VerseNexus hands it to the Discord app on your PC; Discord shows it to your friends.
- Crash reports and usage statistics have their own opt-ins and carry no telemetry; the telemetry passphrase
  is removed from crash reports.
- Settings (including a pasted passphrase) stay in your settings file on this PC. VerseNexus keeps no
  telemetry history on disk (its own log records errors only) and runs no server that receives game data, so
  there is nothing to retain or delete.
- Game actions (the opt-in Action pad) are sent only when you press a button; telemetry, alerts and timers
  never trigger a game action.

The full table (purpose, recipient, default, retention) is in [STAR_CITIZEN.md](STAR_CITIZEN.md#data-use).

## Coming from EDNexus's Star Citizen mode

On its first run VerseNexus copies the setup you had in EDNexus's Star Citizen mode: the telemetry port and
passphrase choice, the Game.log path, online lookups, tab follow, shield advice, the Action pad, the dashboard's
tabs and card layout, the overlay and voice choices, keybind backup (on/off, a folder you chose, snapshots kept)
and Discord (on only if you had both Discord and its Star Citizen option on). It only reads EDNexus's
`settings.json` and never changes it. Crash-report and usage-statistics consent are not copied: VerseNexus asks
its own. The import runs once.

## Limits

- Experimental. It only shows what the game's telemetry service and `Game.log` report, and the log format
  changes between patches.
- Needs Star Citizen 5.0 or later with Game Telemetry turned on.
- The overlay and voice callouts are Windows-only.
- Not available from either source: cargo, coordinates, reputation, and the star system for every location.

## Support and privacy contact

[support@signal-and-thread.com](mailto:support@signal-and-thread.com). Privacy policy:
<https://signal-thread.github.io/EDNexus/privacy.html>.

## Licence

VerseNexus's own code is MIT ([LICENSE](../LICENSE)). The official telemetry schemas it uses are vendored
unmodified under the Star Citizen Developer Terms and Licence (`LicenseRef-StarCitizen-Developer-Terms`,
see `src/StarCitizen.Telemetry/Protos/`); they are not covered by the MIT licence. The app installs its
third-party notices ([packaging/notices/VerseNexus-THIRD-PARTY-NOTICES.txt](../packaging/notices/VerseNexus-THIRD-PARTY-NOTICES.txt))
and the Developer Terms text next to itself; see [packaging/notices/README.md](../packaging/notices/README.md).

VerseNexus is free, with every feature free. Star Citizen, Roberts Space Industries and Cloud Imperium are
trademarks of Cloud Imperium Games. VerseNexus uses no Cloud Imperium Games logos, artwork or game UI icons.
