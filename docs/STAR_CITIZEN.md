# Star Citizen mode (experimental)

Branch: `experimental/star-citizen-mode`. Nothing here ships in the Elite Dangerous build yet.

## Where the data comes from

EDNexus reads two local, read-only sources. Neither involves memory reads, injection, hooks or packet capture,
which keeps the game's anti-cheat (Easy Anti-Cheat) out of the picture.

### 1. The game's gRPC telemetry (live)

The 4.10+ client serves `sc.game.telemetry.v1.GameTelemetryService` as plaintext gRPC on `127.0.0.1:2942`
(`grpc.client.server.port`). On 4.10 it is switched on with the user environment variable
`GRPC_CLIENT_SERVER_ENABLED=true` (restart the RSI Launcher); 5.0 builds may have it on already, or need
`server.game.telemetry.enabled = 1` in `USER.cfg`. The game ships no `.proto` and the server has no reflection;
`src/StarCitizen.Telemetry/Protos/game_telemetry.proto` declares only what EDNexus reads, with the wire
names/numbers documented by the community ([SpartanWolf723/sc-telemetry-api](https://github.com/SpartanWolf723/sc-telemetry-api),
Wingman AI PR #521). Game.log confirms it: `Service 'sc.game.telemetry.v1.GameTelemetryService' registered ... 127.0.0.1:2942 [Insecure]`,
then `<GameTelemetry> Client connected (id=N ...)` for each client.

`TelemetryStream` sends roughly 17 frames a second once the player has spawned. Checked live on
4.10.201.48085 (LIVE) on 2026-12-15, on foot:

| Part | Fields | Live check |
|---|---|---|
| Actor vitals | health, oxygen, hunger, thirst, body temperature (each current/max), heart rate, gravity | yes |
| Actor state | locomotion (on foot / EVA / seated), crew role, seat name, **aUEC balance** | yes |
| Environment | outside temperature, breathable atmosphere | yes |
| Vehicle | name, class, manufacturer, type, hull, shields, speed, altitude, heading, hydrogen and quantum fuel, landed, gear, lights, master mode + quantum spool, power groups | **not yet** (needs a run while seated in a ship) |
| Events | spawn, death, downed, respawn, enter/leave seat | not yet seen |

Notes from the raw frame dump:
- Oxygen came through as current 1 / max 1 (a fraction), the other vitals as 0..100, body temperature as °C over a max of 100.
- Actor vitals carry one more float the proto does not declare (field 9, value 1.0); possibly stamina. It is ignored.
- Proto3 leaves zero/false values out of a frame, so "not breathable" looks the same as "not sent" until the stream
  has once said "breathable". The alert for unbreathable air only fires on that change.
- Vehicle levels are documented as 0..1 fractions; `ScTelemetryState` reads a value above 1 as a percentage, in case a build sends 0..100.

The service also has a `TriggerGameAction` RPC that presses in-game buttons. EDNexus never calls it.

### 2. Game.log (events)

```
<install>\StarCitizen\<LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX>\Game.log
<install>\StarCitizen\<channel>\logbackups\Game Build(...).log   (previous sessions)
```

- The game **rewrites `Game.log` on every launch** (the old one goes to `logbackups`).
- It is a debug log, not a contract: CIG adds and removes lines between patches. Kill/death lines
  (`<Actor Death>`) were only present in 4.0.2-4.3; later builds keep combat server-side and no longer write kills
  or the aUEC balance (telemetry has the balance). HUD notifications (`SHUDEvent_OnNotification`) are the richest source.
- Reading the text file is what every community tool does (StarLogs, all-slain, sc-log-tracker, VerseWatcher).

`src/StarCitizen.GameLog` is a standalone library (no EDNexus dependency). `GameLogTailer` follows the file by
polling and restarts when the game starts a new log; `GameLogParser` turns lines into typed events;
`StarCitizenSession` is the one-writer derived state.

| Area | Events |
|---|---|
| Client | log started, build (`FileVersion`), channel (LIVE/PTU...), RSI handle, shard, entered universe, spawned, disconnect (cause code), quit |
| Location | location with a local inventory (station/outpost/city), jurisdiction, armistice zone, monitored space, private property |
| Travel | quantum target selected, quantum arrival, ship controls taken/released (ship class) |
| Contracts | offered/shared/accepted/completed/failed/abandoned, objectives new/complete, server `EndMission`, blueprints received |
| Money | aUEC sent to you by players, shop kiosk purchases (request + result) |
| Crime/health | crime committed, CrimeStat up/down/cleared, injuries (part, severity, tier), med bed treatment, player death, legacy kills |
| Social | party members connected/disconnected (with times) |
| Other | every other HUD notification, verbatim |

The parser reports each fact once: the handle appears on every network-channel line, the build as both
`FileVersion` and `ProductVersion`, and a disconnect once per channel. The front end's loopback channels
(`remoteAddr=<local>`) are torn down when the client moves from the menu into the universe; that is not
reported as a disconnect. The telemetry service announcement is recognised too (`TelemetryServiceListening`), so
the CLI can say whether this log's client has telemetry on.

Not available from either source: cargo, coordinates, the star system for every location, reputation.

## What the app shows

- **Settings → Game**: Elite Dangerous / Star Citizen (experimental), "Offer Star Citizen mode when its telemetry
  is detected" (on by default) and "Speak Star Citizen alerts" (on by default; needs voice callouts on).
- **Detection**: in Elite mode the app probes `127.0.0.1:<port>` every 15 s (TCP connect, then an HTTP/2 SETTINGS
  handshake, then one `TelemetryStream` call, so another program on the port is not mistaken for the game). When the
  game answers, a bar at the bottom offers **Switch to Star Citizen** / **Dismiss** (dismissed until restart).
- **Star Citizen mode**: the theme switches live to blue on near-black (`Themes/Theme.StarCitizen.axaml`, applied
  by `Services/AppTheme`), and the Elite tabs and cards are replaced by the Star Citizen dashboard. The header shows
  the RSI handle and aUEC.
- **Layout**: the same card system as the Elite dashboard. Cards collapse (▾) and switch between one and two columns
  (▬), are packed into as many masonry columns as the window fits (each only as tall as its content), and are dragged
  by the title to another column or position. Workspace tabs work as in Elite (click or Ctrl+1..9; right-click to
  rename, pick the cards on the tab, move or delete; + adds one). A new install starts with **Overview** (every card),
  **Flight**, **On foot**, **Trading** and **Session**. While Flight or On foot is shown, the dashboard switches
  between them as you board or leave a vehicle (a tab picked by hand stays put). The arrangement is saved in `StarCitizen.Dashboard` in `settings.json`, apart
  from the Elite layout. Combat only shows while the telemetry reports combat data.

Cards:

| Card | Source |
|---|---|
| Alerts (strip, only while something holds) | telemetry via `ScAlertMonitor` |
| Pilot: handle, aUEC, activity, seat | telemetry + log |
| Vitals: health, O2, hunger, thirst, body temp, heart rate, gravity, outside temp/air | telemetry |
| Flight: ship, hull, shields, speed, altitude, heading, fuels, landed/gear/lights, master mode, power groups off | telemetry (log fallback for the ship name) |
| Earnings: net aUEC, aUEC/h, earned/spent, per activity with its own rate | telemetry balance + log via `ScEarningsTracker` |
| Location: location, jurisdiction, zones, quantum, shard | log |
| Contracts: active contracts with time since accepted, objectives | log |
| Health & crime: injuries, crimes/CrimeStat, deaths/downed/kills, aUEC flow | log + telemetry |
| Party: online members with join time, who left | log |
| Timeline: newest 30 of both feeds, merged and de-duplicated, plus raised alerts | log + telemetry |

**Alerts** (`ScAlertMonitor`, edge-triggered with hysteresis so a value at the line does not repeat): health
< 30 %, oxygen < 25 %, hunger or thirst bar < 20 %, body temperature > 38.5 °C or < 35 °C, unbreathable air
while on foot/EVA, downed, hull < 30 %, shields collapsing, hydrogen < 15 %, quantum fuel < 15 %, and
**quantum fuel < 35 % when a quantum destination is selected** (once per destination). With voice callouts on
and Settings → Game → "Speak Star Citizen alerts" on (default), each alert is spoken; one kind can be silenced
by adding `Sc<Kind>` (e.g. `ScHungry`) to the voice `DisabledCallouts` in settings.json.

**Earnings** attribution is a heuristic: a balance change goes to the most recent unclaimed contract completion
(3 min window), shop sale/purchase or player transfer (60 s) of the right sign; a log line read up to 15 s after the
balance moved still claims it. Anything else is "Other" (fines, rentals, refuels, claims...). The rate appears
after 5 minutes. A new Game.log starts a new earnings session.

**Developer mode** (Settings → Developer Options) replaces both feeds with `ScSampleFeed`: a random scenario
through the real session/earnings/alert code, with a 🎲 button on the status bar for a new one.

## Try it

```sh
# Auto-detects the newest Game.log (launcher log, then common install folders on every fixed drive)
dotnet run --project src/EDNexus.Cli -- --sc
# A specific file (e.g. from logbackups), printing every recognised event
dotnet run --project src/EDNexus.Cli -- --sc --sc-log "D:\RSI\StarCitizen\LIVE\Game.log" --events
# Follow the live log while playing
dotnet run --project src/EDNexus.Cli -- --sc --watch
# Probe the telemetry service and stream for 20 s (port, seconds); prints alerts and the balance change
dotnet run --project src/EDNexus.Cli -- --sc --sc-telemetry 2942 20
```

Set `STARCITIZEN_GAMELOG` to a Game.log (or its folder) to skip detection.

## Validation status

- Telemetry: actor part checked live (above). Vehicle part and events still to check in a ship / in combat.
- Game.log: checked against a real 4.10.201.48085 LIVE log (login, shard, location, jurisdiction, armistice,
  monitored space). Contracts, crime, injuries, quantum, party and shop formats come from public parsers
  (MIT: DimmaDont/all-slain, DefaultHahn/sc-log-tracker) and the synthetic fixture
  (`tests/StarCitizen.GameLog.Tests/Fixtures/session.log`); confirm them in play.

## Next steps

1. Capture telemetry while flying (hull, shields, fuels, spool, power groups) and during a quantum jump; check units.
2. Confirm the contract, crime, injury and party log lines in a real session.
3. A location/ship name data set (e.g. a community API such as UEX Corp or the Star Citizen Wiki) instead of the `ScNames` heuristics.
4. Twitch card for SC.
