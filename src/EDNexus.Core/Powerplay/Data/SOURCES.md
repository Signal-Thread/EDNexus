# Powerplay reference data — sources and verification

Where every number in `Powerplay/Data/` came from and what is still unverified. Only `*.json` in this
folder is embedded (`EDNexus.Core.csproj`), so this file does not ship. The licensing notes in
`Exobio/Data/SOURCES.md` apply here too: use facts about the game, never copy another tool's tables.

Last reviewed: **2026-12-05**.

## Data in this folder

| Data | File | Source | Status |
|---|---|---|---|
| Merits at which ranks 1–5 begin (0 / 2,000 / 5,000 / 9,000 / 15,000) | `powerplay-ranks.json` → `ranks` | Community-reported Powerplay 2.0 ladder (forum and wiki summaries of the 2024 launch; Frontier has not published a table). Written from general knowledge, not copied from a specific tool. | **Rank 1 = 0 is certain** (a new pledge starts at rank 1 with no merits). **Ranks 2–5 are UNVERIFIED** (`"verified": false`): the maintainer's journals contain no rank-ups below rank 11. |
| Merits per rank after rank 5 (8,000) | `powerplay-ranks.json` → `meritsPerRankAfterTable` | Same community-reported ladder. | **Partly verified** against real journals (local analysis only, no journal data committed): `Powerplay` at rank 10 with 55,804 merits (table: rank 10 from 55,000, rank 11 from 63,000), and the single `PowerplayRank` → 11, written on the grant that took `TotalMerits` from 62,396 to 63,644 (2026-10-18). Both are consistent with 15,000 + 8,000 × (rank − 5); they bracket rank 11's threshold to 62,397–63,644 but do not prove the step for other ranks. Pinned by `PowerplayStateTests`. |
| Top rank | `powerplay-ranks.json` → `maxRank` | — | **UNKNOWN**, so `null` (open-ended). Community sources describe rank 100 as the last with a reward; whether ranks continue past it is not confirmed. |
| Weekly cycle tick: Thursday 07:00 UTC | `powerplay-cycle.json` | Community-reported Powerplay cycle tick (the weekly Thursday tick, as in Powerplay 1.0). | **UNVERIFIED** (`"verified": false`). Journals carry no cycle marker, so it cannot be checked locally. The day is well established; the hour should be confirmed against an in-game countdown or Frontier's own statement. |

## Notes from real journals (2026-08-30 to 2026-12-05, 77 files)

- 64 `Powerplay`, 54 `PowerplayMerits`, 1 `PowerplayRank`; no `PowerplayJoin`, `PowerplayLeave` or
  `PowerplayDefect`, so those shapes follow Frontier's journal documentation (`Power`; `FromPower`/`ToPower`).
- `Powerplay.Merits` is the lifetime total (it matches the latest `TotalMerits`), not a weekly figure.
- `PowerplayMerits.TotalMerits` does not always move by `MeritsGained`: one 1,248 grant left the total
  unchanged, and others moved it by less than the grant. The tallies therefore sum `MeritsGained`.
- The grant is often written **before** the event that earned it, in the same second or one second
  earlier (mission hand-ins, exploration sales). See the attribution remarks on `PowerplayTracker`.
- Some grants follow nothing but `ShipTargeted` in combat: bounty-less kills of enemy-power ships have
  no journal event, so they land in "Other".
