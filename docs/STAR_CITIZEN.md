# Star Citizen: OrbitOS developer notes

**OrbitOS** is the Star Citizen companion app built from this repository. It is a separate app from OrbitOS
(the Elite Dangerous app), which has no Star Citizen code; see [ADR 0001](adr/0001-split-elite-and-star-citizen-apps.md).
The player-facing summary (what it does, data use, limits, contact) is [ORBITOS.md](ORBITOS.md); this page
is the developer view: where the data comes from, what each card shows and how to try it.

| Project | Role |
|---|---|
| `src/OrbitOS.App` | The desktop app (assembly `OrbitOS`), on `Nexus.Core` + `Nexus.UI` + `SignalThread.Orbit` + `StarCitizen.Community`. |
| `src/OrbitOS.Cli` | The headless harness (see [Try it](#try-it)). References only `SignalThread.Orbit` and `StarCitizen.Community`. |
| `src/SignalThread.Orbit`, `src/StarCitizen.Community` | The game libraries; only OrbitOS projects reference them. |
| `tests/OrbitOS.*.Tests`, `tests/SignalThread.Orbit.Tests`, `tests/StarCitizen.Community.Tests` | Tests for the above. |

OrbitOS references no `EDNexus.*` or `SignalThread.Elite` project, and EDNexus references no `SignalThread.Orbit`, `StarCitizen.*` or
`OrbitOS.*` project; architecture tests on both sides enforce this. Shared code goes in `Nexus.Core` / `Nexus.UI`.

Licence notices: OrbitOS ships [its own notices file](../packaging/notices/OrbitOS-THIRD-PARTY-NOTICES.txt)
and the Developer Terms text; see [packaging/notices/README.md](../packaging/notices/README.md).

This project is unofficial and independent. It is neither endorsed nor supported by Roberts Space Industries or Cloud Imperium Games.

## Data use

The Star Citizen Developer Terms (§5) keep telemetry on the player's device unless the documentation allows a
specific transfer and the player turns it on. OrbitOS's defaults follow that:

| Data | Purpose | Recipient | Default | Retention |
|---|---|---|---|---|
| Telemetry stream and `Game.log` | The dashboard, overlay, alerts and voice callouts | Nobody: read and shown on this PC | Read while OrbitOS runs | In memory for the session; no telemetry history is written to disk (the app's own log records errors only) |
| Ship class name (e.g. `DRAK_Cutlass_Black`) | Ship specs card | Star Citizen Wiki API (`api.star-citizen.wiki`) | **Off** (Settings → Star Citizen → online lookups) | Answers cached in memory for 24 h. The Wiki API's own terms: non-commercial use, credit the site |
| Nothing (plain download of every price and terminal; the Trade routes card also downloads every commodity, the Mining and Salvage cards every raw ore price and refinery yield) | Trade routes, Mining and Salvage cards | UEX Corp (`api.uexcorp.uk`) | **Off** (same setting), and only when you press Find trade routes or Get prices | Prices cached in memory for 10 min, the other lists for 6 h; your location, cargo size, balance, chosen material and load are used on this PC only |
| Ship, activity, party size, session start; location/jurisdiction/quantum destination with *Include location, jurisdiction and quantum destination*; RSI handle (profile link) and vehicle name with *Include your RSI handle*; never the aUEC balance | Discord Rich Presence | Your Discord client on this PC (local IPC), which shows it to your Discord friends and servers | **Off** (Settings → Discord presence → *Show Star Citizen activity on Discord*) | Discord's; OrbitOS clears it when you turn it off or close the app |
| App version, operating system, basic details of the PC (memory, language, time zone), type of error, stack trace, which part of OrbitOS failed, a random install id; never telemetry, `Game.log`, the passphrase or the text of the error message | Crash reports | Sentry | **Off** (asked on first run; Settings → Privacy & online lookups) | Sentry's; the full error stays in the log on this PC |
| Which OrbitOS features are switched on, and counts of trade route searches, price downloads and opening Settings, with the app version and the same install id; never telemetry, `Game.log`, or what was typed or picked ([full list](ORBITOS.md#data-use)) | Usage statistics | Sentry | **Off** (its own question on first run; Settings → Privacy & online lookups) | Sentry's |
| What the player writes in the feedback form, their email address if they give one, app version, operating system; no logs, install id, telemetry or `Game.log` are attached | Feedback | Sentry | Only when the player presses Send (Settings or About → Send feedback) | Sentry's |
| Telemetry passphrase | Authenticating to the local telemetry service | Nobody: sent only to the game on `127.0.0.1` | Read from the game's profile, or pasted in Settings | In the settings file on this PC |

Never: pooling data across players, tracking or profiling, sending telemetry to the Twitch stream card or the EBS
(those are part of EDNexus, which cannot reference Star Citizen code; architecture tests enforce it), or triggering
game actions from telemetry. Usage statistics count only what the player does in OrbitOS itself: nothing read from the game is
sent, used as an attribute or able to trigger a count.

OrbitOS keeps its own `settings.json` in its own data folder. The online-lookups opt-in is saved as
`CommunityDataOptIn` and the Discord choices under `Discord`. The older `UseCommunityData` key (from the Star Citizen
mode EDNexus used to have) defaulted to on and was written whether or not the player chose, so it is ignored: every
install starts with online lookups off. On first run, OrbitOS can import the `StarCitizen` section that EDNexus
keeps verbatim in its own settings file (`AppSettings.LegacyStarCitizen`, #408).

Support and privacy contact: [support@signal-and-thread.com](mailto:support@signal-and-thread.com).

The two readers below are one standalone library, `SignalThread.Orbit`, published to NuGet: see [libraries.md](libraries.md)
for the packages, their licences and what applications built on them must do.

## Where the data comes from

OrbitOS reads two local, read-only sources. Neither involves memory reads, injection, hooks or packet capture,
which keeps the game's anti-cheat (Easy Anti-Cheat) out of the picture.

### 1. The game's gRPC telemetry (live)

Star Citizen 5.0 documents this service officially: CIG publishes the schemas and a Rust SDK
([cig-oss/starcitizen-sdk](https://github.com/cig-oss/starcitizen-sdk), developer portal:
<https://developers.robertsspaceindustries.com/sc/sdk/5.0.0/telemetry/>). OrbitOS uses the official
`api.proto` and `types.proto` (release `sc-5.0.4`), vendored unmodified in
`src/SignalThread.Orbit/Protos/` under CIG's Star Citizen Developer Terms (see the README there).

**Turn it on (5.0):** in the game, Options > Comms, FOIP, VR & Head Tracking > **Game Telemetry: Yes**
(or `server.game.telemetry.enabled = 1` in `user.cfg`). Optional: **Game Telemetry Debug Info** for FPS,
ping and shard. The port is `grpc.client.server.port` (2942); when Settings → Star Citizen leaves it at 2942, OrbitOS
uses the port from the game's `user.cfg` if that sets one. Leave **Local Services Access** on Local Only
(never `grpc.client.server.external`): the connection is not encrypted, so the passphrase would be readable on
the network. Several programs can read the service at once, so OrbitOS runs alongside CIG's Telemetry Viewer,
the StarDeck plugin or other tools. The dashboard says when the game is loading or in the main menu; alerts
pause there, as loading screens report placeholder vitals.

**Passphrase:** every call sends `authorization: Bearer <passphrase>`. When Game Telemetry is turned on the
game saves a passphrase in the player profile, `<channel>\USER\Client\<n>\Profiles\default\attributes.xml`
(`GameTelemetryPassphrase`). OrbitOS reads it from there before every connection attempt (so a passphrase
regenerated in game is picked up), or uses the one pasted in Settings → Star Citizen. The game answers a missing or
wrong passphrase with `UNAUTHENTICATED` (OrbitOS shows how to fix it and retries every 3 s, slow enough to
stay clear of the game's lockout after a burst of wrong ones) and `UNAVAILABLE` while it has none yet. The CLI
takes `--sc-passphrase <p>` or `STARCITIZEN_TELEMETRY_PASSPHRASE`.

Only 5.0 and later builds are supported. Game.log confirms the service: `Service 'sc.game.telemetry.v1.GameTelemetryService' registered ... 127.0.0.1:2942`,
then `<GameTelemetry> Client connected (id=N ...)` for each client.

`TelemetryStream` sends roughly 17 frames a second once the player has spawned. Every frame carries a
`FrameHeader` (sequence, game time) and is complete: a part (vehicle, weapons, turret, force feedback, actor) is
present only while it applies, so a missing part means "none now". A frame repeating the last sequence is the same
frame resent and is not merged twice; a sequence that stops rising for a few seconds marks the stream stale.

| Part | Fields |
|---|---|
| Game | front end / loading / in game, menu, game mode, debug stats (FPS, ping, shard) when Debug Info is on |
| Actor | vitals (health, oxygen, hunger, thirst, body temperature, heart rate, pressure, radiation, intoxication), locomotion, crew role, operator mode, seat, **aUEC balance**, location, jurisdiction, CrimeStat, armistice, the tracked contract |
| Vehicle | name, class, hull, shields, speed, altitude, heading, hydrogen and quantum fuel, landed, gear, lights, master mode, quantum drive, power groups, IFCS switches, warning lights |
| Weapons / turret | weapon groups, ready/powered weapons, countermeasures, turret state |
| Events | spawn, death, downed, respawn, enter/leave seat and others |

Notes on units:
- Oxygen came through as current 1 / max 1 (a fraction), the other vitals as 0..100, body temperature as °C over a max of 100.
- Actor vitals field 9 (value 1.0) turned out to be air pressure in atmospheres (official `ActorVitals.pressure`); the Vitals card shows it in hPa, as the official field catalog does.
- Proto3 leaves zero/false values out of a frame, so "not breathable" looks the same as "not sent" until the stream
  has once said "breathable". The alert for unbreathable air only fires on that change.
- Vehicle levels (hull, shields, hydrogen, quantum fuel, boost) are 0..1 ratios per the official field catalog (`crates/sc-field-catalog/fields.toml`, kind `Ratio01`), shown ×100 as percent. They are clamped to 0..1; the old "a value above 1 is a percentage" guess is gone. Blood oxygen arrives as 0..1 over a max of 1, which the catalog also shows ×100, so its fraction is right as is.

The service also has `ListTriggerableActions` and `TriggerGameAction`, which press in-game actions. OrbitOS calls
them only from the opt-in **Action pad** card (Settings → Star Citizen, off by default; the game's own **Game Telemetry
Actions** option must be on too): one press per click on a button the player put on the pad, never from
telemetry, alerts or timers. Only actions the running game lists are sent, and the same action within 200 ms is
refused before it is sent. `GameActionsGuardTests` fails the build if any other code path calls `TriggerAsync`.

### 2. Game.log (events)

```
<install>\StarCitizen\<LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX>\Game.log
<install>\StarCitizen\<channel>\logbackups\Game Build(...).log   (previous sessions)
```

- The game **rewrites `Game.log` on every launch** (the old one goes to `logbackups`).
- It is a debug log, not a contract: CIG adds and removes lines between patches. It has no kills and no aUEC
  balance (telemetry has the balance). HUD notifications (`SHUDEvent_OnNotification`) are the richest source.
- Reading the text file is what every community tool does (StarLogs, all-slain, sc-log-tracker, VerseWatcher).

`src/SignalThread.Orbit/GameLog` has no app dependency. `GameLogTailer` follows the file by
polling and restarts when the game starts a new log; `GameLogParser` turns lines into typed events;
`StarCitizenSession` is the one-writer derived state.

| Area | Events |
|---|---|
| Client | log started, build (`FileVersion`), channel (LIVE/PTU...), RSI handle, shard, entered universe, spawned, disconnect (cause code), quit |
| Location | location with a local inventory (station/outpost/city), jurisdiction, armistice zone, monitored space, private property |
| Travel | quantum target selected, quantum arrival, ship controls taken/released (ship class) |
| Contracts | offered/shared/accepted/completed/failed/abandoned, objectives new/complete, server `EndMission`, blueprints received |
| Money | aUEC sent to you by players, shop kiosk purchases (request + result) |
| Crime/health | crime committed, CrimeStat up/down/cleared, injuries (part, severity, tier), med bed treatment, player death |
| Social | party members connected/disconnected (with times) |
| Other | every other HUD notification, verbatim |

The parser reports each fact once: the handle appears on every network-channel line, the build as both
`FileVersion` and `ProductVersion`, and a disconnect once per channel. The front end's loopback channels
(`remoteAddr=<local>`) are torn down when the client moves from the menu into the universe; that is not
reported as a disconnect. The telemetry service announcement is recognised too (`TelemetryServiceListening`), so
the CLI can say whether this log's client has telemetry on.

Not available from either source: anything about the rock, laser, scraper or hopper while mining or salvaging, cargo, coordinates, the star system for every location, reputation.

## What the app shows

- **First run**: a consent prompt over the dashboard asks about online lookups (closing it asks again next launch).
- **Settings → Star Citizen**: telemetry port and passphrase, the shield hint, the Action pad, "Speak Star Citizen
  alerts" (on by default; needs voice callouts on), which activities switch tabs, and "Look up ship specs and trade
  prices online" (off by default). **Settings → Discord presence**: "Show Star Citizen activity on Discord" (off by
  default). Also overlay & voice, keybind backup (`actionmaps.xml`), updates and developer mode.
- **Look**: the Blue palette from `Nexus.UI` (blues on near-black). The header shows the RSI handle and aUEC.
- **Layout**: the shared card system from `Nexus.UI` (the same one EDNexus uses). Cards collapse (▾) and switch between one and two columns
  (▬), are packed into as many masonry columns as the window fits (each only as tall as its content), and are dragged
  by the title to another column or position. Workspace tabs: click or Ctrl+1..9; right-click to
  rename, pick the cards on the tab, move or delete; + adds one). A new install starts with **Overview** (every card),
  **Flight**, **Combat**, **On foot**, **Trading**, **Session**, **Mining** and **Salvage** (a saved layout
  that still has a built-in tab gains the ones added since, once, and its Mining and Salvage tabs gain their own card, once). While
  an activity tab is shown (Flight, Combat, On foot, Mining, Salvage, or a tab you name Combat or Scanning), the dashboard follows what you do, from the telemetry's operator mode, crew
  role and locomotion: pilot → Flight, gunnery/turret/missiles or a gunner seat → Combat, mining → Mining, salvage →
  Salvage, scanning → Scanning, on foot / EVA → On foot (seated activities without their own tab go to Flight). A tab
  picked by hand stays until the activity changes. Settings → Star Citizen picks which activities switch tabs
  (`TabFollowOff`) and how long an activity must last first (`TabFollowDelaySeconds`). The arrangement is saved in `Dashboard` in OrbitOS's `settings.json`. Combat only shows while the telemetry reports combat data.

Cards:

| Card | Source |
|---|---|
| Alerts (strip, only while something holds) | telemetry via `ScAlertMonitor` |
| Pilot: handle, aUEC, activity (with operator mode), seat, CrimeStat pips, armistice badge | telemetry (log fallback for the handle) |
| Vitals: health, O2, hunger, thirst, body temp, heart rate, gravity, outside temp/air, pressure (hPa), radiation (with the catalog's bands), intoxication | telemetry |
| Flight: ship, hull, shields, speed, altitude, heading, fuels, landed/gear/lights, master mode, power groups off, boost bar, G load and peak, VTOL/doors, the installed IFCS switches (decoupled and G-safe off in amber), the ten-light warning panel (flashing lights blink); quantum drive state, spool/calibration bars, destination, ETA countdown and distance (HUD units m, km, Mm, Gm) | telemetry (log fallback for the ship name) |
| Combat console (two columns wide), live telemetry only: your ship's outline with each shield face's % (1, 2 or 4 faces) and hull % in the middle, amber at or below 50%, red at or below 25%, ▼ for 3 s after a value falls and ▲ while it recovers, with ≈ hit points under each when the wiki specs are loaded (the pool is assumed to split evenly across faces); a status column (master mode, shields and hull with HP, weapons, countermeasures); a red "Not using all your power" line when a combat power group (power plants, engines, weapons, coolers, sensors, shields) is off (groups are on or off only, not pip counts); optional shield hints, off by default in Settings (turn a stronger face toward fire on a weak falling face; break off when every face is at or below 25%); the warning panel. Below: a tile per gun and per missile rack (green ready, amber powered but not ready, dim off, faded outside the active group) with a detail line each, and decoy / noise charges as pips. Things the telemetry does not report (target, enemies, ammunition, signatures, per-section hull) are left out | telemetry + Wiki hit points (when online lookups are on) |
| Combat: weapon group, ready/powered counts and each weapon, countermeasures (amber when low), turret | telemetry |
| Session & performance: shard (telemetry, log fallback), ping, packet loss, server FPS and hitches with a "server struggling" hint, client FPS, frame time with a one-minute sparkline, GPU time, VRAM bar; a one-line hint when Game Telemetry Debug Info is off; a checkbox adds ping and server FPS to the overlay HUD | telemetry `GameFrame.debug` |
| Earnings: net aUEC, aUEC/h, earned/spent, per source with its own rate; time and aUEC per activity (operator mode) | telemetry balance + log via `ScEarningsTracker`, `ScActivityLedger` |
| Mining: time in mining mode; a signature box (type the scanner's RS number, get the ore and rock count); where the picked ore sells best raw and refined, and the refineries with the best yield, per star system; refinery orders the log says are complete | telemetry operator mode, a community signature table (`ScSignatures`), UEX when you press Get prices, log notifications |
| Salvage: time in salvage mode; a signature box (salvageable panels, wreck debris); where RMC and construction materials sell best, per star system | same |
| Location: breadcrumb (system › planet › place), jurisdiction, zones, quantum, shard | telemetry `ActorState.location` first; log fallback, and monitored space / private property only from the log |
| Contracts: the tracked contract (giver, current objective, n/m objectives, time left, last payout) on top; log contracts with time since accepted, objectives below | telemetry (tracked) + log |
| Health & crime: injuries, crimes/CrimeStat, deaths/downed/respawns, aUEC flow, CrimeStat history | log + telemetry |
| Party: online members with join time, who left | log |
| Timeline: newest 30 of both feeds, merged and de-duplicated, plus raised alerts | log + telemetry |

**Alerts** (`ScAlertMonitor`, edge-triggered with hysteresis so a value at the line does not repeat): health
< 30 %, oxygen < 25 %, hunger or thirst bar < 20 %, body temperature > 38.5 °C or < 35 °C, unbreathable air
while on foot/EVA, downed, hull < 30 %, shields collapsing, hydrogen < 15 %, quantum fuel < 15 %, and
**quantum fuel < 35 % when a quantum destination is selected** (once per destination; the quantum drive's own
destination when the vehicle reports one, else the Game.log's). Journey alerts: quantum arrival (travel ended within
15 s of its ETA), a tracked-contract objective completed, 5 minutes and 1 minute left on the tracked contract,
CrimeStat raised (held while above zero) or cleared (only within the same jurisdiction), entering or leaving an
armistice zone. The first reading after connecting sets the baseline and is not announced. Ship and body: the MISL, PROX and HIT
warning lights going major (missile, collision, taking hits; PROX and HIT re-arm after 10 s without the light, as
they blink with each hit), decoys or noise dropping to 2 or fewer (only after the ship had more), ambient
radiation ≥ 0.3 (the field catalog's warning level), intoxicated or overdosed (coming down from an overdose is not
announced again), and air pressure < 0.5 atm on foot (only once the stream has sent a real pressure). With voice callouts on
and Settings → Star Citizen → "Speak Star Citizen alerts" on (default), each alert is spoken; one kind can be silenced
by adding `Sc<Kind>` (e.g. `ScHungry`) to the voice `DisabledCallouts` in settings.json.

**Earnings** attribution is a heuristic: a balance change goes to the most recent unclaimed contract completion
(3 min window), shop sale/purchase or player transfer (60 s) of the right sign; a log line read up to 15 s after the
balance moved still claims it. Anything else is "Other" (fines, rentals, refuels, claims...). The rate appears
after 5 minutes. A new Game.log starts a new earnings session.

**Feed status**: the bar at the bottom shows where the data comes from. A problem the player can fix (a refused or
missing passphrase, Game Telemetry off, Game.log missing while the game runs, or unreadable) is a line in the alerts.
A game that isn't running, or a stale stream, is not.

**Developer mode** (Settings → Developer options) replaces both feeds with `ScSampleFeed`: a random scenario
through the real session/earnings/alert code, with a 🎲 Shuffle sample button on the dashboard for a new one.

## Try it

```sh
# Auto-detects the newest Game.log (launcher log, then common install folders on every fixed drive)
dotnet run --project src/OrbitOS.Cli
# A specific file (e.g. from logbackups), printing every recognised event
dotnet run --project src/OrbitOS.Cli -- --sc-log "D:\RSI\StarCitizen\LIVE\Game.log" --events
# Follow the live log while playing
dotnet run --project src/OrbitOS.Cli -- --watch
# Probe the telemetry service and stream for 20 s (port, seconds); prints alerts and the balance change.
# The passphrase comes from the game's profile, --sc-passphrase or STARCITIZEN_TELEMETRY_PASSPHRASE.
dotnet run --project src/OrbitOS.Cli -- --sc-telemetry 2942 20
# Also write every raw frame as one JSON object per line (replayable with ScTelemetryState)
dotnet run --project src/OrbitOS.Cli -- --sc-telemetry 2942 20 --dump frames.jsonl
```

Set `STARCITIZEN_GAMELOG` to a Game.log (or its folder) to skip detection.

## Troubleshooting

| What OrbitOS shows | Why | Fix |
|---|---|---|
| Not detected / connection refused | Game Telemetry is off, or the game is not running | Options > Comms, FOIP, VR & Head Tracking > Game Telemetry: Yes |
| Passphrase rejected (`UNAUTHENTICATED`) | The pasted passphrase is wrong, or the game made a new one | Turn on *Read the telemetry passphrase from the game* in Settings → Star Citizen and clear the pasted one, or paste the new one |
| Locked out (`RESOURCE_EXHAUSTED`) | Too many wrong passphrases in a row | Wait; OrbitOS retries slowly on its own |
| Waiting for the game's passphrase (`UNAVAILABLE`) | Game Telemetry was just turned on | Wait for the game to save it, or restart the game |
| Session card says Debug Info is off | No FPS, ping or shard in the stream | Options > Game Telemetry Debug Info: Yes |
| Action pad buttons do nothing | The game's actions switch is off | Options > Game Telemetry Actions: Yes (and the Action pad on in Settings → Star Citizen) |
| Stream marked stale | The game stopped building frames (loading, alt-tabbed, frozen) | Nothing; it clears when frames move again |

## Validation status

- Telemetry: the model follows the official 5.0 schema and field catalog; a live 5.0 capture (actor, ship,
  quantum) is still to check units and the tracked contract.
- Game.log: checked against a real LIVE log (login, shard, location, jurisdiction, armistice,
  monitored space). Contracts, crime, injuries, quantum, party and shop formats come from public parsers
  (MIT: DimmaDont/all-slain, DefaultHahn/sc-log-tracker) and the synthetic fixture
  (`tests/SignalThread.Orbit.Tests/GameLog/Fixtures/session.log`); confirm them in play on 5.0.

## Next steps

1. Capture 5.0 telemetry while flying (hull, shields, fuels, spool, power groups) and during a quantum jump; check units.
2. Confirm the contract, crime, injury and party log lines in a real 5.0 session.
3. A location/ship name data set (e.g. a community API such as UEX Corp or the Star Citizen Wiki) instead of the `ScNames` heuristics.
4. Twitch card for SC: only if RSI confirms it is a permitted transfer and the player opts in (#384). Until then
   OrbitOS has no Twitch card; the stream card and the EBS belong to EDNexus.
