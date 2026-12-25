# OrbitOS

A free desktop companion app for Star Citizen, by Signal & Thread.

**This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.**

> **Status.** OrbitOS was split out of EDNexus ([ADR 0001](adr/0001-split-elite-and-star-citizen-apps.md),
> #402): the desktop app is `src/OrbitOS.App` and the headless harness `src/OrbitOS.Cli`. EDNexus no longer
> has a Star Citizen mode. Developer notes: [STAR_CITIZEN.md](STAR_CITIZEN.md).

## What it does

OrbitOS shows a live dashboard while you play: pilot, vitals, ship, location, contracts, earnings, alerts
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
  Citizen Wiki API for specs, cached in memory for 24 h; plain downloads of UEX Corp's full price, terminal and
  commodity lists for the Trade routes card, and of its price, raw ore price, refinery yield and terminal lists for
  the Mining and Salvage cards, only when you press the button, cached in memory for 10 min (prices) or 6 h (the
  other lists). Never your position, balance or handle.
- **Discord presence** (opt-in, default off): the ship, flying / landed / on foot / in quantum, party size and
  session start; the location, jurisdiction and quantum destination only with *Include location,
  jurisdiction and quantum destination*; your RSI handle (as a profile link) and vehicle name only with
  *Include your RSI handle*. Never your aUEC balance.
  OrbitOS hands it to the Discord app on your PC; Discord shows it to your friends.
- **Crash reports** (opt-in, default off, to Sentry): the app version, operating system, basic details of the PC
  (memory, language, time zone), the type of error, where in
  the code it happened, which part of OrbitOS failed and a random install id. The text of the error message is left
  out, because it could quote telemetry; it stays in the log on your PC. Never your telemetry, passphrase, `Game.log`,
  handle or user name.
- **Usage statistics** (a separate opt-in, default off, to Sentry), so effort goes into the features people use. Only
  what you do in OrbitOS itself is counted, never anything the game reports, and nothing in developer mode. Everything
  sent is defined in `src/OrbitOS.App/Telemetry/UsageMetrics.cs`:
  - `app.launch`: once per launch, with the on/off state of each feature in `FeatureStates` (online lookups, Discord
    presence and its privacy options, overlay options, voice callouts, spoken alerts, shield hint, Action pad, keybind
    backup, automatic updates, crash reports)
  - `settings.feature_toggled`: when one of those is switched on or off (`feature`, `enabled`)
  - `settings.opened`
  - `trade.route`: Find trade routes was pressed; `market.prices`: Get prices was pressed (`card`: mining or salvage)
  - with each: the app's name and version. Not the install id, so counts can't be tied to one install

  Never your telemetry, passphrase, `Game.log`, ship, location, balance or handle, nor the material, cargo or budget
  you typed or picked.
- **Feedback** (only when you press Send in the feedback form, opened from Settings or About, to Sentry): what you wrote, your email
  address if you gave one, the app's name and version, and your operating system. No logs, no install id and nothing
  from the game are attached, so leave your passphrase out of the message.
- Settings (including a pasted passphrase) stay in your settings file on this PC. OrbitOS keeps no
  telemetry history on disk (its own log records errors only) and runs no server that receives game data, so
  there is nothing to retain or delete.
- Game actions (the opt-in Action pad) are sent only when you press a button; telemetry, alerts and timers
  never trigger a game action.

The full table (purpose, recipient, default, retention) is in [STAR_CITIZEN.md](STAR_CITIZEN.md#data-use).

## Coming from EDNexus's Star Citizen mode

On its first run OrbitOS copies the setup you had in EDNexus's Star Citizen mode: the telemetry port and
passphrase choice, the Game.log path, online lookups, tab follow, shield advice, the Action pad, the dashboard's
tabs and card layout, the overlay and voice choices, keybind backup (on/off, a folder you chose, snapshots kept)
and Discord (on only if you had both Discord and its Star Citizen option on). It only reads EDNexus's
`settings.json` and never changes it. Crash-report and usage-statistics consent are not copied: OrbitOS asks
its own. The import runs once.

If you ran the `v1.0.0-rc` pre-release, published under the working name VerseNexus, OrbitOS's first run
copies that app's data folder (settings and logs) into its own instead, and skips the EDNexus import. The old
folder is left as it was; delete it once OrbitOS has your settings. On Windows, the OrbitOS installer upgrades
the pre-release in place.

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

OrbitOS's own code is MIT ([LICENSE](../LICENSE)). The official telemetry schemas it uses are vendored
unmodified under the Star Citizen Developer Terms and Licence (`LicenseRef-StarCitizen-Developer-Terms`,
see `src/SignalThread.Orbit/Protos/`); they are not covered by the MIT licence. The app installs its
third-party notices ([packaging/notices/OrbitOS-THIRD-PARTY-NOTICES.txt](../packaging/notices/OrbitOS-THIRD-PARTY-NOTICES.txt))
and the Developer Terms text next to itself; see [packaging/notices/README.md](../packaging/notices/README.md).

OrbitOS is free, with every feature free. Star Citizen, Roberts Space Industries and Cloud Imperium are
trademarks of Cloud Imperium Games. OrbitOS uses no Cloud Imperium Games logos, artwork or game UI icons.
