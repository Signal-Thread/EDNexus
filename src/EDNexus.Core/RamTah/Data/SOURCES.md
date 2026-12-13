# Ram Tah helper: data provenance

The Ram Tah mission helper (`RamTahTracker`, `RamTahRules`) ships **no data tables**. Everything it
shows comes from the commander's own journal, read as it is written, plus reference data EDNexus
already carries. Clean-room per epic #182: nothing here comes from SrvSurvey (code, assets, maps,
location tables or text).

| What | Where it comes from | Status |
|---|---|---|
| Which missions are Ram Tah's | The mission's own `Name` / `LocalisedName` / `Faction` naming Ram Tah, or the mission being accepted at (or handed in at) Ram Tah's base. The base and system are read from `Engineering/Data/engineers.json` (see that folder's `SOURCES.md`); nothing new is bundled. | **Unverified.** No journal on the development machine had a Ram Tah mission when this was written (checked 2026-12-11), so the exact mission symbols have not been observed. The rule is deliberately name-based and kept in one place (`RamTahRules.IsRamTahMission`) so it can be tightened once a real event is seen. |
| What a mission needs | The `Commodity` / `Commodity_Localised` / `Count` fields of `MissionAccepted` (the same fields real collect missions carry; checked against real `Mission_Collect_Industrial` events). | Field shape verified on real journals; whether Ram Tah's missions use these fields is unverified. A mission without them shows as "requirements not reported". |
| Held counts | `CommanderState` inventory kept by `StateTracker`: `Cargo`, `Materials`, `ShipLocker`/`BackpackChange`. | As accurate as those trackers. |
| Obelisk data materials | The `ancient*` encoded materials in `Engineering/Data/materials.json` (names such as "Pattern Alpha Obelisk Data"). | Existing reference data. |
| Guardian site positions | `ApproachSettlement` events whose `Name` starts `$Ancient` (or whose localised name says Guardian / Ancient Ruins), using the `Latitude` / `Longitude` / `BodyName` the game logged. Recorded from the commander's own journals, all of them on start-up. | Recognition of the `$Ancient` symbol is unverified on this machine's journals (no Guardian site visits). |
| Obelisk data positions | The live `Status.json` surface position (`Surface/SurfacePosition`) at the moment of a `MaterialCollected` for an obelisk data material. Live only (the journal logs no position with a pick-up), and kept in memory for the session. | Recorded from the commander's own play. |
