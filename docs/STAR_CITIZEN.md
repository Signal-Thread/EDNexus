# Star Citizen mode (experimental)

Branch: `experimental/star-citizen-mode`. Nothing here ships in the Elite Dangerous build yet.

## What telemetry Star Citizen exposes

Star Citizen has **no public telemetry API** and nothing like Elite's Journal/Status.json. The only
read-only source that is safe to use is the client's debug log:

```
<install>\StarCitizen\<LIVE|PTU|EPTU|TECH-PREVIEW|HOTFIX>\Game.log
<install>\StarCitizen\<channel>\logbackups\Game Build(...).log   (previous sessions)
```

- The game **rewrites `Game.log` on every launch** (the old one goes to `logbackups`).
- It is a debug log, not a contract: CIG adds and removes lines between patches. Kill/death lines
  (`<Actor Death>`) were only present in 4.0.2-4.3; from the 2026 builds combat is server-side and kills,
  K/D and the aUEC balance are no longer written. HUD notifications (`SHUDEvent_OnNotification`) have been
  logged since 4.5 and are now the richest source.
- Reading the text file is what every community tool does (StarLogs, all-slain, sc-log-tracker, VerseWatcher).
  We do the same and nothing else: no memory reads, injection, hooks or packet capture, which is what keeps
  the game's anti-cheat (Easy Anti-Cheat) out of the picture.

## What `StarCitizen.GameLog` reads

`src/StarCitizen.GameLog` is a standalone library (no EDNexus dependency, like the `EliteDangerous.*`
clients). `GameLogTailer` follows the file by polling and restarts when the game starts a new log;
`GameLogParser` turns lines into typed events; `StarCitizenSession` is the one-writer derived state.

| Area | Events |
|---|---|
| Client | log started, build (`FileVersion`), channel (LIVE/PTU...), RSI handle, shard, entered universe, spawned, disconnect (cause code), quit |
| Location | location with a local inventory (station/outpost/city), jurisdiction, armistice zone, monitored space, private property |
| Travel | quantum target selected, quantum arrival, ship controls taken/released (ship class) |
| Contracts | offered/shared/accepted/completed/failed/abandoned, objectives new/complete, server `EndMission`, blueprints received |
| Money | aUEC sent to you by players, shop kiosk purchases (request + result) |
| Crime/health | crime committed, CrimeStat up/down/cleared, injuries (part, severity, tier), med bed treatment, player death, legacy kills |
| Social | party members connected/disconnected |
| Other | every other HUD notification, verbatim |

Not available from the log (so not in the state): aUEC balance, cargo, ship health/fuel, coordinates,
star system name for every location, reputation.

## Try it

```sh
# Auto-detects the newest Game.log (launcher log, then common install folders on every fixed drive)
dotnet run --project src/EDNexus.Cli -- --sc
# A specific file (e.g. from logbackups), printing every recognised event
dotnet run --project src/EDNexus.Cli -- --sc --sc-log "D:\RSI\StarCitizen\LIVE\Game.log" --events
# Follow the live log while playing
dotnet run --project src/EDNexus.Cli -- --sc --watch
```

Set `STARCITIZEN_GAMELOG` to a Game.log (or its folder) to skip detection.

## Validation status

Formats were taken from public parsers (MIT: DimmaDont/all-slain, DefaultHahn/sc-log-tracker) and checked
against a synthetic log (`tests/StarCitizen.GameLog.Tests/Fixtures/session.log`) plus sc-log-tracker's demo
log. **Not yet validated against a real 4.x Game.log.** Do that before building UI on it.

## Next steps

1. Validate against real `Game.log` + `logbackups` files from the current LIVE build; fix recognisers.
2. App: a game switch (Elite Dangerous / Star Citizen) in Settings, behind a feature flag. In Star Citizen
   mode the engine host runs a `GameLogTailer` instead of the `JournalWatcher`.
3. Cards for SC mode: Session (handle, shard, location, jurisdiction/armistice), Contracts (active +
   objectives), Health & crime (injuries, CrimeStat), Party, Event feed. Dev-mode sample sources for each.
4. Optional: a location/ship name data set (e.g. from a community API) instead of the `ScNames` heuristics.
5. Twitch card for SC (location, ship, contracts) once the app side exists.
