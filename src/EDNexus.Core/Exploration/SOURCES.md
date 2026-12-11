# Exploration payout estimates: sources and method

Where the cartography values in `CartographyValue.cs` come from, how they are worked out, and what is
still uncertain. Used by the Exploration card (`SystemSurveyTracker`), the first-discovery tally
(`ExplorationSessionTally`) and the Exploration Session card (`ExplorationTracker`). Nothing in this
folder is embedded, so this file does not ship.

Last reviewed: **2026-12-10** (issue #187). Clean-room: no code, tables or text were taken from
SrvSurvey or any other third-party tool. Only numeric facts about the game are used, written up here
in our own words.

## Sources

| # | Source | What we take from it | Licence / terms |
|---|---|---|---|
| 1 | MattG, ["Exploration value formulae"](https://forums.frontier.co.uk/threads/exploration-value-formulae.232000/), Frontier forums (updated for Odyssey) | The per-class constants, the mass exponent and factor, the mapping multipliers, the efficiency bonus, the 500 cr floor, the 2.6x first-discovery multiplier and the Odyssey mapping uplift. | Forum post, no licence stated. Only the numbers (facts about the game) are used. The thread sits behind a bot check and could not be re-read automatically on 2026-12-10; the constants are the ones already in `CartographyValue.cs`, now cross-checked against source 2. |
| 2 | Elite Dangerous Wiki (Fandom), [Explorer](https://elite-dangerous.fandom.com/wiki/Explorer), section "Scan Values", revision 172743, retrieved 2026-12-10 through the MediaWiki API | Worked examples: for each of 20 planet classes at its median mass, the payout for FSS only, FSS + first discovery, FSS + efficient map, and FSS + efficient map + first discovered + first mapped. The table cites source 1 and predates Odyssey (game version 3.3). | Community content, CC BY-SA by default. Only the numbers are used, as test expectations. |
| 3 | Frontier Developments, the Player Journal documentation published with each game update | What the events mean: `Scan` (`PlanetClass`, `StarType`, `MassEM`, `StellarMass`, `TerraformState`, `WasDiscovered`, `WasMapped`, `ScanType`), `SAAScanComplete` (`ProbesUsed`, `EfficiencyTarget`), `FSSDiscoveryScan` / `FSSAllBodiesFound` (body counts), `FSDJump` (`JumpDist`). | Game documentation, © Frontier. Field names only. |
| 4 | The maintainer's own journals (local, never committed) | Real event shapes, and a rough comparison with what Universal Cartographics actually paid (see "Checked against real sales"). | Own play. |

## The formula, in our words

**Planets.** Every planet class has a base constant *k*. A terraformable body adds a terraforming bonus
to its *k*; an Earth-like world always counts as terraformable.

| Class (journal spelling) | k | k if terraformable |
|---|---|---|
| Metal rich body | 21,790 | (same) |
| Ammonia world | 96,932 | (same) |
| Sudarsky class I gas giant | 1,656 | (same) |
| Sudarsky class II gas giant | 9,654 | (same) |
| High metal content body | 9,654 | 9,654 + 100,677 |
| Water world | 64,831 | 64,831 + 116,295 |
| Earthlike body | 64,831 + 116,295 | (always) |
| Everything else (rocky, icy, rocky ice, other gas giants, water giants) | 300 | 300 + 93,328 |

The detailed (FSS) scan is worth `k + k × 0.56591828 × mass^0.2`, mass in Earth masses. Mass is the
only physical property that matters.

Mapping (DSS) multiplies that by:

- **3.3333333333** when someone has already mapped the body;
- **8.0956** when the commander is first to map a body someone else discovered;
- **3.699622554** when the commander both discovered and is first to map it (the 2.6x
  first-discovery multiplier below then applies on top);
- then **x1.25** when the map used no more probes than the body's `EfficiencyTarget`.

Since Odyssey a mapped value also gets an **uplift of 30% of itself, or 555 cr if that is more**.

Then, for scans and maps alike: the value is **never less than 500 cr**, and a body nobody had discovered
before (`WasDiscovered: false`) pays **2.6x**.

**Stars.** `k + mass × k / 66.25`, mass in solar masses, with k = 1,200 for ordinary stars, 14,057 for
white dwarfs (any `StarType` starting with D) and 22,628 for neutron stars, black holes and the
supermassive black hole; then 2.6x for a first discovery. Stars cannot be mapped.

## What the tracker counts, and what it leaves out

- Each body is valued once, keyed by `SystemAddress` + `BodyID`; an auto-scan followed by an FSS scan
  of the same body counts once.
- A map adds only what it pays **over** the scan (its value with the scan included, less the scan), so
  scan + mapping never counts the scan twice.
- `ScanType: NavBeaconDetail` bodies are not valued: nav-beacon data is not sold to Universal
  Cartographics. Belt clusters and rings (no `PlanetClass`/`StarType`) are not valued.
- A missing `WasDiscovered` / `WasMapped` (pre-3.3 journals) is read as "already discovered / mapped",
  so the estimate never promises a bonus the journal did not confirm.
- **Not added:** full-system bonuses. Community sources mention a bonus for finding every body with
  the FSS and for mapping every mappable body, but the maintainer's sales below did not show it clearly
  enough to model, so `FSSAllBodiesFound` is shown as a status only.
- **Not applied:** the cut taken when selling at a fleet carrier or a station with a tariff, and data
  lost on death. The figures are what the data would pay at a normal Universal Cartographics contact.
- Exobiology is not part of these totals; it has its own tracker and sources (`../Exobio/Data/SOURCES.md`).

## Tests

`tests/EDNexus.Tests/Exploration/CartographyValueTests.cs`:

- `Matches_the_published_worked_examples_for_every_planet_class`: all 20 rows x 4 columns of source 2,
  within 1 cr (the wiki rounds independently). The mapped columns are computed with the Odyssey uplift
  off, because the table predates it.
- The Odyssey uplift (30% and the 555 cr minimum), first discovery on top of the uplift, the
  efficiency bonus, and the three mapping multipliers, each against values worked by hand from the
  table above.
- Stars by class and mass, and journal versus Spansh spellings of the same class.

`ExplorationTrackerTests.cs` covers the once-per-body rule, map-before-scan, nav beacons, session
resets and replays.

## Known uncertainties

1. **Order of the efficiency bonus and the Odyssey uplift.** `CartographyValue` applies the 1.25 before
   the uplift. The two orders agree whenever 30% of the mapped value exceeds 555 cr; they differ only
   for small bodies (mapped value under about 1,850 cr), by at most 1.25 x 555 - 555 = 139 cr per body
   (before the 2.6x). Not settled, because source 1 could not be re-read.
2. **Stars against real sales.** In the maintainer's single-system sales of star-only systems, what was
   paid differed from the estimate by roughly -10% to +20%. The cause is not established (possibly the
   honk's own small payment per body, or data from bodies not individually scanned).
3. **Planets against real sales.** Multi-system sales could not be matched body-for-body (the sale lists
   bodies per system, not which ones), so the planet formula rests on source 2's worked examples, which
   it matches exactly.

## Checked against real sales (2026-12-10)

A scratch script (not committed) replayed all 69 local journals, valued every scanned body with the
formula above, and compared each `MultiSellExplorationData` / `SellExplorationData` with the bodies
scanned in its systems since the previous sale. Totals were in the right order of magnitude but not
exact, mainly because a sale can include bodies found by the honk alone and the journal does not
say which bodies a sale covered. The `Bonus` field of those sales did not behave like the 2.6x
first-discovery uplift (it is far smaller), so the tracker does not try to reconcile against it.
