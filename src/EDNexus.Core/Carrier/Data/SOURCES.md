# Fleet carrier reference data — sources

Where every number in `fleet-carrier.json` came from and how far it has been checked. Only `*.json`
in this folder is embedded (`EDNexus.Core.csproj`), so this file does not ship. The journal reports
the carrier's balance, its services and their state, but never what anything costs or how the jump
countdown is phased, so these values are the only part of the carrier card that is not read live.
Frontier has changed carrier economics before; when a value changes, edit the JSON and this file,
not code.

Last reviewed: **2026-12-05**.

## Primary secondary source

Elite Dangerous Wiki (Fandom), page **Drake-Class Carrier**, revision **171694**, retrieved
2026-12-05 via the MediaWiki API
(`api.php?action=parse&page=Drake-Class_Carrier&prop=wikitext`). Community content (CC BY-SA by
default); only the numeric facts are used, nothing is copied. The page in turn cites Frontier's own
forum posts: *Fleet Carriers - Content Reveal Announcement* (March 2020) and *Fleet Carriers - Beta 1 -
Feedback Changes*
(<https://forums.frontier.co.uk/threads/fleet-carriers-beta-1-feedback-changes.542193/>), and the
April 2020 livestream recap.

## Values

| Key | Value | Source | Status |
|---|---|---|---|
| `coreWeeklyUpkeep` | 5,000,000 cr/week | Wiki "Upkeep" section: "starting at 5 million credits for a newly-purchased, unmodified vessel"; core services (Captain/Bridge Crew, Commodities, CarrierFuel/Tritium Depot) "Included in minimum upkeep fee". | **Verified by journal arithmetic** (see below). |
| `perJumpMaintenance` | 100,000 cr per jump | Wiki "Upkeep": "a flat cost of 100,000 credits per jump", charged with the weekly upkeep. | **Verified by journal arithmetic** (see below). Not used for the weeks-left estimate, which covers services only; the card mentions it next to the route. |
| `services.*.active` | per service, see JSON | Wiki services table, "Upkeep cost (active)". | **Verified** for Refuel, Repair, Rearm, VoucherRedemption, Exploration, Shipyard, VistaGenomics, PioneerSupplies, Bartender (see below). **Unverified** for Outfitting (active) and BlackMarket: the maintainer's carrier never ran either active through a clean week. |
| `services.*.paused` | per service, see JSON | Wiki services table, "Upkeep cost (suspended)". | **Verified** for Outfitting (1,500,000). **Unverified** for every other paused figure. The Bartender's suspended cost (1,250,000) is unusually close to its active cost (1,750,000); treat it with suspicion. |
| `jumpLockdownLeadSeconds` | 200 s (3:20) | Wiki "Jumping": "At three minutes and 20 seconds before departure, the Fleet Carrier enters pre-flight lockdown", listing the HUD phase "Lockdown protocol active (3:20 - 2:15)". | **Unverified against journals**: the game logs nothing at lock-down. The journals are consistent with the wiki's "cancel until 10 minutes before departure": across 143 `CarrierJumpRequest`s, the 9 `CarrierJumpCancelled`s all came 728 s or more before the booked `DepartureTime`, and every request was booked 910 s or more ahead. |

The post-jump cooldown is **not** in this file: it already lives in
`Overlay/OverlayContentBuilder.CarrierCooldown` (5 minutes, backed there by journals showing the next
booking accepted about 5:02 after departure) and the carrier card and voice callouts reuse it.

## Journal arithmetic (2026-12-05)

Upkeep is deducted from the carrier balance at the weekly server tick (Thursday 07:00 UTC). The
maintainer's journals (September to December 2026; local analysis only, no journal data committed)
were scanned for the `CarrierBalance` in consecutive `CarrierStats`/`CarrierFinance` events either
side of a Thursday tick, with the service states from `CarrierStats.Crew`, and the number of
completed jumps in that upkeep week (`CarrierJumpRequest` followed by `CarrierLocation` in the
booked system).

Services active in all three weeks below: Refuel, Repair, Rearm, VoucherRedemption, Exploration,
Shipyard, VistaGenomics, PioneerSupplies, Bartender. By the table, 5,000,000 + 22,950,000 =
**27,950,000** per week before jumps.

| Week ending (Thu) | Jumps | Predicted (27.95M + jumps × 100k) | Balance change across the tick |
|---|---|---|---|
| 2026-10-29 | 17 | 29,650,000 | −29,650,000 (no other activity between the two readings) |
| 2026-11-05 | 24 | 30,350,000 | −30,350,038 |
| 2026-11-12 | 17 | 29,650,000 | −29,650,038 |

A fourth week (ending 2026-09-17: Refuel, Repair, Rearm, VoucherRedemption, Exploration, Shipyard,
VistaGenomics active; Outfitting paused; 9 jumps) predicts 23,600,000 against an observed drop of
23,461,827 over three days that also carried tax income, which is consistent.

An earlier week (ending 2026-09-03) came out about 1.4M above the prediction. The journals start
that week, so jumps made before the first journal was written are not counted; it is not treated as
a contradiction.
